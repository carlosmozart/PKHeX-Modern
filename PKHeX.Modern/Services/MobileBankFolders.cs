using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// Bank em pasta externa no Android. A pasta escolhida no seletor (content://) nao tem caminho local: o app guarda uma
/// copia privada em external-banks/&lt;id&gt;/&lt;nome&gt;, que o BankStorage usa como uma pasta externa comum, e sincroniza:
/// ao abrir o app traz o que mudou na pasta; cada gravacao ou exclusao no Bank vai de volta para a pasta original.
/// Um arquivo alterado nos dois lados fica com a versao da pasta; a do app vai para os backups.
/// O provedor da pasta pode ser lento ou travar (nuvem): as chamadas a ele saem da thread da interface, e quem precisa do
/// resultado espera por tempo limitado (<see cref="FlushAsync"/>).
/// </summary>
public sealed partial class MobileBankFolders
{
    public sealed class Folder
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Bookmark { get; set; } = "";
        /// <summary>Arquivo → SHA-256 do conteudo na ultima sincronizacao (igual nos dois lados).</summary>
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Arquivo → SHA-256 do que estava sendo gravado na pasta, anotado antes de gravar. Se o app ou o provedor cair no
        /// meio, a proxima sincronizacao sabe que o arquivo pela metade e daqui, e nao uma mudanca feita fora do app.
        /// Vazio: o app ia apagar o arquivo da pasta; se ele sumiu, tambem nao foi por fora.
        /// </summary>
        public Dictionary<string, string> Writing { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Arquivo → o que havia na pasta e o que ia por cima, junto com <see cref="Writing"/>. Um pedaco pode ser um Pokemon
        /// valido (os 136 primeiros bytes de um .pk5 de equipe) e a copia do app pode ja ser outra: so isto prova que e daqui.
        /// </summary>
        public Dictionary<string, Attempt> Attempts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Arquivo → conteudo da pasta que nao forma um Pokemon e nao e daqui (outro app copiando?). Se continuar igual, e reparado.</summary>
        public Dictionary<string, Doubt> Doubts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Arquivo → SHA-256 do que esta vindo da pasta pela primeira vez, anotado antes de gravar no app. Se o app cair antes de
        /// passar para <see cref="Files"/>, a proxima sincronizacao sabe que o arquivo veio de la, e nao e outro Pokemon.
        /// </summary>
        public Dictionary<string, string> Arriving { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>A copia do app recebeu a marca <see cref="MirrorMark(string)"/>: sem a marca, nao e mais a mesma pasta.</summary>
        public bool Marked { get; set; }

        /// <summary>Ha arquivo da pasta que pode estar pela metade.</summary>
        public bool NeedsRepair => Writing.Count + Doubts.Count > 0;
        /// <summary>O arquivo da pasta foi visto inteiro (ou saiu dela): a marca so sai aqui.</summary>
        public void Settle(string name) { Writing.Remove(name); Attempts.Remove(name); Doubts.Remove(name); }
    }

    /// <summary>Uma gravacao na pasta: conteudo anterior e conteudo novo.</summary>
    public sealed record Attempt(byte[] Before, byte[] After);
    /// <summary>Acima disto (nenhum Pokemon chega perto) o conteudo nao entra no registro.</summary>
    private const int MaxAttempt = 64 * 1024;
    /// <summary>Conteudo suspeito visto na pasta: qual, quando e em que abertura do app.</summary>
    public sealed record Doubt(string Hash, DateTime Seen, string Session);
    /// <summary>
    /// Arquivo que marca a copia do app, numa pasta dentro dela. Se a copia sumir e for criada de novo, a marca nao volta
    /// sozinha: arquivos que faltam sem ela nao foram apagados por ninguem.
    /// </summary>
    private static string MirrorMark(string local) => Path.Combine(local, ".pkhex-copia", "marca.txt");
    /// <summary>Quanto um conteudo suspeito tem de ficar igual, na mesma abertura do app, antes de ser reparado.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(30);

    private readonly string _root;
    private readonly string _index;
    private readonly Dictionary<string, Folder> _folders;
    private readonly Dictionary<string, IStorageFolder> _handles = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Action<string> _status;
    private readonly string _session = Guid.NewGuid().ToString("N");
    /// <summary>Pastas vistas em dia desde que o app abriu: so nelas a copia do app deixa de ser a unica garantida.</summary>
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    /// <summary>O registro das pastas estava ilegivel ou sumiu, e as copias continuam no disco.</summary>
    private readonly bool _indexLost;
    private static readonly HashSet<string> Extensions = new(EntityFileExtension.GetExtensionsAll().Select(e => "." + e), StringComparer.OrdinalIgnoreCase);

    public MobileBankFolders(string root, Action<string> status)
    {
        _root = Path.Combine(root, "external-banks");
        _index = Path.Combine(root, "external-banks.json");
        _status = status;
        Directory.CreateDirectory(_root);
        _folders = Load(out _indexLost);
    }

    /// <summary>Le o registro. Um registro ilegivel vai para o lado (nunca e coberto), e as pastas que ainda derem para ler continuam.</summary>
    private Dictionary<string, Folder> Load(out bool lost)
    {
        var folders = new Dictionary<string, Folder>();
        if (!File.Exists(_index))
        {
            lost = Directory.EnumerateDirectories(_root).Any();
            return folders;
        }
        lost = false;
        try
        {
            byte[] index = [];
            SafeFile.Retry(() => index = File.ReadAllBytes(_index));
            foreach (var (id, json) in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(index) ?? [])
            {
                try
                {
                    if (json.Deserialize<Folder>() is { Id.Length: > 0, Name.Length: > 0, Bookmark.Length: > 0 } f && f.Id == id)
                    {
                        // O JSON devolve dicionarios que diferenciam maiusculas; a pasta nao diferencia.
                        f.Files = Clean(f.Files);
                        f.Writing = Clean(f.Writing);
                        f.Attempts = Clean(f.Attempts);
                        f.Doubts = Clean(f.Doubts);
                        f.Arriving = Clean(f.Arriving);
                        foreach (var bad in f.Attempts.Where(a => a.Value.Before is null || a.Value.After is null).Select(a => a.Key).ToArray())
                            f.Attempts.Remove(bad);
                        folders[id] = f;
                        continue;
                    }
                }
                catch (JsonException ex) { CrashLog.Write(ex); }
                lost = true;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { CrashLog.Write(ex); lost = true; }
        if (lost)
            try { File.Move(_index, $"{_index}.{DateTime.Now:yyyyMMdd-HHmmss-fff}.invalido"); if (folders.Count > 0) Persist(folders); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashLog.Write(ex); }
        return folders;

        static Dictionary<string, T> Clean<T>(Dictionary<string, T>? from) where T : class
        {
            var to = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in from ?? [])
                if (value is not null) to[name] = value;
            return to;
        }
    }

    /// <summary>Copias privadas registradas (os caminhos que entram em ExternalBankFolders).</summary>
    public IEnumerable<string> LocalPaths => _folders.Values.Select(LocalPath);

    public bool IsMirror(string path) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(_root) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Nome da pasta original (as mensagens do Bank mostram este, nao o caminho da copia).</summary>
    public string Describe(string path) => Find(path)?.Name ?? path;

    private string LocalPath(Folder f) => Path.Combine(_root, f.Id, f.Name);

    private Folder? Find(string path) => _folders.Values.FirstOrDefault(f => string.Equals(Path.GetFullPath(LocalPath(f)), Path.GetFullPath(path), StringComparison.Ordinal));

    private void Persist() => Persist(_folders);
    private void Persist(Dictionary<string, Folder> folders) => SafeFile.Write(_index, JsonSerializer.SerializeToUtf8Bytes(folders));

    /// <summary>A pasta nao foi removida do Bank (nem removida e adicionada de novo) enquanto a sincronizacao esperava o provedor.</summary>
    private bool IsListed(Folder folder) => ReferenceEquals(_folders.GetValueOrDefault(folder.Id), folder);

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static string SafeName(string name)
    {
        name = Path.GetFileName(name.Replace('\\', '/'));
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) || name is "." or ".." ? "Pasta" : name;
    }

    /// <summary>Escolhe a pasta no seletor, guarda o acesso e traz os arquivos. Retorna o caminho da copia (ou nulo se cancelou).</summary>
    public async Task<string?> AddAsync(IStorageProvider provider)
    {
        var picked = (await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Pasta com arquivos .pk* para usar como banco", AllowMultiple = false })).FirstOrDefault();
        if (picked is null)
            return null;
        var bookmark = await picked.SaveBookmarkAsync() ?? throw new IOException("O Android não deixou guardar o acesso a esta pasta.");
        var id = Hash(System.Text.Encoding.UTF8.GetBytes(picked.Path.ToString()))[..16];
        if (!_folders.TryGetValue(id, out var folder))
            _folders[id] = folder = new Folder { Id = id, Name = SafeName(picked.Name), Bookmark = bookmark };
        else
            folder.Bookmark = bookmark;
        _handles[id] = picked;
        Persist();
        await SyncAsync(folder, provider);
        return LocalPath(folder);
    }

    /// <summary>Pasta saiu da lista do Bank: apaga a copia privada (os arquivos da pasta original ficam).</summary>
    public void Remove(string path)
    {
        if (Find(path) is not { } folder)
            return;
        // A copia pode ser a unica inteira: o que nao chegou la vai antes para os backups (tudo, se a pasta nao foi vista em dia
        // desde que o app abriu). Sem conseguir, a copia fica no disco.
        int kept = 0;
        bool safe = true;
        try
        {
            foreach (var (name, file) in LocalFiles(path))
            {
                var data = File.ReadAllBytes(file.FullName);
                if (_seen.Contains(folder.Id) && !folder.Writing.ContainsKey(name) && !folder.Doubts.ContainsKey(name) && folder.Files.GetValueOrDefault(name) == Hash(data))
                    continue;
                Keep(folder, name, data);
                kept++;
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); safe = false; }
        _folders.Remove(folder.Id);
        _handles.Remove(folder.Id);
        _seen.Remove(folder.Id);
        lock (_queued) _queued.Remove(path);
        Persist();
        if (safe)
            try { Directory.Delete(Path.Combine(_root, folder.Id), true); } catch (IOException) { }
        if (kept > 0)
            _status($"{kept} arquivo(s) podem não estar na pasta {folder.Name}; a versão do app foi para os backups.");
    }

    /// <summary>Guarda uma versao que vai sair de um dos lados, sem gravar por cima de outra e sem repetir a que ja esta la.</summary>
    private void Keep(Folder folder, string name, byte[] data)
    {
        if (data.Length == 0)
            return;
        var backup = Path.Combine(Path.GetDirectoryName(SaveBackup.Folder) ?? _root, "external-bank-conflicts", folder.Id);
        Directory.CreateDirectory(backup);
        if (Directory.GetFiles(backup).Any(f => f.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length == data.Length && File.ReadAllBytes(f).AsSpan().SequenceEqual(data)))
            return;
        var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}";
        var path = Path.Combine(backup, $"{stamp} {name}");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(backup, $"{stamp}-{i} {name}");
        SafeFile.Write(path, data);
    }

    /// <summary>Sincroniza todas as pastas (ao abrir o app).</summary>
    public async Task SyncAllAsync(IStorageProvider provider)
    {
        foreach (var folder in _folders.Values.ToArray())
            await SyncAsync(folder, provider);
        if (_indexLost)
            _status("O registro das pastas externas do Bank se perdeu. Os Pokémon continuam no app; remova e adicione cada pasta de novo no Bank.");
    }

    /// <summary>Uma gravacao do Bank mudou a copia: leva a mudanca para a pasta original. False se nao chegou la.</summary>
    public async Task<bool> PushAsync(string path, IStorageProvider provider)
    {
        if (Find(path) is { } folder)
            return await SyncAsync(folder, provider);
        if (!IsMirror(path) || !Directory.Exists(path))
            return true;
        _status($"Sem acesso à pasta {Path.GetFileName(path)}. Remova e adicione a pasta de novo no Bank."); // copia sem registro: nao ha para onde levar
        return false;
    }

    /// <summary>A Activity mudou: solta os acessos abertos pela anterior (voltam pelo marcador guardado).</summary>
    public void DropHandles() => _handles.Clear();

    private async Task<IStorageFolder?> OpenAsync(Folder folder, IStorageProvider provider)
    {
        if (_handles.TryGetValue(folder.Id, out var handle))
            return handle;
        handle = await Task.Run(() => provider.OpenFolderBookmarkAsync(folder.Bookmark));
        if (handle is not null)
            _handles[folder.Id] = handle;
        return handle;
    }

    private static async Task<byte[]> ReadAsync(IStorageFile file)
    {
        await using var input = await file.OpenReadAsync();
        return await MobileDocuments.ReadBoundedAsync(input);
    }

    private static async Task<Dictionary<string, (IStorageFile File, byte[] Data, DateTimeOffset When)>> ReadRemoteAsync(IStorageFolder folder)
    {
        var remote = new Dictionary<string, (IStorageFile File, byte[] Data, DateTimeOffset When)>(StringComparer.OrdinalIgnoreCase);
        await foreach (var item in folder.GetItemsAsync())
        {
            if (item is not IStorageFile file || !Extensions.Contains(Path.GetExtension(file.Name)))
                continue;
            var data = await ReadAsync(file);
            var props = await file.GetBasicPropertiesAsync();
            remote[SafeName(file.Name)] = (file, data, props.DateCreated ?? props.DateModified ?? DateTimeOffset.MinValue);
        }
        return remote;
    }

    /// <summary>
    /// Os nomes que a pasta tem agora, ou nulo se nao da para acreditar na resposta: sem permissao, ou com o provedor fora do
    /// ar, o Android devolve uma lista vazia sem erro. Vazia de verdade, a pasta ainda diz a data dela.
    /// </summary>
    private static async Task<HashSet<string>?> ListAsync(IStorageFolder folder)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool any = false;
        await foreach (var item in folder.GetItemsAsync())
        {
            any = true;
            if (item is IStorageFile)
                names.Add(SafeName(item.Name));
        }
        return any || (await folder.GetBasicPropertiesAsync()) is { DateModified: not null } or { DateCreated: not null } ? names : null;
    }

    /// <summary>
    /// Forma um Pokemon: tamanho de caixa ou de equipe, checksum certo e especie que existe (um arquivo so de zeros tem checksum
    /// certo). Os formatos sem checksum (Gen 1/2, Colosseum, XD) so permitem conferir o tamanho e a especie.
    /// </summary>
    private static bool IsReadable(string name, byte[] data)
        => BankStorage.Parse(data, Path.GetExtension(name)) is { ChecksumValid: true, Species: > 0 } pk && pk.Species <= pk.MaxSpeciesID;

    /// <summary>
    /// O comeco do que estava sendo gravado, sozinho ou seguido do resto do conteudo anterior (nem todo provedor corta o
    /// arquivo ao abrir), ou o proprio conteudo anterior, que so chega aqui se ja era um pedaco.
    /// </summary>
    private static bool IsPiece(byte[] remote, Attempt attempt)
    {
        int same = remote.AsSpan().CommonPrefixLength(attempt.After);
        return same == remote.Length
            || remote.Length == attempt.Before.Length && remote.AsSpan(same).SequenceEqual(attempt.Before.AsSpan(same));
    }

    /// <summary>
    /// O arquivo da pasta sobrou de uma gravacao interrompida do app. <paramref name="proven"/>: os bytes sao mesmo os da
    /// tentativa; sem isso, basta nao formar um Pokemon.
    /// </summary>
    private static bool IsHalfWritten(Folder folder, string name, byte[] remote, byte[]? local, out bool proven)
    {
        proven = false;
        if (!folder.Writing.TryGetValue(name, out var writing))
            return false;
        if (folder.Attempts.TryGetValue(name, out var attempt))
            proven = IsPiece(remote, attempt);
        else if (writing.Length > 0 && local is not null && remote.Length < local.Length && local.AsSpan().StartsWith(remote))
            return true; // marca antiga, sem o conteudo: vale a comparacao com a copia do app
        return proven || !IsReadable(name, remote);
    }

    /// <summary>
    /// Sem marca: a pasta tem um arquivo que nao forma um Pokemon, e o do app forma (ou foi apagado no app). Nao e uma mudanca
    /// que valha a troca, tenha o tamanho que tiver.
    /// </summary>
    private static bool IsDamaged(Folder folder, string name, byte[] remote, byte[]? local)
        => !IsReadable(name, remote) && (local is null ? folder.Files.ContainsKey(name) : IsReadable(name, local));

    /// <summary>
    /// Pode ser outro app no meio de uma copia: so vale reparar o que continuar igual na abertura seguinte do app, ou depois
    /// de <see cref="Patience"/>.
    /// </summary>
    private bool IsSettled(Folder folder, string name, string hash)
    {
        if (folder.Doubts.GetValueOrDefault(name) is { } doubt && doubt.Hash == hash)
            return doubt.Session != _session || DateTime.UtcNow - doubt.Seen >= Patience;
        folder.Doubts[name] = new Doubt(hash, DateTime.UtcNow, _session);
        return false;
    }

    private static Dictionary<string, FileInfo> LocalFiles(string local) => !Directory.Exists(local) ? []
        : new DirectoryInfo(local).GetFiles().Where(f => Extensions.Contains(f.Extension)).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Confere se a copia do app ainda e a mesma pasta. Se ela sumiu (ou foi criada de novo, vazia), o que falta nela nao foi
    /// apagado por ninguem: tudo sai do registro e volta da pasta como arquivo novo. Uma gravacao que nao terminou tem o
    /// conteudo no registro: volta dele, para a copia sumida ou para o arquivo do app que se estragou. True se refez algo.
    /// </summary>
    private bool PrepareMirror(Folder folder, string local, ICollection<string> remote)
    {
        var mark = MirrorMark(local);
        bool same = File.Exists(mark);
        bool lost = !same && folder.Files.Count + folder.Writing.Count > 0 && (folder.Marked || LocalFiles(local).Count == 0);
        bool restored = false;
        Directory.CreateDirectory(local);
        foreach (var (name, writing) in folder.Writing.ToArray())
        {
            var path = Path.Combine(local, name);
            var mine = File.Exists(path) ? File.ReadAllBytes(path) : null;
            if (lost && mine is not null && !(folder.Attempts.TryGetValue(name, out var done) && mine.AsSpan().SequenceEqual(done.After)))
            {
                File.Move(path, FreePath(local, name, remote)); // guardado depois que a copia sumiu: e outro Pokemon, com o mesmo nome
                mine = null;
            }
            if (mine is null ? !lost : IsReadable(name, mine))
                continue;
            if (folder.Attempts.GetValueOrDefault(name) is { } attempt && Hash(attempt.After) == writing && (mine is null || IsReadable(name, attempt.After)))
            {
                if (mine is not null) Keep(folder, name, mine);
                SafeFile.Write(path, attempt.After);
                restored = true;
            }
            else if (mine is null)
                folder.Settle(name); // era uma exclusao, ou nao ha de onde refazer: o que estiver na pasta volta
        }
        if (lost)
        {
            foreach (var name in folder.Files.Keys.Concat(folder.Doubts.Keys).Where(n => !folder.Writing.ContainsKey(n)).ToArray())
            {
                if (folder.Files.Remove(name, out var last))
                    folder.Arriving[name] = last; // com este conteudo, um arquivo que ainda apareca na copia e o mesmo Pokemon
                folder.Settle(name);
            }
        }
        if (same)
            return restored;
        // Copia refeita: primeiro o registro sem os arquivos que sumiram, depois a marca. Se o app cair no meio, refaz de novo.
        folder.Marked |= lost;
        if (lost) Persist();
        Directory.CreateDirectory(Path.GetDirectoryName(mark)!);
        SafeFile.Write(mark, System.Text.Encoding.UTF8.GetBytes(folder.Id));
        folder.Marked = true;
        Persist();
        return lost;
    }

    /// <summary>Um nome que nenhum dos lados usa: "Pikachu (2).pk5".</summary>
    private static string FreePath(string local, string name, ICollection<string> remote)
    {
        for (int i = 2; ; i++)
        {
            var free = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
            if (!remote.Contains(free, StringComparer.OrdinalIgnoreCase) && !File.Exists(Path.Combine(local, free)))
                return Path.Combine(local, free);
        }
    }

    /// <summary>
    /// Traz da pasta o que mudou la (arquivo sem mudanca no app) e leva para a pasta o que mudou no app.
    /// Falhas viram mensagem de status e false; a copia privada nunca e apagada por um erro de acesso. True so com os dois
    /// lados iguais: um arquivo que pode estar pela metade continua marcado (Writing) ate ser visto inteiro na pasta.
    /// </summary>
    private async Task<bool> SyncAsync(Folder folder, IStorageProvider provider)
    {
        // Uma chamada presa no provedor segura a vez (soltar deixaria duas gravacoes no mesmo arquivo); as outras desistem.
        if (!await _lock.WaitAsync(BusyTimeout))
        {
            _status($"A pasta {folder.Name} não respondeu. As alterações continuam no app e vão na próxima sincronização.");
            return false;
        }
        try
        {
            _seen.Remove(folder.Id);
            var remoteFolder = await OpenAsync(folder, provider);
            if (remoteFolder is null)
            {
                _status($"Sem acesso à pasta {folder.Name}. Remova e adicione a pasta de novo no Bank.");
                return false;
            }
            // Algo mudou num dos lados entre ler e gravar: comeca de novo com o que ha agora.
            for (int pass = 0; pass < 3; pass++)
            {
                if (!IsListed(folder))
                    return true;
                if (await SyncOnceAsync(folder, remoteFolder) is not { } done)
                    continue;
                if (done) _seen.Add(folder.Id);
                return done;
            }
            _status($"A pasta {folder.Name} mudou durante a sincronização. As alterações continuam no app e vão na próxima sincronização.");
            return false;
        }
        catch (Exception) when (!IsListed(folder)) { return true; } // removida do Bank no meio: o que faltava ja foi para os backups
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            try { Persist(); } catch (Exception inner) { CrashLog.Write(inner); } // o que ja foi levado nao se repete
            _status($"Não foi possível sincronizar a pasta {folder.Name}: {FriendlyError.Text(ex)}. As alterações continuam no app e vão na próxima sincronização.");
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Uma passada pelos dois lados. Nulo: algo mudou no meio e e preciso olhar de novo.</summary>
    private async Task<bool?> SyncOnceAsync(Folder folder, IStorageFolder remoteFolder)
    {
        // Pasta original: arquivos .pk* com conteudo e data (a ordem das caixas segue a data, depois o nome).
        var remote = await Task.Run(() => ReadRemoteAsync(remoteFolder));
        if (remote.Count == 0 && folder.Files.Keys.Concat(folder.Writing.Keys).Any(n => !IsLeaving(n)) && await Task.Run(() => ListAsync(remoteFolder)) is null)
        {
            _status($"A pasta {folder.Name} apareceu vazia, e não deu para confirmar. Os Pokémon continuam no app. Se você a esvaziou de propósito, remova a pasta do Bank.");
            return false;
        }
        CheckListed();
        var local = LocalPath(folder);
        bool rebuilt = PrepareMirror(folder, local, remote.Keys);

        byte[]? Local(string name) => File.Exists(Path.Combine(local, name)) ? File.ReadAllBytes(Path.Combine(local, name)) : null;
        bool IsLeaving(string name) => folder.Writing.GetValueOrDefault(name) == ""; // o app ja ia apagar da pasta
        void CheckListed() { if (!IsListed(folder)) throw new OperationCanceledException(); }
        static bool Same(byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);

        bool arriving = false;
        foreach (var (name, r) in remote)
        {
            if (folder.Files.ContainsKey(name) || Local(name) is not null || folder.Arriving.GetValueOrDefault(name) == Hash(r.Data))
                continue;
            folder.Arriving[name] = Hash(r.Data);
            arriving = true;
        }
        if (arriving)
            Persist(); // antes de gravar no app

        // 1) Da pasta para o app, na ordem da pasta (no Android a data de criacao local segue a ordem de gravacao).
        int conflicts = 0, waiting = 0, removed = 0;
        bool again = false;
        var repair = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // vao por cima (ou saem) mesmo que o app esteja como na ultima vez
        foreach (var (name, r) in remote.OrderBy(r => r.Value.When).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase))
        {
            var remoteHash = Hash(r.Data);
            var localData = Local(name);
            var localHash = localData is null ? null : Hash(localData);
            bool interrupted = folder.Writing.TryGetValue(name, out var writing);
            // Inteiro e conhecido: a pasta nao mudou, os dois lados estao iguais, ou a gravacao terminou e o app caiu antes de
            // registrar. Uma mudanca no app (se houver) vai no passo 2, a nao ser que o arquivo do app tenha se estragado.
            if (remoteHash == folder.Files.GetValueOrDefault(name) || remoteHash == localHash || remoteHash == writing)
            {
                if (localData is null || remoteHash == localHash || IsReadable(name, localData) || !IsReadable(name, r.Data))
                {
                    folder.Files[name] = remoteHash;
                    folder.Settle(name);
                    continue;
                }
                rebuilt = true;
            }
            else if (IsHalfWritten(folder, name, r.Data, localData, out var proven) || !interrupted && IsDamaged(folder, name, r.Data, localData))
            {
                // Um pedaco desta gravacao pode ser refeito ja. O que nao e dela espera: outro app pode estar gravando.
                bool ours = proven || interrupted && !folder.Attempts.ContainsKey(name);
                if (!ours && !IsSettled(folder, name, remoteHash))
                {
                    waiting++;
                    continue;
                }
                if (!proven || IsReadable(name, r.Data))
                    Keep(folder, name, r.Data); // nao da para ter certeza de que nao e de outro app
                repair.Add(name);
                continue;
            }
            else if (localData is not null && (interrupted || localHash != folder.Files.GetValueOrDefault(name)))
                conflicts++; // mudou nos dois lados: vale a pasta
            if (localData is not null)
                Keep(folder, name, localData);
            // Um nome que o registro nao conhece e o app tambem usou: sao dois Pokemon, e o do app continua no Bank com outro nome.
            bool other = localData is not null && !interrupted && !folder.Files.ContainsKey(name) && folder.Arriving.GetValueOrDefault(name) != localHash && IsReadable(name, localData);
            var path = Path.Combine(local, name);
            var temp = await Task.Run(() => SafeFile.Stage(local, r.Data));
            // A troca e o ultimo passo, sem espera no meio: uma edicao feita no app enquanto isso nao e coberta.
            if (!IsListed(folder) || !Same(Local(name), localData))
            {
                SafeFile.TryDelete(temp);
                CheckListed();
                again = true;
                continue;
            }
            try
            {
                if (other) File.Move(path, FreePath(local, name, remote.Keys));
                SafeFile.Retry(() => File.Move(temp, path, true));
            }
            catch { SafeFile.TryDelete(temp); throw; }
            if (r.When != DateTimeOffset.MinValue)
            {
                try { File.SetCreationTimeUtc(path, r.When.UtcDateTime); File.SetLastWriteTimeUtc(path, r.When.UtcDateTime); }
                catch (Exception) { /* sem suporte no sistema de arquivos: fica a ordem de gravacao */ }
            }
            folder.Files[name] = remoteHash;
            folder.Settle(name);
        }
        // Apagado na pasta: some do app, se o app nao mudou o arquivo. So com a pasta respondendo e o nome fora dela duas vezes.
        var missing = folder.Files.Keys.Where(n => !remote.ContainsKey(n)).ToArray();
        if (missing.Length > 0)
        {
            var names = await Task.Run(() => ListAsync(remoteFolder));
            CheckListed();
            if (names is null ? !missing.All(IsLeaving) : missing.Any(names.Contains))
                return Again();
            foreach (var name in missing)
            {
                if (folder.Writing.ContainsKey(name) || folder.Doubts.ContainsKey(name))
                {
                    folder.Files.Remove(name); // o que sumiu podia ser so um pedaco: a copia do app fica e vai de novo no passo 2
                    continue;
                }
                var localData = Local(name);
                if (localData is not null && Hash(localData) != folder.Files[name])
                    continue;
                if (localData is not null)
                {
                    Keep(folder, name, localData);
                    File.Delete(Path.Combine(local, name));
                    removed++;
                }
                folder.Files.Remove(name);
            }
        }

        // 2) Do app para a pasta: arquivos novos ou alterados, e os apagados no app.
        var localFiles = LocalFiles(local);
        if (!File.Exists(MirrorMark(local)))
            return Again(); // a copia sumiu agora: a lista acima nao diz o que foi apagado
        foreach (var name in localFiles.Keys)
        {
            if (Local(name) is not { } data)
            {
                again = true;
                continue;
            }
            var hash = Hash(data);
            bool exists = remote.TryGetValue(name, out var r);
            if (!repair.Contains(name) && (folder.Files.GetValueOrDefault(name) == hash || exists && folder.Doubts.ContainsKey(name)))
                continue;
            // O que vai ser coberto ainda e o que foi lido? Criar por cima de um arquivo que apareceu agora tambem o apagaria.
            var now = exists ? await Task.Run(() => ReadAsync(r.File)) : null;
            if (exists ? !Same(now, r.Data) : await Task.Run(() => remoteFolder.GetFileAsync(name)) is not null)
            {
                again = true;
                continue;
            }
            CheckListed();
            var before = exists ? r.Data : [];
            folder.Writing[name] = hash;
            if (before.Length <= MaxAttempt && data.Length <= MaxAttempt) folder.Attempts[name] = new Attempt(before, data);
            else folder.Attempts.Remove(name);
            Persist(); // antes de tocar na pasta
            var target = exists ? r.File : await Task.Run(() => CreateAsync(name));
            await Task.Run(() => MobileDocuments.WriteVerifiedAsync(target, data));
            folder.Files[name] = hash;
            folder.Settle(name);
        }
        var gone = folder.Files.Keys.Union(repair, StringComparer.OrdinalIgnoreCase).Where(n => !localFiles.ContainsKey(n) && (repair.Contains(n) || !folder.Doubts.ContainsKey(n))).ToList();
        var deleted = gone.Where(remote.ContainsKey).ToList();
        foreach (var name in deleted)
            folder.Writing.TryAdd(name, "");
        if (deleted.Count > 0)
            Persist(); // se o app cair depois de apagar e a pessoa desfizer, o Pokemon nao some do app
        foreach (var name in deleted.ToArray())
        {
            var now = await Task.Run(() => ReadAsync(remote[name].File));
            CheckListed();
            if (Local(name) is not null || !Same(now, remote[name].Data))
            {
                again = true; // voltou para o app, ou mudou na pasta, enquanto isso
                deleted.Remove(name);
                gone.Remove(name);
                continue;
            }
            Keep(folder, name, now);
            await Task.Run(() => remote[name].File.DeleteAsync());
        }
        if (deleted.Count > 0)
        {
            // O provedor pode aceitar a exclusao e nao apagar: so a pasta relida diz. (Sem prova de que esta vazia, vale: o
            // arquivo foi lido um instante antes, e se ele reaparecer so volta para o Bank.)
            var left = await Task.Run(() => ListAsync(remoteFolder));
            if (deleted.FirstOrDefault(n => left?.Contains(n) == true) is { } kept)
                throw new IOException($"não foi possível apagar {kept} na pasta");
        }
        // Fora dos dois lados: nao ha mais o que reparar.
        foreach (var name in gone.Concat(folder.Writing.Keys.Concat(folder.Doubts.Keys).Where(n => !remote.ContainsKey(n) && !localFiles.ContainsKey(n))).ToArray())
        {
            folder.Files.Remove(name);
            folder.Settle(name);
        }
        if (again)
            return Again();
        folder.Arriving.Clear();
        Persist();
        if (rebuilt)
            _status($"A cópia da pasta {folder.Name} no app estava incompleta e foi refeita. Nada foi apagado na pasta.");
        if (removed > 0)
            _status($"{removed} arquivo(s) apagados na pasta {folder.Name} saíram do Bank; a versão do app foi para os backups.");
        if (conflicts > 0)
            _status($"{conflicts} arquivo(s) da pasta {folder.Name} mudaram no app e fora dele; ficou a versão da pasta e a do app foi para os backups.");
        if (waiting > 0)
            _status($"{waiting} arquivo(s) da pasta {folder.Name} parecem incompletos. A versão do app foi mantida; se continuarem assim na próxima sincronização, ela vai para a pasta.");
        return !folder.NeedsRepair;

        bool? Again() { Persist(); return null; }

        // Alguns provedores trocam o nome (acrescentam ".bin" ou "(1)"): o arquivo sumiria do Bank na sincronizacao seguinte.
        async Task<IStorageFile> CreateAsync(string name)
        {
            var file = await remoteFolder.CreateFileAsync(name);
            if (file is not null && string.Equals(SafeName(file.Name ?? name), name, StringComparison.OrdinalIgnoreCase))
                return file;
            if (file is not null && (await ReadAsync(file)).Length == 0)
                await file.DeleteAsync(); // o vazio que acabou de ser criado aqui
            throw new IOException($"não foi possível criar {name} na pasta {folder.Name}");
        }
    }
}
