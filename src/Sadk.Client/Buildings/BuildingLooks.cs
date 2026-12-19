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
/// names <c>CMilitaryFlagRenderer</c> builds in code, S 006d2d80, S 006d2ec0).</description></item>
/// <item><description><c>&lt;Lod margin&gt;</c>: the hysteresis of the refined LOD switch, in world units (the remake's own;
/// the faithful switch has none).</description></item>
/// </list>
/// </summary>
public sealed class BuildingLooks
{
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
        l.FlagMeshes = flags?.Elements("Mesh").Select(e => ((string?)e.Attribute("file"))?.Trim() ?? "").ToList() ?? new List<string>();
        l.FlagTextures = flags?.Elements("Texture").Select(e => ((string?)e.Attribute("file"))?.Trim() ?? "").ToList() ?? new List<string>();
        if (l.FlagMeshes.Count == 0) l.Problems.Add("visuals/buildings.xml: no <MilitaryFlags><Mesh>: no military flags");
        if (((string?)root.Element("Lod")?.Attribute("margin")) is { } m
            && float.TryParse(m.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var margin))
            l.LodMargin = Math.Max(0, margin);
        return l;
    }
}
