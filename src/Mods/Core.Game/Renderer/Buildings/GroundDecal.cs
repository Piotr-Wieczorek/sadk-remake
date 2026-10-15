using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A building's ground decal as triangles in world space (Godot's axes): positions, texture coordinates and normals,
/// three per triangle, each triangle facing up in Godot's front-face order.
/// </summary>
public sealed record DecalGeometry(Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals)
{
    public int TriangleCount => Positions.Length / 3;
}

/// <summary>
/// The ground under a decal: the drawn terrain triangles over a rectangle, the ground's height and its normal at a
/// point, and how often each terrain triangle is split where the drawn surface is curved (1 = the triangles are flat,
/// as the original's and the refined look's lowest terrain detail draw them; the height is then the triangle's plane).
/// </summary>
public sealed record DecalGround(
    Func<float, float, float, float, IEnumerable<(Vector3 A, Vector3 B, Vector3 C)>> Triangles,
    Func<float, float, float> Height,
    Func<float, float, Vector3> Normal,
    int Subdivision);

/// <summary>
/// <c>GroundDecalMesh::Build</c> S 006da2a0 (sadk-resurrected docs/sim/rendering.md §3.9 "Ground decal"), without Godot's
/// scene: the type's <c>GROUND</c> mesh, already transformed by the building's world matrix, is clipped against every
/// terrain triangle under its bounds and laid on them, each vertex at the terrain height + 0.01. Where the drawn terrain
/// is curved (the refined look's finer terrain details) each clipped piece is split as often as the terrain triangles are,
/// so the decal follows the same surface. The normal is the ground's at each vertex [inferred: the original's decal
/// vertex normal is not documented], so the decal is lit like the ground it lies on. Pure geometry, safe on a worker
/// thread when the functions are.
/// </summary>
public static class GroundDecal
{
    /// <summary>
    /// The height above the ground every decal vertex is laid at (S 006da2a0).
    /// </summary>
    public const float Lift = 0.01f;

    /// <summary>
    /// Lays a decal on the ground. <paramref name="triangles"/> holds the decal's world positions, three per triangle,
    /// <paramref name="uvs"/> their texture coordinates.
    /// </summary>
    public static DecalGeometry Build(IReadOnlyList<Vector3> triangles, IReadOnlyList<Vector2> uvs, DecalGround ground)
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        var nrm = new List<Vector3>();
        int k = Math.Max(1, ground.Subdivision);
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            Vector3 a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            Vector2 ua = uvs[t], ub = uvs[t + 1], uc = uvs[t + 2];
            Vector2 a2 = new(a.X, a.Z), b2 = new(b.X, b.Z), c2 = new(c.X, c.Z);
            float x0 = MathF.Min(a.X, MathF.Min(b.X, c.X)), x1 = MathF.Max(a.X, MathF.Max(b.X, c.X));
            float z0 = MathF.Min(a.Z, MathF.Min(b.Z, c.Z)), z1 = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            foreach (var (ta, tb, tc) in ground.Triangles(x0, z0, x1, z1))
            {
                var poly = Clip(new List<Vector2> { a2, b2, c2 }, ta, tb, tc);
                if (poly.Count < 3) continue;
                for (int p = 1; p + 1 < poly.Count; p++)
                    foreach (var (q0, q1, q2) in Split(poly[0], poly[p], poly[p + 1], k))
                    {
                        int first = pos.Count;
                        foreach (var q in new[] { q0, q1, q2 })
                        {
                            float y = k == 1 ? PlaneY(ta, tb, tc, q) : ground.Height(q.X, q.Y);
                            pos.Add(new Vector3(q.X, y + Lift, q.Y));
                            uv.Add(Interpolate(a2, b2, c2, q, ua, ub, uc));
                            nrm.Add(ground.Normal(q.X, q.Y));
                        }
                        // facing up in Godot's clockwise front-face order
                        if ((pos[first + 1] - pos[first]).Cross(pos[first + 2] - pos[first]).Y > 0)
                        {
                            (pos[first + 1], pos[first + 2]) = (pos[first + 2], pos[first + 1]);
                            (uv[first + 1], uv[first + 2]) = (uv[first + 2], uv[first + 1]);
                            (nrm[first + 1], nrm[first + 2]) = (nrm[first + 2], nrm[first + 1]);
                        }
                    }
            }
        }
        return new DecalGeometry(pos.ToArray(), uv.ToArray(), nrm.ToArray());
    }

    /// <summary>
    /// Sutherland–Hodgman: a polygon in (x, z) clipped to the three half planes of a triangle (whose y is ignored).
    /// </summary>
    public static List<Vector2> Clip(List<Vector2> poly, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector2 A = new(a.X, a.Z), B = new(b.X, b.Z), C = new(c.X, c.Z);
        float area = Cross(B - A, C - A);
        if (MathF.Abs(area) < 1e-12f) return new List<Vector2>();
        float sign = MathF.Sign(area);
        foreach (var (p, q) in new[] { (A, B), (B, C), (C, A) })
        {
            if (poly.Count == 0) break;
            var output = new List<Vector2>(poly.Count + 2);
            float Side(Vector2 v) => Cross(q - p, v - p) * sign;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 cur = poly[i], prev = poly[(i + poly.Count - 1) % poly.Count];
                float sc = Side(cur), sp = Side(prev);
                if (sc >= 0)
                {
                    if (sp < 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
                    output.Add(cur);
                }
                else if (sp >= 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
            }
            poly = output;
        }
        return poly;
    }

    // a triangle split into k × k by its barycentric grid
    static IEnumerable<(Vector2, Vector2, Vector2)> Split(Vector2 a, Vector2 b, Vector2 c, int k)
    {
        if (k == 1)
        {
            yield return (a, b, c);
            yield break;
        }
        Vector2 P(int i, int j) => a + (b - a) * ((float)i / k) + (c - a) * ((float)j / k);
        for (int j = 0; j < k; j++)
            for (int i = 0; i + j < k; i++)
            {
                yield return (P(i, j), P(i + 1, j), P(i, j + 1));
                if (i + j + 1 < k) yield return (P(i + 1, j), P(i + 1, j + 1), P(i, j + 1));
            }
    }

    static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;

    static float PlaneY(Vector3 a, Vector3 b, Vector3 c, Vector2 q)
    {
        var w = Weights(new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z), q);
        return w.X * a.Y + w.Y * b.Y + w.Z * c.Y;
    }

    static Vector3 Weights(Vector2 a, Vector2 b, Vector2 c, Vector2 q)
    {
        float d = Cross(b - a, c - a);
        if (MathF.Abs(d) < 1e-12f) return new Vector3(1, 0, 0);
        float wb = Cross(q - a, c - a) / d, wc = Cross(b - a, q - a) / d;
        return new Vector3(1 - wb - wc, wb, wc);
    }

    static Vector2 Interpolate(Vector2 a, Vector2 b, Vector2 c, Vector2 q, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        var w = Weights(a, b, c, q);
        return ua * w.X + ub * w.Y + uc * w.Z;
    }
}
