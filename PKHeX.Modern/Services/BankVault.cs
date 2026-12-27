using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>O que muda fora do save junto com um passo do desfazer. Se lançar, nada mudou e o passo não anda.</summary>
public interface IHistorySide
{
    void Undo();
    void Redo();
}

/// <summary>Um arquivo do Bank guardado inteiro (os bytes originais, sem reexportar), com o lugar a que pertence.</summary>
public sealed class VaultFile
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public string Blob { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Title { get; set; } = "";
    public bool External { get; set; }
    public DateTime Created { get; set; }
    [JsonIgnore] public string FullPath => Path.Combine(Folder, Name);
    [JsonIgnore] internal byte[]? Data { get; set; }
    [JsonIgnore] internal bool Unreadable { get; init; }
    internal bool SamePlace(VaultFile o) => Hash == o.Hash && string.Equals(FullPath, o.FullPath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Vínculo (anexado) antes e depois da operação.</summary>
public sealed class VaultLink
{
    public string Id { get; set; } = "";
    public BankLink? Before { get; set; }
    public BankLink? After { get; set; }
}

/// <summary>
/// Intenção de gravar um save, registrada antes de tocar no arquivo e retirada só depois de ele ser conferido. Se o app cair
/// no meio, o conteúdo do arquivo diz se a gravação aconteceu; sem como saber, vale o que preserva os originais.
/// </summary>
public sealed class VaultWrite
{
    /// <summary>A gravação a que pertence (um save pode ter várias operações a caminho).</summary>
    public string Id { get; set; } = "";
    /// <summary>Arquivo local que mostra o resultado: o do save (ou o zip) ou, no Android, a cópia privada. Null: não há como conferir.</summary>
    public string? File { get; set; }
    /// <summary>O destino é um documento do Android: a cópia privada só muda depois dele, então ela ainda antiga não prova nada.</summary>
    public bool Remote { get; set; }
    public string? OldHash { get; set; }
    public string? NewHash { get; set; }
    /// <summary>Lado gravado, numa transferência entre dois saves.</summary>
    public bool Destination { get; set; }
    /// <summary>O estado (antes ou depois da operação) que o arquivo passa a ter.</summary>
    public bool State { get; set; }
}

/// <summary>Um Pokémon que voltou ao Bank (ou mudou de lugar ao voltar).</summary>
public sealed record BankReturn(string Name, string Place, bool Moved);

/// <summary>
/// Uma mudança no Bank com os originais guardados. As ligadas a um save ficam guardadas até o save ser gravado: desfazer,
/// fechar sem salvar ou o app ser encerrado devolvem ao Bank o que saiu dele.
/// </summary>
public sealed class BankOperation : IHistorySide
{
    public string Id { get; set; } = "";
    public string What { get; set; } = "";
    public DateTime When { get; set; }
    /// <summary>Ligada a um save aberto (as outras terminam assim que são gravadas).</summary>
    public bool Tied { get; set; }
    /// <summary>Gravação em andamento: se o app cair aqui, a abertura seguinte devolve os originais.</summary>
    public bool Working { get; set; }
    /// <summary>O Bank está no estado de depois da operação.</summary>
    public bool Applied { get; set; }
    /// <summary>O arquivo do save, no disco, está no estado de depois da operação.</summary>
    public bool InFile { get; set; }
    public List<VaultFile> Before { get; set; } = [];
    public List<VaultFile> After { get; set; } = [];
    public List<VaultLink> Links { get; set; } = [];

    // Entre dois saves: Applied/InFile valem para a origem; estes, para o destino.
    public bool BetweenSaves { get; set; }
    public bool Arrived { get; set; }
    public bool ArrivedInFile { get; set; }

    /// <summary>Gravações do save sem confirmação: em andamento, ou que falharam sem deixar claro como ficou o arquivo.</summary>
    public List<VaultWrite> Writes { get; set; } = [];

    [JsonIgnore] internal string Dir { get; set; } = "";
    [JsonIgnore] internal SlotHistory? Owner { get; set; }
    [JsonIgnore] internal SlotHistory? DestinationOwner { get; set; }
    [JsonIgnore] internal (bool Source, bool Destination) PreviousInFile { get; set; }

    internal void Persist() => SafeFile.WriteText(Path.Combine(Dir, BankVault.InfoFile), JsonSerializer.Serialize(this));

    void IHistorySide.Undo() { if (BankVault.IsLive(this) && Applied) BankVault.Swap(this, After, Before, strict: false, toAfter: false); }
    void IHistorySide.Redo() { if (BankVault.IsLive(this) && !Applied) BankVault.Swap(this, Before, After, strict: false, toAfter: true); }

    /// <summary>O lado de um dos dois saves numa transferência entre eles.</summary>
    internal sealed class SaveSide(BankOperation op, bool source) : IHistorySide
    {
        public void Undo() => Set(false);
        public void Redo() => Set(true);
        private void Set(bool value)
        {
            if (!BankVault.IsLive(op)) return;
            var before = (op.Applied, op.Arrived);
            if (source) op.Applied = value; else op.Arrived = value;
            try { op.Persist(); }
            catch { (op.Applied, op.Arrived) = before; throw; }
        }
    }
}

/// <summary>Vários lados num passo só: se um falhar, os que já mudaram voltam.</summary>
public sealed class HistorySides(params IHistorySide[] sides) : IHistorySide
{
    public void Undo() => Run(s => s.Undo(), s => s.Redo());
    public void Redo() => Run(s => s.Redo(), s => s.Undo());
    private void Run(Action<IHistorySide> go, Action<IHistorySide> back)
    {
        for (int i = 0; i < sides.Length; i++)
        {
            try { go(sides[i]); }
            catch
            {
                while (--i >= 0) back(sides[i]);
                throw;
            }
        }
    }
}

/// <summary>
/// Monta uma mudança de um ou mais slots do Bank que acontece inteira ou não acontece. Os arquivos são resolvidos ao
/// montar (numa pasta externa, a posição muda quando outro arquivo sai) e conferidos de novo ao gravar.
/// </summary>
public sealed class BankTransaction(string what)
{
    private readonly List<VaultFile> _before = [];
    private readonly List<VaultFile> _after = [];
    private readonly List<VaultLink> _links = [];

    /// <summary>Tira do Bank o que está no slot (nada, se estiver vazio).</summary>
    public BankTransaction Remove(BankBox box, int slot)
    {
        Take(box, slot);
        return this;
    }

    private VaultFile? Take(BankBox box, int slot)
    {
        var state = BankStorage.Probe(box, slot);
        if (state.Error is { } error) throw error;
        if (state.File is not { } path) return null;
        if (_before.FirstOrDefault(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase)) is { } already) return already;
        var file = new VaultFile
        {
            Folder = Path.GetDirectoryName(path)!, Name = Path.GetFileName(path), External = box.IsExternal, Data = state.Data,
            Hash = BankVault.HashOf(state.Data!), Created = File.GetCreationTimeUtc(path), Title = BankVault.TitleOf(state.Pkm, path), Unreadable = !state.IsReadable,
        };
        _before.Add(file);
        return file;
    }

    /// <summary>Grava o Pokémon no slot, no formato dele. O que houver ali sai na mesma operação.</summary>
    public BankTransaction Write(BankBox box, int slot, PKM pk)
    {
        var data = CoreAdapter.GetEntityBytes(pk);
        // Confere antes de tocar no Bank: o arquivo precisa voltar a ser o mesmo Pokémon ao ser lido.
        if (BankStorage.Parse(data, "." + pk.Extension) is not { } read || !StoredPokemon.Equal(read, pk))
            throw new IOException("o Pokémon não pôde ser conferido no formato de arquivo do Bank");
        return Put(box, slot, pk, data, pk.Extension);
    }

    /// <summary>Leva os bytes de um arquivo do Bank para outro lugar do Bank, sem reescrever os dados.</summary>
    public BankTransaction Write(BankBox box, int slot, BankSlotState source)
        => Put(box, slot, source.Pkm!, source.Data!, Path.GetExtension(source.File!).TrimStart('.'));

    /// <summary>Num lote: grava só em slot vago (ou que esta mesma operação esvazia), sem nunca substituir outro arquivo.</summary>
    public BankTransaction Add(BankBox box, int slot, PKM pk)
    {
        CheckVacant(box, slot);
        return Write(box, slot, pk);
    }
    public BankTransaction Add(BankBox box, int slot, BankSlotState source)
    {
        CheckVacant(box, slot);
        return Write(box, slot, source);
    }
    private bool _append;
    private void CheckVacant(BankBox box, int slot)
    {
        var path = BankStorage.GetSlotFile(box, slot);
        bool vacant = path is null || _before.Any(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase));
        // Pasta externa: as posições andam quando outro arquivo entra ou sai; o novo vai para o fim.
        if (!vacant && !box.IsExternal) throw new IOException("o slot de destino foi ocupado");
        _append = !vacant;
    }

    private BankTransaction Put(BankBox box, int slot, PKM pk, byte[] data, string extension)
    {
        var old = _append ? null : Take(box, slot);
        _append = false;
        if (old is { Unreadable: true }) throw new IOException(BankStorage.UnreadableSlot);
        string name;
        if (box.IsExternal)
        {
            // Pasta externa: nome no padrão do PKHeX. Substituindo, o arquivo novo herda a posição (a data) do antigo.
            name = Path.ChangeExtension(CoreAdapter.GetEntityFileName(pk), extension);
            var stem = Path.GetFileNameWithoutExtension(name);
            for (int i = 2; IsTaken(name); i++)
                name = $"{stem} ({i}).{extension}";
        }
        else
        {
            name = $"{slot + 1:00} {BankStorage.FileTitle(pk)}.{extension}";
        }
        _after.Add(new VaultFile
        {
            Folder = box.Folder, Name = name, External = box.IsExternal, Data = data, Hash = BankVault.HashOf(data),
            Created = box.IsExternal && old is not null ? old.Created : DateTime.UtcNow.AddMilliseconds(_after.Count * 10), Title = BankVault.TitleOf(pk, name),
        });
        return this;

        bool IsTaken(string n) => _after.Any(f => f.External && Same(f, n))
            || (File.Exists(Path.Combine(box.Folder, n)) && !_before.Any(f => Same(f, n)));
        bool Same(VaultFile f, string n) => string.Equals(f.FullPath, Path.Combine(box.Folder, n), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>O vínculo do Pokémon passa a ser este (null = deixa de ser anexado; as variantes continuam guardadas).</summary>
    public BankTransaction Link(PKM pk, BankLink? link)
    {
        var id = BankLinks.IdOf(pk);
        if (_links.All(l => l.Id != id) && (link is not null || BankLinks.Find(pk) is not null))
            _links.Add(new VaultLink { Id = id, Before = BankLinks.Find(pk)?.Copy(), After = link });
        return this;
    }

    public bool IsEmpty => _before.Count == 0 && _after.Count == 0 && _links.Count == 0;

    /// <summary>
    /// Grava tudo ou lança sem mudar nada. <paramref name="owner"/>: histórico do save de onde vieram ou para onde vão os
    /// Pokémon; sem ele, a mudança é só do Bank e termina aqui.
    /// </summary>
    /// <param name="hold">Sem dono, mas ainda pode voltar atrás: quem chama encerra com Keep ou Revert.</param>
    public BankOperation Commit(SlotHistory? owner = null, bool hold = false)
    {
        var op = BankVault.Begin(what, owner is not null || hold);
        op.Owner = owner;
        op.Before = _before; op.After = _after; op.Links = _links;
        BankVault.Start(op);
        return op;
    }
}

/// <summary>
/// Onde ficam os originais de tudo o que está a caminho: <c>bank\.guardados\&lt;sessão&gt;\&lt;operação&gt;\</c>. Cada
/// sessão do app segura um arquivo aberto; na abertura seguinte, o que sobrou de uma sessão que não fechou é conferido e
/// devolvido. Na dúvida, um Pokémon fica repetido, nunca apagado.
/// </summary>
public static class BankVault
{
    internal const string InfoFile = "info.json";
    internal const string LockFile = "sessao.lock";
    internal const string FolderName = ".guardados";
    public const string RecoveryBox = "Recuperados";

    private static readonly List<BankOperation> Live = [];
    private static readonly List<BankReturn> Notes = [];
    private static string? _root, _session;
    private static FileStream? _lock;

    /// <summary>Testes: chamado antes de cada passo em disco, para falhar ou encerrar o app ali.</summary>
    public static Action<string>? Checkpoint { get; set; }

    internal static string HashOf(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    internal static string TitleOf(PKM? pk, string file) => pk is null || CoreAdapter.IsEmpty(pk) ? Path.GetFileName(file) : pk.IsEgg ? "Ovo" : CoreAdapter.GetSpeciesName(pk.Species);
    internal static bool IsLive(BankOperation op) => Live.Contains(op) && _root == BankStorage.Root;

    /// <summary>O que voltou para um lugar diferente do original desde a última consulta.</summary>
    public static IReadOnlyList<BankReturn> TakeNotes()
    {
        BankReturn[] notes = [.. Notes];
        Notes.Clear();
        return notes;
    }

    // Sessão
    private static string Session()
    {
        if (_root != BankStorage.Root) Release();
        if (_session is not null && Directory.Exists(_session)) return _session;
        _root = BankStorage.Root;
        _session = Path.Combine(_root, FolderName, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_session);
        _lock = new FileStream(Path.Combine(_session, LockFile), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        return _session;
    }

    /// <summary>Solta a sessão (a pasta do Bank vai ser trocada, ou não há mais nada a caminho).</summary>
    private static void Release()
    {
        _lock?.Dispose();
        _lock = null;
        if (_session is not null && Live.Count == 0) DeleteFolder(_session);
        Live.Clear();
        Notes.Clear();
        _session = _root = null;
    }

    private static void DeleteFolder(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) SafeFile.Retry(() => Directory.Delete(dir, true));
            if (Path.GetDirectoryName(dir) is { } parent && Path.GetFileName(parent) == FolderName && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashLog.Write(ex); }
    }

    // Operações
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static BankOperation Begin(string what, bool tied)
    {
        var id = Guid.NewGuid().ToString("N");
        return new BankOperation { Id = id, What = what, When = DateTime.UtcNow, Tied = tied, Dir = Path.Combine(Session(), id) };
    }

    /// <summary>Guarda os originais, registra e grava. Se falhar, tudo continua como estava.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static void Start(BankOperation op)
    {
        try
        {
            Checkpoint?.Invoke("guardar");
            StoreBlobs(op);
            Checkpoint?.Invoke("guardado");
            Swap(op, op.Before, op.After, strict: true, toAfter: true);
        }
        catch
        {
            if (!op.Working) Finish(op); // voltou tudo; se nem isso foi possível, os originais esperam a próxima abertura
            throw;
        }
        if (op.Tied) Live.Add(op);
        else Finish(op);
    }

    /// <summary>A operação valeu: os originais não precisam mais ficar guardados.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static void Keep(BankOperation op) { if (IsLive(op)) Finish(op); }

    /// <summary>O resto da operação falhou: o Bank volta a ser como era.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static void Revert(BankOperation op)
    {
        if (!IsLive(op)) return;
        if (!op.BetweenSaves) ((IHistorySide)op).Undo();
        Finish(op);
    }

    private static void StoreBlobs(BankOperation op)
    {
        Directory.CreateDirectory(op.Dir);
        int n = 0;
        foreach (var f in op.Before.Concat(op.After))
        {
            f.Blob = $"{n++:000}{Path.GetExtension(f.Name)}";
            SafeFile.Write(Path.Combine(op.Dir, f.Blob), f.Data);
            f.Data = null;
        }
    }

    private static void Finish(BankOperation op)
    {
        Live.Remove(op);
        // Primeiro o registro: sem ele a operação está encerrada, mesmo que a pasta não possa ser apagada agora. Com ele, a
        // próxima abertura devolveria ao Bank um Pokémon que já chegou ao destino.
        SafeFile.TryDelete(Path.Combine(op.Dir, InfoFile));
        DeleteFolder(op.Dir);
        if (Live.Count == 0 && _session is not null) Release();
    }

    /// <summary>Um Pokémon que sai de um save aberto para outro: o original fica guardado até o destino ser gravado.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static BankOperation BetweenSaves(string what, IReadOnlyList<PKM> originals, SlotHistory source, SlotHistory destination)
    {
        var op = Begin(what, tied: true);
        op.BetweenSaves = true;
        (op.Owner, op.DestinationOwner) = (source, destination);
        op.Before = [.. originals.Select(pk =>
        {
            var data = CoreAdapter.GetEntityBytes(pk.Clone());
            return new VaultFile { Name = $"01 {BankStorage.FileTitle(pk)}.{pk.Extension}", Data = data, Hash = HashOf(data), Created = DateTime.UtcNow, Title = TitleOf(pk, "") };
        })];
        try
        {
            StoreBlobs(op);
            op.Applied = op.Arrived = true;
            op.Persist();
        }
        catch
        {
            Finish(op);
            throw;
        }
        Live.Add(op);
        return op;
    }

    /// <summary>
    /// Tira <paramref name="remove"/> e põe <paramref name="add"/>: primeiro grava os novos em temporários, depois afasta os
    /// antigos (sem apagar), por fim dá o nome definitivo aos novos. Qualquer falha desfaz os passos na ordem inversa.
    /// Fora do modo estrito (desfazer, refazer, devolver), o que mudou de mãos no Bank fica como está, e um original cujo
    /// lugar foi ocupado vai para outro slot.
    /// </summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static void Swap(BankOperation op, IReadOnlyList<VaultFile> remove, IReadOnlyList<VaultFile> add, bool strict, bool toAfter)
    {
        op.Working = true;
        op.Persist();
        var original = add.ToDictionary(f => f, f => (f.Folder, f.Name));
        var notes = new List<BankReturn>();
        List<(VaultFile File, string Temp)> staged = [], aside = [], placed = [];
        try
        {
            var leaving = new List<VaultFile>();
            foreach (var f in remove)
            {
                if (File.Exists(f.FullPath) && HashOf(File.ReadAllBytes(f.FullPath)) == f.Hash) leaving.Add(f);
                else if (strict) throw new IOException("um arquivo do Bank mudou durante a operação");
                else notes.Add(new(f.Title, "", true));
            }
            foreach (var f in add)
            {
                var data = File.ReadAllBytes(Path.Combine(op.Dir, f.Blob));
                if (HashOf(data) != f.Hash) throw new IOException("a cópia guardada do Pokémon não confere");
                if (strict) Directory.CreateDirectory(f.Folder);
                else if (Relocate(f, leaving, staged)) notes.Add(new(f.Title, PlaceOf(f), true));
                Checkpoint?.Invoke("preparar");
                staged.Add((f, SafeFile.Stage(f.Folder, data)));
            }
            // Devolvendo: o lugar escolhido fica registrado antes, para uma nova queda não devolver o mesmo Pokémon duas vezes.
            if (!strict && staged.Any(s => original[s.File] != (s.File.Folder, s.File.Name))) op.Persist();
            foreach (var f in leaving)
            {
                var temp = SafeFile.TempIn(f.Folder);
                Checkpoint?.Invoke("afastar");
                SafeFile.Retry(() => File.Move(f.FullPath, temp));
                aside.Add((f, temp));
            }
            foreach (var (f, temp) in staged)
            {
                Checkpoint?.Invoke("colocar");
                SafeFile.Retry(() => File.Move(temp, f.FullPath));
                placed.Add((f, temp));
                if (f.External) try { File.SetCreationTimeUtc(f.FullPath, f.Created); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            Checkpoint?.Invoke("vincular");
            BankLinks.Set(op.Links, toAfter);
        }
        catch
        {
            bool back = true;
            foreach (var (f, temp) in Enumerable.Reverse(placed)) back &= Try(() => SafeFile.Retry(() => File.Move(f.FullPath, temp)));
            foreach (var (f, temp) in Enumerable.Reverse(aside)) back &= Try(() => SafeFile.Retry(() => File.Move(temp, f.FullPath)));
            foreach (var (_, temp) in staged) SafeFile.TryDelete(temp);
            foreach (var (f, place) in original) (f.Folder, f.Name) = place;
            if (back)
            {
                op.Working = false;
                Try(op.Persist);
            }
            throw;
        }
        Checkpoint?.Invoke("limpar");
        foreach (var (_, temp) in aside) SafeFile.TryDelete(temp);
        Checkpoint?.Invoke("registrar");
        op.Applied = toAfter;
        op.Working = false;
        Try(op.Persist); // já está gravado: sem este registro, a próxima abertura só devolveria os originais de novo
        Notes.AddRange(notes);
        TrackMoves(op, aside.Select(a => a.File), placed.Select(p => p.File));
        foreach (var folder in aside.Concat(placed).Where(x => x.File.External).Select(x => x.File.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
            BankStorage.NotifyExternalChanged(folder);
        BankStorage.NotifyCollectionChanged();
    }

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { CrashLog.Write(ex); return false; }
    }

    /// <summary>O mesmo arquivo mudou de lugar no Bank (mover, ordenar): as operações a caminho passam a apontar para lá.</summary>
    private static void TrackMoves(BankOperation source, IEnumerable<VaultFile> removed, IEnumerable<VaultFile> added)
    {
        var free = added.ToList();
        var moves = new List<(VaultFile From, VaultFile To)>();
        foreach (var from in removed)
            if (free.FirstOrDefault(f => f.Hash == from.Hash) is { } to)
            {
                free.Remove(to);
                moves.Add((from, to));
            }
        if (moves.Count == 0) return;
        foreach (var op in Live.Where(o => o != source))
        {
            bool changed = false;
            foreach (var f in op.Before.Concat(op.After))
                if (moves.FirstOrDefault(m => m.From.SamePlace(f)) is { To: { } to })
                {
                    (f.Folder, f.Name, f.External, f.Created) = (to.Folder, to.Name, to.External, to.Created);
                    changed = true;
                }
            if (changed) Try(op.Persist);
        }
    }

    /// <summary>Uma caixa ou um banco mudou de nome.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static void FolderMoved(string from, string to)
    {
        foreach (var op in Live)
        {
            bool changed = false;
            foreach (var f in op.Before.Concat(op.After))
                if (string.Equals(f.Folder, from, StringComparison.OrdinalIgnoreCase) || f.Folder.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    f.Folder = to + f.Folder[from.Length..];
                    changed = true;
                }
            if (changed) Try(op.Persist);
        }
    }

    /// <summary>Se o lugar do arquivo foi ocupado (ou a caixa não existe mais), escolhe outro. True se mudou.</summary>
    private static bool Relocate(VaultFile f, List<VaultFile> leaving, List<(VaultFile File, string Temp)> staged)
    {
        bool Gone(string path) => leaving.Any(l => string.Equals(l.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (f.External && Directory.Exists(f.Folder))
        {
            var name = f.Name;
            for (int i = 2; (File.Exists(f.FullPath) && !Gone(f.FullPath)) || staged.Any(s => string.Equals(s.File.FullPath, f.FullPath, StringComparison.OrdinalIgnoreCase)); i++)
                f.Name = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
            return f.Name != name;
        }
        HashSet<int> Used(string folder) => [.. Directory.GetFiles(folder).Where(p => !Gone(p)).Select(p => BankStorage.GetSlot(Path.GetFileName(p))),
            .. staged.Where(s => string.Equals(s.File.Folder, folder, StringComparison.OrdinalIgnoreCase)).Select(s => BankStorage.GetSlot(s.File.Name))];
        int slot = f.External ? -1 : BankStorage.GetSlot(f.Name);
        var title = f.External ? f.Title + Path.GetExtension(f.Name) : f.Name[f.Name.TakeWhile(char.IsDigit).Count()..].TrimStart();
        if (f.Folder.Length > 0 && !f.External && Directory.Exists(f.Folder))
        {
            var used = Used(f.Folder);
            if (!used.Contains(slot)) return false;
            if (FirstFree(used) is { } free)
            {
                f.Name = $"{free + 1:00} {title}";
                return true;
            }
        }
        // Caixa cheia ou apagada: vai para uma caixa "Recuperados" no mesmo banco (ou no primeiro que houver).
        var bank = f is { External: false, Folder.Length: > 0 } && Path.GetDirectoryName(f.Folder) is { } b && Directory.Exists(b) ? Path.GetFileName(b) : BankStorage.GetBanks()[0];
        f.External = false;
        while (true)
        {
            foreach (var box in BankStorage.GetBoxes(bank).Where(x => x.Name == RecoveryBox))
                if (FirstFree(Used(box.Folder)) is { } free)
                {
                    (f.Folder, f.Name) = (box.Folder, $"{free + 1:00} {title}");
                    return true;
                }
            if (BankStorage.CreateBox(bank, RecoveryBox) is { } error) throw new IOException(error);
        }
        static int? FirstFree(HashSet<int> used)
        {
            for (int i = 0; i < BankStorage.SlotsPerBox; i++)
                if (!used.Contains(i)) return i;
            return null;
        }
    }

    private static string PlaceOf(VaultFile f) => f.External ? $"{Path.GetFileName(f.Folder)} › {f.Name}"
        : $"{Path.GetFileName(Path.GetDirectoryName(f.Folder))} › {Loc.T(BankStorage.StripOrder(Path.GetFileName(f.Folder)))}, slot {BankStorage.GetSlot(f.Name) + 1}";

    // O save foi gravado, fechado ou o app reabriu
    /// <summary>
    /// Fotografa o que está a caminho no momento em que os bytes do save são montados. O resultado acompanha a gravação até o
    /// arquivo do usuário: Begin antes de tocar nele, Confirm ou Abort depois.
    /// </summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public static SavePass Capture(SlotHistory? owner) => new(owner is null ? []
        : [.. Live.Where(o => o.Owner == owner || o.DestinationOwner == owner).Select(o => new SavePass.Entry(o, o.Owner == owner, o.DestinationOwner == owner, o.Applied, o.Arrived))]);

    /// <summary>O mesmo, para quem não informa o arquivo: até a confirmação, o resultado é tratado como desconhecido.</summary>
    public static Action Saving(SlotHistory? owner)
    {
        var pass = Capture(owner);
        pass.Begin(null, null);
        return pass.Confirm;
    }

    /// <summary>
    /// Uma gravação de save, do momento em que os bytes são montados até o arquivo do usuário estar conferido: o que estava a
    /// caminho é fotografado (<see cref="Capture"/>), a intenção vai para o disco (<see cref="Begin"/>) e só então o arquivo
    /// muda. <see cref="Confirm"/> vale para o que foi fotografado; o que mudou nesse meio-tempo continua a caminho.
    /// </summary>
    public sealed class SavePass
    {
        internal readonly record struct Entry(BankOperation Op, bool Source, bool Destination, bool Applied, bool Arrived);
        private readonly Entry[] _entries;
        private readonly string _id = Guid.NewGuid().ToString("N");
        private bool _done;

        internal SavePass(Entry[] entries) => _entries = entries;

        /// <summary>
        /// Registra a intenção de gravar. Se não der para registrar, lança, e o save não pode ser gravado: uma queda no meio
        /// deixaria os originais sem ninguém para devolvê-los.
        /// </summary>
        /// <param name="file">Arquivo local que mostra se a gravação aconteceu (null: nenhum).</param>
        /// <param name="data">Conteúdo que esse arquivo vai ter.</param>
        /// <param name="remote">O destino é um documento, e <paramref name="file"/> é a cópia privada, gravada depois dele.</param>
        public void Begin(string? file, byte[]? data, bool remote = false)
        {
            lock (typeof(BankVault))
            {
                var changing = _entries.Where(e => IsLive(e.Op) && (e.Op.Writes.Count > 0 || (e.Source && e.Op.InFile != e.Applied) || (e.Destination && e.Op.ArrivedInFile != e.Arrived))).ToArray();
                if (changing.Length == 0) return;
                var (before, after) = file is null || data is null ? (null, null) : (HashOfFile(file), HashOf(data));
                try
                {
                    foreach (var e in changing)
                    {
                        VaultWrite Write(bool destination, bool state) => new() { Id = _id, File = file, Remote = remote, OldHash = before, NewHash = after, Destination = destination, State = state };
                        if (e.Source) e.Op.Writes.Add(Write(false, e.Applied));
                        if (e.Destination) e.Op.Writes.Add(Write(true, e.Arrived));
                        Checkpoint?.Invoke("intencao");
                        e.Op.Persist();
                    }
                }
                catch
                {
                    Forget();
                    throw;
                }
            }
        }

        /// <summary>O arquivo do usuário foi gravado e conferido.</summary>
        public void Confirm()
        {
            lock (typeof(BankVault))
            {
                if (_done) return;
                _done = true;
                foreach (var e in _entries)
                {
                    if (!IsLive(e.Op)) continue;
                    var op = e.Op;
                    op.PreviousInFile = (op.InFile, op.ArrivedInFile);
                    if (e.Source) op.InFile = e.Applied;
                    if (e.Destination) op.ArrivedInFile = e.Arrived;
                    // As tentativas anteriores deste lado deixam de importar: este arquivo tem o estado certo.
                    op.Writes.RemoveAll(w => w.Destination ? e.Destination : e.Source);
                    Try(() => { Checkpoint?.Invoke("confirmar"); op.Persist(); }); // sem este registro, a próxima abertura confere o arquivo
                }
                foreach (var e in _entries)
                    if (e.Op is { BetweenSaves: true, DestinationOwner: null } op && IsLive(op)) Settle(op); // a origem foi gravada depois de o destino fechar
            }
        }

        /// <summary>
        /// A gravação falhou. <paramref name="intact"/>: o destino continua como era. Sem essa certeza, o arquivo local é
        /// conferido; se nem ele disser, a dúvida fica registrada, e os originais continuam guardados.
        /// </summary>
        public void Abort(bool intact)
        {
            lock (typeof(BankVault))
            {
                if (_done) return;
                _done = true;
                if (intact) { Forget(); return; }
                foreach (var op in _entries.Select(e => e.Op).Where(IsLive))
                {
                    Reconcile(op, only: _id);
                    Try(op.Persist);
                }
            }
        }

        private void Forget()
        {
            foreach (var op in _entries.Select(e => e.Op).Where(o => IsLive(o)))
                if (op.Writes.RemoveAll(w => w.Id == _id) > 0) Try(op.Persist); // se ficar no disco, o arquivo sem mudança a desmente
        }
    }

    private static string? HashOfFile(string path) => File.Exists(path) ? HashOf(File.ReadAllBytes(path)) : null;

    /// <summary>
    /// Confere o que houve com cada gravação sem confirmação, pelo conteúdo do arquivo: a que aconteceu passa a valer, a que não
    /// aconteceu sai da lista, e a que não dá para saber fica.
    /// </summary>
    private static void Reconcile(BankOperation op, string? only = null)
    {
        foreach (var w in op.Writes.Where(w => only is null || w.Id == only).ToArray())
        {
            bool known = false, written = false;
            if (w is { File: { } file, NewHash: not null })
                Try(() =>
                {
                    var now = HashOfFile(file);
                    written = now == w.NewHash;
                    known = written || (!w.Remote && now == w.OldHash);
                });
            if (!known) continue;
            if (!written) { op.Writes.Remove(w); continue; }
            if (w.Destination) op.ArrivedInFile = w.State; else op.InFile = w.State;
            int last = op.Writes.IndexOf(w);
            foreach (var old in op.Writes.Take(last + 1).Where(o => o.Destination == w.Destination).ToArray()) op.Writes.Remove(old);
        }
    }

    /// <summary>
    /// Encerrando a operação: o que ainda for dúvida vira o estado do arquivo que obriga a devolver os originais. Um Pokémon
    /// pode ficar repetido; sumir, não. True se nem o Bank tem estado certo (caiu no meio de um desfazer): devolve os dois lados.
    /// </summary>
    private static bool Decide(BankOperation op)
    {
        if (op.Writes.Count == 0) return false;
        Reconcile(op);
        bool[] States(bool destination) => [.. op.Writes.Where(w => w.Destination == destination).Select(w => w.State)];
        if (op.BetweenSaves)
        {
            op.InFile |= States(false).Contains(true); // talvez já tenha saído da origem
            op.ArrivedInFile &= !States(true).Contains(false); // talvez não tenha chegado ao destino
        }
        bool both = !op.BetweenSaves && op.Working && States(false).Contains(!op.InFile);
        if (!op.BetweenSaves && States(false).Contains(!op.Applied)) op.InFile = !op.Applied;
        op.Writes.Clear();
        return both;
    }

    /// <summary>A última gravação não chegou ao arquivo do usuário (Android): volta a valer o que valia antes dela.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public static void NotSaved(SlotHistory? owner)
    {
        foreach (var op in Live.Where(o => owner is not null && (o.Owner == owner || o.DestinationOwner == owner)).ToArray())
        {
            (op.InFile, op.ArrivedInFile) = op.PreviousInFile;
            Try(op.Persist);
        }
    }

    /// <summary>Pokémon do Bank que voltariam para lá se este save fosse fechado agora, sem salvar.</summary>
    public static int CountPending(SlotHistory? owner) => owner is null || _root != BankStorage.Root ? 0
        : Live.Where(o => o.Owner == owner && !o.BetweenSaves && (o.Applied != o.InFile || o.Writes.Any(w => w.State != o.Applied))).Sum(o => (o.Applied ? o.Before : o.After).Count);

    /// <summary>O save fechou (salvo ou não): o que o arquivo dele não tem volta ao Bank. Retorna o que voltou.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public static IReadOnlyList<BankReturn> Closed(SlotHistory? owner)
    {
        if (owner is null || _root != BankStorage.Root) return [];
        var returned = new List<BankReturn>();
        foreach (var op in Live.ToArray())
        {
            if (op.BetweenSaves)
            {
                bool mine = op.Owner == owner || op.DestinationOwner == owner;
                if (op.Owner == owner) op.Owner = null;
                if (op.DestinationOwner == owner) op.DestinationOwner = null;
                // Com a origem ainda aberta e sem salvar, o arquivo dela continua com o Pokémon: espera ela ser gravada ou fechada.
                if (mine && op.DestinationOwner is null && (op.Owner is null || op.InFile)) returned.AddRange(Settle(op));
            }
            else if (op.Owner == owner)
            {
                returned.AddRange(Settle(op));
            }
        }
        return returned;
    }

    /// <summary>O app vai fechar (ou o Bank vai ser trocado): fecha tudo e solta a sessão.</summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public static IReadOnlyList<BankReturn> CloseAll()
    {
        if (_root != BankStorage.Root) return [];
        var returned = new List<BankReturn>();
        foreach (var op in Live.ToArray())
        {
            (op.Owner, op.DestinationOwner) = (null, null);
            returned.AddRange(Settle(op));
        }
        if (Live.Count == 0) Release();
        else { _lock?.Dispose(); _lock = null; Live.Clear(); _session = null; _root = null; } // o que não deu para devolver espera a próxima abertura
        return returned;
    }

    private static IReadOnlyList<VaultFile> Missing(BankOperation op, bool both)
    {
        IEnumerable<VaultFile> due = op.BetweenSaves ? op is { InFile: true, ArrivedInFile: false } ? op.Before : []
            : !op.Working && (!op.Tied || op.Applied == op.InFile) ? []
            : both ? op.Before.Concat(op.After) : op.InFile ? op.After : op.Before;
        // Já no lugar (inclusive o que uma recuperação interrompida chegou a devolver): não repete.
        return [.. due.Where(f => !(f.Folder.Length > 0 && File.Exists(f.FullPath) && HashOf(File.ReadAllBytes(f.FullPath)) == f.Hash))];
    }

    /// <summary>
    /// Devolve ao Bank o que o arquivo do save não tem e encerra a operação. Só acrescenta: o que o usuário guardou no Bank
    /// continua lá mesmo que o save feche sem salvar.
    /// </summary>
    private static IReadOnlyList<BankReturn> Settle(BankOperation op)
    {
        try
        {
            var missing = Missing(op, Decide(op));
            bool links = op.Links.Count > 0 && (op.Working || op.Applied != op.InFile);
            if (missing.Count > 0 || links) Swap(op, [], missing, strict: false, toAfter: op.InFile);
            Notes.Clear();
            IReadOnlyList<BankReturn> returned = [.. missing.Select(f => new BankReturn(f.Title, PlaceOf(f), false))];
            Finish(op);
            return returned;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex); // fica guardado: a próxima abertura tenta de novo
            return [];
        }
    }

    /// <summary>
    /// Ao abrir o app: confere o que sobrou de sessões que não fecharam direito e devolve os originais ao Bank. Pula a
    /// sessão de outra janela do app que ainda esteja aberta.
    /// </summary>
    [MethodImpl(MethodImplOptions.Synchronized)]
    public static IReadOnlyList<BankReturn> Recover()
    {
        var folder = Path.Combine(BankStorage.Root, FolderName);
        if (!Directory.Exists(folder)) return [];
        var returned = new List<BankReturn>();
        foreach (var session in Directory.GetDirectories(folder).Where(d => d != _session || _root != BankStorage.Root))
        {
            FileStream? mine = null;
            try
            {
                mine = new FileStream(Path.Combine(session, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            var ops = new List<BankOperation>();
            bool all = true;
            foreach (var dir in Directory.GetDirectories(session))
            {
                var info = Path.Combine(dir, InfoFile);
                if (!File.Exists(info)) continue; // caiu antes de mexer no Bank
                try
                {
                    var op = JsonSerializer.Deserialize<BankOperation>(File.ReadAllText(info))!;
                    op.Dir = dir;
                    ops.Add(op);
                }
                catch (Exception ex) { CrashLog.Write(ex); all = false; }
            }
            foreach (var op in ops.OrderBy(o => o.When))
            {
                IEnumerable<string> Places() => op.Before.Concat(op.After).Select(f => f.Folder).Concat(op.Writes.Select(w => Path.GetDirectoryName(w.File) ?? ""));
                var folders = Places().ToHashSet();
                returned.AddRange(Settle(op));
                folders.UnionWith(Places()); // o que voltou pode ter ido para outra caixa
                if (File.Exists(Path.Combine(op.Dir, InfoFile))) { all = false; continue; }
                foreach (var temp in folders.Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(SafeFile.IsTemp)) SafeFile.TryDelete(temp);
            }
            mine.Dispose();
            if (all) DeleteFolder(session);
        }
        return returned;
    }
}
