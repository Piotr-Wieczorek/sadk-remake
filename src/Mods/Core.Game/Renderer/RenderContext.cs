using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Install;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// What a renderer reads from the loaded mod set: the file system, the asset cache, the frozen registry and the
/// original's settings XML as the mods merged and patched them. Any mod's <c>ModContext</c> makes one, so another mod (a
/// map editor) draws maps through core.game's renderer the same way the map view does:
/// <code><![CDATA[
/// var rc = new RenderContext(ctx);
/// var map = MapData.Load(rc, "maps/MP_2P_steinfjord.sadkmap");
/// var renderer = new MapRenderer(rc, new RenderSettings());
/// AddChild(renderer);
/// renderer.Show(map);
/// ]]></code>
/// </summary>
public sealed class RenderContext
{
    readonly Dictionary<string, Texture2D?> textures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Cubemap?> cubes = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reported = new(StringComparer.OrdinalIgnoreCase);
    GameSettings? settings;
    BareNameIndex? names;

    public VirtualFileSystem Vfs { get; }
    public AssetCache Assets { get; }
    public Sadk.Engine.Registry.Registry Registry { get; }
    public PresentationDocuments? Documents { get; }

    /// <summary>
    /// Problems met while loading (a texture that is missing or does not load), each once.
    /// </summary>
    public List<string> Log { get; } = new();

    public RenderContext(ModContext ctx)
        : this(ctx.Vfs, ctx.Assets ?? throw new InvalidOperationException("rendering needs the game's asset cache"), ctx.Registry, ctx.Documents) { }

    public RenderContext(VirtualFileSystem vfs, AssetCache assets, Sadk.Engine.Registry.Registry registry, PresentationDocuments? documents)
    {
        Vfs = vfs;
        Assets = assets;
        Registry = registry;
        Documents = documents;
    }

    /// <summary>
    /// The original's presentation settings (<c>game/settings/*.xml</c> through the presentation documents, so a mod's
    /// patch of <c>terrain_static_data.xml</c> or <c>graphics.xml</c> counts), read on first use.
    /// </summary>
    public GameSettings Settings => settings ??= GameSettings.Load(name => Document($"game/settings/{name}"));

    /// <summary>
    /// A presentation document: merged and patched when the mod set has documents, else the top layer's file.
    /// </summary>
    public System.Xml.Linq.XDocument? Document(string logicalPath)
    {
        if (Documents is not null) return Documents.Get(logicalPath);
        if (Vfs.Find(logicalPath) is not { } e) return null;
        using var s = Vfs.Open(e);
        return System.Xml.Linq.XDocument.Load(s);
    }

    /// <summary>
    /// The file an original reference names (<c>[data]\map\textures\x.dds</c>): <c>[data]</c> is the original's
    /// <c>data\game</c>, so the logical path <c>game/map/textures/x.dds</c> comes first, by stem, so a converted or replaced
    /// format is found; then the path as written; then the original's bare-name rule over every layer
    /// (docs/remake/assets.md §5.4), which the shipped data relies on in a few places.
    /// </summary>
    public VfsEntry? Find(string reference, AssetKind kind)
    {
        var p = reference.Replace('\\', '/').Trim();
        if (p.StartsWith("[data]", StringComparison.OrdinalIgnoreCase) && Vfs.Resolve("game/" + LogicalPath.Normalize(p), kind) is { } e) return e;
        if (Vfs.Resolve(p, kind) is { } direct) return direct;
        names ??= new BareNameIndex(Vfs.EnumerateFiles().Select(f => f.Path));
        return names.Resolve(LogicalPath.Normalize(p)) is { } found ? Vfs.Resolve(found, kind) : null;
    }

    /// <summary>
    /// A texture by an original reference, loaded through the asset cache; null (reported once) when it is missing or
    /// does not load.
    /// </summary>
    public Texture2D? Texture(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        if (textures.TryGetValue(reference, out var t)) return t;
        textures[reference] = t = Load<Texture2D>(reference);
        return t;
    }

    /// <summary>
    /// A cube map by an original reference (the swamp's environment map).
    /// </summary>
    public Cubemap? Cubemap(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        if (cubes.TryGetValue(reference, out var c)) return c;
        cubes[reference] = c = Load<Cubemap>(reference);
        return c;
    }

    T? Load<T>(string reference) where T : class
    {
        if (Find(reference, AssetKinds.Texture) is not { } entry) { Report($"{reference}: not found"); return null; }
        try
        {
            if (Assets.Load<object>(entry.Path, AssetKinds.Texture) is T asset) return asset;
            Report($"{reference}: not a {typeof(T).Name}");
        }
        catch (AssetLoadException e) { Report($"{reference}: {e.Message}"); }
        return null;
    }

    void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }
}
