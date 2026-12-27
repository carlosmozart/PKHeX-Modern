using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace PKHeX.Modern.Services;

/// <summary>Documento SAF e copia privada persistente. URIs content:// nunca viram caminhos locais.</summary>
public sealed class MobileDocuments
{
    public const int MaxBytes = 64 * 1024 * 1024;
    /// <param name="Relative">Saves da pasta de saves: caminho dentro da pasta escolhida (o acesso vem da pasta, nao do arquivo).</param>
    /// <param name="Stamp">Tamanho e data do original na ultima leitura (pula a releitura quando nada mudou).</param>
    /// <param name="Pending">Conteudo de uma gravacao que comecou e ainda nao terminou (fica se o app cair no meio dela).</param>
    public sealed record Document(string Id, string Name, string Path, string? Bookmark, string Hash, string? Relative = null, string? Stamp = null, string? Pending = null);

    /// <summary>Acha o arquivo original de um save da pasta de saves depois de reabrir o app (definido pelo MobileSaveFolder).</summary>
    public Func<Document, IStorageProvider, Task<IStorageFile?>>? ResolveRelative { get; set; }
    private readonly string _root;
    private readonly Dictionary<string, IStorageFile> _handles = new();
    private readonly Dictionary<string, Document> _documents;
    /// <summary>Entregues nesta sessao sem que a copia privada pudesse ser atualizada: o original tem este conteudo.</summary>
    private readonly Dictionary<string, string> _delivered = new();
    public MobileDocuments(string root)
    {
        _root = root;
        Directory.CreateDirectory(Path.Combine(root, "documents"));
        Directory.CreateDirectory(Path.Combine(root, "document-backups"));
        var index = Path.Combine(root, "documents.json");
        _documents = File.Exists(index)
            ? JsonSerializer.Deserialize<Dictionary<string, Document>>(File.ReadAllText(index)) ?? new() : new();
    }
    public IReadOnlyList<Document> Recent => _documents.Values.Where(d => File.Exists(d.Path)).Reverse().ToArray();
    public Document? Find(string path) => _documents.Values.FirstOrDefault(d => d.Path == ZipSaves.FileOf(path));
    public static async Task<byte[]> ReadBoundedAsync(Stream input)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer)) > 0)
        {
            if (output.Length + read > MaxBytes) throw new IOException("Arquivo maior que 64 MiB.");
            await output.WriteAsync(buffer.AsMemory(0, read));
        }
        return output.ToArray();
    }
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public string PathFor(IStorageFile file)
    {
        var id = Hash(System.Text.Encoding.UTF8.GetBytes(file.Path.ToString()));
        var name = Path.GetFileName(file.Name.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") name = "save.sav";
        return Path.Combine(_root, "documents", id, name);
    }
    public async Task<Document> ImportAsync(IStorageFile file)
    {
        await using var input = await file.OpenReadAsync();
        var bytes = await ReadBoundedAsync(input);
        var path = PathFor(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var validation = path + ".import";
        await File.WriteAllBytesAsync(validation, bytes);
        try
        {
            bool zip = Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);
            if (zip)
            {
                using var archive = ZipFile.OpenRead(validation);
                if (archive.Entries.Count > 2048 || archive.Entries.Sum(e => e.Length) > MaxBytes)
                    throw new IOException("ZIP com entradas demais ou conteúdo descompactado maior que 64 MiB.");
            }
            if (zip ? !ZipSaves.ReadAll(validation).Any() : CoreAdapter.LoadSave(validation) is null)
                throw new IOException("Este arquivo não contém um save reconhecido.");
        }
        finally { File.Delete(validation); }
        if (File.Exists(path)) SaveBackup.BeforeOverwrite(path);
        await File.WriteAllBytesAsync(path, bytes);
        string? bookmark = null;
        try { bookmark = await file.SaveBookmarkAsync(); } catch (NotSupportedException) { }
        var id = Path.GetFileName(Path.GetDirectoryName(path))!;
        var doc = new Document(id, file.Name, path, bookmark, Hash(bytes));
        _documents[id] = doc;
        _handles[id] = file;
        Persist();
        return doc;
    }
    private void Persist()
    {
        var path = Path.Combine(_root, "documents.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_documents));
        File.Move(path + ".tmp", path, true);
    }
    /// <summary>
    /// Grava no documento original e confere; so depois a copia privada recebe o mesmo conteudo, e por isso ela serve de prova
    /// de que a entrega aconteceu. Se lancar, a copia privada continua como era, e SafeFile.IsIntact diz se o original tambem.
    /// </summary>
    public async Task SaveAsync(Document doc, byte[] bytes, IStorageProvider provider)
    {
        IStorageFile file;
        byte[] original;
        string folder;
        try
        {
            (file, original, folder) = await PrepareAsync(doc, bytes, provider);
            _documents[doc.Id] = _documents.GetValueOrDefault(doc.Id, doc) with { Pending = Hash(bytes) };
            Persist();
        }
        catch (Exception ex) { SafeFile.MarkIntact(ex); throw; } // nada foi gravado ainda
        await ReplaceAsync(file, original, bytes);
        // Entregue: daqui em diante nada pode dizer que a gravacao falhou.
        try
        {
            _delivered[doc.Id] = Hash(bytes);
            await Task.Run(() => SafeFile.Write(doc.Path, bytes));
            _documents[doc.Id] = _documents.GetValueOrDefault(doc.Id, doc) with { Hash = Hash(bytes), Pending = null };
            Persist();
            PruneBackups(folder);
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    private async Task<(IStorageFile File, byte[] Original, string Folder)> PrepareAsync(Document doc, byte[] bytes, IStorageProvider provider)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Arquivo maior que 64 MiB.");
        if (!_handles.TryGetValue(doc.Id, out var file))
        {
            file = doc.Bookmark is not null ? await provider.OpenFileBookmarkAsync(doc.Bookmark)
                : doc.Relative is not null && ResolveRelative is { } resolve ? await resolve(doc, provider) : null;
            if (file is null) throw new IOException("O Android não concedeu acesso ao arquivo original. Use Salvar como.");
            _handles[doc.Id] = file;
        }
        byte[] original;
        await using (var input = await file.OpenReadAsync()) original = await ReadBoundedAsync(input);
        // A copia privada igual ao original tambem serve: o app caiu entre atualizar a copia e o registro dela.
        var now = Hash(original);
        if (now != doc.Hash && now != _delivered.GetValueOrDefault(doc.Id) && !(File.Exists(doc.Path) && now == Hash(await File.ReadAllBytesAsync(doc.Path)))
            && !IsHalfWritten(doc, original))
            throw new IOException("O arquivo original mudou em outro app. Abra-o novamente ou use Salvar como para preservar as duas versões.");
        var folder = Path.Combine(_root, "document-backups", doc.Id);
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Path.GetFileName(doc.Path)}");
        await Task.Run(() => SafeFile.Write(backup, original));
        SaveBackup.WriteMetadata(backup, "Salvar");
        return (file, original, folder);
    }

    /// <summary>
    /// O documento ficou pela metade (o app ou o provedor caiu no meio da gravacao): deixou de ser um save, e a copia privada
    /// ainda e um. Ele nao substitui a copia, e pode ser gravado por cima (com o conteudo atual nos backups, como sempre).
    /// </summary>
    public bool IsHalfWritten(Document doc, byte[] content)
    {
        var now = Hash(content);
        var pending = _documents.GetValueOrDefault(doc.Id, doc).Pending;
        if (now == doc.Hash || now == pending || !File.Exists(doc.Path)) return false;
        return !IsSave(content, checksums: pending is not null) && IsSave(File.ReadAllBytes(doc.Path), checksums: false);
        bool IsSave(byte[] data, bool checksums)
        {
            if (!Path.GetExtension(doc.Path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return PKHeX.Core.SaveUtil.TryGetSaveFile(data, out var sav) && (!checksums || sav.ChecksumsValid);
            try { using var archive = new ZipArchive(new MemoryStream(data)); return archive.Entries.Count > 0; }
            catch (InvalidDataException) { return false; }
        }
    }

    /// <summary>
    /// Provedores SAF nao oferecem troca atomica (o backup completo existe antes de qualquer escrita). Se a gravacao falhar, o
    /// conteudo anterior volta; o erro sai marcado como intacto so quando o documento e relido e esta como era.
    /// </summary>
    private static async Task ReplaceAsync(IStorageFile file, byte[] original, byte[] bytes)
    {
        try { await WriteVerifiedAsync(file, bytes); }
        catch (Exception ex)
        {
            try { await WriteVerifiedAsync(file, original); SafeFile.MarkIntact(ex); }
            catch (Exception)
            {
                try
                {
                    await using var input = await file.OpenReadAsync();
                    if (Hash(await ReadBoundedAsync(input)) == Hash(original)) SafeFile.MarkIntact(ex);
                }
                catch (Exception) { } // sem acesso: nao da para saber como ficou
            }
            throw;
        }
    }

    public async Task ExportCopyAsync(IStorageFile file, byte[] bytes)
    {
        byte[] previous;
        string folder;
        try
        {
            if (bytes.Length > MaxBytes) throw new IOException("Arquivo maior que 64 MiB.");
            // Salvar como tambem pode selecionar um arquivo existente: preservar seu conteudo antes.
            await using (var input = await file.OpenReadAsync()) previous = await ReadBoundedAsync(input);
            folder = Path.Combine(_root, "document-backups", Path.GetFileName(Path.GetDirectoryName(PathFor(file)))!);
            if (previous.Length > 0)
            {
                Directory.CreateDirectory(folder);
                var backup = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Path.GetFileName(file.Name)}");
                await Task.Run(() => SafeFile.Write(backup, previous));
                SaveBackup.WriteMetadata(backup, "Salvar como");
            }
        }
        catch (Exception ex) { SafeFile.MarkIntact(ex); throw; }
        await ReplaceAsync(file, previous, bytes);
        try { if (Directory.Exists(folder)) PruneBackups(folder); } catch (Exception ex) { CrashLog.Write(ex); }
    }
    public static async Task WriteVerifiedAsync(IStorageFile file, byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Arquivo maior que 64 MiB.");
        await using (var output = await file.OpenWriteAsync())
        {
            if (output.CanSeek) { output.Position = 0; output.SetLength(0); }
            await output.WriteAsync(bytes);
            await output.FlushAsync();
        }
        await using var verify = await file.OpenReadAsync();
        if (Hash(await ReadBoundedAsync(verify)) != Hash(bytes))
            throw new IOException("A gravação não foi confirmada pelo provedor. O backup foi preservado; tente Salvar como.");
    }
    /// <summary>Saves registrados pela pasta de saves (Relative preenchido).</summary>
    public IEnumerable<Document> FolderDocuments => _documents.Values.Where(d => d.Relative is not null).ToArray();

    /// <summary>Registra (ou atualiza) um save da pasta de saves, ja copiado para <paramref name="localPath"/>.</summary>
    public Document Register(IStorageFile file, string localPath, string relative, string hash, string stamp)
    {
        var id = Hash(System.Text.Encoding.UTF8.GetBytes(file.Path.ToString()));
        var doc = new Document(id, file.Name, localPath, null, hash, relative, stamp);
        _documents[id] = doc;
        _handles[id] = file;
        Persist();
        return doc;
    }

    /// <summary>Mesmo original, sem mudanca: so guarda o arquivo aberto nesta sessao (Salvar nao precisa procurar de novo).</summary>
    public void Attach(Document doc, IStorageFile file) => _handles[doc.Id] = file;

    /// <summary>A Activity mudou: solta os acessos abertos por ela que voltam sozinhos (pelo marcador ou pela pasta de saves).</summary>
    public void DropHandles()
    {
        foreach (var id in _handles.Keys.Where(id => _documents.GetValueOrDefault(id) is { } doc && (doc.Bookmark is not null || doc.Relative is not null)).ToArray())
            _handles.Remove(id);
    }

    /// <summary>Tira da biblioteca um save que sumiu da pasta (a copia privada e apagada).</summary>
    public void Forget(Document doc)
    {
        _documents.Remove(doc.Id);
        _handles.Remove(doc.Id);
        Persist();
        try { if (File.Exists(doc.Path)) File.Delete(doc.Path); } catch (IOException) { }
    }

    public static string HashOf(byte[] data) => Hash(data);

    public IReadOnlyList<string> Backups(Document doc)
    {
        var folder = Path.Combine(_root, "document-backups", doc.Id);
        return Directory.Exists(folder) ? Directory.GetFiles(folder).Where(p => !SaveBackup.IsMetadata(p)).OrderByDescending(p => p).ToArray() : [];
    }

    private static void PruneBackups(string folder)
    {
        foreach (var old in new DirectoryInfo(folder).GetFiles().Where(f => !SaveBackup.IsMetadata(f.Name)).OrderByDescending(f => f.Name).Skip(20))
        {
            old.Delete();
            File.Delete(SaveBackup.MetadataPath(old.FullName));
        }
    }
}
