using System.Xml.Linq;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// How the posts of one kind draw: the model, the shader, whether they stand at the sea level.
/// </summary>
/// <param name="Kind">the post kind (<see cref="BorderLooks.Land"/>, <see cref="BorderLooks.Water"/>)</param>
/// <param name="Model">the model's file (a <c>.GR2</c> name is loaded as the <c>.KEX</c> of the same base name)</param>
/// <param name="Shader">the shader (a logical path)</param>
/// <param name="AtSeaLevel">the posts stand at the water level (<c>TerrainGrid::GetSeaLevelHeight</c> S 00687050), else at
/// their cell's height</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record BorderPostLook(string Kind, string Model, string Shader, bool AtSeaLevel);

/// <summary>
/// core.game's <c>visuals/borders.xml</c> (docs/remake/renderer.md §15.2), a presentation document read over the original's
/// code constants: the look of each kind of territory border post.
/// <code><![CDATA[
/// <BorderLooks>
///   <Post kind="land" model="[data]\map\objects\limes.GR2" shader="shaders/objects/border.gdshader"/>
///   <Post kind="water" model="[data]\map\objects\buoy.GR2" shader="shaders/objects/border_water.gdshader" atSeaLevel="true"/>
/// </BorderLooks>
/// ]]></code>
/// The kinds are the original's two lists (<c>BorderMgr::ctor</c> S 006b3290): a post on a cell with the water bit is a
/// <c>water</c> post, every other a <c>land</c> post (<see cref="TerritoryBorders"/>). A <c>&lt;Post&gt;</c> replaces the look of
/// its kind, an attribute it leaves out keeps the original's; a kind no rule makes is reported.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class BorderLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/borders.xml";

    /// <summary>
    /// The post kinds: on land, in water.
    /// </summary>
    public const string Land = "land", Water = "water";

    /// <summary>
    /// The original's looks: the <c>limes</c> post and the <c>buoy</c> (S 006b3290), drawn with the remake's two border shaders,
    /// the buoys at the water level.
    /// </summary>
    public static IReadOnlyList<BorderPostLook> Original { get; } =
    [
        new(Land, @"[data]\map\objects\limes.GR2", "shaders/objects/border.gdshader", false),
        new(Water, @"[data]\map\objects\buoy.GR2", "shaders/objects/border_water.gdshader", true),
    ];

    readonly Dictionary<string, BorderPostLook> byKind = new(StringComparer.Ordinal);

    BorderLooks() { }

    /// <summary>
    /// The look of a kind; every kind of <see cref="Original"/> has one.
    /// </summary>
    public BorderPostLook Of(string kind) => byKind[kind];

    /// <summary>
    /// What the document gets wrong.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static BorderLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() => Parse(rc.Document(Path)));

    /// <summary>
    /// The looks of a document over the original's; null gives the original's.
    /// </summary>
    public static BorderLooks Parse(XDocument? doc)
    {
        var l = new BorderLooks();
        foreach (var o in Original) l.byKind[o.Kind] = o;
        foreach (var e in doc?.Root?.Elements("Post") ?? Enumerable.Empty<XElement>())
        {
            var kind = (string?)e.Attribute("kind") ?? "";
            if (!l.byKind.TryGetValue(kind, out var was))
            {
                l.Problems.Add($"{Path}: <Post kind=\"{kind}\">: no rule makes posts of that kind (only {Land} and {Water}): left out");
                continue;
            }
            l.byKind[kind] = was with
            {
                Model = (string?)e.Attribute("model") is { Length: > 0 } m ? m : was.Model,
                Shader = (string?)e.Attribute("shader") is { Length: > 0 } s ? s : was.Shader,
                AtSeaLevel = (string?)e.Attribute("atSeaLevel") is { } a ? string.Equals(a, "true", StringComparison.OrdinalIgnoreCase) : was.AtSeaLevel,
            };
        }
        return l;
    }
}
