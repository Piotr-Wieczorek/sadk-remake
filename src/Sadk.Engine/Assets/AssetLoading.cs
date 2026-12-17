using System.Collections.Concurrent;

namespace Sadk.Engine.Assets;

/// <summary>
/// The file a loader works on, with access to the rest of the file system for the files it names (a font's page,
/// a model's textures).
/// </summary>
[ModApi]
public sealed class AssetSource
{
    public VirtualFileSystem Vfs { get; }
    public VfsEntry Entry { get; }
    public AssetKind Kind { get; }

    public AssetSource(VirtualFileSystem vfs, VfsEntry entry, AssetKind kind)
    {
        Vfs = vfs;
        Entry = entry;
        Kind = kind;
    }

    public string Path => Entry.Path;
    public byte[] ReadAllBytes() => Vfs.ReadAllBytes(Entry);
    public Stream Open() => Vfs.Open(Entry);

    /// <summary>
    /// A file named relative to this one's folder (a font page), else as a logical path.
    /// </summary>
    public VfsEntry? Sibling(string name) =>
        Vfs.Find(LogicalPath.Combine(LogicalPath.Directory(Entry.Path), name)) ?? Vfs.Find(name);
}

/// <summary>
/// Loads one format of one kind (docs/remake/assets.md §5.2, "loaders by format"). Loading has two steps:
/// <c>Decode</c> reads and decodes; <c>Finish</c> makes the engine's resources from the decoded value (a texture, a mesh)
/// and returns the asset. Loaders without such a part return the decoded value unchanged.
/// <para>
/// Threads: both steps run on the thread that asks <see cref="AssetCache.Load{T}"/>, and the cache is asked from worker
/// threads by design (preloads, Godot's resource loader for <c>vfs://</c>), so <c>Finish</c> may run on any thread. It may
/// make resources (Godot's resource and rendering server calls are thread-safe), but must not touch the scene tree or any
/// other main-thread state; the cache's lock per asset keeps two threads from building the same asset and its shared parts
/// at once. A loader that needs the main thread for its result leaves that step to its caller there: workers then use
/// <see cref="AssetCache.Decode"/> and the main thread finishes and <see cref="AssetCache.Put"/>s the asset.
/// </para>
/// </summary>
[ModApi]
public interface IAssetLoader
{
    AssetKind Kind { get; }
    string Extension { get; }
    object Decode(AssetSource source);
    object Finish(object decoded) => decoded;
}

/// <summary>
/// A loader written as two functions.
/// </summary>
[ModApi]
public sealed class AssetLoader<TDecoded> : IAssetLoader where TDecoded : notnull
{
    readonly Func<AssetSource, TDecoded> decode;
    readonly Func<TDecoded, object>? finish;

    public AssetLoader(AssetKind kind, string extension, Func<AssetSource, TDecoded> decode, Func<TDecoded, object>? finish = null)
    {
        Kind = kind;
        Extension = extension;
        this.decode = decode;
        this.finish = finish;
    }

    public AssetKind Kind { get; }
    public string Extension { get; }
    public object Decode(AssetSource source) => decode(source);
    public object Finish(object decoded) => finish is null ? decoded : finish((TDecoded)decoded);
}

/// <summary>
/// The loaders by (kind, extension). A later registration for the same pair replaces the earlier one and says so
/// (mods.md §6.7); registrations keep their owner (<c>engine</c> or a mod id), and removing an owner's loaders brings the
/// replaced ones back, so a mod set can be unloaded (decision 2026-10-15).
/// </summary>
[ModApi]
public sealed class AssetLoaders
{
    readonly Dictionary<(string, string), List<(string Owner, IAssetLoader Loader)>> loaders = new();
    public event Action<string>? Log;

    public void Register(IAssetLoader loader, string owner = EngineIds.Owner)
    {
        var key = (loader.Kind.Name, loader.Extension.ToLowerInvariant());
        if (!loaders.TryGetValue(key, out var stack)) loaders[key] = stack = new List<(string, IAssetLoader)>();
        if (stack.Count > 0) Log?.Invoke($"loader for {key.Item1} {key.Item2} of {stack[^1].Owner} replaced by {owner}");
        stack.Add((owner, loader));
    }

    public IAssetLoader? Get(AssetKind kind, string extension) =>
        loaders.TryGetValue((kind.Name, extension.ToLowerInvariant()), out var stack) && stack.Count > 0 ? stack[^1].Loader : null;

    public IEnumerable<IAssetLoader> All => loaders.Values.Where(s => s.Count > 0).Select(s => s[^1].Loader);

    /// <summary>
    /// Takes back every loader an owner registered.
    /// </summary>
    public void RemoveOwner(string owner)
    {
        foreach (var stack in loaders.Values) stack.RemoveAll(e => e.Owner == owner);
    }
}

public sealed class AssetLoadException : Exception
{
    public AssetLoadException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Loaded assets by kind and logical path (docs/remake/assets.md §5.5): loaded on first use and cached; an entry
/// belongs to the layer that provided it and is dropped when that layer leaves the file system, or when a layer mounted
/// on top has a file of the same stem.
/// </summary>
public sealed class AssetCache
{
    readonly VirtualFileSystem vfs;
    readonly AssetLoaders loaders;
    readonly ConcurrentDictionary<(string Kind, string Key), Cached> cache = new();

    sealed record Cached(VfsEntry Entry, object Asset);

    public AssetCache(VirtualFileSystem vfs, AssetLoaders loaders)
    {
        this.vfs = vfs;
        this.loaders = loaders;
        vfs.Unmounted += Release;
        vfs.Mounted += ReleaseShadowed;
    }

    public VirtualFileSystem Vfs => vfs;
    public AssetLoaders Loaders => loaders;
    public int Count => cache.Count;

    /// <summary>
    /// The asset a reference names, loaded on this thread (both steps, <see cref="IAssetLoader"/> "Threads"). Throws when the
    /// reference resolves to nothing or no loader takes the file's format. Threads asking for the same asset at once get the
    /// same object: the first loads it (<see cref="IAssetLoader.Finish"/> runs once), the others wait for it.
    /// </summary>
    public T Load<T>(string reference, AssetKind kind) where T : class
    {
        var key = (kind.Name, LogicalPath.Key(LogicalPath.WithoutExtension(reference)));
        if (cache.TryGetValue(key, out var c)) return Cast<T>(c.Asset, c.Entry);
        lock (gates.GetOrAdd(key, _ => new object()))
        {
            if (cache.TryGetValue(key, out c)) return Cast<T>(c.Asset, c.Entry);
            var entry = vfs.Resolve(reference, kind) ?? throw new AssetLoadException($"{kind} {reference}: not found");
            var loader = LoaderFor(entry, kind);
            var asset = loader.Finish(Decode(loader, entry, kind));
            cache[key] = new Cached(entry, asset);
            return Cast<T>(asset, entry);
        }
    }

    readonly ConcurrentDictionary<(string Kind, string Key), object> gates = new();

    public bool TryGet<T>(string reference, AssetKind kind, out T? asset) where T : class
    {
        asset = null;
        if (!cache.TryGetValue((kind.Name, LogicalPath.Key(LogicalPath.WithoutExtension(reference))), out var c)) return false;
        asset = c.Asset as T;
        return asset is not null;
    }

    /// <summary>
    /// The loader that takes a resolved file.
    /// </summary>
    public IAssetLoader LoaderFor(VfsEntry entry, AssetKind kind) =>
        loaders.Get(kind, LogicalPath.Extension(entry.Path))
        ?? throw new AssetLoadException($"{kind} {entry.Path}: no loader for {LogicalPath.Extension(entry.Path)}");

    /// <summary>
    /// The first step only, for preloading on worker threads; <c>Put</c> stores the finished asset afterwards.
    /// </summary>
    public object Decode(IAssetLoader loader, VfsEntry entry, AssetKind kind)
    {
        try { return loader.Decode(new AssetSource(vfs, entry, kind)); }
        catch (AssetLoadException) { throw; }
        catch (Exception e) { throw new AssetLoadException($"{kind} {entry}: {e.Message}", e); }
    }

    /// <summary>
    /// Drops every cached asset: the loaders or layers changed (a mod set was loaded or unloaded).
    /// </summary>
    public void Clear()
    {
        cache.Clear();
        Cleared?.Invoke();
    }

    /// <summary>
    /// Raised after <see cref="Clear"/>: caches that hand out the same assets (Godot's, through <c>vfs://</c>) drop theirs.
    /// </summary>
    public event Action? Cleared;

    public void Put(VfsEntry entry, AssetKind kind, object asset) =>
        cache[(kind.Name, LogicalPath.Key(LogicalPath.WithoutExtension(entry.Path)))] = new Cached(entry, asset);

    void Release(VfsLayer layer)
    {
        foreach (var (k, v) in cache)
            if (v.Entry.Layer == layer) cache.TryRemove(k, out _);
    }

    /// <summary>
    /// A layer joined on top: what it has a file for (by stem, whatever the extension) now resolves to that file.
    /// </summary>
    void ReleaseShadowed(VfsLayer layer)
    {
        if (cache.IsEmpty) return;
        var stems = new HashSet<string>(layer.Entries.Select(e => LogicalPath.Key(LogicalPath.WithoutExtension(e.Path))), StringComparer.Ordinal);
        foreach (var (k, v) in cache)
            if (v.Entry.Layer != layer && stems.Contains(k.Key)) cache.TryRemove(k, out _);
    }

    static T Cast<T>(object asset, VfsEntry entry) where T : class =>
        asset as T ?? throw new AssetLoadException($"{entry}: loaded as {asset.GetType().Name}, not {typeof(T).Name}");
}
