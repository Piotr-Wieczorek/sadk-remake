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
/// only), the render kind it implies, whether the original's passes blend whatever the element's blend mode, and the
/// remake's shader per render state.
/// </summary>
public sealed record FxEntry(string Id, string Fx, string? Type, string Kind, bool PassBlend, IReadOnlyDictionary<ObjectPass, string> Shaders)
{
    /// <summary>
    /// The shader for a render state, falling back to the nearest state the entry has: a cutout draws opaque when the
    /// kind has no cutout file and the other way round; a blended or additive state falls back to the cutout.
    /// </summary>
    public string? ShaderFor(ObjectPass pass)
    {
        ObjectPass[] order = pass switch
        {
            ObjectPass.Opaque => new[] { ObjectPass.Opaque, ObjectPass.Cutout },
            ObjectPass.Cutout => new[] { ObjectPass.Cutout, ObjectPass.Opaque },
            ObjectPass.Blend => new[] { ObjectPass.Blend, ObjectPass.Cutout, ObjectPass.Opaque },
            _ => new[] { ObjectPass.Add, ObjectPass.Blend, ObjectPass.Cutout, ObjectPass.Opaque },
        };
        foreach (var p in order)
            if (Shaders.TryGetValue(p, out var s)) return s;
        return null;
    }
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
/// without one.
/// </summary>
public sealed class ShaderMap
{
    readonly List<FxEntry> entries = new();

    public IReadOnlyList<FxEntry> Entries => entries;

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
                (string?)e.Attribute("kind") ?? "mapobject.plain", (bool?)e.Attribute("passBlend") ?? false, shaders));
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

    /// <summary>
    /// The render kind an element's <c>type</c> implies (renderer.md §5.2, §12), or null when the type names none.
    /// </summary>
    public static string? KindOfType(string? type) => type switch
    {
        "tree" => "mapobject.tree",
        "stone" => "mapobject.stone",
        "wheatField" => "mapobject.wheat",
        "gate" => "mapobject.gate",
        "routeBuoy" => "mapobject.routebuoy",
        "flag" => "mapobject.flag",
        "harbor" => "mapobject.harbor",
        _ => null,
    };
}
