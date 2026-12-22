namespace Sadk.Engine.Assets;

/// <summary>
/// Every asset is read through one virtual file system of logical paths (docs/remake/assets.md §5). Layers stack
/// bottom to top: the converted installation, <c>base</c>'s own files, the mods in load order, the current
/// map package. A file in a higher layer shadows the file with the same logical path below it.
/// <para>
/// Mounting and unmounting happen on one thread (start-up, match load and end); lookups may run on any thread.
/// </para>
/// </summary>
public sealed class VirtualFileSystem : IDisposable
{
    readonly List<VfsLayer> layers = new();
    volatile VfsLayer[] snapshot = Array.Empty<VfsLayer>();

    /// <summary>
    /// Bottom to top.
    /// </summary>
    public IReadOnlyList<VfsLayer> Layers => snapshot;

    /// <summary>
    /// Raised after a layer left the file system; caches drop what came from it.
    /// </summary>
    public event Action<VfsLayer>? Unmounted;

    /// <summary>
    /// Raised after a layer joined the file system on top; caches drop what its files now shadow.
    /// </summary>
    public event Action<VfsLayer>? Mounted;

    public void Mount(VfsLayer layer)
    {
        if (layers.Any(l => l.Name == layer.Name)) throw new InvalidOperationException($"layer {layer.Name} is mounted");
        layers.Add(layer);
        snapshot = layers.ToArray();
        Mounted?.Invoke(layer);
    }

    public void Unmount(VfsLayer layer)
    {
        if (!layers.Remove(layer)) return;
        snapshot = layers.ToArray();
        Unmounted?.Invoke(layer);
        layer.Dispose();
    }

    /// <summary>
    /// The file with exactly this logical path, top layer first.
    /// </summary>
    [ModApi(Since = "0.4")]
    public VfsEntry? Find(string path)
    {
        var key = LogicalPath.Key(path);
        var ls = snapshot;
        for (int i = ls.Length - 1; i >= 0; i--)
            if (ls[i].TryGet(key, out var e)) return e;
        return null;
    }

    /// <summary>
    /// The file a reference of a kind resolves to: each layer from the top is searched for the reference's stem with
    /// every extension the kind accepts; within a layer the kind's order decides, across layers the higher layer wins
    /// whatever its extension. An extension the kind does not know is tried as written after the kind's own.
    /// </summary>
    [ModApi(Since = "0.4")]
    public VfsEntry? Resolve(string reference, AssetKind kind)
    {
        var path = LogicalPath.Normalize(reference);
        var ext = LogicalPath.Extension(path);
        var stem = LogicalPath.Key(LogicalPath.WithoutExtension(path));
        var ls = snapshot;
        var extensions = kind.Extensions;
        bool known = ext.Length == 0 || extensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
        for (int i = ls.Length - 1; i >= 0; i--)
        {
            foreach (var x in extensions)
                if (ls[i].TryGet(stem + x, out var e)) return e;
            if (!known && ls[i].TryGet(stem + ext, out var exact)) return exact;
        }
        return null;
    }

    /// <summary>
    /// Every layer's file with this logical path, bottom to top: the inputs of a merged presentation document
    /// (docs/remake/mods.md §6.6).
    /// </summary>
    public IEnumerable<VfsEntry> FindAll(string path)
    {
        var key = LogicalPath.Key(path);
        foreach (var l in snapshot)
            if (l.TryGet(key, out var e)) yield return e;
    }

    /// <summary>
    /// Every asset of a kind as the lookup sees it: one entry per stem, the one <c>Resolve</c> picks.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IEnumerable<VfsEntry> Enumerate(AssetKind kind)
    {
        var stems = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var l in snapshot)
            foreach (var e in l.Entries)
                if (kind.Accepts(LogicalPath.Extension(e.Path)))
                    stems.Add(LogicalPath.Key(LogicalPath.WithoutExtension(e.Path)));
        foreach (var s in stems)
            if (Resolve(s, kind) is { } e) yield return e;
    }

    /// <summary>
    /// Every visible file: one per logical path, the top layer's.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IEnumerable<VfsEntry> EnumerateFiles()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ls = snapshot;
        for (int i = ls.Length - 1; i >= 0; i--)
            foreach (var e in ls[i].Entries)
                if (seen.Add(e.Key)) yield return e;
    }

    /// <summary>
    /// The whole content of a file the file system found (<see cref="Find"/>, <see cref="Resolve"/>, <see cref="Enumerate"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public byte[] ReadAllBytes(VfsEntry entry) => entry.Layer.ReadAllBytes(entry);

    /// <summary>
    /// A file the file system found, opened for reading; the caller disposes the stream.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Stream Open(VfsEntry entry) => entry.Layer.Open(entry);

    public void Dispose()
    {
        foreach (var l in layers) l.Dispose();
        layers.Clear();
        snapshot = Array.Empty<VfsLayer>();
    }
}
