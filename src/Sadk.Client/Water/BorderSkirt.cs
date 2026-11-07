using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// The map's border skirt as the original builds and draws it (sadk-resurrected docs/sim/rendering.md §3.5) [known]
/// S 006a7fa0, S 006a77d0, S 006a7400, S 006a6a40: one segment per edge block and the four corners
/// (<see cref="WaterMesher.BorderSegments"/>), reaching <see cref="WaterMesher.BorderReach"/> units beyond the map's edge.
/// <c>WorldRenderer::RenderMapBorder</c> S 006a7400 draws every segment twice in one effect pass,
/// <c>RenderMapBorderGround</c> (water_shader.fx: fixed function, colour = texture factor 0, no blending, no depth writes,
/// culling off, S 004d3c20 with 1): first sloped, its inner corners at the one map-wide edge height
/// (<see cref="WaterMesher.MinEdgeHeight"/>) and its outward corners at the water level less 1
/// (<see cref="WaterMesher.SkirtHeights"/>), then flat at the water level (the original only the segments the first pass
/// found in the frustum; Godot culls the mesh as a whole, and a segment outside the frustum draws nothing either way). No
/// water is drawn over it: <c>CMapRenderer::RenderObjectsAndWater</c> S 006889d0 draws the skirt and then one water quad per
/// visible terrain block (<c>AddWaterTileQuad</c> S 006a7de0), none beyond the map, and the water techniques
/// <c>RenderMapBorder</c> and <c>RenderMapBorderNoMirror</c> that S 006a8a20 looks up are not used by any of the water
/// renderer's methods.
/// <para>
/// Drawn on <see cref="RenderLayers.Border"/>, which the mirror view leaves out, like the original's reflection view, with
/// the material the water layer gives it (<c>shaders/water/skirt.gdshader</c>: black, no depth writes, in Godot's
/// transparent pass at a priority after the map's passes and before the water's, as the original draws it after the
/// terrain, the streets and the objects' first pass and before the water).
/// </para>
/// </summary>
public sealed partial class BorderSkirt : MeshInstance3D
{
    /// <summary>
    /// The skirt's render priority: after every map pass but the water (<see cref="WaterLayer"/>, 10), before it.
    /// </summary>
    public const int Priority = 9;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases; the skirt is always built from a map.
    /// </summary>
    public BorderSkirt() { }

    /// <summary>
    /// The edge height the skirt was built with.
    /// </summary>
    public float EdgeHeight { get; private set; }

    /// <summary>
    /// The skirt of a map, drawn with a material.
    /// </summary>
    public static BorderSkirt Build(MapData map, Material material)
    {
        var g = map.Geometry;
        float h = WaterMesher.MinEdgeHeight(g), sea = g.WaterY;
        var pos = new List<Vector3>();
        // EmitWaterQuad S 006a6a40's two triangles 0-3-1 and 3-0-2; Godot's z is the original's negated
        void Quad(BorderSegment q, (float H0, float H1, float H2, float H3) y)
        {
            var (c0, c1, c2, c3) = WaterMesher.QuadCorners(g, q.MinX, q.MinZ, q.MaxX, q.MaxZ);
            Vector3 p0 = new(c0.X, y.H0, -c0.Z), p1 = new(c1.X, y.H1, -c1.Z), p2 = new(c2.X, y.H2, -c2.Z), p3 = new(c3.X, y.H3, -c3.Z);
            pos.Add(p0); pos.Add(p3); pos.Add(p1);
            pos.Add(p3); pos.Add(p0); pos.Add(p2);
        }
        var segments = WaterMesher.BorderSegments(g);
        // the first pass: sloped from the edge height down to the water level less one
        foreach (var q in segments) Quad(q, WaterMesher.SkirtHeights(q.Flags, h, sea));
        // the second pass: flat at the water level
        foreach (var q in segments) Quad(q, (sea, sea, sea, sea));
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return new BorderSkirt
        {
            Name = "BorderSkirt", Mesh = mesh, Layers = RenderLayers.Border, CastShadow = ShadowCastingSetting.Off, EdgeHeight = h,
        };
    }
}
