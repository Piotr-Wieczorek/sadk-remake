using System.Xml.Linq;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// The render states an object shader is written for, one thin wrapper file each (docs/remake/renderer.md §7.1).
/// </summary>
public enum ObjectPass
{
    /// <summary>
    /// Opaque, without alpha.
    /// </summary>
    Opaque,

    /// <summary>
    /// Alpha-tested at the original's threshold in the opaque pass (alpha scissor, alpha to coverage with MSAA): the
    /// original's alpha test, and its blended foliage unless "Blended foliage" is on (renderer.md §12).
    /// </summary>
    Cutout,

    /// <summary>
    /// Alpha-tested and blended (blend mode 1, and the shaders whose passes blend), sorted per batch.
    /// </summary>
    Blend,

    /// <summary>
    /// Additive without fog (blend mode 2).
    /// </summary>
    Add,
}

/// <summary>
/// One entry of the shader map: an original <c>.fx</c> name (with an element <c>type</c> when the entry is for that type
/// only), the render kind it implies, whether the original's passes blend whatever the element's blend mode, whether its
/// shaders read the mirror picture (then the layer asks the renderer for it over those objects), the remake's shader
/// per render state, and its shaders in other reflection modes (<c>&lt;Reflection&gt;</c> children, roles named like the
/// states: <c>opaque</c>, <c>cutout</c>, <c>blend</c>, <c>add</c>).
/// </summary>
public sealed record FxEntry(string Id, string Fx, string? Type, string Kind, bool PassBlend, bool Mirror,
    IReadOnlyDictionary<ObjectPass, string> Shaders, ReflectionVariants? Reflections = null)
{
    /// <summary>
    /// <c>impostor="true"</c>: the entry's opaque and cutout shaders take part in the far pictures (renderer.md §12
    /// "Impostors"): they give way to the picture far away and write the bake's values (<c>objects/pass_cutout</c>,
    /// <c>pass_opaque</c>), so an element drawn with them gets one (<see cref="ObjectVisual.CanBeImpostor"/>).
    /// </summary>
    public bool Impostor { get; init; }

    /// <summary>
    /// The shader for a render state, falling back to the nearest state the entry has: a cutout draws opaque when the
    /// kind has no cutout file and the other way round; a blended or additive state falls back to the cutout.
    /// </summary>
    public string? ShaderFor(ObjectPass pass)
    {
        foreach (var p in Order(pass))
            if (Shaders.TryGetValue(p, out var s)) return s;
        return null;
    }

    /// <summary>
    /// The shader for a render state in a reflection mode: per state in the same order, the mode's variant or the own
    /// shader (<see cref="ReflectionVariants.ShaderFor"/>); <c>fellBack</c> when the found state has no variant for the
    /// mode and so draws without reflection.
    /// </summary>
    public string? ShaderFor(ObjectPass pass, ReflectionMode mode, out bool fellBack)
    {
        var variants = Reflections ?? ReflectionVariants.None;
        foreach (var p in Order(pass))
            if (variants.ShaderFor(Role(p), mode, Shaders.GetValueOrDefault(p), out fellBack) is { } s) return s;
        fellBack = false;
        return null;
    }

    /// <summary>
    /// The attribute name of a render state in the shader map.
    /// </summary>
    public static string Role(ObjectPass pass) => pass.ToString().ToLowerInvariant();

    static ObjectPass[] Order(ObjectPass pass) => pass switch
    {
        ObjectPass.Opaque => new[] { ObjectPass.Opaque, ObjectPass.Cutout },
        ObjectPass.Cutout => new[] { ObjectPass.Cutout, ObjectPass.Opaque },
        ObjectPass.Blend => new[] { ObjectPass.Blend, ObjectPass.Cutout, ObjectPass.Opaque },
        _ => new[] { ObjectPass.Add, ObjectPass.Blend, ObjectPass.Cutout, ObjectPass.Opaque },
    };
}

/// <summary>
/// <c>shaders/fx-map.xml</c> (renderer.md §7.5), a presentation document: maps each original <c>.fx</c> name of
/// <c>map_objects.xml</c> to the remake's shaders, so the original's descriptors keep working unchanged and a mod's new
/// descriptor may name either an <c>.fx</c> or a shader path. Every entry has a unique <c>id</c>, which is what a mod's
/// file of the same path replaces or a patch addresses:
/// <code><![CDATA[
/// <ShaderMap>
///   <Fx id="tree_shader2.fx" kind="mapobject.tree" passBlend="true"
///       cutout="shaders/objects/tree2_cutout.gdshader" blend="shaders/objects/tree2_blend.gdshader"/>
///   <Fx id="doodads_shader.fx:routeBuoy" fx="doodads_shader.fx" type="routeBuoy" kind="mapobject.routebuoy"
///       opaque="shaders/objects/routebuoy.gdshader" cutout="shaders/objects/routebuoy_cutout.gdshader"/>
/// </ShaderMap>
/// ]]></code>
/// <c>fx</c> defaults to the id; an entry with a <c>type</c> applies to elements of that type and wins over the entry
/// without one; <c>mirror="true"</c> says the shaders read the mirror picture. The state attributes are the shaders of
/// the planar reflection mode; a <c>&lt;Reflection mode="ScreenSpace" cutout="..."/&gt;</c> child names a reflecting
/// entry's shaders in another mode (<see cref="ReflectionVariants"/>).
/// </summary>
public sealed class ShaderMap
{
    /// <summary>
    /// The render kind of an entry that names none (the remake's design name, renderer.md §5.2).
    /// </summary>
    public const string PlainKind = "mapobject.plain";

    readonly List<FxEntry> entries = new();

    public IReadOnlyList<FxEntry> Entries => entries;

    /// <summary>
    /// Entries or children that could not be read.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// <c>shaders/fx-map.xml</c> of a render context, parsed once for every layer of every map it shows.
    /// </summary>
    public static ShaderMap Of(Sadk.Presentation.Rendering.RenderContext rc) =>
        rc.Shared(() => Parse(rc.Document("shaders/fx-map.xml")));

    public static ShaderMap Parse(XDocument? doc)
    {
        var map = new ShaderMap();
        foreach (var e in doc?.Root?.Elements("Fx") ?? Enumerable.Empty<XElement>())
        {
            var id = (string?)e.Attribute("id");
            if (id is null) continue;
            var shaders = new Dictionary<ObjectPass, string>();
            foreach (var pass in Enum.GetValues<ObjectPass>())
                if ((string?)e.Attribute(pass.ToString().ToLowerInvariant()) is { Length: > 0 } path) shaders[pass] = path;
            map.entries.Add(new FxEntry(id, (string?)e.Attribute("fx") ?? id, (string?)e.Attribute("type"),
                (string?)e.Attribute("kind") ?? PlainKind, (bool?)e.Attribute("passBlend") ?? false, (bool?)e.Attribute("mirror") ?? false,
                shaders, ReflectionVariants.Read(e, $"shaders/fx-map.xml: <Fx id=\"{id}\">", map.Problems))
            {
                Impostor = (bool?)e.Attribute("impostor") ?? false,
            });
        }
        return map;
    }

    /// <summary>
    /// The entry for an element's shader and type: the one for that type, else the one without a type; null when the
    /// map has neither. <c>.fx</c> names compare without regard to case, as the original's file lookup.
    /// </summary>
    public FxEntry? Find(string fx, string? type)
    {
        FxEntry? general = null;
        foreach (var e in entries)
        {
            if (!e.Fx.Equals(fx, StringComparison.OrdinalIgnoreCase)) continue;
            if (e.Type is null) general ??= e;
            else if (e.Type == type) return e;
        }
        return general;
    }
}
