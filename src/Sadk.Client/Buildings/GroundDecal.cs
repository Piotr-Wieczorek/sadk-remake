using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A building's ground decal as an indexed mesh in world space (Godot's axes): per vertex its position, texture coordinate
/// and normal, and three vertex indices per triangle, each triangle facing up in Godot's front-face order.
/// </summary>
public sealed record DecalGeometry(Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals, int[] Indices)
{
    /// <summary>
    /// A decal without triangles.
    /// </summary>
    public static readonly DecalGeometry Empty = new(Array.Empty<Vector3>(), Array.Empty<Vector2>(), Array.Empty<Vector3>(), Array.Empty<int>());

    public int TriangleCount => Indices.Length / 3;

    /// <summary>
    /// The position of corner <paramref name="corner"/> (three per triangle, in index order).
    /// </summary>
    public Vector3 Corner(int corner) => Positions[Indices[corner]];

    /// <summary>
    /// Per vertex what it carries to follow the terrain level drawn under it (<see cref="Terrain.GroundLevels.Vertex"/>, in the
    /// mesh's four custom arrays), the offsets taken from the level it was laid on; null: it stays where it was laid.
    /// </summary>
    public Terrain.GroundLevelArrays? Levels { get; init; }
}

/// <summary>
/// The ground under a decal: the terrain triangles the clipper cuts the decal with (those under a box, with the vertex
/// normals their edge planes lean along), the height a clipped vertex is laid at (given the vertex where the clip left it),
/// the ground's normal at a point (for a caller without mesh normals), and the lines the clipped pieces are split along
/// where the drawn terrain's finest level is finer than the fine grid (null: the drawn triangles are the fine grid's, as the
/// original's and the refined look's lowest terrain detail draw them).
/// </summary>
public sealed record DecalGround(
    Func<Aabb, IReadOnlyList<DecalTerrainTriangle>> Triangles,
    Func<Vector3, float> Height,
    Func<float, float, Vector3> Normal,
    DecalLattice? Lattice = null);

/// <summary>
/// The lines between the triangles of a terrain level finer than the fine grid (docs/remake/renderer.md §10.3: the fine
/// grid's lattice at <see cref="Spacing"/> grid steps): three families of upright planes, each the points where a linear
/// function <c>a·x + b·z + c</c> of Godot's x, z (the vector's x, y, z) is a whole multiple of <see cref="Spacing"/>: across
/// the rows, and along the lattice's two slanted directions.
/// </summary>
public sealed record DecalLattice(Vector3 Rows, Vector3 Rising, Vector3 Falling, float Spacing);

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
/// A plane <c>a·x + b·y + c·z + d</c> with a unit normal (<c>Plane::FromPoints</c> S 006eb9c0). Every step is a float, as the
/// original's x87 at 24-bit precision computes it (<see cref="TerrainGrid"/>).
/// </summary>
public readonly record struct DecalPlane(Vector3 Normal, float D)
{
    /// <summary>
    /// <c>Plane::FromPoints</c> S 006eb9c0 [known, disassembly]: <c>a = p1 − p0</c>, <c>b = p2 − p0</c>, the normal
    /// <c>(a.y·b.z − a.z·b.y, a.z·b.x − a.x·b.z, a.x·b.y − a.y·b.x)</c> normalised by <c>Math_Vec3_Normalize</c> S 004d8bb0
    /// (times <c>1 / √((x² + y²) + z²)</c>, no zero test), <c>d = −((p0.y·n.y + p0.x·n.x) + p0.z·n.z)</c>.
    /// </summary>
    public static DecalPlane FromPoints(Vector3 p0, Vector3 p1, Vector3 p2)
    {
        float ax = p1.X - p0.X, ay = p1.Y - p0.Y, az = p1.Z - p0.Z;
        float bx = p2.X - p0.X, by = p2.Y - p0.Y, bz = p2.Z - p0.Z;
        var n = TerrainGrid.Normalize(ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
        return new DecalPlane(n, -((p0.Y * n.Y + p0.X * n.X) + p0.Z * n.Z));
    }

    /// <summary>
    /// <c>Plane::DotCoord</c> S 006eb4d0 [known, disassembly]: <c>((p.y·n.y + p.x·n.x) + p.z·n.z)</c>, stored as a float, then
    /// <c>+ d</c>.
    /// </summary>
    public float Distance(Vector3 p) => ((p.Y * Normal.Y + p.X * Normal.X) + p.Z * Normal.Z) + D;

    public DecalPlane Flipped => new(-Normal, -D);
}

/// <summary>
/// <c>GroundDecalMesh::Build</c> S 006da2a0 (sadk-resurrected docs/sim/rendering.md §3.9 "Ground decal"), without Godot's
/// scene [known, decompiled and disassembled]: the terrain triangles under the decal mesh's world box are collected once
/// (<c>CLandscape::CollectTrianglesInBounds</c> S 0068a760, <see cref="DecalGround.Triangles"/>; the box is the mesh's model
/// box with its eight corners transformed by the world matrix, <c>CMesh::ComputeAABB</c> S 0076b6f0,
/// <c>AABB::TransformInPlace</c> S 006ea510). For each of them, the last collected first, the whole mesh, transformed by the world matrix
/// (positions; normals by its upper 3 × 3, not renormalised, <c>TriangleList::AddMeshTransformed</c> S 0076e530), is clipped
/// against the triangle's three edge planes (<see cref="EdgePlanes"/>, <see cref="ClipByPlanes"/>), and every clipped vertex
/// gets the height of the terrain under it (<c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60 at the vertex as clipped,
/// so at the mesh's own height; <see cref="DecalGround.Height"/>) plus 0.01 (the double constant S 007d4a70, which is the
/// float 0.01, added in single precision). The pieces of all terrain triangles make the decal, in that order (both lists are
/// built head first by <c>TriangleList::AddTriangle</c> S 006ecd90, so the mesh's triangles come reversed), as an indexed mesh:
/// <c>DecalMeshBuilder::AddTriangle</c> S 006da1a0 adds each corner through <c>AddVertex</c> S 006da110, which keeps a vertex
/// (position, normal, texture coordinate) once by a hash map and gives the corners its index; the remake keys the corner as
/// clipped (its laid position follows from it), bit for bit, which gives the same triangles. A vertex keeps the mesh's normal,
/// interpolated by the clip like its position and texture coordinate; <c>house_decal.fx</c> lights with it, z test without
/// z write and no depth bias. Presentation only.
/// <para>
/// So the decal is cut along prisms that lean with the terrain's vertex normals, at the mesh's own height: where the mesh
/// lies above or below the ground and the normals around a vertex differ, the pieces of neighbouring terrain triangles do
/// not meet exactly and pieces that span a crease dip under it. That is the original's look [known: S 006ed590,
/// S 006da2a0].
/// </para>
/// <para>
/// The remake's own parts: where the drawn terrain's finest level is finer than the fine grid (the refined look's finer
/// terrain details) each clipped piece is cut along that level's lattice (<see cref="DecalGround.Lattice"/>) and laid on
/// it, so every part lies in one of the drawn triangles; every triangle is
/// turned to face up in Godot's front-face order; the edge planes are oriented so that the terrain triangle's third vertex
/// lies in front (the original's index winding does the same: with its inside behind the planes no decal would show), since
/// Godot's mirrored z turns every plane's sign. A caller without mesh normals (the selection ring) gets the ground's normal
/// at each vertex. Pure geometry, safe on a worker thread when the functions are.
/// </para>
/// </summary>
public static class GroundDecal
{
    /// <summary>
    /// The height above the ground every decal vertex is laid at (S 006da2a0: the double at S 007d4a70, equal to the float
    /// 0.01).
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
    /// turned by the world matrix's 3 × 3; <paramref name="bounds"/> is the world box the terrain triangles are collected
    /// under (null: the box of the positions).
    /// </summary>
    public static DecalGeometry Build(IReadOnlyList<Vector3> triangles, IReadOnlyList<Vector2> uvs, DecalGround ground,
        IReadOnlyList<Vector3>? normals = null, Aabb? bounds = null)
    {
        var pos = buildPositions ??= new List<Vector3>();
        var uv = buildUvs ??= new List<Vector2>();
        var nrm = buildNormals ??= new List<Vector3>();
        var idx = buildIndices ??= new List<int>();
        var known = buildVertices ??= new Dictionary<VertexKey, int>();
        var source = buildSource ??= new List<DecalTriangle>();
        var list = buildList ??= new List<DecalTriangle>();
        pos.Clear();
        uv.Clear();
        nrm.Clear();
        idx.Clear();
        known.Clear();
        source.Clear();
        for (int t = 0; t + 2 < triangles.Count; t += 3)
            source.Add(new DecalTriangle
            {
                P0 = triangles[t], P1 = triangles[t + 1], P2 = triangles[t + 2],
                N0 = normals?[t] ?? Vector3.Zero, N1 = normals?[t + 1] ?? Vector3.Zero, N2 = normals?[t + 2] ?? Vector3.Zero,
                U0 = uvs[t], U1 = uvs[t + 1], U2 = uvs[t + 2],
            });
        if (source.Count == 0) return DecalGeometry.Empty;
        var box = bounds ?? BoxOf(triangles);
        // TriangleList::AddTriangle S 006ecd90 puts each triangle at the head of its list, so the terrain triangles are walked
        // last collected first and the mesh's triangles are clipped and kept in reverse order
        source.Reverse();
        var terrain = ground.Triangles(box);
        var planes = new DecalPlane[3];
        Span<int> corner = stackalloc int[3];
        for (int ti = terrain.Count - 1; ti >= 0; ti--)
        {
            var tt = terrain[ti];
            EdgePlanes(tt.A, tt.B, tt.C, tt.NA, tt.NB, tt.NC, planes);
            list.Clear();
            list.AddRange(source);
            ClipByPlanes(list, planes);
            if (ground.Lattice is { } lattice) SplitAlong(list, lattice);
            foreach (var piece in list)
            {
                for (int i = 0; i < 3; i++)
                {
                    // DecalMeshBuilder::AddVertex S 006da110: a vertex met before gives its index
                    var p = piece.P(i);
                    var key = new VertexKey(p, piece.U(i), piece.N(i));
                    if (!known.TryGetValue(key, out int at))
                    {
                        at = pos.Count;
                        known.Add(key, at);
                        pos.Add(new Vector3(p.X, ground.Height(p) + Lift, p.Z));
                        uv.Add(piece.U(i));
                        nrm.Add(normals is null ? ground.Normal(p.X, p.Z) : piece.N(i));
                    }
                    corner[i] = at;
                }
                // facing up in Godot's clockwise front-face order
                var p0 = pos[corner[0]];
                bool flip = (pos[corner[1]] - p0).Cross(pos[corner[2]] - p0).Y > 0;
                idx.Add(corner[0]);
                idx.Add(corner[flip ? 2 : 1]);
                idx.Add(corner[flip ? 1 : 2]);
            }
        }
        return new DecalGeometry(pos.ToArray(), uv.ToArray(), nrm.ToArray(), idx.ToArray());
    }

    // the lists a lay reuses, one set per thread (a lay runs on one worker thread); only the finished arrays are new
    [ThreadStatic] static List<Vector3>? buildPositions, buildNormals;
    [ThreadStatic] static List<Vector2>? buildUvs;
    [ThreadStatic] static List<int>? buildIndices;
    [ThreadStatic] static Dictionary<VertexKey, int>? buildVertices;
    [ThreadStatic] static List<DecalTriangle>? buildSource, buildList;

    // a clipped corner as the vertex map tells vertices apart: its position, texture coordinate and normal, bit for bit
    readonly struct VertexKey : IEquatable<VertexKey>
    {
        readonly int px, py, pz, u, v, nx, ny, nz;

        public VertexKey(Vector3 p, Vector2 uv, Vector3 n)
        {
            px = BitConverter.SingleToInt32Bits(p.X); py = BitConverter.SingleToInt32Bits(p.Y); pz = BitConverter.SingleToInt32Bits(p.Z);
            u = BitConverter.SingleToInt32Bits(uv.X); v = BitConverter.SingleToInt32Bits(uv.Y);
            nx = BitConverter.SingleToInt32Bits(n.X); ny = BitConverter.SingleToInt32Bits(n.Y); nz = BitConverter.SingleToInt32Bits(n.Z);
        }

        public bool Equals(VertexKey o) =>
            px == o.px && py == o.py && pz == o.pz && u == o.u && v == o.v && nx == o.nx && ny == o.ny && nz == o.nz;

        public override bool Equals(object? obj) => obj is VertexKey o && Equals(o);

        public override int GetHashCode() => HashCode.Combine(HashCode.Combine(px, py, pz), HashCode.Combine(u, v, nx, ny, nz));
    }

    /// <summary>
    /// The world box of a mesh placed by a matrix as <c>GroundDecalMesh::Build</c> S 006da2a0 takes it: the box of the model's
    /// positions (<c>CMesh::ComputeAABB</c> S 0076b6f0; every shipped <c>GROUND</c> mesh indexes all its vertices, so the
    /// triangles' positions give the same box), its eight corners transformed and boxed again (<c>AABB::TransformInPlace</c>
    /// S 006ea510).
    /// </summary>
    public static Aabb WorldBox(IReadOnlyList<Vector3> modelPositions, Transform3D toWorld)
    {
        var m = BoxOf(modelPositions);
        Vector3 lo = m.Position, hi = m.End;
        var corners = new List<Vector3>(8);
        for (int i = 0; i < 8; i++)
            corners.Add(toWorld * new Vector3((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z));
        return BoxOf(corners);
    }

    static Aabb BoxOf(IReadOnlyList<Vector3> points)
    {
        Vector3 lo = points[0], hi = points[0];
        foreach (var p in points)
        {
            lo = new Vector3(MathF.Min(lo.X, p.X), MathF.Min(lo.Y, p.Y), MathF.Min(lo.Z, p.Z));
            hi = new Vector3(MathF.Max(hi.X, p.X), MathF.Max(hi.Y, p.Y), MathF.Max(hi.Z, p.Z));
        }
        return new Aabb(lo, hi - lo);
    }

    /// <summary>
    /// <c>TriangleListNode::BuildEdgePlanes</c> S 006ed590 [known, disassembly]: for the edges (0, 1), (1, 2), (2, 0) (table
    /// S 007fd5a8) the plane through both edge vertices and <c>(((nA + vA) + vB) + nB) × 0.5</c>, the edge's middle moved by
    /// the vertices' averaged normal (<c>Plane::FromPoints</c> S 006eb9c0). Each plane is turned so that the third vertex lies
    /// in front.
    /// </summary>
    public static void EdgePlanes(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, DecalPlane[] planes)
    {
        Span<Vector3> v = stackalloc Vector3[] { a, b, c };
        Span<Vector3> n = stackalloc Vector3[] { na, nb, nc };
        for (int e = 0; e < 3; e++)
        {
            int i = e, j = (e + 1) % 3, o = (e + 2) % 3;
            var third = (((n[i] + v[i]) + v[j]) + n[j]) * 0.5f;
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
    /// <c>t1</c> becomes 0 below 0 and also above 1 (the original's quirk, disassembly S 006ed865..006ed89f). Two in front
    /// (<c>f0 &lt; f1</c>, behind <c>b</c>): the clip points <c>c0</c> on <c>f0–b</c> (<c>t</c> clamped to 0..1) and <c>c1</c> on <c>f1–b</c> (0 below 0 and above 1); the
    /// triangle keeps <c>f0</c>, <c>f1</c> and puts <c>c0</c> in <c>b</c>'s slot, and a new triangle (slots <c>f0, f1, b</c> =
    /// <c>f1, c1, c0</c>) is inserted after it, to be clipped against every plane from the first. Every step is a float
    /// (the x87 at 24-bit precision): <c>t</c>, and the interpolations <c>(b − f)·t + f</c>.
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

    // FLD d(f); FLD d(b); FSUBR; FDIVP: both steps rounded to a float at the x87's 24-bit precision
    static float Ratio(float df, float db) => df / (df - db);

    // t0: below 0 (or not a number) gives 0, above 1 gives 1
    static float Clamp01(float t) => !(t >= 0) ? 0 : t > 1 ? 1 : t;

    // t1: below 0 (or not a number) gives 0, and above 1 gives 0 too (S 006ed882: the quirk)
    static float ZeroOutside(float t) => !(t >= 0) ? 0 : t > 1 ? 0 : t;

    static Vector3 Lerp(Vector3 f, Vector3 b, float t) => new((b.X - f.X) * t + f.X, (b.Y - f.Y) * t + f.Y, (b.Z - f.Z) * t + f.Z);

    static Vector2 Lerp(Vector2 f, Vector2 b, float t) => new((b.X - f.X) * t + f.X, (b.Y - f.Y) * t + f.Y);

    /// <summary>
    /// Cuts every triangle of a list along the lines of a lattice (the remake's own: the parts of a piece each lie in one
    /// triangle of the drawn level), positions, normals and texture coordinates interpolated linearly, each crossing from the
    /// edge's end below the line, so the triangles on both sides of an edge get the same point and share its vertex; the parts
    /// are fanned from their first corner. Parts keep no particular order or winding (<see cref="Build"/> turns them up).
    /// </summary>
    public static void SplitAlong(List<DecalTriangle> list, DecalLattice lattice)
    {
        var parts = splitParts ??= new List<DecalTriangle>();
        var rest = splitRest ??= new List<DecalTriangle>();
        var above = splitAbove ??= new List<DecalTriangle>();
        for (int family = 0; family < 3; family++)
        {
            var f = family == 0 ? lattice.Rows : family == 1 ? lattice.Rising : lattice.Falling;
            parts.Clear();
            foreach (var t in list) SplitByLines(t, f, lattice.Spacing, parts, rest, above);
            list.Clear();
            list.AddRange(parts);
        }
    }

    // the lists the lattice cut reuses, one set per thread (a lay runs on one worker thread; the cut holds the pieces of
    // one terrain triangle at a time, a few hundred at most)
    [ThreadStatic] static List<DecalTriangle>? splitParts, splitRest, splitAbove;

    // How close to a line (in lattice steps) a corner counts as on it: no sliver is cut off there.
    const float OnLine = 1e-4f;

    // a point's place across one line family, in lattice steps
    static float Across(Vector3 f, float spacing, Vector3 p) => (f.X * p.X + f.Y * p.Z + f.Z) / spacing;

    // one triangle cut by every line of one family that crosses it, from the lowest line up; rest and above are scratch
    static void SplitByLines(in DecalTriangle t, Vector3 f, float spacing, List<DecalTriangle> output, List<DecalTriangle> rest,
        List<DecalTriangle> above)
    {
        float a0 = Across(f, spacing, t.P0), a1 = Across(f, spacing, t.P1), a2 = Across(f, spacing, t.P2);
        float lo = MathF.Min(a0, MathF.Min(a1, a2)), hi = MathF.Max(a0, MathF.Max(a1, a2));
        rest.Clear();
        rest.Add(t);
        for (float line = MathF.Floor(lo + OnLine) + 1; line < hi - OnLine; line++)
        {
            above.Clear();
            foreach (var r in rest) Cut(r, f, spacing, line, output, above);
            (rest, above) = (above, rest);
        }
        output.AddRange(rest);
    }

    // a corner of a piece being cut
    struct Corner
    {
        public Vector3 P, N;
        public Vector2 U;
    }

    // a triangle cut by the line where its place across the family equals line into the polygon below it and the one above it,
    // each fanned into triangles
    static void Cut(in DecalTriangle t, Vector3 f, float spacing, float line, List<DecalTriangle> below, List<DecalTriangle> above)
    {
        Span<float> dist = stackalloc float[3];
        for (int i = 0; i < 3; i++)
        {
            dist[i] = Across(f, spacing, t.P(i)) - line;
            if (MathF.Abs(dist[i]) < OnLine) dist[i] = 0;
        }
        if (dist[0] <= 0 && dist[1] <= 0 && dist[2] <= 0) { below.Add(t); return; }
        if (dist[0] >= 0 && dist[1] >= 0 && dist[2] >= 0) { above.Add(t); return; }
        // a side holds at most its corners and the two crossings: four
        Span<Corner> lo = stackalloc Corner[4], hi = stackalloc Corner[4];
        int nlo = 0, nhi = 0;
        for (int i = 0; i < 3; i++)
        {
            int j = (i + 1) % 3;
            var v = new Corner { P = t.P(i), N = t.N(i), U = t.U(i) };
            if (dist[i] <= 0) lo[nlo++] = v;
            if (dist[i] >= 0) hi[nhi++] = v;
            if (dist[i] * dist[j] < 0)
            {
                // the crossing worked out from the edge's end below the line toward the one above, whichever way the triangle
                // runs along it: the triangle on the edge's other side gets the same point to the bit, and the two share it
                int a = dist[i] < 0 ? i : j, b = dist[i] < 0 ? j : i;
                float s = dist[a] / (dist[a] - dist[b]);
                var x = new Corner { P = Lerp(t.P(a), t.P(b), s), N = Lerp(t.N(a), t.N(b), s), U = Lerp(t.U(a), t.U(b), s) };
                lo[nlo++] = x;
                hi[nhi++] = x;
            }
        }
        Fan(lo[..nlo], below);
        Fan(hi[..nhi], above);
    }

    static void Fan(ReadOnlySpan<Corner> polygon, List<DecalTriangle> output)
    {
        for (int k = 1; k + 1 < polygon.Length; k++)
        {
            Corner a = polygon[0], b = polygon[k], c = polygon[k + 1];
            output.Add(new DecalTriangle { P0 = a.P, P1 = b.P, P2 = c.P, N0 = a.N, N1 = b.N, N2 = c.N, U0 = a.U, U1 = b.U, U2 = c.U });
        }
    }
}
