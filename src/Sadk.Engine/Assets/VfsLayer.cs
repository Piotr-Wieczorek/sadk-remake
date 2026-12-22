using System.IO.Compression;

namespace Sadk.Engine.Assets;

/// <summary>
/// One file of a layer.
/// </summary>
/// <param name="Layer">The layer that holds the file.</param>
/// <param name="Path">The file's logical path (docs/remake/assets.md §5).</param>
/// <param name="Size">The file's length in bytes.</param>
/// <param name="ModifiedUtc">When the file was last written, in UTC.</param>
[ModApi(Since = "0.4")]
public sealed record VfsEntry(VfsLayer Layer, string Path, long Size, DateTime ModifiedUtc)
{
    /// <summary>
    /// The logical path as the file system compares it (<see cref="LogicalPath.Key"/>: canonical and lower case).
    /// </summary>
    public string Key => LogicalPath.Key(Path);
    public override string ToString() => $"{Layer.Name}:{Path}";
}

/// <summary>
/// A layer of the virtual file system: the converted installation, <c>base</c>'s own files, a mod's
/// <c>assets/</c> folder or a map package's (docs/remake/assets.md §5.1). A layer indexes its files when it is created.
/// </summary>
public abstract class VfsLayer : IDisposable
{
    /// <summary>
    /// <c>install</c>, <c>base</c>, <c>mod:&lt;id&gt;</c>, <c>map:&lt;id&gt;</c>.
    /// </summary>
    public string Name { get; }
    protected readonly Dictionary<string, VfsEntry> entries = new(StringComparer.Ordinal);
    readonly List<string> caseCollisions = new();

    protected VfsLayer(string name) => Name = name;

    /// <summary>
    /// Whether the layer may hold files in the original's formats, which the asset cache imports before it loads them
    /// (<see cref="IAssetImporter"/>): a mod's <c>assets/</c> (a mod made for the original ships raw <c>.kex</c>, <c>.tga</c> or
    /// <c>.dds</c> files). False for the layers that hold the remake's formats only: the converted installation, the engine's
    /// own files, map packages.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Imports { get; init; }

    public IEnumerable<VfsEntry> Entries => entries.Values;
    public int Count => entries.Count;

    /// <summary>
    /// Files whose paths differ only in case; the first in ordinal order is kept (the original's lookup could not
    /// tell them apart either).
    /// </summary>
    public IReadOnlyList<string> CaseCollisions => caseCollisions;

    public bool TryGet(string key, out VfsEntry entry) => entries.TryGetValue(key, out entry!);

    public abstract Stream Open(VfsEntry entry);

    public virtual byte[] ReadAllBytes(VfsEntry entry)
    {
        using var s = Open(entry);
        var buffer = new byte[entry.Size];
        s.ReadExactly(buffer);
        return buffer;
    }

    protected void Add(string path, long size, DateTime modifiedUtc)
    {
        var e = new VfsEntry(this, LogicalPath.Normalize(path), size, modifiedUtc);
        if (!entries.TryAdd(e.Key, e)) caseCollisions.Add(e.Path);
    }

    public virtual void Dispose() { }

    public override string ToString() => Name;
}

/// <summary>
/// A folder on disk.
/// </summary>
public sealed class DirectoryLayer : VfsLayer
{
    public string Root { get; }

    public DirectoryLayer(string name, string root) : base(name)
    {
        Root = Path.GetFullPath(root);
        if (!System.IO.Directory.Exists(Root)) return;
        var files = System.IO.Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Select(f => (full: f, rel: Path.GetRelativePath(Root, f).Replace('\\', '/')))
            .OrderBy(f => f.rel, StringComparer.Ordinal);
        foreach (var (full, rel) in files)
        {
            if (rel.EndsWith(".tmp", StringComparison.Ordinal)) continue;   // an interrupted conversion's leftovers
            var info = new FileInfo(full);
            Add(rel, info.Length, info.LastWriteTimeUtc);
        }
    }

    public string FullPath(VfsEntry entry) => Path.Combine(Root, entry.Path);

    public override Stream Open(VfsEntry entry) => File.OpenRead(FullPath(entry));

    public override byte[] ReadAllBytes(VfsEntry entry) => File.ReadAllBytes(FullPath(entry));
}

/// <summary>
/// A zip file: a mod or a map package (<c>.sadkmap</c>). Entries are read into memory, since zip streams are neither
/// seekable nor safe to share between threads.
/// </summary>
public sealed class ZipLayer : VfsLayer
{
    readonly ZipArchive zip;
    readonly string prefix;
    readonly object gate = new();

    /// <summary>
    /// <c>prefix</c> limits the layer to one folder of the archive (a map package's <c>assets/</c>).
    /// </summary>
    public ZipLayer(string name, string zipPath, string prefix = "") : this(name, ZipFile.OpenRead(zipPath), prefix) { }

    /// <summary>
    /// A zip held in memory: a packed asset read through another layer (assets.md §5.6).
    /// </summary>
    public ZipLayer(string name, byte[] zipBytes, string prefix = "")
        : this(name, new ZipArchive(new MemoryStream(zipBytes, writable: false), ZipArchiveMode.Read), prefix) { }

    ZipLayer(string name, ZipArchive archive, string prefix) : base(name)
    {
        zip = archive;
        this.prefix = prefix.Length == 0 || prefix.EndsWith('/') ? prefix : prefix + "/";
        foreach (var e in zip.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            if (e.FullName.EndsWith('/') || !e.FullName.StartsWith(this.prefix, StringComparison.OrdinalIgnoreCase)) continue;
            Add(e.FullName[this.prefix.Length..], e.Length, e.LastWriteTime.UtcDateTime);
        }
    }

    public override Stream Open(VfsEntry entry) => new MemoryStream(ReadAllBytes(entry), writable: false);

    public override byte[] ReadAllBytes(VfsEntry entry)
    {
        lock (gate)
        {
            var z = zip.GetEntry(prefix + entry.Path)
                    ?? zip.Entries.First(e => LogicalPath.Key(e.FullName) == LogicalPath.Key(prefix + entry.Path));
            using var s = z.Open();
            var buffer = new byte[z.Length];
            s.ReadExactly(buffer);
            return buffer;
        }
    }

    public override void Dispose() => zip.Dispose();
}

/// <summary>
/// Files held in memory, by path (a mod read out of a map package, docs/remake/map-editor.md §6.1).
/// </summary>
public sealed class MemoryLayer : VfsLayer
{
    readonly Dictionary<string, byte[]> contents = new(StringComparer.Ordinal);

    public MemoryLayer(string name, IEnumerable<KeyValuePair<string, byte[]>> files) : base(name)
    {
        foreach (var (path, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            Add(path, bytes.Length, default);
            contents.TryAdd(LogicalPath.Key(path), bytes);
        }
    }

    public override Stream Open(VfsEntry entry) => new MemoryStream(contents[entry.Key], writable: false);

    public override byte[] ReadAllBytes(VfsEntry entry) => (byte[])contents[entry.Key].Clone();
}

/// <summary>
/// A folder of other files seen as a layer of its own: the entries below <c>prefix</c>, with the prefix taken off. Reads go
/// to the files' own layers. This is how a folder named like a packed asset is laid over that asset's contents
/// (<c>maps/X.sadkmap/locale/en/map.txt</c> → <c>locale/en/map.txt</c> in the package, assets.md §5.6), and how a package's
/// <c>assets/</c> folder becomes a layer of the game's file system.
/// </summary>
public sealed class FolderLayer : VfsLayer
{
    readonly Dictionary<string, VfsEntry> sources = new(StringComparer.Ordinal);

    public FolderLayer(string name, IEnumerable<VfsEntry> files, string prefix) : base(name)
    {
        var p = LogicalPath.Key(prefix).TrimEnd('/') + "/";
        foreach (var e in files.OrderBy(e => e.Path, StringComparer.Ordinal))
        {
            if (!e.Key.StartsWith(p, StringComparison.Ordinal)) continue;
            var inner = e.Path[p.Length..];
            Add(inner, e.Size, e.ModifiedUtc);
            sources.TryAdd(LogicalPath.Key(inner), e);
        }
    }

    public override Stream Open(VfsEntry entry) => sources[entry.Key].Layer.Open(sources[entry.Key]);

    public override byte[] ReadAllBytes(VfsEntry entry) => sources[entry.Key].Layer.ReadAllBytes(sources[entry.Key]);
}

