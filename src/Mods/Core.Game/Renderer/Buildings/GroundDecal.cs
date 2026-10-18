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
/// One triangle of the original's clipping list (<c>TriangleListNode</c>: three positions, three normals, three texture
/// coordinates).
/// </summary>
public struct DecalTriangle
{
    public Vector3 P0, P1, P2;
    public Vector3 N0, N1, N2;
    public Vector2 U0, U1, U2;

    public Vector3 P(int i) => i == 0 ? P0 : i == 1 ? P1 : P2;
    public Vector3 N(int i) => i == 0 ? N0 : i == 1 ? N1 : N2;
    public Vector2 U(int i) => i == 0 ? U0 : i == 1 ? U1 : U2;

    public void Set(int i, Vector3 p, Vector3 n, Vector2 u)
    {
        if (i == 0) { P0 = p; N0 = n; U0 = u; }
        else if (i == 1) { P1 = p; N1 = n; U1 = u; }
        else { P2 = p; N2 = n; U2 = u; }
    }
}

/// <summary>
/// A plane <c>a·x + b·y + c·z + d</c> with a unit normal (<c>Plane::FromPoints</c> S 006eb9c0).
/// </summary>
public readonly record struct DecalPlane(Vector3 Normal, float D)
{
    /// <summary>
    /// <c>Plane::FromPoints</c> S 006eb9c0: the normalised <c>(p1 − p0) × (p2 − p0)</c>, <c>d = −n·p0</c>.
    /// </summary>
    public static DecalPlane FromPoints(Vector3 p0, Vector3 p1, Vector3 p2)
    {
        var n = (p1 - p0).Cross(p2 - p0);
        float l = n.Length();
        if (l > 0) n /= l;
        return new DecalPlane(n, -(p0.Z * n.Z + p0.X * n.X + p0.Y * n.Y));
    }

    /// <summary>
    /// <c>Plane::DotCoord</c> S 006eb4d0 (stored as a float).
    /// </summary>
    public float Distance(Vector3 p) => p.Z * Normal.Z + p.X * Normal.X + p.Y * Normal.Y + D;

    public DecalPlane Flipped => new(-Normal, -D);
}

/// <summary>
/// <c>GroundDecalMesh::Build</c> S 006da2a0 (sadk-resurrected docs/sim/rendering.md §3.9 "Ground decal"), without Godot's
/// scene [known]: the type's <c>GROUND</c> mesh, transformed by the building's world matrix (positions; normals by its upper
/// 3 × 3, not renormalised, <c>TriangleList::AddMeshTransformed</c> S 0076e530), is clipped against the three edge planes of
/// every terrain triangle under its bounds (<c>TriangleListNode::BuildEdgePlanes</c> S 006ed590,
/// <c>TriangleList::ClipByPlanes</c> S 006ed6e0, ported in <see cref="ClipByPlanes"/>), and every clipped vertex is laid at the
/// height of the terrain triangle under it (<c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60, called with no normal
/// out) + 0.01 (added as a double, stored as a float). A vertex keeps the mesh's normal, interpolated by the clip like
/// its position and texture coordinate; <c>house_decal.fx</c> lights with it. Presentation only.
/// <para>
/// The remake's own parts: where the drawn terrain is curved (the refined look's finer terrain details) each clipped piece is
/// split as often as the terrain triangles are and laid on the drawn surface, so the decal follows it; every triangle is
/// turned to face up in Godot's front-face order; the edge planes are oriented so that the terrain triangle's third vertex
/// lies in front (the original's index winding does the same: with its inside behind the planes no decal would show), since
/// Godot's mirrored z turns every plane's sign. The edge planes use the ground's normal at the terrain vertices (the
/// original: the terrain mesh's packed vertex normals, <c>CLandscape::CollectTrianglesInBounds</c> S 0068a760). The original
/// samples the height on the full-resolution grid's triangle under the point; the remake takes the triangle it clipped
/// against, which is the same triangle up to the clip's tolerance. A caller without mesh normals (the selection ring) gets the
/// ground's normal at each vertex. Pure geometry, safe on a worker thread when the functions are.
/// </para>
/// </summary>
public static class GroundDecal
{
    /// <summary>
    /// The height above the ground every decal vertex is laid at (S 006da2a0).
    /// </summary>
    public const float Lift = 0.01f;

    /// <summary>
    /// How far behind a plane a vertex may lie and still count as in front (<c>ClipByPlanes</c> S 006ed6e0: the float at
    /// S 007fcd00, negated; a vertex is behind when its distance is below <c>−1e-4</c> or not a number).
    /// </summary>
    public const float Tolerance = 1e-4f;

    /// <summary>
    /// Lays a decal on the ground. <paramref name="triangles"/> holds the decal's world positions, three per triangle,
    /// <paramref name="uvs"/> their texture coordinates and <paramref name="normals"/> (optional) the mesh's normals already
    /// turned by the world matrix's 3 × 3.
    /// </summary>
    public static DecalGeometry Build(IReadOnlyList<Vector3> triangles, IReadOnlyList<Vector2> uvs, DecalGround ground,
        IReadOnlyList<Vector3>? normals = null)
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        var nrm = new List<Vector3>();
        int k = Math.Max(1, ground.Subdivision);
        var list = new List<DecalTriangle>();
        var planes = new DecalPlane[3];
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            Vector3 a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            var source = new DecalTriangle
            {
                P0 = a, P1 = b, P2 = c,
                N0 = normals?[t] ?? Vector3.Zero, N1 = normals?[t + 1] ?? Vector3.Zero, N2 = normals?[t + 2] ?? Vector3.Zero,
                U0 = uvs[t], U1 = uvs[t + 1], U2 = uvs[t + 2],
            };
            float x0 = MathF.Min(a.X, MathF.Min(b.X, c.X)), x1 = MathF.Max(a.X, MathF.Max(b.X, c.X));
            float z0 = MathF.Min(a.Z, MathF.Min(b.Z, c.Z)), z1 = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            foreach (var (ta, tb, tc) in ground.Triangles(x0, z0, x1, z1))
            {
                EdgePlanes(ta, tb, tc, ground.Normal(ta.X, ta.Z), ground.Normal(tb.X, tb.Z), ground.Normal(tc.X, tc.Z), planes);
                list.Clear();
                list.Add(source);
                ClipByPlanes(list, planes);
                foreach (var q in list)
                    foreach (var piece in Split(q, k))
                    {
                        int first = pos.Count;
                        for (int i = 0; i < 3; i++)
                        {
                            var p = piece.P(i);
                            float y = k == 1 ? PlaneY(ta, tb, tc, new Vector2(p.X, p.Z)) : ground.Height(p.X, p.Z);
                            pos.Add(new Vector3(p.X, (float)((double)y + 0.01), p.Z));
                            uv.Add(piece.U(i));
                            nrm.Add(normals is null ? ground.Normal(p.X, p.Z) : piece.N(i));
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
    /// <c>TriangleListNode::BuildEdgePlanes</c> S 006ed590: for the edges (0, 1), (1, 2), (2, 0) (table S 007fd5a8) the plane
    /// through both edge vertices and <c>(vA + nA + vB + nB) × 0.5</c>, the edge's middle moved by the vertices' averaged
    /// normal (<c>Plane::FromPoints</c> S 006eb9c0). Each plane is turned so that the third vertex lies in front.
    /// </summary>
    public static void EdgePlanes(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, DecalPlane[] planes)
    {
        Span<Vector3> v = stackalloc Vector3[] { a, b, c };
        Span<Vector3> n = stackalloc Vector3[] { na, nb, nc };
        for (int e = 0; e < 3; e++)
        {
            int i = e, j = (e + 1) % 3, o = (e + 2) % 3;
            var third = (n[j] + v[j] + n[i] + v[i]) * 0.5f;
            var plane = DecalPlane.FromPoints(v[i], v[j], third);
            planes[e] = plane.Distance(v[o]) < 0 ? plane.Flipped : plane;
        }
    }

    /// <summary>
    /// <c>TriangleList::ClipByPlanes</c> S 006ed6e0 with <c>projectCulled = 0</c>, every branch: each triangle is tested
    /// against each plane in turn; a vertex is behind when its distance is below <c>−</c><see cref="Tolerance"/> (or not a
    /// number). No vertex in front: the triangle is removed. One in front (index <c>f</c>, behind <c>b0 &lt; b1</c> in index
    /// order): <c>b0</c> moves to <c>f + (b0 − f)·t0</c> and <c>b1</c> to <c>f + (b1 − f)·t1</c>, with
    /// <c>t = d(f) / (d(f) − d(b))</c>, positions, normals and texture coordinates alike; <c>t0</c> is clamped to 0..1, while
    /// <c>t1</c> becomes 0 below 0 and also above 1 (the original's quirk). Two in front (<c>f0 &lt; f1</c>, behind <c>b</c>): the
    /// clip points <c>c0</c> on <c>f0–b</c> (<c>t</c> clamped to 0..1) and <c>c1</c> on <c>f1–b</c> (0 below 0 and above 1); the
    /// triangle keeps <c>f0</c>, <c>f1</c> and puts <c>c0</c> in <c>b</c>'s slot, and a new triangle (slots <c>f0, f1, b</c> =
    /// <c>f1, c1, c0</c>) is inserted after it, to be clipped against every plane from the first. The interpolations run in
    /// floats; <c>t</c> is divided in double and stored as a float (x87, the remake's double).
    /// </summary>
    public static void ClipByPlanes(List<DecalTriangle> list, IReadOnlyList<DecalPlane> planes)
    {
        Span<float> dist = stackalloc float[3];
        Span<int> front = stackalloc int[3], behind = stackalloc int[3];
        int index = 0;
        while (index < list.Count)
        {
            var tri = list[index];
            bool removed = false;
            for (int pi = 0; pi < planes.Count; pi++)
            {
                var plane = planes[pi];
                int nf = 0, nb = 0;
                for (int v = 0; v < 3; v++)
                {
                    float d = plane.Distance(tri.P(v));
                    dist[v] = d;
                    if (d >= -Tolerance) front[nf++] = v;
                    else behind[nb++] = v;
                }
                if (nf == 0)
                {
                    list.RemoveAt(index);
                    removed = true;
                    break;
                }
                if (nb == 0) continue;
                if (nf == 1)
                {
                    int f = front[0], b0 = behind[0], b1 = behind[1];
                    float t0 = Clamp01(Ratio(dist[f], dist[b0]));
                    float t1 = ZeroOutside(Ratio(dist[f], dist[b1]));
                    var o = tri;
                    tri.Set(b0, Lerp(o.P(f), o.P(b0), t0), Lerp(o.N(f), o.N(b0), t0), Lerp(o.U(f), o.U(b0), t0));
                    tri.Set(b1, Lerp(o.P(f), o.P(b1), t1), Lerp(o.N(f), o.N(b1), t1), Lerp(o.U(f), o.U(b1), t1));
                }
                else
                {
                    int f0 = front[0], f1 = front[1], b = behind[0];
                    float t0 = Clamp01(Ratio(dist[f0], dist[b]));
                    float t1 = ZeroOutside(Ratio(dist[f1], dist[b]));
                    var o = tri;
                    Vector3 c0p = Lerp(o.P(f0), o.P(b), t0), c1p = Lerp(o.P(f1), o.P(b), t1);
                    Vector3 c0n = Lerp(o.N(f0), o.N(b), t0), c1n = Lerp(o.N(f1), o.N(b), t1);
                    Vector2 c0u = Lerp(o.U(f0), o.U(b), t0), c1u = Lerp(o.U(f1), o.U(b), t1);
                    tri.Set(b, c0p, c0n, c0u);
                    var added = new DecalTriangle();
                    added.Set(f0, o.P(f1), o.N(f1), o.U(f1));
                    added.Set(f1, c1p, c1n, c1u);
                    added.Set(b, c0p, c0n, c0u);
                    list.Insert(index + 1, added);
                }
            }
            if (removed) continue;
            list[index] = tri;
            index++;
        }
    }

    static float Ratio(float df, float db) => (float)(df / ((double)df - db));

    // t0: below 0 (or not a number) gives 0, above 1 gives 1
    static float Clamp01(float t) => !(t >= 0) ? 0 : t > 1 ? 1 : t;

    // t1: below 0 (or not a number) gives 0, and above 1 gives 0 too (S 006ed882: the quirk)
    static float ZeroOutside(float t) => !(t >= 0) ? 0 : t > 1 ? 0 : t;

    static Vector3 Lerp(Vector3 f, Vector3 b, float t) => new((b.X - f.X) * t + f.X, (b.Y - f.Y) * t + f.Y, (b.Z - f.Z) * t + f.Z);

    static Vector2 Lerp(Vector2 f, Vector2 b, float t) => new((b.X - f.X) * t + f.X, (b.Y - f.Y) * t + f.Y);

    // a clipped triangle split into k × k by its barycentric grid in (x, z) (the remake's finer terrain details)
    static IEnumerable<DecalTriangle> Split(DecalTriangle q, int k)
    {
        if (k == 1)
        {
            yield return q;
            yield break;
        }
        (Vector3, Vector3, Vector2) At(int i, int j)
        {
            float u = (float)i / k, w = (float)j / k;
            return (q.P0 + (q.P1 - q.P0) * u + (q.P2 - q.P0) * w, q.N0 + (q.N1 - q.N0) * u + (q.N2 - q.N0) * w,
                q.U0 + (q.U1 - q.U0) * u + (q.U2 - q.U0) * w);
        }
        DecalTriangle Tri((Vector3 P, Vector3 N, Vector2 U) a, (Vector3 P, Vector3 N, Vector2 U) b, (Vector3 P, Vector3 N, Vector2 U) c) =>
            new() { P0 = a.P, P1 = b.P, P2 = c.P, N0 = a.N, N1 = b.N, N2 = c.N, U0 = a.U, U1 = b.U, U2 = c.U };
        for (int j = 0; j < k; j++)
            for (int i = 0; i + j < k; i++)
            {
                yield return Tri(At(i, j), At(i + 1, j), At(i, j + 1));
                if (i + j + 1 < k) yield return Tri(At(i + 1, j), At(i + 1, j + 1), At(i, j + 1));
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
}
