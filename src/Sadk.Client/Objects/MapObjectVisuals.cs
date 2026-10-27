using System.Xml.Linq;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A map object the original's code links to a landscape element by a name of its own rather than through a gfx name
/// of the property scripts: the element, and whether the placement shifts it off the street by the vertex hash
/// (MapObjLayer::AddInstance S 0068dd40 does so for its object kinds 1 and 9, flags and harbour places).
/// </summary>
public sealed record FixedElement(string Id, string Element, bool StreetShift);

/// <summary>
/// core.game's <c>visuals/map-objects.xml</c> (docs/remake/renderer.md §5, §22), a presentation document, read over the
/// original's code constants:
/// <list type="bullet">
/// <item><description><c>&lt;Fixed id element streetShift&gt;</c>: the elements the original's code names itself
/// (<see cref="Original"/>); an entry replaces the constant of its id.</description></item>
/// <item><description><c>&lt;Type id kind&gt;</c>: the render kind an element's <c>type</c> attribute implies; an element whose
/// type is not listed takes the kind of its shader map entry; <c>growthWidth</c> and <c>growthHeight</c> say how a deposit of the
/// type grows (<see cref="GrowthOf"/>); <c>fells="true"</c>: a deposit of the type falls when it is worked at
/// (<see cref="Fells"/>); <c>groundDecal</c>: the model file whose <c>GROUND</c> mesh lies under every object of the type
/// (<see cref="GroundDecalOf"/>).</description></item>
/// <item><description><c>&lt;Border land water&gt;</c>: the border posts' models (<see cref="BorderLand"/>).</description></item>
/// </list>
/// </summary>
public sealed class MapObjectVisuals
{
    /// <summary>
    /// The original's code constants: the buoy every sea route end gets (S 00683040), the harbour place (S 00682ec0),
    /// which the placement shifts like a flag (object kind 9, S 0068dd40), and the flag of the street net (S 00682ca0,
    /// object kind 1, shifted), <c>z_harbor_flag_00</c> when the flag serves a harbour (its reference at +0x17c valid,
    /// S 00682ca0; its element has type <c>flag</c>, object kind 1, so it is shifted too).
    /// </summary>
    public static IReadOnlyList<FixedElement> Original { get; } = new[]
    {
        new FixedElement("seaRouteEnd", "RouteBuoy", false),
        new FixedElement("harbor", "z_harbor_00", true),
        new FixedElement("flag", "z_flag_00", true),
        new FixedElement("harborFlag", "z_harbor_flag_00", true),
    };

    readonly Dictionary<string, FixedElement> fixedElements = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> kindOfType = new(StringComparer.Ordinal);
    readonly Dictionary<string, (float Width, float Height)> growthOfType = new(StringComparer.Ordinal);
    readonly HashSet<string> fellingTypes = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> groundDecalOfType = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>visuals/map-objects.xml</c> of a render context, parsed once for every layer of every map it shows.
    /// </summary>
    public static MapObjectVisuals Of(Sadk.Presentation.Rendering.RenderContext rc) =>
        rc.Shared(() => Parse(rc.Document("visuals/map-objects.xml")));

    public static MapObjectVisuals Parse(XDocument? doc)
    {
        var v = new MapObjectVisuals();
        foreach (var f in Original) v.fixedElements[f.Id] = f;
        if (doc?.Root?.Element("Border") is { } border)
        {
            v.BorderLand = (string?)border.Attribute("land");
            v.BorderWater = (string?)border.Attribute("water");
        }
        foreach (var e in doc?.Root?.Elements("Fixed") ?? Enumerable.Empty<XElement>())
            if ((string?)e.Attribute("id") is { } id && (string?)e.Attribute("element") is { } element)
                v.fixedElements[id] = new FixedElement(id, element, (bool?)e.Attribute("streetShift") ?? false);
        foreach (var e in doc?.Root?.Elements("Type") ?? Enumerable.Empty<XElement>())
            if ((string?)e.Attribute("id") is { } type && (string?)e.Attribute("kind") is { } kind)
            {
                v.kindOfType[type] = kind;
                float w = (float?)e.Attribute("growthWidth") ?? 0, h = (float?)e.Attribute("growthHeight") ?? 0;
                if (w > 0 || h > 0) v.growthOfType[type] = (w, h);
                if ((bool?)e.Attribute("fells") == true) v.fellingTypes.Add(type);
                if ((string?)e.Attribute("groundDecal") is { Length: > 0 } decal) v.groundDecalOfType[type] = decal;
            }
        return v;
    }

    /// <summary>
    /// <c>&lt;Border land water&gt;</c>: the border posts' models on land and in water (<see cref="Borders.BorderLayer"/>); null
    /// where the document names none.
    /// </summary>
    public string? BorderLand { get; private set; }

    public string? BorderWater { get; private set; }

    /// <summary>
    /// The fixed element of an id, or null.
    /// </summary>
    public FixedElement? Fixed(string id) => fixedElements.GetValueOrDefault(id);

    /// <summary>
    /// The render kind an element type implies, or null when the document lists none for it.
    /// </summary>
    public string? KindOfType(string? type) => type is null ? null : kindOfType.GetValueOrDefault(type);

    /// <summary>
    /// How a deposit drawn by an element of this type grows: the factors <c>w</c>, <c>h</c> of its model-axis scale
    /// <c>(min(1, w·g), min(1, h·g), min(1, w·g))</c> at growth <c>g</c> (a factor of 0 keeps the axis at 1); null when it
    /// stands full whatever its growth.
    /// </summary>
    public (float Width, float Height)? GrowthOf(string? type) =>
        type is not null && growthOfType.TryGetValue(type, out var g) ? g : null;

    /// <summary>
    /// Whether a deposit drawn by an element of this type falls when a worker works at it (the original's
    /// <c>TreeInstance</c>, <c>StartFalling</c> S 006dd050; <see cref="LivingMap.DepositGrowth"/>).
    /// </summary>
    public bool Fells(string? type) => type is not null && fellingTypes.Contains(type);

    /// <summary>
    /// The model file whose <c>GROUND</c> mesh is laid on the terrain under every object drawn by an element of this type,
    /// at the object's world matrix, or null when the type has none. The original gives one to its object kind 9, the
    /// harbour place: <c>Harborplace::ctor</c> S 006db7a0 adds <c>[data]/buildings/Harbour_decal.KEX</c> (the string
    /// S 007fc234) through <c>HouseDecalRenderer::AddDecal</c> S 006b4400, <c>Harborplace::UpdateGroundHeight</c> S 006db8d0
    /// lays it again when the ground under it changes, <c>Harborplace::dtor</c> S 006db700 removes it.
    /// </summary>
    public string? GroundDecalOf(string? type) => type is null ? null : groundDecalOfType.GetValueOrDefault(type);
}
