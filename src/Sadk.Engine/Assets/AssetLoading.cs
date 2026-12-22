using System.Collections.Concurrent;

namespace Sadk.Engine.Assets;

/// <summary>
/// The file a loader works on, with access to the rest of the file system for the files it names (a font's page,
/// a model's textures). A file a mod ships in one of the original's formats reaches its loader imported
/// (<see cref="IAssetImporter"/>): then <see cref="Path"/>, <see cref="ReadAllBytes"/> and <see cref="ReadSibling"/> are the
/// import's, and <see cref="Entry"/> is the file it was made from.
/// </summary>
[ModApi]
public sealed class AssetSource
{
    readonly ImportResult? imported;

    public VirtualFileSystem Vfs { get; }
    public VfsEntry Entry { get; }
    public AssetKind Kind { get; }

    public AssetSource(VirtualFileSystem vfs, VfsEntry entry, AssetKind kind)
    {
        Vfs = vfs;
        Entry = entry;
        Kind = kind;
    }

    /// <summary>
    /// A file as an import made it from <paramref name="entry"/>: the loader reads <paramref name="imported"/>'s main file.
    /// </summary>
    [ModApi(Since = "0.4")]
    public AssetSource(VirtualFileSystem vfs, VfsEntry entry, AssetKind kind, ImportResult imported) : this(vfs, entry, kind) =>
        this.imported = imported;

    /// <summary>
    /// The import the loader reads, or null for a file read as it is.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ImportResult? Imported => imported;

    /// <summary>
    /// The logical path of what the loader reads: the file's, or the import's main file's (<c>x.tga</c> read as <c>x.png</c>).
    /// </summary>
    public string Path => imported?.Main.Path ?? Entry.Path;

    public byte[] ReadAllBytes() => imported is { } i ? (byte[])i.Main.Bytes.Clone() : Vfs.ReadAllBytes(Entry);
    public Stream Open() => imported is { } i ? new MemoryStream(i.Main.Bytes, writable: false) : Vfs.Open(Entry);

    /// <summary>
    /// A file named relative to this one's folder (a font page), else as a logical path.
    /// </summary>
    public VfsEntry? Sibling(string name) =>
        Vfs.Find(LogicalPath.Combine(LogicalPath.Directory(Entry.Path), name)) ?? Vfs.Find(name);

    /// <summary>
    /// The bytes of a file named relative to this one's folder, else as a logical path (<see cref="Sibling"/>): a file of the
    /// import first (an imported font's page), then the file system's; null when neither has it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public byte[]? ReadSibling(string name)
    {
        if (imported is { } i)
        {
            var near = LogicalPath.Key(LogicalPath.Combine(LogicalPath.Directory(Path), name));
            var far = LogicalPath.Key(name);
            foreach (var f in i.Files)
                if (LogicalPath.Key(f.Path) is var k && (k == near || k == far)) return (byte[])f.Bytes.Clone();
        }
        return Sibling(name) is { } e ? Vfs.ReadAllBytes(e) : null;
    }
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
/// The loaders by (kind, extension) and the importers by extension (<see cref="IAssetImporter"/>). A later registration for
/// the same pair or extension replaces the earlier one and says so (mods.md §6.7); registrations keep their owner
/// (<c>engine</c> or a mod id), and removing an owner's loaders and importers brings the replaced ones back, so a mod set
/// can be unloaded (decision 2026-10-15).
/// </summary>
[ModApi]
public sealed class AssetLoaders
{
    readonly Dictionary<(string, string), List<(string Owner, IAssetLoader Loader)>> loaders = new();
    readonly Dictionary<string, List<(string Owner, IAssetImporter Importer)>> importers = new(StringComparer.Ordinal);
    public event Action<string>? Log;

    /// <summary>
    /// Registers an importer for each of its extensions, over an earlier one of the same extension.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void RegisterImporter(IAssetImporter importer, string owner = EngineIds.Owner)
    {
        lock (importers)
            foreach (var ext in importer.Extensions.Select(e => e.ToLowerInvariant()))
            {
                if (!importers.TryGetValue(ext, out var stack)) importers[ext] = stack = new List<(string, IAssetImporter)>();
                if (stack.Count > 0) Log?.Invoke($"importer for {ext} of {stack[^1].Owner} replaced by {owner}");
                stack.Add((owner, importer));
            }
    }

    /// <summary>
    /// The importer of an extension, or null.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IAssetImporter? Importer(string extension)
    {
        lock (importers)
            return importers.TryGetValue(extension.ToLowerInvariant(), out var stack) && stack.Count > 0 ? stack[^1].Importer : null;
    }

    /// <summary>
    /// The importers in effect, by extension.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<(string Extension, IAssetImporter Importer, string Owner)> Importers
    {
        get
        {
            lock (importers)
                return importers.Where(p => p.Value.Count > 0).OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => (p.Key, p.Value[^1].Importer, p.Value[^1].Owner)).ToList();
        }
    }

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
    /// Takes back every loader and importer an owner registered.
    /// </summary>
    public void RemoveOwner(string owner)
    {
        foreach (var stack in loaders.Values) stack.RemoveAll(e => e.Owner == owner);
        lock (importers)
            foreach (var stack in importers.Values) stack.RemoveAll(e => e.Owner == owner);
    }
}

/// <summary>
/// An asset that could not be loaded (<see cref="AssetCache.Load{T}"/>): its reference resolves to no file, no loader takes
/// the file's format, its loader failed (the failure as the inner exception), or it loaded as another type than asked for;
/// the message names the asset.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class AssetLoadException : Exception
{
    public AssetLoadException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Loaded assets by kind and logical path (docs/remake/assets.md §5.5): loaded on first use and cached; an entry
/// belongs to the layer that provided it and is dropped when that layer leaves the file system, or when a layer mounted
/// on top has a file of the same stem.
/// <para>
/// A file of a layer that may hold the original's formats (<see cref="VfsLayer.Imports"/>: a mod's) whose extension has an
/// importer that applies to it is imported first (<see cref="IAssetImporter"/>, the conversion's own step) and read by the
/// loader of the import's extension; the imports are kept by their content's hash (<see cref="Imports"/>).
/// </para>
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

    /// <summary>
    /// The file system the cache loads from.
    /// </summary>
    [ModApi(Since = "0.4")]
    public VirtualFileSystem Vfs => vfs;

    /// <summary>
    /// The loaders and importers the cache reads files with.
    /// </summary>
    [ModApi(Since = "0.4")]
    public AssetLoaders Loaders => loaders;

    public int Count => cache.Count;

    /// <summary>
    /// The asset a reference names, loaded on this thread (both steps, <see cref="IAssetLoader"/> "Threads"). Throws when the
    /// reference resolves to nothing or no loader takes the file's format. Threads asking for the same asset at once get the
    /// same object: the first loads it (<see cref="IAssetLoader.Finish"/> runs once), the others wait for it.
    /// </summary>
    [ModApi(Since = "0.4")]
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

    /// <summary>
    /// The asset a reference names when it is loaded already and of the type asked for; loads nothing.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool TryGet<T>(string reference, AssetKind kind, out T? asset) where T : class
    {
        asset = null;
        if (!cache.TryGetValue((kind.Name, LogicalPath.Key(LogicalPath.WithoutExtension(reference))), out var c)) return false;
        asset = c.Asset as T;
        return asset is not null;
    }

    /// <summary>
    /// The loader that takes a resolved file: for a file a layer of the original's formats holds and an importer takes, one
    /// that imports it and hands the import to the loader of its extension.
    /// </summary>
    public IAssetLoader LoaderFor(VfsEntry entry, AssetKind kind)
    {
        var ext = LogicalPath.Extension(entry.Path);
        if (entry.Layer.Imports && loaders.Importer(ext) is { } importer) return new ImportingLoader(this, importer, kind, ext);
        return loaders.Get(kind, ext) ?? throw new AssetLoadException($"{kind} {entry.Path}: no loader for {ext}");
    }

    /// <summary>
    /// The imports made for this cache's files, by their content's hash.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ImportCache Imports { get; } = new();

    /// <summary>
    /// The source an importer gets for a file of the file system: its plain bytes (an encrypted container of the original's
    /// decrypted, as the conversion reads the installation), the other files by logical path, and the original's bare-name
    /// lookup over every visible file.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ImportSource ImportSourceOf(VfsEntry entry) =>
        new(entry.Path, Plain(entry), p => vfs.Find(p) is { } e ? (e.Path, Plain(e)) : null, Names);

    byte[] Plain(VfsEntry entry)
    {
        var bytes = vfs.ReadAllBytes(entry);
        return Sadk.Formats.Container.SadkContainer.IsEncrypted(bytes)
            ? Sadk.Formats.Container.SadkContainer.Decrypt(bytes, LogicalPath.FileName(entry.Path)) : bytes;
    }

    // the bare-name index over the visible files, made again when the layers change
    (VfsLayer[]? Layers, Sadk.Formats.Install.BareNameIndex? Index) names;

    Sadk.Formats.Install.BareNameIndex Names()
    {
        var layers = (VfsLayer[])vfs.Layers;
        var n = names;
        if (ReferenceEquals(n.Layers, layers) && n.Index is not null) return n.Index;
        var index = new Sadk.Formats.Install.BareNameIndex(vfs.EnumerateFiles().Select(e => e.Path).Order(StringComparer.Ordinal));
        names = (layers, index);
        return index;
    }

    /// <summary>
    /// Imports a file, then decodes the import with the loader of its main file's extension; a file the importer does not
    /// apply to goes to the loader of its own extension.
    /// </summary>
    sealed class ImportingLoader(AssetCache cache, IAssetImporter importer, AssetKind kind, string extension) : IAssetLoader
    {
        public AssetKind Kind => kind;
        public string Extension => extension;

        public object Decode(AssetSource source)
        {
            var import = cache.ImportSourceOf(source.Entry);
            if (!importer.Applies(import))
            {
                var own = cache.loaders.Get(kind, extension) ?? throw new AssetLoadException($"{kind} {source.Entry.Path}: no loader for {extension}");
                return new Decoded(own, own.Decode(source));
            }
            var result = cache.Imports.Import(importer, import);
            var ext = LogicalPath.Extension(result.Main.Path);
            var loader = cache.loaders.Get(kind, ext)
                         ?? throw new AssetLoadException($"{kind} {source.Entry.Path}: imported by {importer.Name} as {result.Main.Path}, no loader for {ext}");
            return new Decoded(loader, loader.Decode(new AssetSource(source.Vfs, source.Entry, kind, result)));
        }

        public object Finish(object decoded) => decoded is Decoded d ? d.Loader.Finish(d.Value) : decoded;

        sealed record Decoded(IAssetLoader Loader, object Value);
    }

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
        Imports.Clear();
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
