using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// core.game's <c>visuals/buildings.xml</c> (docs/remake/renderer.md §5, §13), a presentation document: what the
/// original's building renderer takes from its code rather than from <c>buildings.xml</c>, as data a mod may replace or
/// patch:
/// <list type="bullet">
/// <item><description><c>&lt;Shaders house cut frame decal flag/&gt;</c>: the remake's shader of each building pass (the
/// original draws them with <c>house_shader.fx</c>, <c>house_decal.fx</c> and <c>house_soldierflag.fx</c>; the decal
/// shader also draws the plots of other owners, <see cref="HouseDecalSet{TKey}"/>).</description></item>
/// <item><description><c>&lt;MilitaryFlags&gt;</c> with <c>&lt;Mesh file&gt;</c> children in the order of the mesh index
/// (<see cref="BuildingRules.FlagMesh"/>) and <c>&lt;Texture file&gt;</c> children in the order of the texture index (the
/// names <c>CMilitaryFlagRenderer</c> builds in code, S 006d2d80, S 006d2ec0): mesh 0 the inactive flag, then eleven a
/// soldier kind (0 .. 10 soldiers), kind 0 first (the original's sword soldiers, 1 .. 11) and kind 1 next (its bowmen,
/// 12 .. 22); <c>&lt;Kind number&gt;</c> children give a further kind (a mod's, mod API decision 5) its meshes, and
/// <c>&lt;Default kind&gt;</c> names the kind whose flag a kind without meshes shows (<see cref="FlagKind"/>).</description></item>
/// <item><description><c>&lt;Lod margin&gt;</c>: the hysteresis of the refined LOD switch, in world units (the remake's own;
/// the faithful switch has none).</description></item>
/// <item><description><c>&lt;Default building ruin&gt;</c>: the gfx names that draw a building or remains type without a
/// descriptor of its own (<see cref="DefaultBuilding"/>).</description></item>
/// </list>
/// </summary>
public sealed class BuildingLooks
{
    /// <summary>
    /// The meshes of a soldier kind's flag in the original's layout: 0 .. 10 soldiers (S 006d2a13 .. S 006d2a2b).
    /// </summary>
    public const int FlagMeshesPerKind = 11;

    public string HouseShader { get; private set; } = "";
    public string CutShader { get; private set; } = "";
    public string FrameShader { get; private set; } = "";
    public string DecalShader { get; private set; } = "";
    public string FlagShader { get; private set; } = "";

    /// <summary>
    /// The military flag meshes by mesh index.
    /// </summary>
    public IReadOnlyList<string> FlagMeshes { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The first mesh index and the number of meshes of each soldier kind's flag (<see cref="FlagMeshes"/>).
    /// </summary>
    public IReadOnlyDictionary<int, (int First, int Count)> FlagKinds { get; private set; } = new Dictionary<int, (int, int)>();

    /// <summary>
    /// <c>&lt;MilitaryFlags&gt;&lt;Default kind&gt;</c>: the kind whose flag a soldier kind without meshes shows (−1: none, such a
    /// building shows no flag).
    /// </summary>
    public int DefaultFlagKind { get; private set; } = -1;

    /// <summary>
    /// The meshes of a soldier kind's flag: its own, else the default kind's (<see cref="DefaultFlagKind"/>); null when
    /// neither has any.
    /// </summary>
    public (int First, int Count)? FlagKind(int kind) =>
        FlagKinds.TryGetValue(kind, out var own) ? own : FlagKinds.TryGetValue(DefaultFlagKind, out var d) ? d : null;

    /// <summary>
    /// The military flag textures by texture index.
    /// </summary>
    public IReadOnlyList<string> FlagTextures { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The refined LOD switch's hysteresis in world units.
    /// </summary>
    public float LodMargin { get; private set; }

    /// <summary>
    /// What the document lacks.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// <c>visuals/buildings.xml</c> of a render context, parsed once for every layer of every map it shows.
    /// </summary>
    public static BuildingLooks Of(Sadk.Presentation.Rendering.RenderContext rc) =>
        rc.Shared(() => Parse(rc.Document("visuals/buildings.xml")));

    public static BuildingLooks Parse(XDocument? doc)
    {
        var l = new BuildingLooks();
        var root = doc?.Root;
        if (root is null)
        {
            l.Problems.Add("visuals/buildings.xml: missing: buildings cannot be drawn");
            return l;
        }
        var s = root.Element("Shaders");
        string Shader(string role)
        {
            var v = ((string?)s?.Attribute(role))?.Trim();
            if (string.IsNullOrEmpty(v)) l.Problems.Add($"visuals/buildings.xml: <Shaders {role}> missing");
            return v ?? "";
        }
        l.HouseShader = Shader("house");
        l.CutShader = Shader("cut");
        l.FrameShader = Shader("frame");
        l.DecalShader = Shader("decal");
        l.FlagShader = Shader("flag");
        var flags = root.Element("MilitaryFlags");
        static string File(XElement e) => ((string?)e.Attribute("file"))?.Trim() ?? "";
        var meshes = flags?.Elements("Mesh").Select(File).ToList() ?? new List<string>();
        var kinds = new Dictionary<int, (int First, int Count)>();
        // the original's layout: the inactive flag, then eleven meshes a kind in the kinds' order
        for (int first = 1, kind = 0; first < meshes.Count; first += FlagMeshesPerKind, kind++)
            kinds[kind] = (first, Math.Min(FlagMeshesPerKind, meshes.Count - first));
        foreach (var k in flags?.Elements("Kind") ?? Enumerable.Empty<XElement>())
        {
            var own = k.Elements("Mesh").Select(File).ToList();
            if (!int.TryParse((string?)k.Attribute("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number < 0 || own.Count == 0)
            {
                l.Problems.Add($"visuals/buildings.xml: <MilitaryFlags><Kind number=\"{(string?)k.Attribute("number")}\"> needs a number and meshes: left out");
                continue;
            }
            kinds[number] = (meshes.Count, own.Count);
            meshes.AddRange(own);
        }
        l.FlagMeshes = meshes;
        l.FlagKinds = kinds;
        if (flags?.Elements("Default").LastOrDefault() is { } fd
            && int.TryParse((string?)fd.Attribute("kind"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fallback))
            l.DefaultFlagKind = fallback;
        l.FlagTextures = flags?.Elements("Texture").Select(e => ((string?)e.Attribute("file"))?.Trim() ?? "").ToList() ?? new List<string>();
        if (l.FlagMeshes.Count == 0) l.Problems.Add("visuals/buildings.xml: no <MilitaryFlags><Mesh>: no military flags");
        if (((string?)root.Element("Lod")?.Attribute("margin")) is { } m
            && float.TryParse(m.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var margin))
            l.LodMargin = Math.Max(0, margin);
        if (root.Elements("Default").LastOrDefault() is { } d)
        {
            l.DefaultBuilding = (string?)d.Attribute("building") is { Length: > 0 } b ? b.Trim() : null;
            l.DefaultRuin = (string?)d.Attribute("ruin") is { Length: > 0 } r ? r.Trim() : null;
        }
        return l;
    }

    /// <summary>
    /// <c>&lt;Default building&gt;</c>: the gfx name whose descriptor of the same tribe draws a building type that has none of its
    /// own (<c>&lt;tribe&gt;_&lt;gfx&gt;</c> missing in <c>buildings.xml</c>: a mod's type whose mod gives no look), reported
    /// once; null: such a type is not drawn, as in the original (<c>BuildingRenderer::AddBuilding</c> S 006a2bf0).
    /// </summary>
    public string? DefaultBuilding { get; private set; }

    /// <summary>
    /// <c>&lt;Default ruin&gt;</c>: the same for a remains type's ruin (<c>AddRuin</c> S 006a19b0).
    /// </summary>
    public string? DefaultRuin { get; private set; }
}
