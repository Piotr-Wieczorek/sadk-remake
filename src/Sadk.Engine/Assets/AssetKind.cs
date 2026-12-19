namespace Sadk.Engine.Assets;

/// <summary>
/// What a reference asks for. A kind lists the extensions it accepts in order of preference; the lookup treats the
/// extension a reference carries as a hint only (docs/remake/assets.md §5.2), so a mod replaces a <c>.kex</c> model by a
/// <c>.glb</c> or a <c>.dds</c> texture by a <c>.png</c> at the same path.
/// </summary>
[ModApi]
public sealed class AssetKind
{
    public string Name { get; }
    public IReadOnlyList<string> Extensions { get; }

    public AssetKind(string name, params string[] extensions)
    {
        Name = name;
        Extensions = extensions;
    }

    public bool Accepts(string extension) => Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public override string ToString() => Name;
}

/// <summary>
/// The kinds of the engine. Mods add kinds of their own through <see cref="Registry"/>.
/// </summary>
public static class AssetKinds
{
    public static readonly AssetKind Model = new("model", ".glb", ".gltf", ".kex");
    public static readonly AssetKind Texture = new("texture", ".dds", ".ktx2", ".png", ".webp", ".jpg", ".tga");
    public static readonly AssetKind Sound = new("sound", ".ogg", ".wav", ".mp3");
    public static readonly AssetKind Shader = new("shader", ".gdshader");
    public static readonly AssetKind ShaderInclude = new("shader-include", ".gdshaderinc");
    public static readonly AssetKind Glsl = new("glsl", ".glsl");
    public static readonly AssetKind Effect = new("effect", ".pfx.json", ".pfx");
    public static readonly AssetKind Font = new("font", ".fnt", ".ttf", ".otf");
    public static readonly AssetKind TextTable = new("text", ".txt");
    public static readonly AssetKind Xml = new("xml", ".xml");
    public static readonly AssetKind Lua = new("lua", ".lua");
    public static readonly AssetKind Map = new("map", ".sadkmap");

    // the engine's own, before every registered one
    static readonly AssetKind[] own =
    [
        Model, Texture, Sound, Shader, ShaderInclude, Glsl, Effect, Font, TextTable, Xml, Lua, Map,
    ];

    /// <summary>
    /// The kinds mods add (docs/remake/mods.md §14.5), by their name, in the order registered; one under the name of a kind
    /// of the engine is ignored (the engine's kinds are fixed). They go with the mod.
    /// <code><![CDATA[
    /// ctx.Register(AssetKinds.Registry, "mymod.track", new AssetKind("mymod.track", ".trk"));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Mods.RegistryKey<AssetKind> Registry = new("engine.assetKinds", Mods.RegistryTie.Registration);

    /// <summary>
    /// The engine's kinds, then the registered ones.
    /// </summary>
    public static IReadOnlyList<AssetKind> All
    {
        get
        {
            var registered = Registry.Current.Entries;
            if (registered.Count == 0) return own;
            var all = new List<AssetKind>(own);
            foreach (var e in registered)
                if (!all.Exists(k => k.Name == e.Value.Name)) all.Add(e.Value);
            return all;
        }
    }

    public static AssetKind? ByName(string name)
    {
        foreach (var k in All)
            if (k.Name == name) return k;
        return null;
    }

    /// <summary>
    /// The kinds that accept a file with this extension.
    /// </summary>
    public static IEnumerable<AssetKind> ForExtension(string extension) => All.Where(k => k.Accepts(extension));
}
