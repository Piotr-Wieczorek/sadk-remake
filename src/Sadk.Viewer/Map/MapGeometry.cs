using Godot;
using Sadk.Formats.Map;

namespace Sadk.Viewer.Map;

/// Grid to world positions (rendering.md §2.1). The original's world is left-handed with Y up:
/// `x = vx * stepX + originX (+ stepX / 2 on odd vy)`, `y = height * heightScale`, `z = vy * stepZ + originZ`,
/// centred on the origin. Godot gets the same point with z negated; "D3D z" below is the original's z.
public sealed class MapGeometry
{
    public readonly S2mMap Map;
    public readonly float StepX, HeightScale, StepZ, OriginX, OriginZ;
    /// The renderer's water plane: the constant seaLevel -100 (S 00881448), not the map's minHeight (§2.1).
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

    /// Terrain height at a Godot (x, z), bilinear on the shifted vertex rows.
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

    /// The cell whose sample vertex is nearest to a Godot (x, z); null outside the map.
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

    static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
