using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// The landscape elements of <c>map_objects.xml</c> by name.
    /// </summary>
    public Dictionary<string, LandscapeElement> Elements { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>map_objects.xml</c>'s <c>&lt;LandscapeElement&gt;</c>s.
    /// </summary>
    void ReadLandscapeElements(XDocument mo)
    {
        // MapObjDefs_ParseLandscapeElement S 0068f200: an element without mesh or shader is not stored; its defaults for
        // absent attributes: rot 0 0, the three scales 1 1, offset 0 0, shadowCast and shadowReceive true, blendMode 0,
        // alignOnWater and transparent false (rendering.md §3.11).
        foreach (var e in mo.Descendants("LandscapeElement"))
        {
            var mesh = e.Attribute("mesh")?.Value; var shader = e.Attribute("shader")?.Value;
            var name = e.Attribute("name")?.Value;
            if (mesh is null || shader is null || name is null) continue;
            Elements.TryAdd(name, new LandscapeElement
            {
                Name = name, Mesh = mesh, Shader = shader, Type = e.Attribute("type")?.Value,
                Rot = Vec(e, "rot", 0, 0), ScaleX = Vec(e, "scaleX", 1, 1), ScaleY = Vec(e, "scaleY", 1, 1), ScaleZ = Vec(e, "scaleZ", 1, 1),
                Offset = Vec(e, "offset", 0, 0), AlignOnWater = Bool(e, "alignOnWater"), BlendMode = (int)Num(e, "blendMode", 0),
                Transparent = Bool(e, "transparent"),
                ShadowCast = e.Attribute("shadowCast") is null || Bool(e, "shadowCast"),          // default true
                ShadowReceive = e.Attribute("shadowReceive") is null || Bool(e, "shadowReceive"),
                // meshType: "extended" 1, "none" 2, anything else 0 (exact compares, S 0068f200)
                MeshNone = e.Attribute("meshType")?.Value == "none",
                MeshExtended = e.Attribute("meshType")?.Value == "extended",
                // priority: 0 when absent (read at S 0068f57b)
                Priority = (int)Num(e, "priority", 0),
            });
        }
    }
}

/// <summary>
/// One <c>&lt;LandscapeElement&gt;</c> (<c>MapObjDefs_ParseLandscapeElement</c> S 0068f200): the mesh and shader of a map
/// object with its placement, scale and shadow values.
/// </summary>
public sealed class LandscapeElement
{
    /// <summary>
    /// The element's name, its mesh and its shader.
    /// </summary>
    public string Name = "", Mesh = "", Shader = "";

    /// <summary>
    /// The <c>type</c> attribute; null when absent.
    /// </summary>
    public string? Type;

    /// <summary>
    /// <c>rot</c>, <c>scaleX</c>, <c>scaleY</c>, <c>scaleZ</c> and <c>offset</c>: two numbers each.
    /// </summary>
    public float[] Rot = null!, ScaleX = null!, ScaleY = null!, ScaleZ = null!, Offset = null!;

    /// <summary>
    /// <c>alignOnWater</c>, <c>meshType="none"</c>, <c>transparent</c>, <c>shadowCast</c> and <c>shadowReceive</c> (both true when absent).
    /// </summary>
    public bool AlignOnWater, MeshNone, Transparent, ShadowCast = true, ShadowReceive = true;
    /// <summary>
    /// <c>meshType="extended"</c> (mesh type 1, <c>MapObjDefs_ParseLandscapeElement</c> S 0068f200, compared exactly): drawn as
    /// a scattered cluster of its subsets (<c>S2CG::ExtendedMeshData</c>, made by <c>InstanceMeshRenderer::LoadMesh</c>
    /// S 006b9690).
    /// </summary>
    public bool MeshExtended;

    /// <summary>
    /// <c>blendMode</c>; 0 when absent.
    /// </summary>
    public int BlendMode;
    /// <summary>
    /// <c>priority</c> (<c>MapObjDefs_ParseLandscapeElement</c> S 0068f200, read at S 0068f57b; 0 when absent): the detail level
    /// from which the element is drawn. <c>MapObjLayer::RenderEntries</c> S 0068d360 draws an element only while its priority
    /// is not above the pass's detail level; the minimap's overview passes level 0 (<c>RenderWaterPass</c> S 00688f70).
    /// </summary>
    public int Priority;
}
