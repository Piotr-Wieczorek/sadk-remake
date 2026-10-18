using Godot;
using Sadk.Formats.Map;

namespace Sadk.Viewer.Map;

/// <summary>
/// Grid to world positions (rendering.md §2.1). The original's world is left-handed with Y up:
/// <c>x = vx * stepX + originX (+ stepX / 2 on odd vy)</c>, <c>y = height * heightScale</c>, <c>z = vy * stepZ + originZ</c>,
/// centred on the origin. Godot gets the same point with z negated; "D3D z" below is the original's z.
/// </summary>
public sealed class MapGeometry
{
    public readonly S2mMap Map;
    public readonly float StepX, HeightScale, StepZ, OriginX, OriginZ;
    /// <summary>
    /// The renderer's water plane: the constant seaLevel -100 (S 00881448), not the map's minHeight (§2.1).
    /// </summary>
    public readonly int SeaLevel = -100, DeepWaterLevel = -3000;
    public float WaterY => SeaLevel * HeightScale;

    public MapGeometry(S2mMap map, (float X, float Height, float Z) scaling)
    {
        Map = map;
        (StepX, HeightScale, StepZ) = scaling;
        OriginX = -(map.VertexWidth - 1) * StepX / 2;
        OriginZ = -(map.VertexHeight - 1) * StepZ / 2;
    }

    public float D3DX(int vx, int vy) => vx * StepX + OriginX + ((vy & 1) != 0 ? StepX / 2 : 0);
    public float D3DZ(int vy) => vy * StepZ + OriginZ;

    public Vector3 Vertex(int vx, int vy) => new(D3DX(vx, vy), Map.HeightAt(vx, vy) * HeightScale, -D3DZ(vy));
    public Vector3 CellCenter(Cell c) { var (vx, vy) = S2mMap.CellVertex(c.X, c.Y); return Vertex(vx, vy); }

    /// <summary>
    /// The terrain's triangles that overlap a Godot x, z rectangle, as Godot positions. The vertex grid with its odd
    /// rows shifted by half a step is a triangular lattice, so its triangulation is unique: between rows r and r + 1
    /// an "up" and a "down" triangle per column (the small triangles TerrainBuilder draws).
    /// </summary>
    public IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> TerrainTriangles(float x0, float z0, float x1, float z1)
    {
        // rows from the original's z (Godot z negated), columns from x with the half-step shift
        float d0 = -Math.Max(z0, z1), d1 = -Math.Min(z0, z1);
        int r0 = Math.Clamp((int)MathF.Floor((d0 - OriginZ) / StepZ) - 1, 0, Map.VertexHeight - 2);
        int r1 = Math.Clamp((int)MathF.Floor((d1 - OriginZ) / StepZ) + 1, 0, Map.VertexHeight - 2);
        int c0 = Math.Clamp((int)MathF.Floor((Math.Min(x0, x1) - OriginX) / StepX) - 2, 0, Map.VertexWidth - 2);
        int c1 = Math.Clamp((int)MathF.Floor((Math.Max(x0, x1) - OriginX) / StepX) + 2, 0, Map.VertexWidth - 2);
        for (int r = r0; r <= r1; r++)
            for (int i = c0; i <= c1; i++)
            {
                if ((r & 1) == 0)
                {
                    // row r + 1 is shifted right: its vertex i lies between i and i + 1 of row r
                    yield return (Vertex(i, r), Vertex(i + 1, r), Vertex(i, r + 1));
                    yield return (Vertex(i + 1, r), Vertex(i + 1, r + 1), Vertex(i, r + 1));
                }
                else
                {
                    // row r is shifted right: vertex i + 1 of row r + 1 lies between i and i + 1 of row r
                    yield return (Vertex(i, r), Vertex(i + 1, r), Vertex(i + 1, r + 1));
                    yield return (Vertex(i, r), Vertex(i + 1, r + 1), Vertex(i, r + 1));
                }
            }
    }

    /// <summary>
    /// Terrain height at a Godot (x, z), bilinear on the shifted vertex rows.
    /// </summary>
    public float HeightAt(float x, float z)
    {
        float fy = (-z - OriginZ) / StepZ;
        int r0 = Math.Clamp((int)MathF.Floor(fy), 0, Map.VertexHeight - 1), r1 = Math.Min(r0 + 1, Map.VertexHeight - 1);
        float t = Math.Clamp(fy - r0, 0, 1);
        return Lerp(RowHeight(r0, x), RowHeight(r1, x), t) * HeightScale;
    }

    float RowHeight(int vy, float x)
    {
        float fx = (x - OriginX - ((vy & 1) != 0 ? StepX / 2 : 0)) / StepX;
        int c0 = Math.Clamp((int)MathF.Floor(fx), 0, Map.VertexWidth - 1), c1 = Math.Min(c0 + 1, Map.VertexWidth - 1);
        float t = Math.Clamp(fx - c0, 0, 1);
        return Lerp(Map.HeightAt(c0, vy), Map.HeightAt(c1, vy), t);
    }

    /// <summary>
    /// The cell whose sample vertex is nearest to a Godot (x, z); null outside the map.
    /// </summary>
    public Cell? CellAt(float x, float z)
    {
        float d3dz = -z;
        int cy = (int)MathF.Round((d3dz - OriginZ) / (4 * StepZ));
        Cell? best = null; float bestD = float.MaxValue;
        for (int y = cy - 1; y <= cy + 1; y++)
        {
            if (y < 0 || y >= Map.Height) continue;
            int cx = (int)MathF.Round((x - OriginX - 2 * StepX * (y & 1)) / (4 * StepX));
            for (int xx = cx - 1; xx <= cx + 1; xx++)
            {
                if (xx < 0 || xx >= Map.Width) continue;
                var p = CellCenter(new Cell(xx, y));
                float d = (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);
                if (d < bestD) { bestD = d; best = new Cell(xx, y); }
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Camera_GetGroundFocusPoint</c> S 0068ce50 in the original's frame (Godot z negated): the screen-centre ray
    /// (<c>Camera_BuildScreenCenterRay</c> S 0068cdc0: the eye and the normalised direction) meets the ground by
    /// <c>Terrain_RayHitGroundApprox</c> S 0068a610; when that returns t &lt; 0 or t &gt; 1000 (double 007d3e58) the point
    /// 1000 along the ray stands in. With <c>d</c> the horizontal distance eye–point (<c>dy</c> is 0), the focus is
    /// <c>(60 hit + d eye) / (60 + d)</c> per x and z (60.0 at 007dc9c8), the sum times the float reciprocal.
    /// </summary>
    /// <param name="eye">the camera position, original frame</param>
    /// <param name="dir">the normalised screen-centre direction, original frame</param>
    public (float X, float Z) GroundFocus(Vector3 eye, Vector3 dir)
    {
        float t = RayHitGroundApprox(eye, dir, out var hit);
        if (t < 0f || t > 1000f) hit = new Vector3(eye.X + dir.X * 1000f, eye.Y + dir.Y * 1000f, eye.Z + dir.Z * 1000f);
        float o0 = hit.X * 60f, o1 = hit.Z * 60f;
        float dx = eye.X - hit.X, dz = eye.Z - hit.Z;
        float d2 = (float)((double)dx * dx + (double)dz * dz);
        float d = MathF.Sqrt(d2);
        float inv = 1f / (float)(d + 60.0);
        return ((float)((double)eye.X * d + o0) * inv, (float)((double)eye.Z * d + o1) * inv);
    }

    /// <summary>
    /// <c>Terrain_RayHitGroundApprox</c> S 0068a610: -1 for a ray that does not point down (<c>dir.y &gt; 0</c>); otherwise
    /// the hit with the plane y = 0, lifted to the height of the nearest terrain vertex
    /// (<c>TerrainGrid::FindNearestVertex</c> S 00687570, 3D distance over the 3 x 3 vertices around the rounded position;
    /// 0 when none lies on the map); returns the distance eye–hit.
    /// </summary>
    float RayHitGroundApprox(Vector3 o, Vector3 dir, out Vector3 hit)
    {
        hit = default;
        if (0f < dir.Y) return -1f;
        float k = -o.Y / dir.Y;
        var p = new Vector3(o.X + dir.X * k, o.Y + dir.Y * k, o.Z + dir.Z * k);
        float y = 0f;
        if (NearestVertex(p) is var (vx, vy)) y = Map.HeightAt(vx, vy) * HeightScale;
        hit = new Vector3(p.X, y, p.Z);
        float ex = hit.X - o.X, ey = hit.Y - o.Y, ez = hit.Z - o.Z;
        return MathF.Sqrt(ex * ex + ey * ey + ez * ez);
    }

    /// <summary>
    /// <c>TerrainGrid::FindNearestVertex</c> S 00687570 (original frame): row <c>round(2((z − originZ)/stepZ + 0.5) − 0.5) &gt;&gt; 1</c>,
    /// column likewise with the odd rows' half step, then the nearest (3D, squared, strict &lt;) of the 3 x 3 vertices around
    /// them that lie on the map; null when none does. Rounding is x87's (to nearest even).
    /// </summary>
    (int, int)? NearestVertex(Vector3 w)
    {
        float fz = (w.Z - OriginZ) * (1f / StepZ) + 0.5f;
        int row = (int)MathF.Round(fz + fz - 0.5f) >> 1;
        float fx = w.X - OriginX;
        fx = (row & 1) == 0 ? fx * (1f / StepX) + 0.5f : (1f / StepX) * (fx - StepX * 0.5f) + 0.5f;
        fx += fx;
        (int, int)? best = null;
        float bestD = float.MaxValue;
        for (int dy = -1; dy < 2; dy++)
            for (int dx = -1; dx < 2; dx++)
            {
                int vx = ((int)MathF.Round(fx - 0.5f) >> 1) + dx, vy = row + dy;
                if (vx < 0 || vy < 0 || vx >= Map.VertexWidth || vy >= Map.VertexHeight) continue;
                float x = vx * StepX + OriginX;
                if ((vy & 1) != 0) x = StepX * 0.5f + x;
                float hy = Map.HeightAt(vx, vy) * HeightScale - w.Y, hz = vy * StepZ + OriginZ - w.Z;
                float d = hz * hz + hy * hy + (x - w.X) * (x - w.X);
                if (d < bestD) { best = (vx, vy); bestD = d; }
            }
        return best;
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
