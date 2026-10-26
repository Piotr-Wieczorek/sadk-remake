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
/// The kinds of the engine. Mods add kinds of their own through <c>AssetKinds.Register</c>.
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

    static readonly List<AssetKind> all = new()
    {
        Model, Texture, Sound, Shader, ShaderInclude, Glsl, Effect, Font, TextTable, Xml, Lua, Map,
    };

    public static IReadOnlyList<AssetKind> All => all;

    public static AssetKind? ByName(string name) => all.Find(k => k.Name == name);

    /// <summary>
    /// The kinds that accept a file with this extension.
    /// </summary>
    public static IEnumerable<AssetKind> ForExtension(string extension) => all.Where(k => k.Accepts(extension));

    public static void Register(AssetKind kind)
    {
        if (ByName(kind.Name) is not null) throw new ArgumentException($"asset kind {kind.Name} exists");
        all.Add(kind);
    }
}
