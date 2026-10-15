using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The map's border skirt (sadk-resurrected docs/sim/rendering.md §3.5, S 006a7fa0 [inferred]): for every 16-vertex
/// stretch of the terrain's edge a flat black ground reaching <see cref="WaterMesher.BorderReach"/> units beyond the
/// edge at the stretch's lowest height, with a wall down to it from the terrain's edge; risers close the steps between
/// stretches and corner squares close the corners. The water continues over it (<see cref="WaterLayer"/>). Drawn on
/// <see cref="RenderLayers.Border"/>, which the mirror view leaves out, like the original's reflection view, with the
/// material the water layer gives it (<c>shaders/water/skirt.gdshader</c>: black, or fading into the background colour
/// beyond the map's edge).
/// </summary>
public sealed partial class BorderSkirt : MeshInstance3D
{
    /// <summary>
    /// The pieces the wall's top is drawn in per fine-grid step, as many as the finest terrain detail splits an edge.
    /// </summary>
    const int WallSteps = 4;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases; the skirt is always built from a map.
    /// </summary>
    public BorderSkirt() { }

    /// <summary>
    /// The skirt of a map, drawn with a material.
    /// </summary>
    public static BorderSkirt Build(MapData map, Material material)
    {
        var g = map.Geometry;
        var m = g.Map;
        const float reach = WaterMesher.BorderReach;
        var pos = new List<Vector3>();
        var idx = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int k = pos.Count;
            pos.Add(a); pos.Add(b); pos.Add(c); pos.Add(d);
            idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3, k, k + 2, k + 1, k, k + 3, k + 2 });   // both sides
        }
        // a riser between two ground heights along the line from an edge point outward
        void Riser(Vector3 at, Vector3 outward, float h0, float h1)
        {
            if (MathF.Abs(h0 - h1) < 1e-4f) return;
            var a = new Vector3(at.X, h0, at.Z);
            var b = new Vector3(at.X, h1, at.Z);
            Quad(a, a + outward * reach, b + outward * reach, b);
        }
        // one side: per 16-vertex stretch the wall down to its lowest height and the ground from there outward; the
        // ground follows the edge's zigzag. Returns the end stretches' heights for the corners.
        (float First, float Last) Side(IList<(int vx, int vy)> edge, Vector3 outward)
        {
            float first = 0, prev = float.NaN;
            for (int i0 = 0; i0 + 1 < edge.Count; i0 += 16)
            {
                int i1 = Math.Min(i0 + 16, edge.Count - 1);
                float h = float.MaxValue;
                for (int i = i0; i <= i1; i++) h = MathF.Min(h, m.HeightAt(edge[i].vx, edge[i].vy) * g.HeightScale);
                for (int i = i0; i < i1; i++)
                {
                    var a = g.Vertex(edge[i].vx, edge[i].vy);
                    var b = g.Vertex(edge[i + 1].vx, edge[i + 1].vy);
                    var ah = new Vector3(a.X, h, a.Z);
                    var bh = new Vector3(b.X, h, b.Z);
                    // the wall's top follows the drawn terrain's edge (straight in the original's flat surface, curved in
                    // the smooth one: renderer.md §10.2)
                    for (int k = 0; k < WallSteps; k++)
                    {
                        var p = a.Lerp(b, (float)k / WallSteps);
                        var q = a.Lerp(b, (float)(k + 1) / WallSteps);
                        p.Y = g.HeightAt(p.X, p.Z);
                        q.Y = g.HeightAt(q.X, q.Z);
                        Quad(p, q, new Vector3(q.X, h, q.Z), new Vector3(p.X, h, p.Z));
                    }
                    Quad(ah, bh, bh + outward * reach, ah + outward * reach);
                }
                if (i0 == 0) first = h; else Riser(g.Vertex(edge[i0].vx, edge[i0].vy), outward, prev, h);
                prev = h;
            }
            return (first, prev);
        }
        // a corner square at the lower of the two neighbouring end stretches, with risers to both
        void Corner((int vx, int vy) cv, Vector3 outA, float hA, Vector3 outB, float hB)
        {
            var c = g.Vertex(cv.vx, cv.vy);
            float h = MathF.Min(hA, hB);
            var p = new Vector3(c.X, h, c.Z);
            Quad(p, p + outA * reach, p + (outA + outB) * reach, p + outB * reach);
            Riser(c, outA, hB, h);
            Riser(c, outB, hA, h);
        }
        // The terrain's boundary: the outermost cells' sample points, joined along the patch subdivision, so it zigzags at
        // cell scale on the west and east sides and ends at row 4(H − 1), short of the height grid's edge.
        int W = m.Width, H = m.Height;
        static (int, int) Along(int u0, int u1, int row0, int j)
        {
            float u = u0 + (u1 - u0) * j / 4f;
            int row = row0 + j;
            return ((int)MathF.Round(u - 0.5f * (row & 1)), row);
        }
        var left = new List<(int, int)>();
        var right = new List<(int, int)>();
        for (int y = 0; y + 1 < H; y++)
            for (int jj = y == 0 ? 0 : 1; jj <= 4; jj++)
            {
                left.Add(Along(2 * (y & 1), 2 * ((y + 1) & 1), 4 * y, jj));
                right.Add(Along(4 * (W - 1) + 2 * (y & 1), 4 * (W - 1) + 2 * ((y + 1) & 1), 4 * y, jj));
            }
        int lastRow = 4 * (H - 1), shiftLast = 2 * ((H - 1) & 1);
        var top = Enumerable.Range(0, 4 * (W - 1) + 1).Select(x => (x, 0)).ToList();
        var bottom = Enumerable.Range(shiftLast, 4 * (W - 1) + 1).Select(x => (x, lastRow)).ToList();
        Vector3 north = new(0, 0, 1), south = new(0, 0, -1), west = new(-1, 0, 0), east = new(1, 0, 0);
        var t = Side(top, north);
        var bo = Side(bottom, south);
        var l = Side(left, west);
        var r = Side(right, east);
        Corner(left[0], west, l.First, north, t.First);
        Corner(right[0], east, r.First, north, t.Last);
        Corner(left[^1], west, l.Last, south, bo.First);
        Corner(right[^1], east, r.Last, south, bo.Last);
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return new BorderSkirt
        {
            Name = "BorderSkirt", Mesh = mesh, Layers = RenderLayers.Border, CastShadow = ShadowCastingSetting.Off,
        };
    }
}
