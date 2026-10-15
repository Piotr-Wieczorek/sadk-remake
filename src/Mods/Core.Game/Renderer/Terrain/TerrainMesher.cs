using System.Numerics;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// One terrain pattern record (the original's <c>TerrainPatternRecord</c>): a map pattern id with the
/// <c>&lt;Pattern&gt;</c> it draws with.
/// </summary>
public sealed class TerrainRecord
{
    /// <summary>
    /// The map's pattern id (a <c>pa_*</c> property id).
    /// </summary>
    public int MapPatternId { get; init; }

    /// <summary>
    /// The pattern (<c>terrain_static_data.xml</c>), or null when the id has none: its cells are not drawn.
    /// </summary>
    public TerrainPattern? Pattern { get; init; }

    /// <summary>
    /// The pattern whose textures it uses: the one its <c>alias</c> names, or itself.
    /// </summary>
    public TerrainPattern? TextureSource { get; init; }

    /// <summary>
    /// The blend rank: the pattern's position in <c>terrain_static_data.xml</c>; -1 without a pattern.
    /// </summary>
    public int Rank => Pattern?.Rank ?? -1;

    /// <summary>
    /// The draw order of the blend layers: patterns without an alias by rank, then aliased ones in the order the map
    /// first uses them (<c>CTerrainPatternManager</c> S 006bb3a0; "the map's pattern list" read as first use [inferred]).
    /// </summary>
    public int Order { get; internal set; }
}

/// <summary>
/// One surface of a terrain region: the solid or the blend patches of one pattern, as vertex and index arrays in
/// Godot's axes (the original's z negated). Positions, normals and tangents are 3 and 4 floats per vertex.
/// </summary>
public sealed class TerrainSurface
{
    public int Region { get; init; }
    public int MapPatternId { get; init; }

    /// <summary>
    /// True for a blend surface (alpha-blended through the pattern's transition mask over the lower patterns).
    /// </summary>
    public bool Blend { get; init; }

    public Vector3[] Positions { get; init; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; init; } = Array.Empty<Vector3>();

    /// <summary>
    /// x, y, z and the binormal sign (always 1) per vertex.
    /// </summary>
    public float[] Tangents { get; init; } = Array.Empty<float>();

    /// <summary>
    /// The under-water tint per vertex (r, g, b, a); white above the water.
    /// </summary>
    public Vector4[] Colors { get; init; } = Array.Empty<Vector4>();

    /// <summary>
    /// The transition mask's coordinates (blend surfaces only).
    /// </summary>
    public Vector2[] Uv2 { get; init; } = Array.Empty<Vector2>();

    public int[] Indices { get; init; } = Array.Empty<int>();
}

/// <summary>
/// The terrain's mesh data: the records, and the surfaces per region in draw order (solid surfaces by record order,
/// then blend surfaces by record order).
/// </summary>
public sealed class TerrainMeshData
{
    public required IReadOnlyDictionary<int, TerrainRecord> Records { get; init; }
    public required IReadOnlyList<TerrainSurface> Surfaces { get; init; }

    /// <summary>
    /// The number of regions across the map (a region's index is <c>row * RegionsX + column</c>).
    /// </summary>
    public int RegionsX { get; init; }
    public int RegionsY { get; init; }

    public int VertexCount => Surfaces.Sum(s => s.Positions.Length);
    public int TriangleCount => Surfaces.Sum(s => s.Indices.Length / 3);
}

/// <summary>
/// Builds the terrain like the original's <c>CLandscape</c> (sadk-resurrected docs/sim/rendering.md §3.3,
/// docs/remake/renderer.md §10.1), without Godot: per 4 × 4 cell block, solid and blend patches per pattern. A patch is
/// one triangle of a cell quad, subdivided four times on the vertex grid (16 flat triangles). A triangle whose three
/// corners have the pattern, or which has the pattern at one or two corners and no lower-ranked pattern, is solid; a
/// pattern that is not the block's lowest is also laid as a blend patch over every triangle where it holds one or two
/// corners, with the transition mask centred on the corner that differs.
/// <para>
/// The surfaces are grouped per region of <c>regionBlocks</c> × <c>regionBlocks</c> blocks and per pattern, so that the
/// renderer can leave out the regions outside a view (the remake's batching, renderer.md §4.3).
/// </para>
/// </summary>
public sealed class TerrainMesher
{
    readonly S2mMap m;
    readonly float stepX, heightScale, stepZ, originX, originZ;
    readonly Dictionary<int, TerrainRecord> records = new();
    Vector3[] normals = Array.Empty<Vector3>();
    Vector4[] tint = Array.Empty<Vector4>();

    /// <summary>
    /// The records by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records => records;

    /// <param name="map">the map</param>
    /// <param name="scaling"><c>graphics.xml &lt;Map scaling&gt;</c>: step x, height scale, step z</param>
    /// <param name="patternOf">the pattern a map pattern id draws with (by the registry's gfx name), or null</param>
    /// <param name="textureSource">the pattern whose textures a pattern uses (its alias, or itself)</param>
    public TerrainMesher(S2mMap map, (float X, float Height, float Z) scaling, Func<int, TerrainPattern?> patternOf,
        Func<TerrainPattern, TerrainPattern> textureSource)
    {
        m = map;
        (stepX, heightScale, stepZ) = scaling;
        originX = -(map.VertexWidth - 1) * stepX / 2;
        originZ = -(map.VertexHeight - 1) * stepZ / 2;
        var used = new List<int>();
        foreach (var id in m.Patterns)
        {
            if (records.ContainsKey(id)) continue;
            var p = patternOf(id);
            records[id] = new TerrainRecord { MapPatternId = id, Pattern = p, TextureSource = p is null ? null : textureSource(p) };
            used.Add(id);
        }
        int order = 0;
        foreach (var r in records.Values.Where(r => r.Pattern is { Alias: null }).OrderBy(r => r.Rank)) r.Order = order++;
        foreach (var id in used) if (records[id].Pattern is { Alias: not null }) records[id].Order = order++;
    }

    // ── Geometry (the same formulas as MapGeometry, in System.Numerics) ─────────────────────────────────────────
    float D3DX(int vx, int vy) => vx * stepX + originX + ((vy & 1) != 0 ? stepX / 2 : 0);
    float D3DZ(int vy) => vy * stepZ + originZ;

    /// <summary>
    /// A vertex's position in Godot's axes.
    /// </summary>
    public Vector3 Vertex(int vx, int vy) => new(D3DX(vx, vy), m.HeightAt(vx, vy) * heightScale, -D3DZ(vy));

    /// <summary>
    /// The height along a vertex row at the original's x, linear between the row's vertices (clamped to the row).
    /// </summary>
    float RowHeight(int vy, float x)
    {
        float fx = (x - originX - ((vy & 1) != 0 ? stepX / 2 : 0)) / stepX;
        int c0 = Math.Clamp((int)MathF.Floor(fx), 0, m.VertexWidth - 1), c1 = Math.Min(c0 + 1, m.VertexWidth - 1);
        float t = Math.Clamp(fx - c0, 0, 1);
        return (m.HeightAt(c0, vy) + (m.HeightAt(c1, vy) - m.HeightAt(c0, vy)) * t) * heightScale;
    }

    int Rank(int patternId) => records[patternId].Rank;

    /// <summary>
    /// The mesh data. <c>water</c> gives the under-water tint's shallow and deep colours; without a preset (graphics.xml
    /// has no <c>&lt;WaterProperty&gt;</c>) the ground under water has no tint.
    /// </summary>
    public TerrainMeshData Build(WaterPreset? water, int regionBlocks)
    {
        if (regionBlocks < 1) throw new ArgumentOutOfRangeException(nameof(regionBlocks));
        ComputeNormals();
        ComputeTint(water);
        var solids = new Dictionary<(int Region, int Pattern), Builder>();
        var blends = new Dictionary<(int Region, int Pattern), Builder>();
        int W = m.Width, H = m.Height;
        int regionsX = (W + 4 * regionBlocks - 1) / (4 * regionBlocks);
        int regionsY = (H + 4 * regionBlocks - 1) / (4 * regionBlocks);
        var distinct = new HashSet<int>();
        for (int by = 0; by * 4 < H; by++)
            for (int bx = 0; bx * 4 < W; bx++)
            {
                int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, W - 1), y1 = Math.Min(y0 + 4, H - 1);
                int region = by / regionBlocks * regionsX + bx / regionBlocks;
                distinct.Clear();
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) distinct.Add(m.Patterns[m.CellIndex(x, y)]);
                var ordered = distinct.OrderBy(Rank).ToList();
                int blockLowest = Rank(ordered[0]);
                foreach (int p in ordered)
                {
                    if (records[p].Pattern is null) continue;
                    int rp = Rank(p);
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                            for (int t = 0; t < 2; t++)
                            {
                                var c = Triangle(x, y, t);
                                int n = 0, minRank = int.MaxValue;
                                foreach (var cc in c)
                                {
                                    int id = m.Patterns[m.CellIndex(cc.X, cc.Y)];
                                    if (id == p) n++;
                                    minRank = Math.Min(minRank, Rank(id));
                                }
                                if (n == 3 || (n is 1 or 2 && rp <= minRank))
                                    AddSolid(Get(solids, (region, p)), c);
                                if (rp != blockLowest && n is 1 or 2)
                                {
                                    int bi = -1;
                                    for (int k = 0; k < 3; k++)
                                    {
                                        bool has = m.Patterns[m.CellIndex(c[k].X, c[k].Y)] == p;
                                        if (n == 1 ? has : !has) bi = k;
                                    }
                                    AddBlend(Get(blends, (region, p)), c, c[bi], n == 1);
                                }
                            }
                }
            }
        var surfaces = new List<TerrainSurface>();
        foreach (var (k, b) in solids.OrderBy(k => k.Key.Region).ThenBy(k => records[k.Key.Pattern].Order))
            surfaces.Add(b.ToSurface(k.Region, k.Pattern, blend: false));
        foreach (var (k, b) in blends.OrderBy(k => k.Key.Region).ThenBy(k => records[k.Key.Pattern].Order))
            surfaces.Add(b.ToSurface(k.Region, k.Pattern, blend: true));
        return new TerrainMeshData { Records = records, Surfaces = surfaces, RegionsX = regionsX, RegionsY = regionsY };
    }

    static Builder Get(Dictionary<(int, int), Builder> d, (int, int) key)
    {
        if (!d.TryGetValue(key, out var s)) d[key] = s = new Builder();
        return s;
    }

    /// <summary>
    /// The three corner cells of triangle t of quad (x, y), by row parity (tables S 007fad68 / S 007fad80).
    /// </summary>
    public static Cell[] Triangle(int x, int y, int t)
    {
        Cell c0 = new(x, y), c1 = new(x + 1, y), c2 = new(x, y + 1), c3 = new(x + 1, y + 1);
        if ((y & 1) == 0) return t == 0 ? new[] { c0, c1, c2 } : new[] { c2, c1, c3 };
        return t == 0 ? new[] { c0, c1, c3 } : new[] { c3, c2, c0 };
    }

    // A corner as (u, row) on the vertex grid, u = vx + 0.5 for odd rows (the true horizontal position).
    static (float u, int row) Corner(Cell c) => (4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// The 15 vertex-grid points of a triangle subdivided four times.
    /// </summary>
    public static (int vx, int vy)[] Points(Cell[] c)
    {
        var a = Corner(c[0]);
        var b = Corner(c[1]);
        var d = Corner(c[2]);
        var pts = new (int, int)[15];
        int k = 0;
        for (int j = 0; j <= 4; j++)
            for (int i = 0; i <= 4 - j; i++)
            {
                float u = a.u + (b.u - a.u) * i / 4f + (d.u - a.u) * j / 4f;
                int row = a.row + (b.row - a.row) * i / 4 + (d.row - a.row) * j / 4;
                pts[k++] = ((int)MathF.Round(u - 0.5f * (row & 1)), row);
            }
        return pts;
    }

    static int P(int i, int j) => j * (11 - j) / 2 + i;    // index of point (i, j) in Points()

    static IEnumerable<(int, int, int)> SmallTriangles()
    {
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4 - j; i++)
            {
                yield return (P(i, j), P(i + 1, j), P(i, j + 1));
                if (i + j < 3) yield return (P(i + 1, j), P(i + 1, j + 1), P(i, j + 1));
            }
    }

    /// <summary>
    /// The 16 small triangles of a subdivided patch, as indices into <see cref="Points"/>.
    /// </summary>
    public static readonly (int A, int B, int C)[] Small = SmallTriangles().ToArray();

    void AddSolid(Builder s, Cell[] c)
    {
        var pts = Points(c);
        Span<int> local = stackalloc int[15];
        for (int k = 0; k < 15; k++)
        {
            var (vx, vy) = pts[k];
            int gi = vy * m.VertexWidth + vx;
            if (!s.Remap.TryGetValue(gi, out int li))
            {
                li = s.Pos.Count;
                s.Remap[gi] = li;
                AddVertex(s, vx, vy, null);
            }
            local[k] = li;
        }
        AddTriangles(s, local);
    }

    void AddBlend(Builder s, Cell[] c, Cell blendCorner, bool oneCorner)
    {
        var pts = Points(c);
        var (bvx, bvy) = S2mMap.CellVertex(blendCorner.X, blendCorner.Y);
        float bx = D3DX(bvx, bvy), bz = D3DZ(bvy);
        int baseIdx = s.Pos.Count;
        Span<int> local = stackalloc int[15];
        float inv = 1f / (4 * stepX);                           // one over the cell width
        for (int k = 0; k < 15; k++)
        {
            var (vx, vy) = pts[k];
            // Transition mask coordinates (S 006bd940): two masks side by side, centred on the blend vertex.
            float u = ((D3DX(vx, vy) - bx) * inv + 1) * 0.25f + (oneCorner ? 0.5f : 0f);
            float v = ((D3DZ(vy) - bz) * inv + 1) * 0.5f;
            AddVertex(s, vx, vy, new Vector2(u, v));
            local[k] = baseIdx + k;
        }
        AddTriangles(s, local);
    }

    void AddVertex(Builder s, int vx, int vy, Vector2? uv2)
    {
        int gi = vy * m.VertexWidth + vx;
        s.Pos.Add(Vertex(vx, vy));
        var n = normals[gi];
        s.Nrm.Add(n);
        // Tangent (n x a) x n with the fixed axis a = unit X (S 006c0410).
        var t = Vector3.Normalize(Vector3.Cross(Vector3.Cross(n, Vector3.UnitX), n));
        s.Tan.Add(t.X); s.Tan.Add(t.Y); s.Tan.Add(t.Z); s.Tan.Add(1);
        s.Col.Add(tint[gi]);
        if (uv2 is { } u) s.Uv2.Add(u);
    }

    static void AddTriangles(Builder s, ReadOnlySpan<int> local)
    {
        foreach (var (a, b, c) in Small)
        {
            int ia = local[a], ib = local[b], ic = local[c];
            // Godot's front faces are clockwise seen from the camera: from above the normal must point down.
            var n = Vector3.Cross(s.Pos[ib] - s.Pos[ia], s.Pos[ic] - s.Pos[ia]);
            if (n.Y > 0) (ib, ic) = (ic, ib);
            s.Idx.Add(ia); s.Idx.Add(ib); s.Idx.Add(ic);
        }
    }

    // ── Per-vertex data ─────────────────────────────────────────────────────────────────────────────────────
    void ComputeNormals()
    {
        int vw = m.VertexWidth, vh = m.VertexHeight;
        normals = new Vector3[vw * vh];
        for (int vy = 0; vy < vh; vy++)
            for (int vx = 0; vx < vw; vx++)
            {
                var p = Vertex(vx, vy);
                var l = Vertex(Math.Max(vx - 1, 0), vy);
                var r = Vertex(Math.Min(vx + 1, vw - 1), vy);
                float zUp = vy > 0 ? RowHeight(vy - 1, p.X) : p.Y, zDn = vy < vh - 1 ? RowHeight(vy + 1, p.X) : p.Y;
                float dx = (r.Y - l.Y) / Math.Max(r.X - l.X, 1e-6f);
                float dzD3d = (zDn - zUp) / (2 * stepZ);           // along the original's +z
                normals[vy * vw + vx] = Vector3.Normalize(new Vector3(-dx, 1, dzD3d));   // Godot z = -D3D z
            }
    }

    /// <summary>
    /// The under-water ground tint (TerrainDrawBatch::ComputeUnderwaterTint S 006bd770), computed for every vertex as the
    /// original does; the shaders of the types that use it read it as the vertex colour. White above the water; below
    /// it the preset's shallow colour turning into its deep one, the alpha falling as the depth grows.
    /// The constants (the 0.05 offset, the 7-unit depth range, 0.97 above -10, the 0.07 floor below -0.1) are that
    /// function's. Without a preset, or one lacking the colours, every vertex is white (no tint).
    /// </summary>
    void ComputeTint(WaterPreset? water)
    {
        tint = new Vector4[m.Heights.Length];
        if (water?.ShallowColor is not { Length: >= 3 } sc || water.DeepColor is not { Length: >= 3 } dc)
        {
            Array.Fill(tint, Vector4.One);
            return;
        }
        var shallow = new Vector3(sc[0], sc[1], sc[2]);
        var deep = new Vector3(dc[0], dc[1], dc[2]);
        for (int i = 0; i < tint.Length; i++)
        {
            float y = m.Heights[i] * heightScale;
            float d = (y + 0.05f) / 7.0f;
            if (d >= 0) { tint[i] = Vector4.One; continue; }
            if (d <= -1) { tint[i] = Vector4.Zero; continue; }
            float t = Math.Clamp(-MathF.Sin(d * MathF.PI / 2), 0, 1);
            if (y > -10) t *= 0.97f;
            if (y < -0.1f) t = Math.Clamp(t, 0.07f, 1);
            var c = Vector3.Lerp(shallow, deep, t);
            tint[i] = new Vector4(c, 1 - t);
        }
    }

    /// <summary>
    /// The accumulators of one surface.
    /// </summary>
    sealed class Builder
    {
        public readonly List<Vector3> Pos = new(), Nrm = new();
        public readonly List<Vector4> Col = new();
        public readonly List<Vector2> Uv2 = new();
        public readonly List<float> Tan = new();
        public readonly List<int> Idx = new();
        public readonly Dictionary<int, int> Remap = new();   // vertex grid index → local index (solid surfaces)

        public TerrainSurface ToSurface(int region, int pattern, bool blend) => new()
        {
            Region = region, MapPatternId = pattern, Blend = blend,
            Positions = Pos.ToArray(), Normals = Nrm.ToArray(), Tangents = Tan.ToArray(), Colors = Col.ToArray(),
            Uv2 = Uv2.ToArray(), Indices = Idx.ToArray(),
        };
    }
}
