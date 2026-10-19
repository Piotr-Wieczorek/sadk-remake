using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// One terrain triangle as the original's <c>CLandscape::CollectTrianglesInBounds</c> S 0068a760 hands it to the decal
/// clipper, in Godot's axes: its three vertex positions and the vertices' normals unpacked from the terrain grid's bytes
/// (<see cref="TerrainGrid.PackedNormal"/>), in the original's vertex order.
/// </summary>
public readonly record struct DecalTerrainTriangle(Vector3 A, Vector3 B, Vector3 C, Vector3 NA, Vector3 NB, Vector3 NC);

/// <summary>
/// The original's terrain grid queries (<c>ai::map::TerrainGrid</c>, the global <c>g_TerrainGrid</c> S 00881440;
/// sadk-resurrected docs/sim/rendering.md §2.1), computed as the original computes them: in its axes (x, y, z = Godot's x,
/// y, −z) and in single precision, every x87 operation rounded to a float (the program runs the FPU at 24-bit precision,
/// <c>Fpu_SetDefaultControlWord</c> S 0057b9b0, app-shell.md §3.3), which C# <c>float</c> arithmetic reproduces. The
/// heights are the map's current ones (<see cref="MapGeometry.Map"/>). Presentation only; safe on a worker thread while the
/// heights do not change.
/// </summary>
public static class TerrainGrid
{
    // g_TerrainTriFanOffsets_EvenRow S 00881478 and _OddRow S 008814b0 [known, data]: the six triangles around a vertex as
    // seven neighbour offsets (x, y), triangle k = (centre, entry k, entry k + 1)
    static readonly (int X, int Y)[] EvenFan = { (1, 0), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1), (1, 0) };
    static readonly (int X, int Y)[] OddFan = { (1, 0), (1, -1), (0, -1), (-1, 0), (0, 1), (1, 1), (1, 0) };

    /// <summary>
    /// <c>TerrainGrid::VertexToWorldPos</c> S 00687500 [known]: a vertex's position in the original's axes,
    /// <c>x = vx · stepX + originX</c> (an odd row adds <c>stepX · 0.5</c> after that), <c>y = height · heightScale</c>,
    /// <c>z = vy · stepZ + originZ</c>.
    /// </summary>
    public static Vector3 VertexPosition(MapGeometry g, int vx, int vy)
    {
        float x = vx * g.StepX + g.OriginX;
        float y = g.Map.HeightAt(vx, vy) * g.HeightScale;
        float z = vy * g.StepZ + g.OriginZ;
        if ((vy & 1) != 0) x = g.StepX * 0.5f + x;
        return new Vector3(x, y, z);
    }

    /// <summary>
    /// A vertex's normal as the decal clipper sees it, in Godot's axes [known]: <c>TerrainGrid::ComputeNormalsInRect</c>
    /// S 00687810 (central differences: <c>dX = h(vx + 1, vy) − h(vx − 1, vy)</c> along the row, <c>dZ = h(vx, vy + 1) −
    /// h(vx, vy − 1)</c> at the same column index in the rows above and below, each neighbour clamped to the vertex itself at
    /// the map's border while the divisors stay <c>2 · stepX</c> and <c>2 · stepZ</c>; the normal <c>(0·dZ − dX·2stepZ,
    /// 2stepX·2stepZ − 0, 0·dX − 2stepX·dZ)</c> times <c>1 / √((x² + y²) + z²)</c>), packed to bytes by
    /// <c>TerrainGrid::PackNormalToBytes</c> S 00687090 (<c>(n + 1) · 127.5</c> truncated, the low byte), copied into the terrain
    /// mesh's vertices (S 006c0410) and unpacked by <c>CLandscape::CollectTrianglesInBounds</c> S 0068a760 as
    /// <c>b · 0.0078431367874145508 − 1</c> (the double constant S 007f94b8; not normalised again).
    /// </summary>
    public static Vector3 PackedNormal(MapGeometry g, int vx, int vy)
    {
        int w = g.Map.VertexWidth, h = g.Map.VertexHeight;
        float hs = g.HeightScale;
        int xr = w - 1 <= vx ? vx : vx + 1, xl = vx < 1 ? vx : vx - 1;
        float sx2 = g.StepX * 2f;
        float dX = g.Map.HeightAt(xr, vy) * hs - g.Map.HeightAt(xl, vy) * hs;
        int yd = h - 1 <= vy ? vy : vy + 1, yu = vy < 1 ? vy : vy - 1;
        float dZ = g.Map.HeightAt(vx, yd) * hs - hs * g.Map.HeightAt(vx, yu);
        float sz2 = g.StepZ * 2f;
        float nx = dZ * 0f - dX * sz2;
        float ny = sx2 * sz2 - 0f;
        float nz = dX * 0f - sx2 * dZ;
        float inv = 1f / MathF.Sqrt((ny * ny + nx * nx) + nz * nz);
        nx = inv * nx;
        ny = ny * inv;
        nz = nz * inv;
        // the original's z is Godot's negated
        return new Vector3(Unpack(Pack(nx)), Unpack(Pack(ny)), -Unpack(Pack(nz)));
    }

    // PackNormalToBytes S 00687090: FADD 1, FMUL double 127.5, FISTP with truncation, the low byte
    static byte Pack(float n) => unchecked((byte)(int)((n + 1f) * 127.5f));

    // CollectTrianglesInBounds S 0068a760: FILD byte, FMUL double 0.0078431367874145508 (exact in double, rounded once), FSUB 1
    static float Unpack(byte b) => (float)(b * 0.0078431367874145508) - 1f;

    /// <summary>
    /// <c>TerrainGrid::FindTriangleAt</c> S 00687a70 [known]: the vertex nearest to the point in 3D
    /// (<see cref="GroundRay.NearestVertex"/>, so the point's height takes part), then the first of its six fan triangles
    /// (<c>S 00881478</c> / <c>S 008814b0</c> by the row's parity) with both of its other vertices in the map whose wedge holds
    /// the point: <c>p'x·a'z − p'z·a'x ≥ 0</c> and <c>p'x·b'z − p'z·b'x ≤ 0</c> relative to the centre. Only the wedge is tested,
    /// not the far edge, so a point outside the fan gets the wedge's triangle. Null when no vertex is near (outside the map) or
    /// no wedge holds it. <paramref name="p"/> is in the original's axes; the triangle is (centre, entry k, entry k + 1).
    /// </summary>
    public static ((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)? FindTriangleAt(MapGeometry g, Vector3 p)
    {
        if (GroundRay.NearestVertex(g, p) is not { } c) return null;
        var cw = VertexPosition(g, c.X, c.Y);
        float px = p.X - cw.X, pz = p.Z - cw.Z;
        var fan = (c.Y & 1) == 0 ? EvenFan : OddFan;
        int w = g.Map.VertexWidth, h = g.Map.VertexHeight;
        for (int k = 0; k < 6; k++)
        {
            (int X, int Y) a = (c.X + fan[k].X, c.Y + fan[k].Y), b = (c.X + fan[k + 1].X, c.Y + fan[k + 1].Y);
            if (a.X < 0 || a.Y < 0 || a.X >= w || a.Y >= h || b.X < 0 || b.Y < 0 || b.X >= w || b.Y >= h) continue;
            var aw = VertexPosition(g, a.X, a.Y);
            var bw = VertexPosition(g, b.X, b.Y);
            float ax = aw.X - cw.X, az = aw.Z - cw.Z, bx = bw.X - cw.X, bz = bw.Z - cw.Z;
            float c1 = az * px - pz * ax;
            if (!(c1 >= 0f)) continue;
            float c2 = px * bz - pz * bx;
            if (!(c2 <= 0f)) continue;
            return (c, a, b);
        }
        return null;
    }

    /// <summary>
    /// <c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60 [known] for a Godot point: the height of the plane of the triangle
    /// <see cref="FindTriangleAt"/> gives at the point's x, z, <c>y = −(((z·nz + x·nx) − d) / ny)</c> with the plane's unit
    /// normal <c>(p1 − p0) × (p2 − p0)</c> (<c>Math_Vec3_Normalize</c> S 004d8bb0) and <c>d = (p0y·ny + p0x·nx) + p0z·nz</c>;
    /// null where the query finds no triangle (the original then leaves the point as it is).
    /// </summary>
    public static float? SampleHeight(MapGeometry g, Vector3 godot)
    {
        var p = new Vector3(godot.X, godot.Y, -godot.Z);
        if (FindTriangleAt(g, p) is not { } t) return null;
        var p0 = VertexPosition(g, t.A.X, t.A.Y);
        var p1 = VertexPosition(g, t.B.X, t.B.Y);
        var p2 = VertexPosition(g, t.C.X, t.C.Y);
        float e1x = p1.X - p0.X, e1y = p1.Y - p0.Y, e1z = p1.Z - p0.Z;
        float e2x = p2.X - p0.X, e2y = p2.Y - p0.Y, e2z = p2.Z - p0.Z;
        var n = Normalize(e1y * e2z - e1z * e2y, e1z * e2x - e1x * e2z, e1x * e2y - e1y * e2x);
        float dot = (p0.Y * n.Y + p0.X * n.X) + p0.Z * n.Z;
        return -(((p.Z * n.Z + p.X * n.X) + -dot) / n.Y);
    }

    /// <summary>
    /// <c>Math_Vec3_Normalize</c> S 004d8bb0 [known]: times <c>1 / √((x² + y²) + z²)</c>, each step a float (no zero test).
    /// </summary>
    public static Vector3 Normalize(float x, float y, float z)
    {
        float inv = 1f / MathF.Sqrt((y * y + x * x) + z * z);
        return new Vector3(x * inv, inv * y, inv * z);
    }

    /// <summary>
    /// The terrain triangles under a Godot box with their vertex normals, as the decal clipper gets them
    /// (<c>CLandscape::CollectTrianglesInBounds</c> S 0068a760 with the step 1 that <c>HouseDecal::ctor</c> S 006da650 passes)
    /// [known]: <c>TerrainMesh::CollectTrianglesInAabb</c> S 006c08a0 takes the vertices nearest (in 3D) to the box's two
    /// corners, widens the range by step + 1 on every side, clamps it (below to 0, above to the last vertex), and walks the
    /// rows from the first to the last and the columns from the first up to, not including, the last; each quad gives its two
    /// triangles in the row parity's order (even rows (x, y), (x+1, y), (x, y+1) and (x+1, y), (x+1, y+1), (x, y+1); odd rows
    /// (x, y), (x+1, y+1), (x, y+1) and (x, y), (x+1, y), (x+1, y+1)), each kept when its x, z box touches the query box
    /// (<c>TerrainMesh::AppendTriangleIfOverlapsXZ</c> S 006c0600, both bounds inclusive).
    /// </summary>
    public static List<DecalTerrainTriangle> CollectTriangles(MapGeometry g, Aabb box)
    {
        var list = new List<DecalTerrainTriangle>();
        // the box in the original's axes
        var lo = new Vector3(box.Position.X, box.Position.Y, -box.End.Z);
        var hi = new Vector3(box.End.X, box.End.Y, -box.Position.Z);
        (int X, int Y) min = GroundRay.NearestVertex(g, lo) ?? (-1, -1), max = GroundRay.NearestVertex(g, hi) ?? (-1, -1);
        int w = g.Map.VertexWidth, h = g.Map.VertexHeight;
        const int step = 1;
        int x0 = Math.Max(0, min.X - 1 - step), y0 = Math.Max(0, min.Y - 1 - step);
        int x1 = Math.Min(w - 1, max.X + 1 + step), y1 = Math.Min(h - 1, max.Y + 1 + step);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x < x1; x++)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                // [TODO] S 006c08a0: on the grid's last row the original reads the row below past the vertex array; skipped
                if (y + step >= h) continue;
                if ((y & 1) == 0)
                {
                    Append(g, list, lo, hi, (x, y), (x + step, y), (x, y + step));
                    Append(g, list, lo, hi, (x + step, y), (x + step, y + step), (x, y + step));
                }
                else
                {
                    Append(g, list, lo, hi, (x, y), (x + step, y + step), (x, y + step));
                    Append(g, list, lo, hi, (x, y), (x + step, y), (x + step, y + step));
                }
            }
        return list;
    }

    static void Append(MapGeometry g, List<DecalTerrainTriangle> list, Vector3 lo, Vector3 hi,
        (int X, int Y) a, (int X, int Y) b, (int X, int Y) c)
    {
        var pa = VertexPosition(g, a.X, a.Y);
        var pb = VertexPosition(g, b.X, b.Y);
        var pc = VertexPosition(g, c.X, c.Y);
        float minX = MathF.Min(pa.X, MathF.Min(pb.X, pc.X)), maxX = MathF.Max(pa.X, MathF.Max(pb.X, pc.X));
        float minZ = MathF.Min(pa.Z, MathF.Min(pb.Z, pc.Z)), maxZ = MathF.Max(pa.Z, MathF.Max(pb.Z, pc.Z));
        if (!(lo.X <= maxX && minX <= hi.X && lo.Z <= maxZ && minZ <= hi.Z)) return;
        static Vector3 Godot(Vector3 v) => new(v.X, v.Y, -v.Z);
        list.Add(new DecalTerrainTriangle(Godot(pa), Godot(pb), Godot(pc),
            PackedNormal(g, a.X, a.Y), PackedNormal(g, b.X, b.Y), PackedNormal(g, c.X, c.Y)));
    }
}
