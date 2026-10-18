using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The original's approximate ray-to-ground hit, in the original's axes (x, y, z = Godot's x, y, −z): what the minimap's
/// view frame (<c>MiniMap::DrawCameraFrustum</c> S 005f2a50) and the environment's focus point
/// (<c>Camera_GetGroundFocusPoint</c> S 0068ce50) cast their rays with.
/// </summary>
public static class GroundRay
{
    /// <summary>
    /// <c>Terrain_RayHitGroundApprox</c> S 0068a610 [known]: a ray going up (<c>dir.y &gt; 0</c>) misses (−1, and
    /// <paramref name="point"/> is left as it is). Otherwise the ray is cut with the plane <c>y = 0</c>
    /// (<c>t = −origin.y / dir.y</c> as a float), the terrain vertex nearest to that point is found
    /// (<see cref="NearestVertex"/>) and the point takes its height (0 when there is none); <paramref name="point"/> gets the
    /// point and the result is its distance from the origin.
    /// </summary>
    public static float HitApprox(MapGeometry g, Vector3 origin, Vector3 dir, ref Vector3 point)
    {
        if (0f < dir.Y) return -1f;
        float t = -origin.Y / dir.Y;
        var p = new Vector3(origin.X + dir.X * t, origin.Y + dir.Y * t, origin.Z + dir.Z * t);
        float y = NearestVertex(g, p) is { } v ? g.Map.HeightAt(v.X, v.Y) * g.HeightScale : 0f;
        point = new Vector3(p.X, y, p.Z);
        float dx = p.X - origin.X, dy = y - origin.Y, dz = p.Z - origin.Z;
        return (float)Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
    }

    /// <summary>
    /// <c>TerrainGrid::FindNearestVertex</c> S 00687570 [known]: the row and column nearest to the point (rounded with the
    /// x87's round-to-even, <c>round(2f − 0.5) &gt;&gt; 1</c>), then of the 3 × 3 vertices around them inside the map the one
    /// with the smallest 3D squared distance (strictly smaller wins, so the first in row-then-column order keeps a tie);
    /// null when none lies inside.
    /// </summary>
    public static (int X, int Y)? NearestVertex(MapGeometry g, Vector3 p)
    {
        float invX = 1f / g.StepX, invZ = 1f / g.StepZ;
        float fz = (p.Z - g.OriginZ) * invZ + 0.5f;
        int row = Round(fz + fz - 0.5f) >> 1;
        float fx = p.X - g.OriginX;
        if ((row & 1) == 0)
        {
            fx = fx * invX + 0.5f;
            fx += fx;
        }
        else
        {
            fx = invX * (fx - g.StepX * 0.5f) + 0.5f;
            fx += fx;
        }
        int column = Round(fx - 0.5f) >> 1;
        (int X, int Y)? best = null;
        float bestDistSq = float.MaxValue;
        for (int dy = -1; dy < 2; dy++)
        {
            int vy = row + dy;
            for (int dx = -1; dx < 2; dx++)
            {
                int vx = column + dx;
                if (vx < 0 || vy < 0 || vx >= g.Map.VertexWidth || vy >= g.Map.VertexHeight) continue;
                float wx = vx * g.StepX + g.OriginX;
                if ((vy & 1) != 0) wx = g.StepX * 0.5f + wx;
                float hy = g.Map.HeightAt(vx, vy) * g.HeightScale - p.Y;
                float hz = (vy * g.StepZ + g.OriginZ) - p.Z;
                float d = hz * hz + hy * hy + (wx - p.X) * (wx - p.X);
                if (d < bestDistSq)
                {
                    best = (vx, vy);
                    bestDistSq = d;
                }
            }
        }
        return best;
    }

    static int Round(float v) => (int)Math.Round(v, MidpointRounding.ToEven);
}
