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
    public string Name => name;
    public Uri Path => new(uri);
    public bool CanBookmark => true;
    public Task<string?> SaveBookmarkAsync() => Task.FromResult<string?>(uri);
    public bool BrokenRead;
    public Task<Stream> OpenReadAsync() => BrokenRead ? Task.FromException<Stream>(new IOException("leitura negada")) : Task.FromResult<Stream>(new MemoryStream(Bytes));
    public async Task<Stream> OpenWriteAsync()
    {
        Writes++;
        if (HoldWrite is { } hold) await hold;
        if (DieAfter is { } count) return new CommitStream(data => { Bytes = data[..count]; throw new IOException("o provedor caiu"); });
        if (ReadOnly) throw new IOException("somente leitura");
        var corrupt = CorruptWriteOnce; CorruptWriteOnce = false;
        return new CommitStream(data => Bytes = corrupt ? [0] : data);
    }
    public Task<StorageItemProperties> GetBasicPropertiesAsync() => Task.FromResult(new StorageItemProperties());
    public Task<IStorageFolder?> GetParentAsync() => Task.FromResult<IStorageFolder?>(null);
    public FakeFolder? Parent;
    public Task DeleteAsync() { Parent?.Files.Remove(this); return Task.CompletedTask; }
    public Task<IStorageItem?> MoveAsync(IStorageFolder folder) => Task.FromResult<IStorageItem?>(null);
    public Task ReleaseBookmarkAsync() => Task.CompletedTask;
    public void Dispose() { }
}
public sealed class CommitStream(Action<byte[]> commit) : MemoryStream
{
    protected override void Dispose(bool disposing) { if (disposing) commit(ToArray()); base.Dispose(disposing); }
    public override ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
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
    public string Uri { get; } public string Name { get; } public IStorageBookmarkFolder Handle { get; }
    public FakeFolder(string uri, string name) { Uri = uri; Name = name; Handle = DispatchProxy.Create<IStorageBookmarkFolder, FolderProxy>(); ((FolderProxy)(object)Handle).State = this; }
    public FakeFile Add(string name, byte[] bytes) { var f = new FakeFile(Uri + "/" + name, name, bytes) { Parent = this }; Files.Add(f); return f; }
    public readonly List<FakeFolder> Folders = [];
    public FakeFolder AddFolder(string name) { var f = new FakeFolder(Uri + "/" + name, name); Folders.Add(f); return f; }
    public FakeFile? Get(string name) => Files.FirstOrDefault(f => f.Name == name);
    public void Remove(string name) => Files.RemoveAll(f => f.Name == name);
    public async IAsyncEnumerable<IStorageItem> Items()
    {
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
        "CreateFileAsync" => Task.FromResult<IStorageFile?>(State.Add((string)args![0]!, []).Handle),
        "GetBasicPropertiesAsync" => Task.FromResult(new StorageItemProperties()),
        "GetFolderAsync" => Task.FromResult<IStorageFolder?>(State.Folders.FirstOrDefault(f => f.Name == (string)args![0]!)?.Handle),
        "GetFileAsync" => Task.FromResult<IStorageFile?>(State.Get((string)args![0]!)?.Handle),
        "Dispose" => null, _ => throw new NotSupportedException(method?.Name)
    };
}
