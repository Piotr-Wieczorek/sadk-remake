using System.Xml.Linq;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// How a street draws: the look of its kind (<c>visuals/streets.xml</c>, <see cref="StreetLooks"/>), which the street layer,
/// the figures walking it and the boats of its carriers read instead of the street's number.
/// </summary>
/// <param name="Kind">the street kind's name the look is for (<see cref="StreetKindNames"/>, a mod's own), empty for the
/// default look</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record StreetLook(string Kind)
{
    /// <summary>
    /// The street is drawn at all: a strip or buoys, flag nodes with their crossings at its ends, its figures on a route
    /// spline. The sea street has none of them (the original raises no street event for type 3).
    /// </summary>
    public bool Drawn { get; init; } = true;

    /// <summary>
    /// A strip on the drawn ground (<c>StreetDecal</c>), with the textures of <see cref="Paved"/>'s set or its own.
    /// </summary>
    public bool Strip { get; init; } = true;

    /// <summary>
    /// The strip, and the crossings it makes at its flags, take the second texture set of <c>graphics.xml &lt;Street&gt;</c>
    /// (<c>texture1</c>, <c>crossingTexture1</c>: the original's kind 1, an upgraded street, drawn first,
    /// <c>StreetRenderer::Render</c> S 006c3ab0); without it the first (kind 0).
    /// </summary>
    public bool Paved { get; init; }

    /// <summary>
    /// The strip's own texture and normal map (logical paths), over the set's.
    /// </summary>
    public string? Texture { get; init; }

    /// <inheritdoc cref="Texture"/>
    public string? Normal { get; init; }

    /// <summary>
    /// A chain of buoys at the sea level (<c>StreetBuoy::BuildBuoyChain</c> S 006e1e30) instead of a strip.
    /// </summary>
    public bool Buoys { get; init; }

    /// <summary>
    /// The figures walking the street follow a spline at the sea level (<c>CStreet::BuildSpline</c> S 006cd320 with
    /// <c>TerrainGrid::GetSeaLevelHeight</c> for type 2); a flag node's corners toward it keep the centre's height
    /// (<c>StreetFlagNode::GetCornerPoint</c> S 006d1310).
    /// </summary>
    public bool AtSeaLevel { get; init; }

    /// <summary>
    /// Its carrier rows a boat (<c>CharacterCarrier::Update</c> S 006c9250).
    /// </summary>
    public bool Boat { get; init; }
}

/// <summary>
/// core.game's <c>visuals/streets.xml</c> (docs/remake/renderer.md §15.1), a presentation document: the look of every street
/// kind by its name, and the look of a kind without one.
/// <code><![CDATA[
/// <StreetLooks>
///   <Look kind="net.streetKind.land"/>
///   <Look kind="net.streetKind.upgraded" paved="true"/>
///   <Look kind="net.streetKind.water" strip="false" buoys="true" atSeaLevel="true" boat="true"/>
///   <Look kind="net.streetKind.sea" drawn="false"/>
///   <Default/>
/// </StreetLooks>
/// ]]></code>
/// A <c>&lt;Look&gt;</c> of a name already read replaces it (a mod's patch over the base game's); the attributes default to a
/// plain land strip. <c>&lt;Default&gt;</c> is the look of a kind without a <c>&lt;Look&gt;</c> (a mod's kind whose mod gives
/// none) and of a street number no kind has; without one it is the plain land strip.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class StreetLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/streets.xml";

    readonly Dictionary<string, StreetLook> byKind = new(StringComparer.Ordinal);

    StreetLooks() { }

    /// <summary>
    /// The original's rule for its four street types, in code (<c>StreetRenderer</c>, <c>StreetSet</c>): type 0 the plain
    /// strip, type 1 the paved one (<c>PromoteStreetToKind1</c> S 006c39f0), type 2 the buoys at the sea level
    /// (<c>StreetBuoy::BuildBuoyChain</c> S 006e1e30, <c>CStreet::BuildSpline</c> S 006cd320) with the carrier's boat
    /// (<c>CharacterCarrier::Update</c> S 006c9250), type 3 none (no street event, <c>NotifyStreet_Slot3C</c> S 005309a0). The
    /// base game's document says the same; a world without the document (a test, a tool) draws with these.
    /// </summary>
    public static StreetLooks Original { get; } = OriginalLooks();

    static StreetLooks OriginalLooks()
    {
        var l = new StreetLooks();
        l.byKind[StreetKindNames.Land] = new(StreetKindNames.Land);
        l.byKind[StreetKindNames.Upgraded] = new(StreetKindNames.Upgraded) { Paved = true };
        l.byKind[StreetKindNames.Water] = new(StreetKindNames.Water) { Strip = false, Buoys = true, AtSeaLevel = true, Boat = true };
        l.byKind[StreetKindNames.Sea] = new(StreetKindNames.Sea) { Drawn = false };
        return l;
    }

    /// <summary>
    /// The looks by kind name.
    /// </summary>
    public IReadOnlyDictionary<string, StreetLook> ByKind => byKind;

    /// <summary>
    /// The look of a kind the document has no look for.
    /// </summary>
    public StreetLook Default { get; private set; } = new("");

    /// <summary>
    /// What the document lacks or gets wrong.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static StreetLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() => Parse(rc.Document(Path)));

    /// <summary>
    /// The looks of a document; null gives the original's (<see cref="Original"/>), with the problem named.
    /// </summary>
    public static StreetLooks Parse(XDocument? doc)
    {
        var l = new StreetLooks();
        if (doc?.Root is not { } root)
        {
            foreach (var (kind, look) in Original.byKind) l.byKind[kind] = look;
            l.Problems.Add($"{Path}: missing: the streets are drawn by the original's rule, a mod's kind as a land street");
            return l;
        }
        foreach (var e in root.Elements("Look"))
        {
            if ((string?)e.Attribute("kind") is not { Length: > 0 } kind)
            {
                l.Problems.Add($"{Path}: a <Look> without a kind: left out");
                continue;
            }
            l.byKind[kind] = Read(e, kind);
        }
        if (root.Elements("Default").LastOrDefault() is { } d) l.Default = Read(d, "");
        return l;
    }

    static StreetLook Read(XElement e, string kind) => new(kind)
    {
        Drawn = Flag(e, "drawn", true),
        Strip = Flag(e, "strip", true),
        Paved = Flag(e, "paved", false),
        Texture = (string?)e.Attribute("texture") is { Length: > 0 } t ? t : null,
        Normal = (string?)e.Attribute("normal") is { Length: > 0 } n ? n : null,
        Buoys = Flag(e, "buoys", false),
        AtSeaLevel = Flag(e, "atSeaLevel", false),
        Boat = Flag(e, "boat", false),
    };

    static bool Flag(XElement e, string name, bool otherwise) =>
        (string?)e.Attribute(name) is { } v ? string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : otherwise;
}

/// <summary>
/// The street looks of one shown map by street number: the number's kind in the match's kinds
/// (<see cref="MapData.StreetKinds"/>), that kind's look by its name (<see cref="StreetLooks"/>), else the default look. A
/// number without a kind and a kind without a look are reported once each.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class StreetLookTable
{
    readonly StreetLooks looks;
    readonly StreetKindSet kinds;
    readonly Action<string>? report;
    readonly StreetLook?[] byType = new StreetLook?[StreetKindSet.LastId + 1];

    public StreetLookTable(StreetLooks looks, StreetKindSet kinds, Action<string>? report = null)
    {
        this.looks = looks;
        this.kinds = kinds;
        this.report = report;
    }

    /// <summary>
    /// The base game's kinds and the looks of a document, without reports: what a test or a tool without a match draws with.
    /// </summary>
    public static StreetLookTable Base(StreetLooks looks) => new(looks, StreetKindSet.Base);

    /// <summary>
    /// The base game's kinds with the original's looks (<see cref="StreetLooks.Original"/>).
    /// </summary>
    public static StreetLookTable BaseGame { get; } = Base(StreetLooks.Original);

    /// <summary>
    /// The look of a street number.
    /// </summary>
    public StreetLook Of(StreetType type)
    {
        int i = (int)type;
        if ((uint)i >= (uint)byType.Length) return Resolve(type);
        return byType[i] ??= Resolve(type);
    }

    /// <summary>
    /// The number a street of the number becomes when it is upgraded: its kind's upgrade, else the base game's upgraded street
    /// (<see cref="StreetType.Upgraded"/>, which the simulation announces only for a kind with an upgrade).
    /// </summary>
    public StreetType UpgradeOf(StreetType type) => kinds.Find(type)?.UpgradesTo?.Type ?? StreetType.Upgraded;

    StreetLook Resolve(StreetType type)
    {
        if (kinds.Find(type) is not { } kind)
        {
            report?.Invoke($"street type {(int)type}: no street kind of that number: drawn with the default look of {StreetLooks.Path}");
            return looks.Default;
        }
        if (looks.ByKind.TryGetValue(kind.Name, out var look)) return look;
        report?.Invoke($"street kind {kind.Name}: no <Look> in {StreetLooks.Path}: drawn with the default look");
        return looks.Default;
    }
}
