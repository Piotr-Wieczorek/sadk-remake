using System.IO.Compression;

namespace Sadk.Engine.Assets;

/// One file of a layer.
public sealed record VfsEntry(VfsLayer Layer, string Path, long Size, DateTime ModifiedUtc)
{
    public string Key => LogicalPath.Key(Path);
    public override string ToString() => $"{Layer.Name}:{Path}";
}

/// A layer of the virtual file system: the converted installation, `base`'s own files, `refined`, a mod's
/// `assets/` folder or a map package's (docs/remake/assets.md §5.1). A layer indexes its files when it is created.
public abstract class VfsLayer : IDisposable
{
    /// `install`, `base`, `mod:<id>`, `map:<id>`.
    public string Name { get; }
    protected readonly Dictionary<string, VfsEntry> entries = new(StringComparer.Ordinal);
    readonly List<string> caseCollisions = new();

    protected VfsLayer(string name) => Name = name;

    public IEnumerable<VfsEntry> Entries => entries.Values;
    public int Count => entries.Count;

    /// Files whose paths differ only in case; the first in ordinal order is kept (the original's lookup could not
    /// tell them apart either).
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

/// A folder on disk.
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

/// A zip file: a mod or a map package (`.sadkmap`). Entries are read into memory, since zip streams are neither
/// seekable nor safe to share between threads.
public sealed class ZipLayer : VfsLayer
{
    readonly ZipArchive zip;
    readonly string prefix;
    readonly object gate = new();

    /// `prefix` limits the layer to one folder of the archive (a map package's `assets/`).
    public ZipLayer(string name, string zipPath, string prefix = "") : this(name, ZipFile.OpenRead(zipPath), prefix) { }

    /// A zip held in memory: a packed asset read through another layer (assets.md §5.6).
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

/// A folder of other files seen as a layer of its own: the entries below `prefix`, with the prefix taken off. Reads go
/// to the files' own layers. This is how a folder named like a packed asset is laid over that asset's contents
/// (`maps/X.sadkmap/locale/en/map.txt` → `locale/en/map.txt` in the package, assets.md §5.6), and how a package's
/// `assets/` folder becomes a layer of the game's file system.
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

