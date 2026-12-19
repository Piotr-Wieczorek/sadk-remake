using System.Numerics;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// How the ground between the height samples is shaped (docs/remake/renderer.md §10.2).
/// </summary>
public enum SurfaceMode
{
    /// <summary>
    /// The original's: flat triangles of the fine vertex grid, normals interpolated from the stored vertex normals.
    /// </summary>
    Flat,

    /// <summary>
    /// The refined look's: a cubic patch per fine triangle through the three samples, its edges shaped by the samples
    /// further along their lattice lines.
    /// </summary>
    Smooth,
}

/// <summary>
/// The terrain's surface, without Godot (renderer.md §10.2): the one height function of the mesh builder, object
/// placement and picking. Heights sit on the fine vertex grid, a triangular lattice (odd rows half a step to the right);
/// positions are in Godot's axes (the original's z negated).
/// <para>
/// Points are addressed in grid space (<c>u</c>, <c>row</c>): <c>row</c> the vertex row, <c>u</c> the column with odd rows'
/// half step added, so that <c>x = u · stepX + originX</c> and the original's <c>z = row · stepZ + originZ</c>.
/// </para>
/// <para>
/// The smooth surface (the maintainer's formula, 2026-10-15): every fine-triangle edge lies on one of the lattice's three
/// lines. Along an edge A → B the height is a cubic Hermite curve whose slopes come from the samples next in line,
/// <c>P₋₁ = A − (B − A)</c> and <c>P₂ = B + (B − A)</c> (Catmull-Rom: <c>m_A = (h(B) − h(P₋₁)) / 2</c>,
/// <c>m_B = (h(P₂) − h(A)) / 2</c> per step; one-sided at the map's border), limited monotonically (Fritsch–Carlson: a
/// vertex whose two secants on the line differ in sign or one is zero gets slope 0, otherwise at most three times the
/// smaller secant). So an edge depends only on its own line's samples (neighbouring triangles meet without cracks), never
/// overshoots, a level plot stays level, a straight ramp stays straight and a ridge along one line stays sharp across it.
/// Inside, the cubic Bézier triangle with exactly those edges (edge controls a third of the way along, from the Hermite
/// slopes), its centre control by the PN-triangle rule and limited to the corners' range.
/// </para>
/// <para>
/// Normals: at a grid vertex the average of the surrounding patches' normals there (from their derivatives); between the
/// vertices the PN-triangle quadratic normal field over those, which is continuous across the edges, so the light is
/// smooth while it still follows the curvature inside a triangle.
/// </para>
/// </summary>
public sealed class TerrainSurface
{
    readonly float[] heights;       // world heights per grid vertex
    // the smooth surface's vertex normals, made on first use: x and z as signed 16-bit fractions in one int (y follows, the
    // normals point up), a third of three floats on a large map (a 1024 x 1024 map: 64 MB instead of 192) and closer than
    // anything that reads them keeps (the textures take 8 bits). The stored normals (the original's) are worked out where
    // they are read: four samples each
    int[]? smoothNormals;
    readonly object smoothLock = new();

    public int VertexWidth { get; }
    public int VertexHeight { get; }
    public float StepX { get; }
    public float StepZ { get; }
    public float HeightScale { get; }
    public float OriginX { get; }
    public float OriginZ { get; }

    /// <param name="map">the map</param>
    /// <param name="scaling"><c>graphics.xml &lt;Map scaling&gt;</c>: step x, height scale, step z</param>
    public TerrainSurface(S2mMap map, (float X, float Height, float Z) scaling)
    {
        (StepX, HeightScale, StepZ) = scaling;
        VertexWidth = map.VertexWidth;
        VertexHeight = map.VertexHeight;
        OriginX = -(VertexWidth - 1) * StepX / 2;
        OriginZ = -(VertexHeight - 1) * StepZ / 2;
        heights = new float[VertexWidth * VertexHeight];
        for (int i = 0; i < heights.Length; i++) heights[i] = map.Heights[i] * HeightScale;
    }

    /// <summary>
    /// How far a height sample reaches into the surface's derived values, in grid vertices: a stored normal reads the
    /// samples one step away, a smooth normal the patches around its vertex, whose edge slopes read the samples two
    /// lattice steps away (two rows, and up to three columns with the odd rows' half step).
    /// </summary>
    public const int Reach = 3;

    /// <summary>
    /// Takes new heights over an inclusive rectangle of grid vertices (<c>MapChanged(Heights, rect)</c>, docs/remake/renderer.md
    /// §10.2): the samples inside it from the map's heights; then, around the samples that really changed (the original's
    /// rectangle carries a margin of 16 vertices, S 00672df0), the smooth normals, once made, as far as the samples reach
    /// (<see cref="Reach"/>), on workers (the stored normals are worked out where they are read). Returns the rectangle of grid vertices around which the surface may
    /// have changed: the changed samples' rectangle grown by <see cref="Reach"/> and one more vertex (a point depends on its
    /// fine triangle's corners), clamped to the grid; empty (<c>X0 &gt; X1</c>) when no sample changed.
    /// <para>
    /// Runs on the main thread while workers may read the surface: the samples and the smooth normals are written in place,
    /// and readers take no lock (the smooth normals' lock only guards their first computation), so a reader during the
    /// update may see a mix of old and new values inside the returned rectangle and nowhere else. Every such reader is to
    /// be run again over it and its result dropped: the terrain's normal patches are versioned by the changes they overlap
    /// (<see cref="TerrainNormals"/>).
    /// </para>
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) UpdateHeights(int[] mapHeights, int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
        x1 = Math.Min(VertexWidth - 1, x1); y1 = Math.Min(VertexHeight - 1, y1);
        int cx0 = int.MaxValue, cy0 = int.MaxValue, cx1 = int.MinValue, cy1 = int.MinValue;
        for (int vy = y0; vy <= y1; vy++)
            for (int vx = x0; vx <= x1; vx++)
            {
                int i = vy * VertexWidth + vx;
                float h = mapHeights[i] * HeightScale;
                if (h == heights[i]) continue;
                heights[i] = h;
                cx0 = Math.Min(cx0, vx); cy0 = Math.Min(cy0, vy); cx1 = Math.Max(cx1, vx); cy1 = Math.Max(cy1, vy);
            }
        if (cx0 > cx1) return (0, 0, -1, -1);
        int gx0 = Math.Max(0, cx0 - Reach), gy0 = Math.Max(0, cy0 - Reach);
        int gx1 = Math.Min(VertexWidth - 1, cx1 + Reach), gy1 = Math.Min(VertexHeight - 1, cy1 + Reach);
        lock (smoothLock)
            if (smoothNormals is { } sn)
                Parallel.For(gy0, gy1 + 1, ParallelWork.Options, vy =>
                {
                    for (int vx = gx0; vx <= gx1; vx++) sn[vy * VertexWidth + vx] = Pack(SmoothNormalOf(vx, vy));
                });
        return (Math.Max(0, gx0 - 1), Math.Max(0, gy0 - 1), Math.Min(VertexWidth - 1, gx1 + 1), Math.Min(VertexHeight - 1, gy1 + 1));
    }

    /// <summary>
    /// A grid vertex's height.
    /// </summary>
    public float Sample(int vx, int vy) => heights[vy * VertexWidth + vx];

    /// <summary>
    /// A grid vertex's stored normal (unit length).
    /// </summary>
    public Vector3 StoredNormal(int vx, int vy)
    {
        // the original's (S 006c0410): the slope along the row from the two row neighbours, across the rows from the
        // neighbouring rows' heights at the vertex's x
        int vw = VertexWidth, vh = VertexHeight;
        float x = X(vx + 0.5f * (vy & 1)), y = Sample(vx, vy);
        int l = Math.Max(vx - 1, 0), r = Math.Min(vx + 1, vw - 1);
        float xl = X(l + 0.5f * (vy & 1)), xr = X(r + 0.5f * (vy & 1));
        float zUp = vy > 0 ? RowHeight(vy - 1, x) : y, zDn = vy < vh - 1 ? RowHeight(vy + 1, x) : y;
        float dx = (Sample(r, vy) - Sample(l, vy)) / Math.Max(xr - xl, 1e-6f);
        float dzD3d = (zDn - zUp) / (2 * StepZ);                     // along the original's +z
        return Vector3.Normalize(new Vector3(-dx, 1, dzD3d));       // Godot z = -D3D z
    }

    /// <summary>
    /// A grid vertex's normal on the smooth surface: the average of the surrounding patches' normals there.
    /// </summary>
    public Vector3 SmoothNormal(int vx, int vy) => Unpack(SmoothNormals()[vy * VertexWidth + vx]);

    // a unit normal that points up as x and z in 16 bits each, and back
    static int Pack(Vector3 n) =>
        (ushort)(short)MathF.Round(Math.Clamp(n.X, -1, 1) * short.MaxValue) | (int)(ushort)(short)MathF.Round(Math.Clamp(n.Z, -1, 1) * short.MaxValue) << 16;

    static Vector3 Unpack(int packed)
    {
        float x = (short)(packed & 0xffff) / (float)short.MaxValue, z = (short)(packed >> 16) / (float)short.MaxValue;
        return new Vector3(x, MathF.Sqrt(MathF.Max(0, 1 - x * x - z * z)), z);
    }

    /// <summary>
    /// A grid vertex's place in grid space.
    /// </summary>
    public static Vector2 GridPoint(int vx, int vy) => new(vx + 0.5f * (vy & 1), vy);

    /// <summary>
    /// The Godot x of a grid-space point.
    /// </summary>
    public float X(float u) => u * StepX + OriginX;

    /// <summary>
    /// The Godot z of a grid row (the original's z negated).
    /// </summary>
    public float Z(float row) => -(row * StepZ + OriginZ);

    /// <summary>
    /// The grid-space point of a Godot x, z.
    /// </summary>
    public Vector2 ToGrid(float x, float z) => new((x - OriginX) / StepX, (-z - OriginZ) / StepZ);

    /// <summary>
    /// The map's extent in Godot's x and z: (x0, z0) the smaller corner, (x1, z1) the larger.
    /// </summary>
    public (Vector2 Min, Vector2 Max) Extent =>
        (new Vector2(OriginX, Z(VertexHeight - 1)), new Vector2(X(VertexWidth - 1 + 0.5f), Z(0)));

    /// <summary>
    /// The height at a Godot x, z, clamped to the map.
    /// </summary>
    public float HeightAt(float x, float z, SurfaceMode mode) => At(ToGrid(x, z), mode).Height;

    /// <summary>
    /// The normal at a Godot x, z (unit length).
    /// </summary>
    public Vector3 NormalAt(float x, float z, SurfaceMode mode) => At(ToGrid(x, z), mode).Normal;

    /// <summary>
    /// The surface at a grid-space point: its height and its normal (unit length). In <see cref="SurfaceMode.Flat"/> the
    /// normal is the stored vertex normals interpolated across the fine triangle, as the original draws it.
    /// </summary>
    public (float Height, Vector3 Normal) At(Vector2 p, SurfaceMode mode)
    {
        Locate(p, out var ia, out var ib, out var ic, out float wa, out float wb, out float wc);
        if (mode == SurfaceMode.Flat)
        {
            float h = wa * Sample(ia.X, ia.Y) + wb * Sample(ib.X, ib.Y) + wc * Sample(ic.X, ic.Y);
            var n = wa * StoredNormal(ia.X, ia.Y) + wb * StoredNormal(ib.X, ib.Y) + wc * StoredNormal(ic.X, ic.Y);
            return (h, Vector3.Normalize(n));
        }
        var patch = new Patch(this, ia, ib, ic);
        return (patch.Height(wa, wb, wc), NormalField(ia, ib, ic, wa, wb, wc));
    }

    /// <summary>
    /// The fine triangle under a grid-space point and the point's barycentric weights in it (corners as grid vertices),
    /// the same split as the drawn triangles (renderer.md §10.1): in skewed coordinates, even rows split each square
    /// along the diagonal from (1, 0) to (0, 1), odd rows from (0, 0) to (1, 1).
    /// </summary>
    public void Locate(Vector2 p, out (int X, int Y) a, out (int X, int Y) b, out (int X, int Y) c,
        out float wa, out float wb, out float wc) =>
        Locate(p, VertexWidth, VertexHeight, out a, out b, out c, out wa, out wb, out wc);

    /// <summary>
    /// A terrain level's surface at a grid-space point, as the terrain draws the level (<see cref="TerrainMesher.BuildBlock"/>,
    /// renderer.md §10.3): the level splits every cell triangle's edges <paramref name="resolution"/> times, so its vertices
    /// are the fine grid's lattice scaled by <c>4 / resolution</c> grid steps (4: the fine grid itself, 2: every second fine
    /// vertex, 1: the cell corners), placed on the surface in <paramref name="mode"/> and flat between them. Returns the
    /// height there; <paramref name="corners"/> gets the level's triangle under the point (grid space) and
    /// <paramref name="weights"/> the point's weights on its corners.
    /// </summary>
    public float LevelHeight(Vector2 p, int resolution, SurfaceMode mode, Span<Vector2> corners, Span<float> weights)
    {
        LevelTriangle(p, resolution, corners, weights);
        float h = 0;
        for (int k = 0; k < 3; k++) h += weights[k] * Height(corners[k], mode);
        return h;
    }

    /// <summary>
    /// The surface's height at a grid-space point (<see cref="At"/> without the normal).
    /// </summary>
    public float Height(Vector2 p, SurfaceMode mode)
    {
        Locate(p, out var ia, out var ib, out var ic, out float wa, out float wb, out float wc);
        if (mode == SurfaceMode.Flat) return wa * Sample(ia.X, ia.Y) + wb * Sample(ib.X, ib.Y) + wc * Sample(ic.X, ic.Y);
        return new Patch(this, ia, ib, ic).Height(wa, wb, wc);
    }

    /// <summary>
    /// The triangle of a terrain level under a grid-space point (<see cref="LevelHeight"/>): its corners in grid space and
    /// the point's weights on them.
    /// </summary>
    public void LevelTriangle(Vector2 p, int resolution, Span<Vector2> corners, Span<float> weights)
    {
        float spacing = 4f / resolution;
        int width = (int)((VertexWidth - 1) / spacing) + 1, height = (int)((VertexHeight - 1) / spacing) + 1;
        Locate(p / spacing, width, height, out var a, out var b, out var c, out weights[0], out weights[1], out weights[2]);
        corners[0] = spacing * GridPoint(a.X, a.Y);
        corners[1] = spacing * GridPoint(b.X, b.Y);
        corners[2] = spacing * GridPoint(c.X, c.Y);
    }

    // Locate on a lattice of the fine grid's shape with width × height vertices
    static void Locate(Vector2 p, int width, int height, out (int X, int Y) a, out (int X, int Y) b, out (int X, int Y) c,
        out float wa, out float wb, out float wc)
    {
        float fy = Math.Clamp(p.Y, 0, height - 1);
        int r = Math.Min((int)fy, height - 2);
        float t = Math.Clamp(fy - r, 0, 1);
        bool even = (r & 1) == 0;
        float s = even ? p.X - 0.5f * t : p.X - 0.5f * (1 - t);
        s = Math.Clamp(s, 0, width - 1);
        int i = Math.Min((int)s, width - 2);
        float sf = Math.Clamp(s - i, 0, 1);
        if (even)
        {
            if (sf + t <= 1) { a = (i, r); b = (i + 1, r); c = (i, r + 1); wa = 1 - sf - t; wb = sf; wc = t; }
            else { a = (i + 1, r + 1); b = (i, r + 1); c = (i + 1, r); wa = sf + t - 1; wb = 1 - sf; wc = 1 - t; }
        }
        else
        {
            if (sf >= t) { a = (i, r); b = (i + 1, r); c = (i + 1, r + 1); wa = 1 - sf; wb = sf - t; wc = t; }
            else { a = (i, r); b = (i + 1, r + 1); c = (i, r + 1); wa = 1 - t; wb = sf; wc = t - sf; }
        }
    }

    // ── The smooth surface ──────────────────────────────────────────────────────────────────────────────────────

    bool Inside(int vx, int vy) => vx >= 0 && vy >= 0 && vx < VertexWidth && vy < VertexHeight;

    // the grid vertex at a grid-space point (u, row) on the lattice
    static (int X, int Y) Vertex(Vector2 g) { int vy = (int)MathF.Round(g.Y); return ((int)MathF.Round(g.X - 0.5f * (vy & 1)), vy); }

    /// <summary>
    /// The Hermite slope at vertex <c>a</c> toward its lattice neighbour <c>b</c>, per step: Catmull-Rom from the sample
    /// before <c>a</c> on the line and <c>b</c>, limited monotonically (Fritsch–Carlson); one-sided at the map's border.
    /// </summary>
    float Slope((int X, int Y) a, (int X, int Y) b)
    {
        var ga = GridPoint(a.X, a.Y);
        var before = Vertex(ga - (GridPoint(b.X, b.Y) - ga));
        float ha = Sample(a.X, a.Y), forward = Sample(b.X, b.Y) - ha;
        if (!Inside(before.X, before.Y)) return forward;
        float back = ha - Sample(before.X, before.Y);
        if (back * forward <= 0) return 0;
        float m = (back + forward) / 2;
        float limit = 3 * MathF.Min(MathF.Abs(back), MathF.Abs(forward));
        return Math.Clamp(m, -limit, limit);
    }

    /// <summary>
    /// The lattice's three line directions in grid space, as <see cref="LatticeSlopes"/> orders them.
    /// </summary>
    public static readonly Vector2[] LineDirections = { new(1, 0), new(0.5f, 1), new(-0.5f, 1) };

    /// <summary>
    /// A grid vertex's Hermite slopes along the lattice's three lines (<see cref="LineDirections"/>), as the terrain on the
    /// graphics processor reads them to shape the smooth surface (renderer.md §10.6): per direction d the slope toward the
    /// neighbour at +d; toward the neighbour at −d the slope is its negative, since the two secants swap and change sign (exact in
    /// floating point). Where the neighbour at +d lies outside the map, the negative of the one-sided slope toward −d; 0 where
    /// both do.
    /// </summary>
    public Vector3 LatticeSlopes(int vx, int vy)
    {
        var g = GridPoint(vx, vy);
        Span<float> s = stackalloc float[3];
        for (int k = 0; k < 3; k++)
        {
            var plus = Vertex(g + LineDirections[k]);
            var minus = Vertex(g - LineDirections[k]);
            s[k] = Inside(plus.X, plus.Y) ? Slope((vx, vy), plus) : Inside(minus.X, minus.Y) ? -Slope((vx, vy), minus) : 0;
        }
        return new Vector3(s[0], s[1], s[2]);
    }

    /// <summary>
    /// One fine triangle's cubic patch: the corners, the edge controls from the Hermite slopes and the centre control.
    /// </summary>
    readonly struct Patch
    {
        readonly float ha, hb, hc, b210, b120, b021, b012, b102, b201, b111;
        public readonly Vector2 Pa, Pb, Pc;     // corners in Godot's x, z

        public Patch(TerrainSurface s, (int X, int Y) a, (int X, int Y) b, (int X, int Y) c)
        {
            ha = s.Sample(a.X, a.Y); hb = s.Sample(b.X, b.Y); hc = s.Sample(c.X, c.Y);
            // a Hermite edge from p to q: its controls a third of the way along (b = corner + slope / 3, per step)
            b210 = ha + s.Slope(a, b) / 3; b120 = hb + s.Slope(b, a) / 3;
            b021 = hb + s.Slope(b, c) / 3; b012 = hc + s.Slope(c, b) / 3;
            b102 = hc + s.Slope(c, a) / 3; b201 = ha + s.Slope(a, c) / 3;
            float e = (b210 + b120 + b021 + b012 + b102 + b201) / 6, v = (ha + hb + hc) / 3;
            b111 = Math.Clamp(e + (e - v) / 2, MathF.Min(ha, MathF.Min(hb, hc)), MathF.Max(ha, MathF.Max(hb, hc)));
            Pa = s.XZ(a); Pb = s.XZ(b); Pc = s.XZ(c);
        }

        public float Height(float u, float v, float w) =>
            ha * u * u * u + hb * v * v * v + hc * w * w * w
            + 3 * b210 * u * u * v + 3 * b120 * u * v * v + 3 * b201 * u * u * w
            + 3 * b021 * v * v * w + 3 * b102 * u * w * w + 3 * b012 * v * w * w + 6 * b111 * u * v * w;

        /// <summary>
        /// The normal from the patch's derivative at barycentric weights (unit length).
        /// </summary>
        public Vector3 Normal(float u, float v, float w)
        {
            float du = 3 * ha * u * u + 6 * b210 * u * v + 3 * b120 * v * v + 6 * b201 * u * w + 3 * b102 * w * w + 6 * b111 * v * w;
            float dv = 3 * hb * v * v + 6 * b120 * u * v + 3 * b210 * u * u + 6 * b021 * v * w + 3 * b012 * w * w + 6 * b111 * u * w;
            float dw = 3 * hc * w * w + 6 * b102 * u * w + 3 * b201 * u * u + 6 * b012 * v * w + 3 * b021 * v * v + 6 * b111 * u * v;
            float fu = du - dw, fv = dv - dw;        // dh/du and dh/dv with w = 1 - u - v
            // x, z = pc + u (pa - pc) + v (pb - pc): solve J^T g = (fu, fv)
            var e1 = Pa - Pc; var e2 = Pb - Pc;
            float det = e1.X * e2.Y - e1.Y * e2.X;
            var g = MathF.Abs(det) < 1e-12f ? Vector2.Zero
                : new Vector2((fu * e2.Y - fv * e1.Y) / det, (fv * e1.X - fu * e2.X) / det);
            return Vector3.Normalize(new Vector3(-g.X, 1, -g.Y));
        }
    }

    Vector2 XZ((int X, int Y) v) => new(X(v.X + 0.5f * (v.Y & 1)), Z(v.Y));

    Vector3 Position((int X, int Y) v) => new(X(v.X + 0.5f * (v.Y & 1)), Sample(v.X, v.Y), Z(v.Y));

    /// <summary>
    /// The PN-triangle quadratic normal field over the vertex normals of a fine triangle (unit length).
    /// </summary>
    Vector3 NormalField((int X, int Y) a, (int X, int Y) b, (int X, int Y) c, float u, float v, float w)
    {
        var sn = SmoothNormals();
        Vector3 na = Unpack(sn[a.Y * VertexWidth + a.X]), nb = Unpack(sn[b.Y * VertexWidth + b.X]), nc = Unpack(sn[c.Y * VertexWidth + c.X]);
        Vector3 pa = Position(a), pb = Position(b), pc = Position(c);
        static Vector3 Mid(Vector3 p0, Vector3 n0, Vector3 p1, Vector3 n1)
        {
            var d = p1 - p0;
            float vij = 2 * Vector3.Dot(d, n0 + n1) / Vector3.Dot(d, d);
            var m = n0 + n1 - vij * d;
            return m.LengthSquared() < 1e-12f ? Vector3.Normalize(n0 + n1) : Vector3.Normalize(m);
        }
        var n = na * (u * u) + nb * (v * v) + nc * (w * w)
                + Mid(pa, na, pb, nb) * (u * v) + Mid(pb, nb, pc, nc) * (v * w) + Mid(pc, nc, pa, na) * (w * u);
        return Vector3.Normalize(n);
    }

    /// <summary>
    /// The smooth surface's vertex normals: per grid vertex the average of the normals its surrounding patches have there.
    /// </summary>
    // the six lattice neighbours of a grid vertex in turn (one allocation, not one per vertex)
    static readonly Vector2[] LatticeNeighbours =
        { new(1, 0), new(0.5f, 1), new(-0.5f, 1), new(-1, 0), new(-0.5f, -1), new(0.5f, -1) };

    // asked per sample point (a street's vertices, the normal texture's texels): the made array without an allocation. The
    // making is a method of its own, since a method with a lambda allocates the lambda's closure where it begins, made or not
    int[] SmoothNormals() => smoothNormals ?? MakeSmoothNormals();

    int[] MakeSmoothNormals()
    {
        lock (smoothLock)
        {
            if (smoothNormals is { } d2) return d2;
            var result = new int[heights.Length];
            Parallel.For(0, VertexHeight, ParallelWork.Options, vy =>
            {
                for (int vx = 0; vx < VertexWidth; vx++) result[vy * VertexWidth + vx] = Pack(SmoothNormalOf(vx, vy));
            });
            smoothNormals = result;
            return result;
        }
    }

    // one grid vertex's smooth normal: the six lattice neighbours in turn, each two consecutive ones closing a triangle
    // with the vertex
    Vector3 SmoothNormalOf(int vx, int vy)
    {
        var g = GridPoint(vx, vy);
        var dirs = LatticeNeighbours;
        var sum = Vector3.Zero;
        for (int k = 0; k < 6; k++)
        {
            var p = Vertex(g + dirs[k]); var q = Vertex(g + dirs[(k + 1) % 6]);
            if (!Inside(p.X, p.Y) || !Inside(q.X, q.Y)) continue;
            sum += new Patch(this, (vx, vy), p, q).Normal(1, 0, 0);
        }
        return sum == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(sum);
    }

    // The height along a vertex row at a Godot x, linear between the row's vertices (clamped to the row).
    float RowHeight(int vy, float x)
    {
        float fx = (x - OriginX) / StepX - 0.5f * (vy & 1);
        int c0 = Math.Clamp((int)MathF.Floor(fx), 0, VertexWidth - 1), c1 = Math.Min(c0 + 1, VertexWidth - 1);
        float t = Math.Clamp(fx - c0, 0, 1);
        return Sample(c0, vy) + (Sample(c1, vy) - Sample(c0, vy)) * t;
    }

    // ── The baked normal texture ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The smooth surface's normals over the map's extent at <c>perStep</c> texels per fine-grid step (renderer.md §10.2:
    /// the light of the cheap settings follows the curvature without more triangles), as two bytes per texel: the
    /// normal's x and z mapped from −1 .. 1 to 0 .. 255 (y follows, the normals point up). Row 0 is the extent's smaller
    /// z. Made once on the CPU (and again where heights change).
    /// </summary>
    public (int Width, int Height, byte[] Texels) BakeNormals(int perStep)
    {
        var (w, h) = NormalTextureSize(perStep);
        var texels = new byte[w * h * 2];
        BakeNormals(perStep, texels, 0, 0, w - 1, h - 1);
        return (w, h, texels);
    }

    /// <summary>
    /// The baked normal texture's size at <c>perStep</c> texels per fine-grid step.
    /// </summary>
    public (int Width, int Height) NormalTextureSize(int perStep)
    {
        var (min, max) = Extent;
        return (Math.Max(1, (int)MathF.Ceiling((max.X - min.X) / StepX * perStep)),
                Math.Max(1, (int)MathF.Ceiling((max.Y - min.Y) / StepZ * perStep)));
    }

    /// <summary>
    /// The texels of the baked normal texture (<see cref="NormalTextureSize"/>) that cover an inclusive rectangle of grid
    /// vertices, one texel of margin added for the filtering, clamped to the texture: the part to bake again where heights
    /// changed (renderer.md §10.2), the rectangle <see cref="UpdateHeights"/> returns. Empty (<c>I0 &gt; I1</c>) for an empty
    /// rectangle.
    /// </summary>
    public (int I0, int J0, int I1, int J1) NormalTexels(int perStep, int x0, int y0, int x1, int y1)
    {
        if (x0 > x1 || y0 > y1) return (0, 0, -1, -1);
        var (w, h) = NormalTextureSize(perStep);
        var (min, max) = Extent;
        // the vertices' Godot x reach half a step further on odd rows; z runs against the rows
        float gx0 = X(x0), gx1 = X(x1 + 0.5f), gzLo = Z(y1), gzHi = Z(y0);
        int i0 = (int)MathF.Floor((gx0 - min.X) / (max.X - min.X) * w) - 1, i1 = (int)MathF.Ceiling((gx1 - min.X) / (max.X - min.X) * w) + 1;
        int j0 = (int)MathF.Floor((gzLo - min.Y) / (max.Y - min.Y) * h) - 1, j1 = (int)MathF.Ceiling((gzHi - min.Y) / (max.Y - min.Y) * h) + 1;
        return (Math.Max(0, i0), Math.Max(0, j0), Math.Min(w - 1, i1), Math.Min(h - 1, j1));
    }

    /// <summary>
    /// Bakes an inclusive rectangle of texels of the normal texture into <c>texels</c> (the whole texture's bytes, its size
    /// <see cref="NormalTextureSize"/>): the same values a whole bake gives there, so a patch after a height change equals a
    /// bake of the whole map.
    /// </summary>
    public void BakeNormals(int perStep, byte[] texels, int i0, int j0, int i1, int j1)
    {
        var (w, h) = NormalTextureSize(perStep);
        if (texels.Length != w * h * 2) throw new ArgumentException($"{texels.Length} bytes for a {w} × {h} RG8 texture", nameof(texels));
        var (min, max) = Extent;
        SmoothNormals();
        Parallel.For(Math.Max(0, j0), Math.Min(h - 1, j1) + 1, ParallelWork.Options, j =>
        {
            float z = min.Y + (j + 0.5f) / h * (max.Y - min.Y);
            for (int i = Math.Max(0, i0); i <= Math.Min(w - 1, i1); i++)
            {
                float x = min.X + (i + 0.5f) / w * (max.X - min.X);
                var n = NormalAt(x, z, SurfaceMode.Smooth);
                texels[(j * w + i) * 2] = (byte)Math.Clamp(MathF.Round((n.X * 0.5f + 0.5f) * 255), 0, 255);
                texels[(j * w + i) * 2 + 1] = (byte)Math.Clamp(MathF.Round((n.Z * 0.5f + 0.5f) * 255), 0, 255);
            }
        });
    }
}
