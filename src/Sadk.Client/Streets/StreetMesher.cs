using Core.Game.Rendering.Terrain;
using Godot;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// A street's or crossing's triangles in world space (Godot's axes), ready for an <c>ArrayMesh</c>: positions, normals,
/// texture coordinates, tangents (xyz the side vector, w the sign of the binormal along <c>v</c>) and indices.
/// </summary>
public sealed class StreetMeshData
{
    // the data of finished lays, kept for the next ones (Rent, Return): their lists and level arrays keep their capacity. A
    // lay holds its data only while it builds and copies it into Godot's form (StreetArrays.Of), so the pool holds as many
    // as ran at once
    static readonly Stack<StreetMeshData> Pool = new();
    GroundLevelArrays? levelsHeld;

    /// <summary>
    /// Empty mesh data, taken from the data of finished lays when there is one (<see cref="Return"/>), so a lay grows no
    /// list it grew before. Thread-safe.
    /// </summary>
    public static StreetMeshData Rent()
    {
        lock (Pool)
            if (Pool.TryPop(out var data)) return data;
        return new StreetMeshData();
    }

    /// <summary>
    /// Hands the data back once its mesh or its arrays are made (<see cref="StreetLayer.MeshOf"/>,
    /// <see cref="StreetArrays.Of"/>): it is cleared and kept for a later <see cref="Rent"/>. The caller does not touch it
    /// afterwards. Thread-safe.
    /// </summary>
    public void Return()
    {
        Positions.Clear();
        Normals.Clear();
        Uvs.Clear();
        Tangents.Clear();
        Indices.Clear();
        Levels = null;
        lock (Pool) Pool.Push(this);
    }

    /// <summary>
    /// Makes room for <paramref name="vertices"/> more vertices and <paramref name="indices"/> more indices at once, so a lay
    /// that knows its size grows each list at most once.
    /// </summary>
    public void Reserve(int vertices, int indices)
    {
        Positions.EnsureCapacity(Positions.Count + vertices);
        Normals.EnsureCapacity(Normals.Count + vertices);
        Uvs.EnsureCapacity(Uvs.Count + vertices);
        Tangents.EnsureCapacity(Tangents.Count + 4 * vertices);
        Indices.EnsureCapacity(Indices.Count + indices);
    }

    /// <summary>
    /// Level arrays for <paramref name="vertices"/> vertices, all zero: the ones this data held before when there are
    /// (<see cref="GroundLevelArrays.Reset"/>). Set them as <see cref="Levels"/>.
    /// </summary>
    public GroundLevelArrays LevelArrays(int vertices)
    {
        if (levelsHeld is null) levelsHeld = new GroundLevelArrays(vertices);
        else levelsHeld.Reset(vertices);
        return levelsHeld;
    }

    public List<Vector3> Positions { get; } = new();
    public List<Vector3> Normals { get; } = new();
    public List<Vector2> Uvs { get; } = new();
    public List<float> Tangents { get; } = new();
    public List<int> Indices { get; } = new();

    /// <summary>
    /// Per vertex what it carries to lie on the terrain's drawn level, in the mesh's form (<c>CUSTOM0</c> to <c>CUSTOM3</c>;
    /// <see cref="Terrain.GroundLevels"/>), or null (<see cref="StreetLayer.FollowLevels"/>).
    /// </summary>
    public GroundLevelArrays? Levels { get; set; }

    public bool IsEmpty => Indices.Count == 0;
}

/// <summary>
/// <c>ai::math::RouteSpline</c> S 006d7a80 (world-objects-rendering.md §3.5): a Hermite curve through the world positions
/// of a street's cells with the tangent factor 1.3; each segment's length is measured with 31 chords of the curve while its
/// <c>w</c> still holds the neighbour distance, as the original does.
/// </summary>
public sealed class RouteSpline
{
    /// <summary>
    /// The Hermite tangents' factor (S 006d6db0).
    /// </summary>
    public static float TangentFactor => 1.3f;

    readonly Vector3[] points;
    readonly Vector3[] normals;
    readonly Vector3[] tangents;
    readonly float[] w;

    /// <param name="points">the cells' world positions</param>
    /// <param name="normals">the cells' terrain normals (<c>TerrainGrid::GetCellNormal</c>)</param>
    public RouteSpline(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> normals) : this(points.ToArray(), normals.ToArray())
    {
    }

    /// <summary>
    /// A spline over arrays made for it alone, kept without a copy (a walker's free path makes one at every path change).
    /// </summary>
    internal static RouteSpline Over(Vector3[] points, Vector3[] normals) => new(points, normals);

    RouteSpline(Vector3[] points, Vector3[] normals)
    {
        int n = points.Length;
        this.points = points;
        this.normals = normals;
        tangents = new Vector3[n];
        w = new float[n];
        // ComputeTangent S 006d6ff0: d = P[i+1] - P[i-1], one-sided at the ends
        for (int i = 0; i < n; i++)
        {
            var d = n < 2 ? Vector3.Zero : i == 0 ? this.points[1] - this.points[0] : i == n - 1 ? this.points[n - 1] - this.points[n - 2]
                : this.points[i + 1] - this.points[i - 1];
            float len = d.Length();
            tangents[i] = len > 0 ? d / len : Vector3.Zero;
            w[i] = len;
        }
        // ApproxSegmentLength S 006d71a0: 31 chords of k / 32, k = 0..31; the last point has none
        for (int i = 0; i < n; i++)
        {
            if (i == n - 1)
            {
                w[i] = 0;
                break;
            }
            float sum = 0;
            var prev = Evaluate(i, 0);
            for (int k = 1; k < 32; k++)
            {
                var p = Evaluate(i, k / 32f);
                sum += (p - prev).Length();
                prev = p;
            }
            w[i] = sum;
            TotalLength += sum;
        }
    }

    public int Count => points.Length;

    public float TotalLength { get; }

    /// <summary>
    /// <c>EvaluateSegment(seg, t)</c> S 006d6db0: the Hermite point; <c>t</c> = 0 and 1 give the cells' positions.
    /// </summary>
    public Vector3 Evaluate(int seg, float t)
    {
        if (seg >= points.Length - 1) return points[^1];
        if (t <= 0) return points[seg];
        if (t >= 1) return points[seg + 1];
        var m0 = tangents[seg] * TangentFactor * w[seg];
        var m1 = tangents[seg + 1] * TangentFactor * w[seg];
        float t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * points[seg] + (-2 * t3 + 3 * t2) * points[seg + 1] + (t3 - 2 * t2 + t) * m0 + (t3 - t2) * m1;
    }

    /// <summary>
    /// <c>RouteSpline::EvaluatePosAndTangent</c> S 006d7280, which a walking figure follows
    /// (<c>CharacterMovement::StepAlongSpline</c> S 006c4d90): inside the spline (<c>segment &lt; count − 1</c>) and with
    /// <c>t</c> not 0, the Hermite point and its derivative normalised, for any other <c>t</c> than 1 (also below 0 or above
    /// 1: the curve is extended, as a step's progress may pass 1); at <c>t</c> = 1 the next cell's position and stored
    /// tangent; at <c>t</c> = 0 or on the last cell the cell's own. A segment beyond the last cell is the caller's to avoid
    /// (the original reads past its cells).
    /// </summary>
    public (Vector3 Position, Vector3 Tangent) PositionAndTangent(int segment, float t)
    {
        if (segment < points.Length - 1 && t != 0f)
        {
            if (t == 1f) return (points[segment + 1], tangents[segment + 1]);
            var m0 = tangents[segment] * TangentFactor * w[segment];
            var m1 = tangents[segment + 1] * TangentFactor * w[segment];
            float t2 = t * t, t3 = t2 * t;
            var position = (2 * t3 - 3 * t2 + 1) * points[segment] + (-2 * t3 + 3 * t2) * points[segment + 1] + (t3 - 2 * t2 + t) * m0
                           + (t3 - t2) * m1;
            var d = (6 * t2 - 6 * t) * points[segment] + (-6 * t2 + 6 * t) * points[segment + 1] + (3 * t2 - 4 * t + 1) * m0
                    + (3 * t2 - 2 * t) * m1;
            float length = d.Length();
            return (position, length > 0f ? d / length : d);
        }
        return (points[segment], tangents[segment]);
    }

    /// <summary>
    /// <c>EvaluateFrame</c> S 006d75b0: position, unit tangent and the normal interpolated between the cells' normals (not
    /// normalised); at <c>t</c> = 0 or 1 (and past the end) the cell's position, normal and stored tangent.
    /// </summary>
    public (Vector3 Position, Vector3 Tangent, Vector3 Normal) Frame(int seg, float t)
    {
        if (seg >= points.Length - 1) return (points[^1], tangents[^1], normals[^1]);
        if (t <= 0) return (points[seg], tangents[seg], normals[seg]);
        if (t >= 1) return (points[seg + 1], tangents[seg + 1], normals[seg + 1]);
        var m0 = tangents[seg] * TangentFactor * w[seg];
        var m1 = tangents[seg + 1] * TangentFactor * w[seg];
        float t2 = t * t;
        var d = (6 * t2 - 6 * t) * points[seg] + (-6 * t2 + 6 * t) * points[seg + 1] + (3 * t2 - 4 * t + 1) * m0 + (3 * t2 - 2 * t) * m1;
        var n = normals[seg] + t * (normals[seg + 1] - normals[seg]);
        return (Evaluate(seg, t), d.LengthSquared() > 0 ? d.Normalized() : tangents[seg], n);
    }
}

/// <summary>
/// The street meshes of <c>StreetDecal::BuildFromSpline</c> S 006df940 and <c>StreetDecal::BuildJunctionFan</c> S 006de590
/// (world-objects-rendering.md §3.6). The strip follows the spline in <c>numSegments</c> slices per segment, half width
/// <c>width</c>, <c>u</c> 0..1 across, <c>v</c> advancing <c>texStretch</c> per world unit; its first slice is left out at a
/// flag with more than one street, and so is the last at such an end flag (not in a first segment already trimmed), where
/// the crossing covers the gap. The original clips the terrain's triangles to each slice; here each slice is a grid of
/// <see cref="Across"/> × <see cref="Along"/> quads whose vertices are laid on the drawn surface (<c>heightAt</c>), the
/// way the remake's design allows (world-objects-rendering.md §9), and a depth offset toward the camera in the shader
/// takes the original's near-plane shift. Pure geometry, no Godot objects.
/// </summary>
public static class StreetMesher
{
    /// <summary>
    /// The quads across a slice.
    /// </summary>
    public static int Across => 4;

    /// <summary>
    /// The quads along a slice.
    /// </summary>
    public static int Along => 2;

    /// <summary>
    /// The street strip.
    /// </summary>
    public static StreetMeshData Strip(RouteSpline spline, int numSegments, float width, float texStretch, bool trimStart, bool trimEnd,
        Func<float, float, float> heightAt)
    {
        var mesh = StreetMeshData.Rent();
        int n = spline.Count;
        if (n < 2 || numSegments < 1) return mesh;
        // the slices the loop below lays: numSegments per segment, one fewer in a trimmed first or last segment
        int slices = (n - 1) * numSegments - (trimStart ? 1 : 0) - (trimEnd && !(n == 2 && trimStart) ? 1 : 0);
        mesh.Reserve(slices * SliceVertices, slices * SliceIndices);
        float step = 1f / numSegments;
        var (pos, tan, nrm) = spline.Frame(0, trimStart ? step : 0);
        var side = Side(tan, nrm);
        var prevLeft = pos - width * side;
        var prevRight = pos + width * side;
        var prevPos = pos;
        var prevSide = side;
        float vAccum = 0;
        for (int seg = 0; seg < n - 1; seg++)
        {
            bool firstTrimmed = seg == 0 && trimStart;
            int count = numSegments;
            float t0 = 0;
            if (firstTrimmed)
            {
                count = numSegments - 1;
                t0 = step;
            }
            else if (seg == n - 2 && trimEnd) count = numSegments - 1;
            for (int k = 1; k <= count; k++)
            {
                (pos, tan, nrm) = spline.Frame(seg, t0 + k * step);
                side = Side(tan, nrm);
                var left = pos - width * side;
                var right = pos + width * side;
                float sliceLength = (pos - prevPos).Length();
                var tangent = (prevSide + side) / 2;
                Slice(mesh, prevLeft, prevRight, left, right, vAccum, texStretch * sliceLength, tangent, heightAt);
                vAccum += texStretch * sliceLength;
                prevLeft = left;
                prevRight = right;
                prevPos = pos;
                prevSide = side;
            }
        }
        return mesh;
    }

    /// <summary>
    /// <c>StreetDecal::BuildStraight</c> S 006e0e30, the strip of a two-point street (<c>CStreet::ctor(from, to)</c> S 006ccc70;
    /// a building's path from its entrance flag to its cell, <c>Building::CreateEntranceStreet</c> S 006aa7b0): one slice
    /// from <paramref name="from"/> to <paramref name="to"/>, the cells' world positions, with their terrain normals
    /// (<c>TerrainGrid::GetCellNormal</c>). <c>d = normalize(to − from)</c>; each end's side is its normal × <c>d</c> in the
    /// original's axes, not normalised; its edges at <c>± width · side</c>; the tangent attribute the mean of the two sides;
    /// <c>v</c> runs 0 .. <c>texStretch · |to − from|</c> along, <c>u</c> 0..1 across. No trimming at the flag, no batch
    /// split. The original clips the terrain's triangles to the one slice; here the slice is laid on the drawn surface in
    /// <paramref name="pieces"/> parts along (the strips' density, <c>numSegments</c>, so a bump between the cells does not
    /// hide it), each with the slice's own <c>u</c> and <c>v</c>.
    /// </summary>
    public static StreetMeshData Straight(Vector3 from, Vector3 to, Vector3 fromNormal, Vector3 toNormal, float width, float texStretch,
        Func<float, float, float> heightAt, int pieces = 1)
    {
        var mesh = StreetMeshData.Rent();
        var delta = to - from;
        float length = delta.Length();
        if (length <= 0) return mesh;
        var d = delta / length;
        // normal x d in the original's axes is d x normal in Godot's (z negated)
        var sideFrom = d.Cross(fromNormal);
        var sideTo = d.Cross(toNormal);
        Vector3 fromLeft = from - width * sideFrom, fromRight = from + width * sideFrom;
        Vector3 toLeft = to - width * sideTo, toRight = to + width * sideTo;
        var tangent = (sideFrom + sideTo) * 0.5f;
        int n = Math.Max(1, pieces);
        mesh.Reserve(n * SliceVertices, n * SliceIndices);
        float v = texStretch * length;
        for (int k = 0; k < n; k++)
        {
            float f0 = k / (float)n, f1 = (k + 1) / (float)n;
            Slice(mesh, fromLeft.Lerp(toLeft, f0), fromRight.Lerp(toRight, f0), fromLeft.Lerp(toLeft, f1), fromRight.Lerp(toRight, f1),
                f0 * v, (f1 - f0) * v, tangent, heightAt);
        }
        return mesh;
    }

    // a slice's vertices and indices (Slice): (Along + 1) x (Across + 1) points, Along x Across quads of two triangles
    static int SliceVertices => (Along + 1) * (Across + 1);
    static int SliceIndices => Along * Across * 6;

    // side(frame) = normal x tangent in the original's left-handed axes, which is tangent x normal in Godot's (z negated)
    static Vector3 Side(Vector3 tangent, Vector3 normal)
    {
        var s = tangent.Cross(normal);
        return s.LengthSquared() > 0 ? s.Normalized() : Vector3.Right;
    }

    static void Slice(StreetMeshData mesh, Vector3 prevLeft, Vector3 prevRight, Vector3 left, Vector3 right, float v0, float dv,
        Vector3 tangent, Func<float, float, float> heightAt)
    {
        int baseIndex = mesh.Positions.Count;
        var forward = ((left + right) - (prevLeft + prevRight)) / 2;
        var t = tangent.LengthSquared() > 0 ? tangent.Normalized() : Vector3.Right;
        for (int l = 0; l <= Along; l++)
        {
            float f = l / (float)Along;
            var a = prevLeft.Lerp(left, f);
            var b = prevRight.Lerp(right, f);
            for (int c = 0; c <= Across; c++)
            {
                float u = c / (float)Across;
                var p = a.Lerp(b, u);
                p.Y = heightAt(p.X, p.Z);
                var nrm = GroundNormal(p.X, p.Z, heightAt);
                mesh.Positions.Add(p);
                mesh.Normals.Add(nrm);
                mesh.Uvs.Add(new Vector2(u, v0 + f * dv));
                // the binormal's sign: along +v (the street's direction)
                float sign = nrm.Cross(t).Dot(forward) >= 0 ? 1 : -1;
                mesh.Tangents.Add(t.X);
                mesh.Tangents.Add(t.Y);
                mesh.Tangents.Add(t.Z);
                mesh.Tangents.Add(sign);
            }
        }
        int row = Across + 1;
        for (int l = 0; l < Along; l++)
            for (int c = 0; c < Across; c++)
            {
                int i0 = baseIndex + l * row + c, i1 = i0 + 1, i2 = i0 + row, i3 = i2 + 1;
                mesh.Indices.Add(i0);
                mesh.Indices.Add(i2);
                mesh.Indices.Add(i1);
                mesh.Indices.Add(i1);
                mesh.Indices.Add(i2);
                mesh.Indices.Add(i3);
            }
    }

    /// <summary>
    /// The drawn surface's normal at a point, from its heights half a unit around.
    /// </summary>
    public static Vector3 GroundNormal(float x, float z, Func<float, float, float> heightAt)
    {
        const float e = 0.5f;
        float dx = heightAt(x + e, z) - heightAt(x - e, z);
        float dz = heightAt(x, z + e) - heightAt(x, z - e);
        return new Vector3(-dx, 2 * e, -dz).Normalized();
    }

    /// <summary>
    /// The pieces a crossing's fan triangle is split into along each edge (<see cref="Crossing"/>): the remake's own, so that
    /// the pieces (radius 2.25 / 6 = 0.375 units) are finer than the terrain's vertex step (1.5) and its smooth patches.
    /// </summary>
    public static int CrossingPieces => 6;

    // the fan's triangles (S 006de590)
    static readonly int[] FanTriangles = [0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 5, 4, 0, 6, 5, 0, 1, 6];

    /// <summary>
    /// <c>StreetDecal::BuildJunctionFan</c> S 006de590: a hexagon fan of 7 vertices around the flag node's position; corner
    /// <c>k</c> at <c>position + radius · (sin a, 0, cos a)</c> in the original's axes, <c>a</c> = 60°..360°, laid on the
    /// terrain with its normal (S 006d1670, S 006d1310); the centre with the normal up and uv (0.5, 0.5), a corner's uv from
    /// its offset over the radius; triangles (0,2,1) (0,3,2) (0,4,3) (0,5,4) (0,6,5) (0,1,6). Not clipped to the terrain.
    /// A corner whose index is a hex direction holding a water street (bit <c>k</c> of <paramref name="waterDirections"/>,
    /// <c>StreetFlagNode::GetCornerPoint</c> S 006d1310) is not laid on the terrain: it keeps the centre's height, and its normal
    /// is the previous corner's [known: S 006d1310 returns before <c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60 for a
    /// water street, and <c>BuildJunctionFan</c> S 006de590 writes the normal's stack slot only through that call, copying it
    /// into every corner]. A water corner before the first land corner gets uninitialised stack in the original
    /// [runtime-only]; the remake's choice there is up. A land corner's normal is the plane normal of the terrain triangle
    /// under it (S 00687e60), given by <paramref name="normalAt"/> (null: <see cref="GroundNormal"/>, or where it has none).
    /// <para>
    /// The original's flat fan is seen over the terrain that bulges through it because its pass pulls it toward the camera
    /// by moving the near plane from 1.0 to 1.1 [known: <c>StreetRenderer::Render</c> S 006c3ab0 calls
    /// <c>SetNearPlaneOffset</c> S 004d9e10 with the street depth bias that <c>CMapRenderer::Render</c> S 006898f0 passes
    /// (0.1, CVar <c>Street/DepthBias</c>, <c>CMapRenderer::ctor</c> S 006890f0); <c>UpdateCameraMatrices</c> S 004d9300 builds
    /// <c>PerspectiveFovLH</c> S 006e97e0 with near 1.0 + 0.1 and far 500 (<c>Camera::ResetView</c> S 007867c0)]: a point at 40
    /// units is depth-tested like one at 36.64, a pull of about 3.4 units (world-objects-rendering.md §3.8 says 3.6, the value
    /// for an infinite far plane). The remake's street shader moves its vertices 0.1 units, its own value: a full pull is
    /// impossible in Godot [known: <c>street_shader.fx</c> draws streets with z test and no z write, and
    /// <c>Scene::RenderPasses</c> S 0067eb20 draws the map pass (streets) before the characters, items, animals, ships, meshes
    /// and decals, so in the original nothing drawn later is covered by a street; Godot draws the opaque objects before the
    /// transparent streets, so a pulled street would cover settlers, goods and buildings]. So here each fan triangle
    /// is split into <paramref name="pieces"/>² triangles: positions, normals and uv interpolated from the fan's seven
    /// vertices exactly as the original's rasteriser interpolates them, and a point that would lie under the drawn surface
    /// (<paramref name="heightAt"/>) raised onto it, where the original's pull shows the fan anyway. With
    /// <paramref name="pieces"/> 1 the mesh is the original's seven vertices and six triangles.
    /// </para>
    /// </summary>
    public static StreetMeshData Crossing(Vector3 centre, float radius, Func<float, float, float> heightAt, int waterDirections = 0,
        int pieces = 1, Func<float, float, Vector3?>? normalAt = null)
    {
        var mesh = StreetMeshData.Rent();
        void Add(Vector3 p, Vector3 n, Vector2 uv)
        {
            mesh.Positions.Add(p);
            mesh.Normals.Add(n);
            mesh.Uvs.Add(uv);
            mesh.Tangents.Add(1);
            mesh.Tangents.Add(0);
            mesh.Tangents.Add(0);
            mesh.Tangents.Add(1);
        }
        int n = Math.Max(1, pieces);
        if (n == 1) mesh.Reserve(7, FanTriangles.Length);
        else mesh.Reserve(6 * (n + 1) * (n + 2) / 2, 6 * n * n * 3);
        // the fan's seven vertices: the centre, then corners k = 1..6
        Span<Vector3> fanP = stackalloc Vector3[7];
        Span<Vector3> fanN = stackalloc Vector3[7];
        Span<Vector2> fanUv = stackalloc Vector2[7];
        fanP[0] = centre;
        fanN[0] = Vector3.Up;
        fanUv[0] = new Vector2(0.5f, 0.5f);
        for (int k = 1; k <= 6; k++)
        {
            float a = Mathf.DegToRad(60f * k);
            // the original's (sin a, 0, cos a) with its z negated
            var p = centre + radius * new Vector3(MathF.Sin(a), 0, -MathF.Cos(a));
            bool water = (waterDirections & (1 << (k - 1))) != 0;
            if (!water) p.Y = heightAt(p.X, p.Z);
            fanP[k] = p;
            fanN[k] = water ? (k > 1 ? fanN[k - 1] : Vector3.Up)
                : normalAt?.Invoke(p.X, p.Z) ?? GroundNormal(p.X, p.Z, heightAt);
            // uv from the offset in the original's axes (its z is Godot's -z)
            fanUv[k] = new Vector2((p.X - centre.X) / radius * 0.5f + 0.5f, (-p.Z + centre.Z) / radius * 0.5f + 0.5f);
        }
        var tris = FanTriangles;
        if (n == 1)
        {
            for (int k = 0; k < 7; k++) Add(fanP[k], fanN[k], fanUv[k]);
            mesh.Indices.AddRange(tris);
            return mesh;
        }
        for (int t = 0; t < tris.Length; t += 3)
        {
            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
            int baseIndex = mesh.Positions.Count;
            // the triangle's points at barycentric (i, j) / n from b and c, row i from a toward b, j toward c
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n - i; j++)
                {
                    float wb = i / (float)n, wc = j / (float)n, wa = 1 - wb - wc;
                    var p = wa * fanP[a] + wb * fanP[b] + wc * fanP[c];
                    float ground = heightAt(p.X, p.Z);
                    if (p.Y < ground) p.Y = ground;
                    var nrm = wa * fanN[a] + wb * fanN[b] + wc * fanN[c];
                    Add(p, nrm.LengthSquared() > 0 ? nrm.Normalized() : Vector3.Up, wa * fanUv[a] + wb * fanUv[b] + wc * fanUv[c]);
                }
            // the index of point (i, j): rows of n + 1 - i points
            int Index(int i, int j) => baseIndex + i * (n + 1) - i * (i - 1) / 2 + j;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n - i; j++)
                {
                    // the same winding as (a, b, c)
                    mesh.Indices.Add(Index(i, j));
                    mesh.Indices.Add(Index(i + 1, j));
                    mesh.Indices.Add(Index(i, j + 1));
                    if (j < n - i - 1)
                    {
                        mesh.Indices.Add(Index(i + 1, j));
                        mesh.Indices.Add(Index(i + 1, j + 1));
                        mesh.Indices.Add(Index(i, j + 1));
                    }
                }
        }
        return mesh;
    }
}
