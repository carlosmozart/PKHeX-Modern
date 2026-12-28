// Provedor de arquivos do Android simulado (content://), usado pelas suítes Android e Restart.
using Avalonia.Platform.Storage;
using System.Reflection;

public class ProviderProxy : DispatchProxy
{
    public IStorageBookmarkFile? File;
    public IStorageBookmarkFolder? Folder;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "OpenFileBookmarkAsync" => Task.FromResult(File),
        "OpenFolderBookmarkAsync" => Task.FromResult(Folder),
        "OpenFolderPickerAsync" => Task.FromResult<IReadOnlyList<IStorageFolder>>(Folder is null ? [] : [Folder]),
        _ => throw new NotSupportedException(method?.Name),
    };
}
public sealed class FakeFile
{
    private readonly string uri; private readonly string name; public byte[] Bytes; public IStorageBookmarkFile Handle { get; } public FakeFile(string uri, string name, byte[] bytes) { this.uri = uri; this.name = name; Bytes = bytes; Handle = DispatchProxy.Create<IStorageBookmarkFile, FileProxy>(); ((FileProxy)(object)Handle).State = this; }
    public bool ReadOnly;
    public bool CorruptWriteOnce;
    /// <summary>Provedor lento ou travado: a escrita só termina quando o teste liberar.</summary>
    public Task? HoldWrite;
    /// <summary>A escrita para no meio: ficam só estes bytes, e o provedor não responde mais.</summary>
    public int? DieAfter;
    public int Writes;
    /// <summary>O provedor não corta o arquivo ao abrir: o resto do conteúdo anterior fica depois do que foi gravado.</summary>
    public bool KeepTail;
    /// <summary>A exclusão é recusada (Refuse) ou aceita sem acontecer (Ignore).</summary>
    public string? OnDelete;
    private byte[] Partial(byte[] data, int count) => KeepTail && Bytes.Length > count ? [.. data.AsSpan(0, Math.Min(count, data.Length)), .. Bytes.AsSpan(count)] : data[..Math.Min(count, data.Length)];
    private Task Step(string what) => Parent?.Step is { } step ? step(name + " " + what) : Task.CompletedTask;
    public string Name => name;
    public Uri Path => new(uri);
    public bool CanBookmark => true;
    public Task<string?> SaveBookmarkAsync() => Task.FromResult<string?>(uri);
    public bool BrokenRead;
    public async Task<Stream> OpenReadAsync()
    {
        await Step("ler");
        return BrokenRead ? throw new IOException("leitura negada") : new MemoryStream(Bytes);
    }
    public async Task<Stream> OpenWriteAsync()
    {
        Writes++;
        if (HoldWrite is { } hold) await hold;
        await Step("abrir");
        if (DieAfter is { } count) return new CommitStream(data => { Bytes = Partial(data, count); throw new IOException("o provedor caiu"); });
        if (ReadOnly) throw new IOException("somente leitura");
        if (Parent?.Step is not null) return new StepStream(async data =>
        {
            var old = Bytes;
            foreach (var cut in new[] { 0, 1, 100, 136 }.Where(c => c < data.Length)) { Bytes = old; Bytes = Partial(data, cut); await Step($"gravou {cut}"); }
            Bytes = data; await Step("gravou tudo");
        });
        var corrupt = CorruptWriteOnce; CorruptWriteOnce = false;
        return new CommitStream(data => Bytes = corrupt ? [0] : data);
    }
    public Task<StorageItemProperties> GetBasicPropertiesAsync() => Task.FromResult(new StorageItemProperties());
    public Task<IStorageFolder?> GetParentAsync() => Task.FromResult<IStorageFolder?>(null);
    public FakeFolder? Parent;
    public async Task DeleteAsync()
    {
        await Step("apagar");
        if (Parent?.Silent == true) return;
        if (OnDelete == "Refuse") throw new IOException("somente leitura");
        if (OnDelete != "Ignore") Parent?.Files.Remove(this);
        await Step("apagou");
    }
    public Task<IStorageItem?> MoveAsync(IStorageFolder folder) => Task.FromResult<IStorageItem?>(null);
    public Task ReleaseBookmarkAsync() => Task.CompletedTask;
    public void Dispose() { }
}
public sealed class CommitStream(Action<byte[]> commit) : MemoryStream
{
    protected override void Dispose(bool disposing) { if (disposing) commit(ToArray()); base.Dispose(disposing); }
    public override ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>Grava aos poucos ao fechar: o teste pode parar (ou matar o processo) entre um pedaço e outro.</summary>
public sealed class StepStream(Func<byte[], Task> commit) : MemoryStream
{
    public override async ValueTask DisposeAsync() { await commit(ToArray()); await base.DisposeAsync(); }
}

public class FileProxy : DispatchProxy
{
    public FakeFile State = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "get_Name" => State.Name, "get_Path" => State.Path, "get_CanBookmark" => true,
        "OpenReadAsync" => State.OpenReadAsync(), "OpenWriteAsync" => State.OpenWriteAsync(),
        "SaveBookmarkAsync" => State.SaveBookmarkAsync(), "GetBasicPropertiesAsync" => State.GetBasicPropertiesAsync(),
        "GetParentAsync" => State.GetParentAsync(), "DeleteAsync" => State.DeleteAsync(),
        "MoveAsync" => State.MoveAsync((IStorageFolder)args![0]!), "ReleaseBookmarkAsync" => State.ReleaseBookmarkAsync(),
        "Dispose" => null, _ => throw new NotSupportedException(method?.Name)
    };
}

public sealed class FakeFolder
{
    public readonly List<FakeFile> Files = [];
    /// <summary>Chamado em cada passo do provedor (listar, criar, ler, abrir, cada pedaço gravado, apagar).</summary>
    public Func<string, Task>? Step;
    public string Uri { get; } public string Name { get; } public IStorageBookmarkFolder Handle { get; }
    public FakeFolder(string uri, string name) { Uri = uri; Name = name; Handle = DispatchProxy.Create<IStorageBookmarkFolder, FolderProxy>(); ((FolderProxy)(object)Handle).State = this; }
    public FakeFile Add(string name, byte[] bytes) { var f = new FakeFile(Uri + "/" + name, name, bytes) { Parent = this }; Files.Add(f); return f; }
    /// <summary>Sem permissão ou com o provedor fora do ar, o Android responde como uma pasta vazia, sem erro (Avalonia 12.2, AndroidStorageFolder).</summary>
    public bool Silent;
    /// <summary>O provedor não informa a data da pasta: vazia, ela não se distingue de uma sem resposta.</summary>
    public bool Undated;
    /// <summary>O provedor dá outro nome ao arquivo criado (ex.: acrescenta ".bin").</summary>
    public Func<string, string>? Rename;
    public StorageItemProperties Properties => Silent || Undated ? new() : new(null, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    public readonly List<FakeFolder> Folders = [];
    public FakeFolder AddFolder(string name) { var f = new FakeFolder(Uri + "/" + name, name); Folders.Add(f); return f; }
    public async Task<IStorageFile?> CreateAsync(string name) { if (Step is { } before) await before("criar"); if (Silent) return null; if (Get(name) is { } old) { old.Bytes = []; return old.Handle; } /* como o do Android: zera o que ja existe */ var f = Add(Rename?.Invoke(name) ?? name, []); if (Step is { } after) await after("criou"); return f.Handle; }
    public FakeFile? Get(string name) => Files.FirstOrDefault(f => f.Name == name);
    public void Remove(string name) => Files.RemoveAll(f => f.Name == name);
    public async IAsyncEnumerable<IStorageItem> Items()
    {
        if (Step is { } step) await step("listar");
        if (Silent) yield break;
        foreach (var f in Files.ToArray()) { await Task.Yield(); yield return f.Handle; }
        foreach (var d in Folders.ToArray()) { await Task.Yield(); yield return d.Handle; }
    }
}
public class FolderProxy : DispatchProxy
{
    public FakeFolder State = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "get_Name" => State.Name, "get_Path" => new Uri(State.Uri), "get_CanBookmark" => true,
        "SaveBookmarkAsync" => Task.FromResult<string?>(State.Uri),
        "GetItemsAsync" => State.Items(),
        "CreateFileAsync" => State.CreateAsync((string)args![0]!),
        "GetBasicPropertiesAsync" => Task.FromResult(State.Properties),
        "GetFolderAsync" => Task.FromResult<IStorageFolder?>(State.Folders.FirstOrDefault(f => f.Name == (string)args![0]!)?.Handle),
        "GetFileAsync" => Task.FromResult<IStorageFile?>(State.Silent ? null : State.Get((string)args![0]!)?.Handle),
        "Dispose" => null, _ => throw new NotSupportedException(method?.Name)
    };
}
