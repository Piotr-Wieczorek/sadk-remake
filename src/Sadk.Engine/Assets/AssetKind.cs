namespace Sadk.Engine.Assets;

/// <summary>
/// What a reference asks for. A kind lists the extensions it accepts in order of preference; the lookup treats the
/// extension a reference carries as a hint only (docs/remake/assets.md §5.2), so a mod replaces a <c>.kex</c> model by a
/// <c>.glb</c> or a <c>.dds</c> texture by a <c>.png</c> at the same path. A mod adds an extension to a kind with
/// <see cref="AssetKinds.AddExtension"/>: it comes after the kind's own and goes with the mod.
/// </summary>
[ModApi]
public sealed class AssetKind
{
    public string Name { get; }

    /// <summary>
    /// The extensions the kind was made with, in order of preference.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<string> OwnExtensions { get; }

    // the extensions in effect with the registry listing they were made from, made again when that listing changes
    sealed record Effective(object? Entries, IReadOnlyList<string> Extensions);
    volatile Effective effective;

    public AssetKind(string name, params string[] extensions)
    {
        Name = name;
        OwnExtensions = extensions;
        effective = new Effective(null, extensions);
    }

    /// <summary>
    /// The extensions the kind accepts, in order of preference: its own, then those registered for it in the current scope
    /// (<see cref="AssetKinds.Extensions"/>), in the order registered.
    /// </summary>
    public IReadOnlyList<string> Extensions
    {
        get
        {
            var entries = AssetKinds.Extensions.Current.Entries;
            var e = effective;
            if (ReferenceEquals(e.Entries, entries)) return e.Extensions;
            if (entries.Count == 0 && e.Entries is null) return e.Extensions;
            var all = new List<string>(OwnExtensions);
            foreach (var x in entries)
                if (x.Value.Kind == Name && !all.Contains(x.Value.Extension, StringComparer.OrdinalIgnoreCase)) all.Add(x.Value.Extension);
            var list = all.Count == OwnExtensions.Count ? OwnExtensions : all.ToArray();
            effective = new Effective(entries, list);
            return list;
        }
    }

    public bool Accepts(string extension) => Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public override string ToString() => Name;
}

/// <summary>
/// An extension registered for a kind (<see cref="AssetKinds.Extensions"/>): the kind's name and the extension, lower case,
/// with the dot.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record AssetExtension(string Kind, string Extension);

/// <summary>
/// The kinds of the engine. Mods add kinds of their own through <see cref="Registry"/>, and extensions to a kind through
/// <see cref="AddExtension"/>.
/// </summary>
[ModApi(Since = "0.4")]
public static class AssetKinds
{
    /// <summary>A model (<c>.glb</c>, <c>.gltf</c>; the original's <c>.kex</c> in a mod's files).</summary>
    public static readonly AssetKind Model = new("model", ".glb", ".gltf", ".kex");

    /// <summary>A texture or picture.</summary>
    public static readonly AssetKind Texture = new("texture", ".dds", ".ktx2", ".png", ".webp", ".jpg", ".tga", ".bmp");

    /// <summary>A sound or a piece of music.</summary>
    public static readonly AssetKind Sound = new("sound", ".ogg", ".wav", ".mp3");

    /// <summary>A Godot shader.</summary>
    public static readonly AssetKind Shader = new("shader", ".gdshader");

    /// <summary>A Godot shader include.</summary>
    public static readonly AssetKind ShaderInclude = new("shader-include", ".gdshaderinc");

    /// <summary>A GLSL shader source.</summary>
    public static readonly AssetKind Glsl = new("glsl", ".glsl");

    /// <summary>A particle effect (<c>.pfx.json</c>; the original's <c>.pfx</c>).</summary>
    public static readonly AssetKind Effect = new("effect", ".pfx.json", ".pfx");

    /// <summary>A font.</summary>
    public static readonly AssetKind Font = new("font", ".fnt", ".ttf", ".otf");

    /// <summary>A text table (key, tab, text per line).</summary>
    public static readonly AssetKind TextTable = new("text", ".txt");

    /// <summary>An XML document.</summary>
    public static readonly AssetKind Xml = new("xml", ".xml");

    /// <summary>A Lua source (the original's scripts and data).</summary>
    public static readonly AssetKind Lua = new("lua", ".lua");

    /// <summary>A map package (<c>.sadkmap</c>).</summary>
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
    public static readonly Mods.RegistryKey<AssetKind> Registry = new("engine.assetKinds", Mods.RegistryTie.Registration);

    /// <summary>
    /// The extensions mods add to kinds, the engine's or a mod's (docs/remake/mods.md §14.5), each under the name
    /// <c>&lt;kind&gt;&lt;extension&gt;</c> (<c>texture.basis</c>), in the order registered; they come after the kind's own
    /// (<see cref="AssetKind.Extensions"/>) and go with the mod. <see cref="AddExtension"/> registers one.
    /// </summary>
    public static readonly Mods.RegistryKey<AssetExtension> Extensions = new("engine.assetExtensions", Mods.RegistryTie.Registration);

    /// <summary>
    /// Adds an extension to a kind for the registrar's owner (a mod's <c>ctx.Registrar</c>), after the kind's own; a loader
    /// (or an importer) for the pair is the mod's to register too.
    /// <code><![CDATA[
    /// AssetKinds.AddExtension(ctx.Registrar, AssetKinds.Texture, ".basis");
    /// ctx.AddAssetLoader(new AssetLoader<object>(AssetKinds.Texture, ".basis", DecodeBasis, ...));
    /// ]]></code>
    /// </summary>
    public static IDisposable AddExtension(Mods.Registrar registrar, AssetKind kind, string extension)
    {
        var ext = extension.ToLowerInvariant();
        if (!ext.StartsWith('.')) throw new ArgumentException($"an extension starts with a dot: {extension}", nameof(extension));
        return registrar.Register(Extensions, kind.Name + ext, new AssetExtension(kind.Name, ext));
    }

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

    /// <summary>
    /// The kind of a name (<see cref="AssetKind.Name"/>), the engine's or a registered one; null when none has it.
    /// </summary>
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
