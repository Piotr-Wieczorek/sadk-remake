using System.Numerics;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// One terrain pattern record (the original's <c>TerrainPatternRecord</c>, 0x18 bytes): a map pattern id with the
/// <c>&lt;Pattern&gt;</c> it draws with. <see cref="TerrainMesher.BuildRecords"/> makes them as
/// <c>CTerrainPatternManager::Init</c> S 006bb3a0 does, from every pattern property, whether the map uses it or not.
/// </summary>
public sealed class TerrainRecord
{
    /// <summary>
    /// The pattern (<c>terrain_static_data.xml</c>; the record's <c>+0x00</c> holds its index, <c>patternIdx</c>, S 006bb524), or
    /// null when the id has no record or its pattern is not drawn: its cells are not drawn.
    /// </summary>
    public TerrainPattern? Pattern { get; init; }

    /// <summary>
    /// The map's pattern id (a <c>pa_*</c> property id; <c>+0x04</c>, S 006bb521).
    /// </summary>
    public int MapPatternId { get; init; }

    /// <summary>
    /// The pattern whose textures it uses: an alias's base record's pattern (<c>baseRecordIdx</c>, <c>+0x08</c>), or itself.
    /// </summary>
    public TerrainPattern? TextureSource { get; init; }

    /// <summary>
    /// The blend rank: the pattern's registration index (<c>def+0</c>, <c>TerrainPatterns_RegisterFromXml</c> S 006bade0); -1
    /// without a pattern.
    /// </summary>
    public int Rank => Pattern?.Rank ?? -1;

    /// <summary>
    /// The record's index, which is the draw order of the blend layers (<c>RenderTransitionLayers</c> S 006bbeb0 draws the
    /// records in index order): the patterns without an alias by rank (the original's swap sort), then the aliases in
    /// ascending signed property id [known] S 006bb3a0 (<see cref="TerrainPatternRecords"/>). -1 for an id without a record.
    /// </summary>
    public int Order { get; init; } = -1;
}

/// <summary>
/// One surface of terrain geometry: the solid or the blend patches of one pattern, as vertex and index arrays in Godot's
/// axes (the original's z negated). Tangents are four floats per vertex (x, y, z, the binormal sign 1).
/// </summary>
public sealed class TerrainMeshSurface
{
    public int Region { get; init; }
    public int MapPatternId { get; init; }

    /// <summary>
    /// True for a blend surface (alpha-blended through the pattern's transition mask over the lower patterns).
    /// </summary>
    public bool Blend { get; init; }

    public Vector3[] Positions { get; init; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; init; } = Array.Empty<Vector3>();
    public float[] Tangents { get; init; } = Array.Empty<float>();

    /// <summary>
    /// The under-water tint per vertex (r, g, b, a); white above the water.
    /// </summary>
    public Vector4[] Colors { get; init; } = Array.Empty<Vector4>();

    /// <summary>
    /// The transition mask's coordinates (blend surfaces only).
    /// </summary>
    public Vector2[] Uv2 { get; init; } = Array.Empty<Vector2>();

    /// <summary>
    /// For the refined levels: the vertex's position one level coarser (xyz) and the distance where it starts to blend
    /// toward it (w); empty in the faithful look, which does not blend.
    /// </summary>
    public Vector4[] Morph { get; init; } = Array.Empty<Vector4>();

    /// <summary>
    /// The coarser level's normal at the vertex (xyz, not normalised) and the distance where the blend is complete (w).
    /// </summary>
    public Vector4[] MorphNormal { get; init; } = Array.Empty<Vector4>();

    public int[] Indices { get; init; } = Array.Empty<int>();

    /// <summary>
    /// The level each vertex was built at (an index into the chain), for the level colours.
    /// </summary>
    public float[] Levels { get; init; } = Array.Empty<float>();

    /// <summary>
    /// The box of the positions and the coarser positions together.
    /// </summary>
    public (Vector3 Min, Vector3 Max) Bounds { get; init; }
}

/// <summary>
/// A terrain made of whole surfaces: the records and the surfaces in draw order (solid surfaces by record order, then
/// blend surfaces by record order), for one region or for the whole map at one level.
/// </summary>
public sealed class TerrainMeshData
{
    public required IReadOnlyDictionary<int, TerrainRecord> Records { get; init; }
    public required IReadOnlyList<TerrainMeshSurface> Surfaces { get; init; }
    public int RegionsX { get; init; }
    public int RegionsY { get; init; }
    public int VertexCount => Surfaces.Sum(s => s.Positions.Length);
    public int TriangleCount => Surfaces.Sum(s => s.Indices.Length / 3);
}

/// <summary>
/// One block's geometry at one level (renderer.md §10.3): its patches per pattern as lattice points of the cell
/// triangles, positioned on the CPU on the terrain's surface, with the vertices on the block's edges listed for the
/// stitching to a coarser neighbour.
/// </summary>
public sealed class TerrainBlockMesh
{
    public required int Block { get; init; }
    public required int Level { get; init; }
    public required int Resolution { get; init; }
    public required IReadOnlyList<TerrainMesher.Part> Parts { get; init; }
    public required IReadOnlyList<TerrainMesher.BorderVertex> Border { get; init; }
    public int VertexCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Parts.Count; i++) n += Parts[i].Pos.Count;
            return n;
        }
    }

    public int TriangleCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Parts.Count; i++) n += Parts[i].Idx.Count / 3;
            return n;
        }
    }

    /// <summary>
    /// The managed memory the mesh holds, estimated from its lists' capacities (element sizes plus the .NET object and array
    /// headers of a 64-bit process). A built mesh does not change, so it is counted once.
    /// </summary>
    public long Bytes => bytes ??= Measure();
    long? bytes;

    // an object header with its method table (16) and an array's length (+8); a List<T> holds its array, count, version (32)
    const long ObjectBytes = 16, ArrayBytes = 24, ListBytes = 32;

    long Measure()
    {
        static long List<T>(List<T> l, int size) => ListBytes + ArrayBytes + (long)l.Capacity * size;
        long n = ObjectBytes + 3 * 8 + 3 * 4 + ListBytes + ArrayBytes + 8L * Parts.Count;
        foreach (var p in Parts)
            n += ObjectBytes + 8 * 7 + 8 + List(p.Pos, 12) + List(p.Nrm, 12) + List(p.Col, 16) + List(p.Morph, 16) + List(p.MorphNormal, 16)
                 + List(p.Uv2, 8) + List(p.Idx, 4);
        // the border list: a BorderVertex is three ints, two Vector2 and a float (36 bytes, aligned to 4)
        n += Border is List<TerrainMesher.BorderVertex> b ? List(b, 36) : ListBytes + ArrayBytes + 36L * Border.Count;
        return n;
    }
}

/// <summary>
/// Builds the terrain like the original's <c>CLandscape</c> (sadk-resurrected docs/sim/rendering.md §3.3,
/// docs/remake/renderer.md §10), without Godot. Per 4 × 4 cell block and per pattern, solid and blend patches: a patch
/// is one cell triangle. A triangle whose three corners have the pattern, or which has the pattern at one or two corners
/// and no lower-ranked pattern, is solid; a pattern that is not the block's lowest is also laid as a blend patch over
/// every triangle where it holds one or two corners, with the transition mask centred on the corner that differs. The
/// patches do not depend on the level; a level only sets how finely each cell triangle is split
/// (<see cref="TerrainLodChain"/>): its vertices are the lattice points of the triangle, placed on the
/// <see cref="TerrainSurface"/> on the CPU, with the mask coordinates linear in x and z around the blend vertex.
/// </summary>
public sealed class TerrainMesher
{
    readonly S2mMap m;
    // replaced, never changed, once built: the meshes are made on workers (PatternsChanged)
    Dictionary<int, TerrainRecord> records = new();
    HashSet<int> used = new();
    readonly BlockPatches[] blocks;
    Vector3 shallow, deep;
    bool tinted;

    /// <summary>
    /// The under-water tint's colours (<see cref="Tint"/>): whether the ground is tinted, the shallow and the deep colour.
    /// </summary>
    public (bool Tinted, Vector3 Shallow, Vector3 Deep) TintColours => (tinted, shallow, deep);

    /// <summary>
    /// The records by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records => records;

    /// <summary>
    /// The pattern ids the map's cells hold or have held (a set replaced whole when a pattern change adds one).
    /// </summary>
    public IReadOnlySet<int> UsedPatterns => used;

    /// <summary>
    /// The surface the vertices are placed on.
    /// </summary>
    public TerrainSurface Surface { get; }

    /// <summary>
    /// The blocks as the level selection sees them.
    /// </summary>
    public TerrainBlockGrid Grid { get; }

    /// <summary>
    /// How far each block's bands reach (the setting <c>Terrain lod="Shape"</c>, the kept ground of every refined detail), so
    /// the refined levels' vertices blend over their blocks' own distances (<see cref="TerrainLodScales.VertexScale"/>); null:
    /// the chain's distances (the faithful look with <c>Terrain lod="Distance"</c>).
    /// </summary>
    public TerrainLodScales? Scales { get; set; }

    /// <summary>
    /// A block's cells: x0 .. x1, y0 .. y1 inclusive (the last ones are the next block's first).
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) CellRect(int block)
    {
        var b = blocks[block];
        return (b.X0, b.Y0, b.X1, b.Y1);
    }

    /// <param name="map">the map</param>
    /// <param name="scaling"><c>graphics.xml &lt;Map scaling&gt;</c>: step x, height scale, step z</param>
    /// <param name="records">the pattern records in the original's order (<see cref="BuildRecords"/>)</param>
    /// <param name="surface">the map's surface when one is made already (the map geometry's), else a new one</param>
    public TerrainMesher(S2mMap map, (float X, float Height, float Z) scaling, IEnumerable<TerrainRecord> records,
        TerrainSurface? surface = null)
    {
        m = map;
        Surface = surface ?? new TerrainSurface(map, scaling);
        foreach (var r in records) this.records.TryAdd(r.MapPatternId, r);
        foreach (var id in m.Patterns)
        {
            used.Add(id);
            // an id without a record: its cells are not drawn
            this.records.TryAdd(id, new TerrainRecord { MapPatternId = id });
        }
        (blocks, Grid) = BuildPatches();
    }

    /// <summary>
    /// The pattern records as <c>CTerrainPatternManager::Init</c> S 006bb3a0 makes them (<see cref="TerrainPatternRecords"/>):
    /// from every pattern property's id and gfx name, the patterns without an alias sorted by rank, then the aliases whose
    /// target has a record, each with its base record's pattern as its texture source; <see cref="TerrainRecord.Order"/> is
    /// the record index. A record whose pattern <c>drawable</c> refuses keeps its place and draws nothing.
    /// </summary>
    /// <param name="properties">every pattern property's id and gfx name</param>
    /// <param name="patterns">the <c>&lt;Pattern&gt;</c> definitions in registration order</param>
    /// <param name="drawable">whether a pattern can be drawn (null: every one)</param>
    public static List<TerrainRecord> BuildRecords(IEnumerable<(int Id, string? GfxName)> properties,
        IReadOnlyList<TerrainPattern> patterns, Func<TerrainPattern, bool>? drawable = null)
    {
        var built = TerrainPatternRecords.Build(properties, patterns);
        // [TODO] S 006bb3a0: a record's ground-cover layer (+0x14, GroundCover_FindLayerIndexByName for a pattern with a
        // groundCover attribute) is not carried: the ground cover renderer (rendering.md §3.6) is not built.
        var list = new List<TerrainRecord>(built.Count);
        for (int i = 0; i < built.Count; i++)
        {
            var b = built[i];
            var p = patterns[b.PatternIndex];
            bool draw = drawable?.Invoke(p) ?? true;
            list.Add(new TerrainRecord
            {
                MapPatternId = b.MapPatternId, Order = i, Pattern = draw ? p : null,
                TextureSource = draw ? b.BaseRecord >= 0 ? patterns[built[b.BaseRecord].PatternIndex] : p : null,
            });
        }
        return list;
    }

    /// <summary>
    /// The map's patterns changed over an inclusive rectangle of cells (<c>MapChanged(Patterns)</c>, the original's slot 1 of
    /// <c>NMap::CallbackReceiver</c>; the caller has copied them into the map): a pattern new to the map keeps the record it
    /// has had since the map was shown, so its draw order is the one it would have had from the start [known] S 006bb3a0
    /// (the records exist for every pattern property from <c>Init</c>; a cell only joins its record's visible-cell list,
    /// S 006bbeb0); an id without a record gets an empty one and is not drawn. The patches of every block that holds a
    /// changed cell are made again from the map. Records and patches are replaced whole, never changed, so a block a worker is
    /// building from the old ones is built consistently (and dropped by its version). Returns those blocks; their meshes are
    /// to be rebuilt.
    /// </summary>
    public IReadOnlyList<int> PatternsChanged(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(m.Width - 1, x1); y1 = Math.Min(m.Height - 1, y1);
        var changed = new List<int>();
        if (x0 > x1 || y0 > y1) return changed;
        Dictionary<int, TerrainRecord>? added = null;
        HashSet<int>? nowUsed = null;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int id = m.Patterns[m.CellIndex(x, y)];
                if (!used.Contains(id) && nowUsed?.Contains(id) != true) (nowUsed ??= new HashSet<int>(used)).Add(id);
                if (records.ContainsKey(id) || added?.ContainsKey(id) == true) continue;
                added ??= new Dictionary<int, TerrainRecord>(records);
                added[id] = new TerrainRecord { MapPatternId = id };
            }
        if (added is not null) records = added;
        if (nowUsed is not null) used = nowUsed;
        for (int i = 0; i < blocks.Length; i++)
        {
            var b = blocks[i];
            if (b.X1 < x0 || b.X0 > x1 || b.Y1 < y0 || b.Y0 > y1) continue;
            blocks[i] = PatchesOf(b.X0, b.Y0, b.X1, b.Y1);
            changed.Add(i);
        }
        return changed;
    }

    int Rank(int patternId) => records[patternId].Rank;

    /// <summary>
    /// The under-water tint's colours: the water preset's shallow and deep colours; without a preset (graphics.xml has no
    /// <c>&lt;WaterProperty&gt;</c>) the ground under water has no tint.
    /// </summary>
    public void SetWater(WaterPreset? water)
    {
        tinted = water?.ShallowColor is { Length: >= 3 } && water.DeepColor is { Length: >= 3 };
        if (!tinted) return;
        var sc = water!.ShallowColor!; var dc = water.DeepColor!;
        shallow = new Vector3(sc[0], sc[1], sc[2]);
        deep = new Vector3(dc[0], dc[1], dc[2]);
    }

    /// <summary>
    /// The under-water ground tint at a height (TerrainDrawBatch::ComputeUnderwaterTint S 006bd770), computed for every
    /// drawn vertex as the original does; the shaders of the types that use it read it as the vertex colour. White above
    /// the water; below it the preset's shallow colour turning into its deep one, the alpha falling as the depth grows.
    /// The constants (the 0.05 offset, the 7-unit depth range, 0.97 above -10, the 0.07 floor below -0.1) are that
    /// function's. Without a preset every vertex is white.
    /// </summary>
    public Vector4 Tint(float y)
    {
        if (!tinted) return Vector4.One;
        float d = (y + 0.05f) / 7.0f;
        if (d >= 0) return Vector4.One;
        if (d <= -1) return Vector4.Zero;
        float t = Math.Clamp(-MathF.Sin(d * MathF.PI / 2), 0, 1);
        if (y > -10) t *= 0.97f;
        if (y < -0.1f) t = Math.Clamp(t, 0.07f, 1);
        return new Vector4(Vector3.Lerp(shallow, deep, t), 1 - t);
    }

    // ── Patches ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The three corner cells of triangle t of quad (x, y), by row parity (tables S 007fad68 / S 007fad80).
    /// </summary>
    public static Cell[] Triangle(int x, int y, int t)
    {
        Cell c0 = new(x, y), c1 = new(x + 1, y), c2 = new(x, y + 1), c3 = new(x + 1, y + 1);
        if ((y & 1) == 0) return t == 0 ? new[] { c0, c1, c2 } : new[] { c2, c1, c3 };
        return t == 0 ? new[] { c0, c1, c3 } : new[] { c3, c2, c0 };
    }

    /// <summary>
    /// A cell's sample vertex in grid space (<see cref="TerrainSurface"/>).
    /// </summary>
    public static Vector2 Corner(Cell c) => new(4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// The cell whose sample vertex a grid-space point is (the inverse of <see cref="Corner"/>).
    /// </summary>
    public static Cell CellAt(Vector2 corner)
    {
        int y = (int)MathF.Round(corner.Y / 4);
        return new Cell((int)MathF.Round((corner.X - 2 * (y & 1)) / 4), y);
    }

    sealed class PatternPatches
    {
        public int Pattern;
        public readonly List<Cell[]> Solid = new();
        public readonly List<(Cell[] Tri, Cell BlendCell, bool OneCorner)> Blend = new();
    }

    sealed class BlockPatches
    {
        public int X0, Y0, X1, Y1;
        public readonly List<PatternPatches> Patterns = new();
    }

    // the blocks of 4 x 4 cells that hold triangles: (W - 1 + 3) / 4 across, (H - 1 + 3) / 4 down. The original makes
    // ceil(W / 4) x ceil(H / 4) terrain cells (CTerrainCellMgr::CreateTerrainCells S 006b73b0, cell size 4 at S 00881e7c,
    // as the water's blocks, WaterMesher.BlockCount); with W = 4k + 1 its last column starts at the last vertex, x0 = x1 =
    // W - 1 with an overhang of 4, and TerrainCell::BuildPatches S 006b6840 walks x0 <= x < x1, so that cell has no patches
    // (the overhang only widens its box): the same triangles
    /// <summary>
    /// The terrain blocks of a map of <paramref name="width"/> × <paramref name="height"/> cells: <see cref="MapGeometry.BlockCells"/>
    /// cell quads per block along each axis, the last ones holding what is left.
    /// </summary>
    public static (int Columns, int Rows) BlockCounts(int width, int height)
    {
        const int b = MapGeometry.BlockCells;
        return (Math.Max(1, (width - 1 + b - 1) / b), Math.Max(1, (height - 1 + b - 1) / b));
    }

    (BlockPatches[], TerrainBlockGrid) BuildPatches()
    {
        int W = m.Width, H = m.Height;
        const int b = MapGeometry.BlockCells;
        var (columns, rows) = BlockCounts(W, H);
        var list = new BlockPatches[columns * rows];
        var centres = new Vector2[list.Length];
        var rects = new (Vector2, Vector2)[list.Length];
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++)
            {
                int x0 = bx * b, y0 = by * b, x1 = Math.Min(x0 + b, W - 1), y1 = Math.Min(y0 + b, H - 1);
                list[by * columns + bx] = PatchesOf(x0, y0, x1, y1);
                var min = new Vector2(float.MaxValue); var max = new Vector2(float.MinValue);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        for (int t = 0; t < 2; t++)
                            foreach (var cc in Triangle(x, y, t))
                            {
                                var g = Corner(cc);
                                var xz = new Vector2(Surface.X(g.X), Surface.Z(g.Y));
                                min = Vector2.Min(min, xz); max = Vector2.Max(max, xz);
                            }
                if (min.X > max.X) { min = max = Vector2.Zero; }
                centres[by * columns + bx] = (min + max) / 2;
                rects[by * columns + bx] = (min, max);
            }
        return (list, new TerrainBlockGrid(columns, rows, centres, rects));
    }

    // one block's patches over its cells (x1, y1 the next block's first column and row): per pattern in rank order its solid
    // triangles and, for a pattern that is not the block's lowest, its blend triangles
    BlockPatches PatchesOf(int x0, int y0, int x1, int y1)
    {
        var b = new BlockPatches { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 };
        var distinct = new HashSet<int>();
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) distinct.Add(m.Patterns[m.CellIndex(x, y)]);
        var ordered = distinct.OrderBy(Rank).ToList();
        int blockLowest = Rank(ordered[0]);
        foreach (int p in ordered)
        {
            if (records[p].Pattern is null) continue;
            var pp = new PatternPatches { Pattern = p };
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
                        if (n == 3 || (n is 1 or 2 && rp <= minRank)) pp.Solid.Add(c);
                        if (rp != blockLowest && n is 1 or 2)
                        {
                            int bi = -1;
                            for (int k = 0; k < 3; k++)
                            {
                                bool has = m.Patterns[m.CellIndex(c[k].X, c[k].Y)] == p;
                                if (n == 1 ? has : !has) bi = k;
                            }
                            pp.Blend.Add((c, c[bi], n == 1));
                        }
                    }
            if (pp.Solid.Count > 0 || pp.Blend.Count > 0) b.Patterns.Add(pp);
        }
        return b;
    }

    /// <summary>
    /// The blocks whose drawn geometry reads the surface inside an inclusive rectangle of grid vertices: those whose cell
    /// triangles' lattice points (from the first cell's sample vertex to the last one's, odd rows' half step included) overlap
    /// it. A height change rebuilds them (renderer.md §10.1).
    /// </summary>
    public IEnumerable<int> BlocksTouching(int vx0, int vy0, int vx1, int vy1)
    {
        var (c0, c1) = Run(true, vx0, vx1, open: false);
        var (r0, r1) = Run(false, vy0, vy1, open: false);
        return Blocks(c0, c1, r0, r1);
    }

    // the blocks of the columns c0 .. c1 - 1 and the rows r0 .. r1 - 1, row by row: the order of the blocks' array
    IEnumerable<int> Blocks(int c0, int c1, int r0, int r1)
    {
        for (int row = r0; row < r1; row++)
            for (int column = c0; column < c1; column++)
                yield return row * Grid.Columns + column;
    }

    /// <summary>
    /// The columns (<paramref name="alongX"/>) or rows whose blocks' lattice overlaps <paramref name="lo"/> .. <paramref name="hi"/>
    /// along that axis, as first and end: a block overlaps a rectangle when its column and its row do, since its lattice is its
    /// column's along x and its row's along z (the blocks lie row by row, <see cref="BuildPatches"/>). A block's lattice start and
    /// end grow with its column and row, so those that lie wholly before make a run at the start and those wholly after one at
    /// the end; a walk along the first row or column finds the run between them, and the blocks of the runs come out in the
    /// order a walk of every block met them, at a cost of the columns and rows instead of the blocks (65,536 on a 1024 × 1024
    /// map). <paramref name="open"/>: a lattice that only touches the interval at an end does not overlap.
    /// </summary>
    (int First, int End) Run(bool alongX, float lo, float hi, bool open)
    {
        int count = alongX ? Grid.Columns : Grid.Rows, stride = alongX ? 1 : Grid.Columns;
        int first = 0;
        while (first < count)
        {
            var b = blocks[first * stride];
            float end = alongX ? 4 * b.X1 + 2 : 4 * b.Y1;
            if (open ? end > lo : end >= lo) break;
            first++;
        }
        int last = first;
        while (last < count)
        {
            var b = blocks[last * stride];
            float start = alongX ? 4 * b.X0 : 4 * b.Y0;
            if (open ? start >= hi : start > hi) break;
            last++;
        }
        return (first, last);
    }

    /// <summary>
    /// The blocks a box of Godot's x, z keeps (<see cref="KeptGround"/>, <see cref="TerrainLodScales.Keep"/>): those whose
    /// lattice (from the first cell's sample vertex to the last one's, odd rows' half step included) overlaps the box grown by
    /// one fine step, so no edge a kept block stitches to a coarser neighbour runs under the box.
    /// </summary>
    public IEnumerable<int> BlocksUnder(KeptGround.Area area)
    {
        var p = Surface.ToGrid(area.MinX, area.MaxZ);
        var q = Surface.ToGrid(area.MaxX, area.MinZ);
        // grid x of a vertex in an odd row is its column + 1/2: the box's columns reach half a step further down
        float u0 = MathF.Min(p.X, q.X) - 1.5f, u1 = MathF.Max(p.X, q.X) + 1, r0 = MathF.Min(p.Y, q.Y) - 1, r1 = MathF.Max(p.Y, q.Y) + 1;
        var (c0, c1) = Run(true, u0, u1, open: true);
        var (w0, w1) = Run(false, r0, r1, open: true);
        return Blocks(c0, c1, w0, w1);
    }

    // ── One block at one level ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The vertices and triangles of one pattern's solid or blend patches in one block.
    /// </summary>
    public sealed class Part
    {
        public int Pattern;
        public bool Blend;
        public readonly List<Vector3> Pos = new(), Nrm = new();
        public readonly List<Vector4> Col = new(), Morph = new(), MorphNormal = new();
        public readonly List<Vector2> Uv2 = new();
        public readonly List<int> Idx = new();
    }

    /// <summary>
    /// A vertex on one of its block's four edges (not a corner): the part and index it sits at, the side (0: x − 1,
    /// 1: x + 1, 2: y − 1, 3: y + 1), the cell triangle edge in grid space and the vertex's place along it (0 .. 1).
    /// </summary>
    public readonly record struct BorderVertex(int Part, int Index, int Side, Vector2 P0, Vector2 P1, float T);

    /// <summary>
    /// One block's patches at one level of a chain. Thread-safe: it reads the map and the surface only.
    /// </summary>
    public TerrainBlockMesh BuildBlock(int block, TerrainLodChain chain, int level)
    {
        var bp = blocks[block];
        int n = chain.Resolutions[level];
        int nc = level + 1 < chain.Count ? chain.Resolutions[level + 1] : 0;
        var morph = chain.Morph[level];
        // the refined levels carry their next coarser level's position in every vertex (the last level: its own, never
        // blended), the faithful ones none
        bool blends = !chain.Faithful;
        bool coarser = blends && nc > 0 && morph.Start < TerrainLodChain.Never;
        var cache = new Dictionary<long, (float H, Vector3 N)>();
        var parts = new List<Part>();
        var border = new List<BorderVertex>();
        // solids first, by record order; then blends by record order (the region merge keeps this order)
        foreach (bool blend in new[] { false, true })
            foreach (var pp in bp.Patterns)
            {
                var tris = blend ? pp.Blend.Select(b => (b.Tri, (Cell?)b.BlendCell, b.OneCorner)).ToList()
                                 : pp.Solid.Select(c => (c, (Cell?)null, false)).ToList();
                if (tris.Count == 0) continue;
                var part = new Part { Pattern = pp.Pattern, Blend = blend };
                int partIndex = parts.Count;
                parts.Add(part);
                var shared = blend ? null : new Dictionary<long, int>();
                foreach (var (tri, blendCell, oneCorner) in tris)
                    AddTriangle(part, partIndex, tri, blendCell, oneCorner, n, coarser ? nc : 0, blends, morph, level, chain.Mode, bp, shared, cache, border);
            }
        return new TerrainBlockMesh { Block = block, Level = level, Resolution = n, Parts = parts, Border = border };
    }

    static long Key(Vector2 p) => ((long)MathF.Round(p.X * 48) << 32) ^ (uint)(int)MathF.Round(p.Y * 48);

    (float H, Vector3 N) SurfaceAt(Vector2 p, SurfaceMode mode, Dictionary<long, (float, Vector3)> cache)
    {
        long k = Key(p);
        if (cache.TryGetValue(k, out var v)) return v;
        v = Surface.At(p, mode);
        cache[k] = v;
        return v;
    }

    void AddTriangle(Part part, int partIndex, Cell[] c, Cell? blendCell, bool oneCorner, int n, int nc, bool blends,
        (float Start, float End) morph, int level, SurfaceMode mode, BlockPatches bp, Dictionary<long, int>? shared,
        Dictionary<long, (float, Vector3)> cache, List<BorderVertex> border)
    {
        Vector2 a = Corner(c[0]), b = Corner(c[1]), cc = Corner(c[2]);
        Vector2 Point(float i, float j, int res) => LatticePoint(a, b, cc, i, j, res);
        // the block edges this triangle's edges lie on: AB (j = 0), AC (i = 0), BC (i + j = n)
        int SideOf(Cell p, Cell q)
        {
            if (p.X == bp.X0 && q.X == bp.X0) return 0;
            if (p.X == bp.X1 && q.X == bp.X1) return 1;
            if (p.Y == bp.Y0 && q.Y == bp.Y0) return 2;
            if (p.Y == bp.Y1 && q.Y == bp.Y1) return 3;
            return -1;
        }
        int sideAB = SideOf(c[0], c[1]), sideAC = SideOf(c[0], c[2]), sideBC = SideOf(c[1], c[2]);
        float bx = 0, bz = 0, inv = 0;
        if (blendCell is { } bc)
        {
            var g = Corner(bc);
            bx = Surface.X(g.X); bz = Surface.Z(g.Y);
            inv = 1f / (4 * Surface.StepX);                 // one over the cell width
        }
        // the lattice points' vertex indices: on the stack for the usual resolutions, on the heap above them (no limit)
        int points = (n + 1) * (n + 2) / 2;
        Span<int> local = points <= 256 ? stackalloc int[points] : new int[points];
        int L(int i, int j) => j * (2 * n + 3 - j) / 2 + i;
        // a lattice point's weights on the triangle's corners (the blocks holding it set its blend distances)
        Span<float> weights = stackalloc float[3];
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n - j; i++)
            {
                var p = Point(i, j, n);
                long key = Key(p);
                if (shared is not null && shared.TryGetValue(key, out int existing)) { local[L(i, j)] = existing; continue; }
                var (h, nrm) = SurfaceAt(p, mode, cache);
                var pos = new Vector3(Surface.X(p.X), h, Surface.Z(p.Y));
                int index = part.Pos.Count;
                part.Pos.Add(pos);
                part.Nrm.Add(nrm);
                part.Col.Add(Tint(h));
                if (blendCell is not null)
                {
                    // the transition mask's coordinates (S 006bd940): two masks side by side, centred on the blend vertex
                    // (the original's z: Godot's negated)
                    float u = ((pos.X - bx) * inv + 1) * 0.25f + (oneCorner ? 0.5f : 0f);
                    float v = ((-pos.Z - -bz) * inv + 1) * 0.5f;
                    part.Uv2.Add(new Vector2(u, v));
                }
                if (blends)
                {
                    var (mp, mn) = nc > 0 ? Coarser(i, j, n, nc, a, b, cc, mode, cache) : (pos, nrm);
                    float sc = 1;
                    if (nc > 0 && Scales is { } scales)
                    {
                        weights[0] = (float)(n - i - j) / n; weights[1] = (float)i / n; weights[2] = (float)j / n;
                        sc = scales.VertexScale(c, weights, level);
                    }
                    part.Morph.Add(new Vector4(mp, nc > 0 ? morph.Start * sc : TerrainLodChain.Never));
                    part.MorphNormal.Add(new Vector4(mn, nc > 0 ? morph.End * sc : TerrainLodChain.Never));
                }
                local[L(i, j)] = index;
                shared?.Add(key, index);
                // on a block edge (not at a corner): listed for the stitching
                void Edge(int side, Vector2 p0, Vector2 p1, float t)
                {
                    if (side >= 0 && t > 1e-4f && t < 1 - 1e-4f) border.Add(new BorderVertex(partIndex, index, side, p0, p1, t));
                }
                if (j == 0) Edge(sideAB, a, b, (float)i / n);
                if (i == 0) Edge(sideAC, a, cc, (float)j / n);
                if (i + j == n) Edge(sideBC, b, cc, (float)j / n);
            }
        // Godot's front faces are clockwise seen from the camera: from above the normal must point down
        var pa = new Vector3(Surface.X(a.X), 0, Surface.Z(a.Y));
        var pb = new Vector3(Surface.X(b.X), 0, Surface.Z(b.Y));
        var pc = new Vector3(Surface.X(cc.X), 0, Surface.Z(cc.Y));
        bool flip = Vector3.Cross(pb - pa, pc - pa).Y > 0;
        void Tri(int x, int y, int z)
        {
            if (flip) (y, z) = (z, y);
            part.Idx.Add(x); part.Idx.Add(y); part.Idx.Add(z);
        }
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n - j; i++)
            {
                Tri(local[L(i, j)], local[L(i + 1, j)], local[L(i, j + 1)]);
                if (i + j < n - 1) Tri(local[L(i + 1, j)], local[L(i + 1, j + 1)], local[L(i, j + 1)]);
            }
    }

    // a lattice point (i, j) of resolution res of the cell triangle with the corners a, b, c (grid space)
    static Vector2 LatticePoint(Vector2 a, Vector2 b, Vector2 c, float i, float j, int res) =>
        a + (b - a) * (i / res) + (c - a) * (j / res);

    /// <summary>
    /// The position and normal one level coarser at lattice point (i, j) of resolution n of the cell triangle a, b, c: the
    /// coarser level's triangle through its own vertices, interpolated linearly (its normal not normalised).
    /// </summary>
    (Vector3 P, Vector3 N) Coarser(int i, int j, int n, int nc, Vector2 a, Vector2 b, Vector2 c, SurfaceMode mode,
        Dictionary<long, (float, Vector3)> cache)
    {
        float ci = (float)i * nc / n, cj = (float)j * nc / n;
        int i0 = (int)MathF.Floor(ci + 1e-4f), j0 = (int)MathF.Floor(cj + 1e-4f);
        float fi = Math.Max(0, ci - i0), fj = Math.Max(0, cj - j0);
        Span<(int I, int J, float W)> corners = stackalloc (int, int, float)[3];
        if (fi + fj <= 1 + 1e-4f) { corners[0] = (i0, j0, 1 - fi - fj); corners[1] = (i0 + 1, j0, fi); corners[2] = (i0, j0 + 1, fj); }
        else { corners[0] = (i0 + 1, j0 + 1, fi + fj - 1); corners[1] = (i0, j0 + 1, 1 - fi); corners[2] = (i0 + 1, j0, 1 - fj); }
        Vector3 p = Vector3.Zero, nn = Vector3.Zero;
        foreach (var (ki, kj, w) in corners)
        {
            if (w <= 1e-5f) continue;
            var q = LatticePoint(a, b, c, ki, kj, nc);
            var (h, qn) = SurfaceAt(q, mode, cache);
            p += w * new Vector3(Surface.X(q.X), h, Surface.Z(q.Y));
            nn += w * qn;
        }
        return (p, nn);
    }

    // ── Stitching ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The faithful stitch of a vertex on a block edge (TerrainDrawBatch::AddPatch S 006bd940): an odd vertex of the
    /// edge at its own resolution takes the average height and normal of its two neighbours on the edge; x, z and the
    /// other attributes stay. Null for an even vertex, which keeps its own.
    /// </summary>
    public (float H, Vector3 N)? FaithfulStitch(BorderVertex v, int resolution)
    {
        int k = (int)MathF.Round(v.T * resolution);
        if ((k & 1) == 0) return null;
        var (h0, n0) = Surface.At(Vector2.Lerp(v.P0, v.P1, (float)(k - 1) / resolution), SurfaceMode.Flat);
        var (h1, n1) = Surface.At(Vector2.Lerp(v.P0, v.P1, (float)(k + 1) / resolution), SurfaceMode.Flat);
        return ((h0 + h1) / 2, (n0 + n1) / 2);
    }

    /// <summary>
    /// The refined stitch of a vertex on a block edge toward a coarser neighbour: what the neighbour's level draws at
    /// the same place on the shared edge (its position, normal, coarser position and blend distances), so that both
    /// blocks move the edge alike.
    /// </summary>
    public (Vector3 P, Vector3 N, Vector4 Morph, Vector4 MorphNormal) RefinedStitch(BorderVertex v, TerrainLodChain chain, int neighbourLevel)
    {
        int nn = chain.Resolutions[neighbourLevel];
        float s = v.T * nn;
        int s0 = (int)MathF.Floor(s + 1e-4f);
        float f = Math.Max(0, s - s0);
        var d0 = EdgeVertex(v.P0, v.P1, (float)s0 / nn, chain, neighbourLevel);
        if (f < 1e-4f) return d0;
        var d1 = EdgeVertex(v.P0, v.P1, (float)(s0 + 1) / nn, chain, neighbourLevel);
        return (Vector3.Lerp(d0.P, d1.P, f), Vector3.Lerp(d0.N, d1.N, f),
                Vector4.Lerp(d0.Morph, d1.Morph, f), Vector4.Lerp(d0.MorphNormal, d1.MorphNormal, f));
    }

    /// <summary>
    /// A level's vertex at a lattice point of a cell triangle edge (t a multiple of one over the level's resolution).
    /// </summary>
    (Vector3 P, Vector3 N, Vector4 Morph, Vector4 MorphNormal) EdgeVertex(Vector2 p0, Vector2 p1, float t, TerrainLodChain chain, int level)
    {
        var q = Vector2.Lerp(p0, p1, t);
        var (h, n) = Surface.At(q, chain.Mode);
        var pos = new Vector3(Surface.X(q.X), h, Surface.Z(q.Y));
        var morph = chain.Morph[level];
        if (level + 1 >= chain.Count || morph.Start >= TerrainLodChain.Never)
            return (pos, n, new Vector4(pos, TerrainLodChain.Never), new Vector4(n, TerrainLodChain.Never));
        int nc = chain.Resolutions[level + 1];
        float s = t * nc;
        int s0 = (int)MathF.Floor(s + 1e-4f);
        float f = Math.Max(0, s - s0);
        (Vector3 P, Vector3 N) At(float tt)
        {
            var qq = Vector2.Lerp(p0, p1, tt);
            var (hh, nn) = Surface.At(qq, chain.Mode);
            return (new Vector3(Surface.X(qq.X), hh, Surface.Z(qq.Y)), nn);
        }
        var c0 = At((float)s0 / nc);
        if (f >= 1e-4f)
        {
            var c1 = At((float)(s0 + 1) / nc);
            c0 = (Vector3.Lerp(c0.P, c1.P, f), Vector3.Lerp(c0.N, c1.N, f));
        }
        // the blend distances the blocks holding this point give it (the same in both blocks of the edge)
        float sc = Scales is { } scales
            ? scales.VertexScale(stackalloc Cell[] { CellAt(p0), CellAt(p1) }, stackalloc float[] { 1 - t, t }, level) : 1;
        return (pos, n, new Vector4(c0.P, morph.Start * sc), new Vector4(c0.N, morph.End * sc));
    }

    // ── Regions ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The surfaces of a set of blocks drawn together (a region, or one block drawn on its own): their parts concatenated
    /// per pattern in draw order, with every edge that stitches to a coarser neighbour moved onto that neighbour's edge.
    /// <c>stitch</c> is each block's stitch bits, <c>levels</c> every block's level (by block index).
    /// </summary>
    public IReadOnlyList<TerrainMeshSurface> Merge(int region, IEnumerable<TerrainBlockMesh> members, Func<int, int> stitch,
        Func<int, int> levels, TerrainLodChain chain)
    {
        var blocks = members as IReadOnlyList<TerrainBlockMesh> ?? members.ToList();
        // first the surfaces and their sizes, so that each surface's arrays are made once at their length (no list grown and
        // copied): the sizes are the members' own counts, whatever they are
        var acc = new SortedDictionary<(bool Blend, int Order, int Pattern), Acc>();
        foreach (var bm in blocks)
            foreach (var part in bm.Parts)
            {
                var key = (part.Blend, records[part.Pattern].Order, part.Pattern);
                if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Acc { Pattern = part.Pattern, Blend = part.Blend };
                a.Reserve(part);
            }
        foreach (var a in acc.Values) a.Allocate();
        // the stitched values, by part and vertex (one table, emptied per member)
        var replace = new Dictionary<(int, int), (Vector3 P, Vector3 N, Vector4 M, Vector4 MN, bool Full)>();
        foreach (var bm in blocks)
        {
            int mask = stitch(bm.Block);
            replace.Clear();
            if (mask != 0)
                foreach (var v in bm.Border)
                {
                    if ((mask & (1 << v.Side)) == 0) continue;
                    var part = bm.Parts[v.Part];
                    if (chain.Faithful)
                    {
                        if (FaithfulStitch(v, bm.Resolution) is not { } st) continue;
                        var old = part.Pos[v.Index];
                        replace[(v.Part, v.Index)] = (new Vector3(old.X, st.H, old.Z), st.N, default, default, false);
                    }
                    else
                    {
                        int nb = TerrainGridNeighbour(bm.Block, v.Side);
                        if (nb < 0) continue;
                        var st = RefinedStitch(v, chain, levels(nb));
                        replace[(v.Part, v.Index)] = (st.P, st.N, st.Morph, st.MorphNormal, true);
                    }
                }
            for (int pi = 0; pi < bm.Parts.Count; pi++)
            {
                var part = bm.Parts[pi];
                var a = acc[(part.Blend, records[part.Pattern].Order, part.Pattern)];
                int baseIndex = a.Vertices;
                for (int vi = 0; vi < part.Pos.Count; vi++)
                {
                    var pos = part.Pos[vi]; var nrm = part.Nrm[vi];
                    Vector4 mo = part.Morph.Count > 0 ? part.Morph[vi] : default, mn = part.MorphNormal.Count > 0 ? part.MorphNormal[vi] : default;
                    if (replace.TryGetValue((pi, vi), out var r))
                    {
                        pos = r.P; nrm = r.N;
                        if (r.Full && part.Morph.Count > 0) { mo = r.M; mn = r.MN; }
                    }
                    a.Add(pos, nrm, part.Nrm[vi], part.Col[vi], part.Uv2.Count > 0 ? part.Uv2[vi] : default, part.Morph.Count > 0, mo, mn,
                        bm.Level);
                }
                foreach (int i in part.Idx) a.AddIndex(baseIndex + i);
            }
        }
        return acc.Values.Select(a => a.ToSurface(region)).ToList();
    }

    int TerrainGridNeighbour(int block, int side) => Grid.Neighbour(block, side);

    // one surface of a merge: its arrays made at the length its parts add up to (Reserve, then Allocate), then filled in order
    sealed class Acc
    {
        public int Pattern;
        public bool Blend;
        int vertexCount, morphCount, indexCount;
        Vector3[] pos = [], nrm = [];
        float[] tan = [], level = [];
        Vector4[] col = [], morph = [], morphNormal = [];
        Vector2[] uv2 = [];
        int[] idx = [];
        int morphs, indices;
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);

        /// <summary>The vertices added so far: the next vertex's index.</summary>
        public int Vertices { get; private set; }

        // a part's share of the surface: its vertices (with their morph targets when it has them) and its indices
        public void Reserve(Part part)
        {
            vertexCount += part.Pos.Count;
            if (part.Morph.Count > 0) morphCount += part.Pos.Count;
            indexCount += part.Idx.Count;
        }

        public void Allocate()
        {
            pos = new Vector3[vertexCount];
            nrm = new Vector3[vertexCount];
            tan = new float[4 * vertexCount];
            col = new Vector4[vertexCount];
            level = new float[vertexCount];
            uv2 = Blend ? new Vector2[vertexCount] : [];
            morph = morphCount > 0 ? new Vector4[morphCount] : [];
            morphNormal = morphCount > 0 ? new Vector4[morphCount] : [];
            idx = new int[indexCount];
        }

        public void Add(Vector3 p, Vector3 n, Vector3 ownNormal, Vector4 c, Vector2 uv, bool morphs, Vector4 mo, Vector4 mn, int lvl)
        {
            int v = Vertices++;
            pos[v] = p;
            nrm[v] = n;
            // tangent (n x a) x n with the fixed axis a = unit X (S 006c0410), from the vertex's own normal: a stitched
            // vertex keeps its tangent, as the original's
            var t = Vector3.Normalize(Vector3.Cross(Vector3.Cross(ownNormal, Vector3.UnitX), ownNormal));
            tan[4 * v] = t.X; tan[4 * v + 1] = t.Y; tan[4 * v + 2] = t.Z; tan[4 * v + 3] = 1;
            col[v] = c;
            level[v] = lvl;
            if (Blend) uv2[v] = uv;
            min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            if (!morphs) return;
            int m = this.morphs++;
            morph[m] = mo;
            morphNormal[m] = mn;
            var mp = new Vector3(mo.X, mo.Y, mo.Z);
            min = Vector3.Min(min, mp); max = Vector3.Max(max, mp);
        }

        public void AddIndex(int i) => idx[indices++] = i;

        public TerrainMeshSurface ToSurface(int region) => new()
        {
            Region = region, MapPatternId = Pattern, Blend = Blend,
            Positions = pos, Normals = nrm, Tangents = tan, Colors = col, Uv2 = uv2, Morph = morph, MorphNormal = morphNormal,
            Indices = idx, Levels = level, Bounds = (min, max),
        };
    }

    /// <summary>
    /// The whole map at one level, merged per region of <c>regionBlocks</c> × <c>regionBlocks</c> blocks and without
    /// stitching (every block at the same level): for tests and reports.
    /// </summary>
    public TerrainMeshData BuildAll(TerrainLodChain chain, int level, int regionBlocks)
    {
        if (regionBlocks < 1) throw new ArgumentOutOfRangeException(nameof(regionBlocks));
        int rx = (Grid.Columns + regionBlocks - 1) / regionBlocks, ry = (Grid.Rows + regionBlocks - 1) / regionBlocks;
        var surfaces = new List<TerrainMeshSurface>();
        for (int r = 0; r < rx * ry; r++)
        {
            int cx = r % rx, cy = r / rx;
            var members = new List<TerrainBlockMesh>();
            for (int by = cy * regionBlocks; by < Math.Min(Grid.Rows, (cy + 1) * regionBlocks); by++)
                for (int bx = cx * regionBlocks; bx < Math.Min(Grid.Columns, (cx + 1) * regionBlocks); bx++)
                    members.Add(BuildBlock(by * Grid.Columns + bx, chain, level));
            surfaces.AddRange(Merge(r, members, _ => 0, _ => level, chain));
        }
        return new TerrainMeshData { Records = records, Surfaces = surfaces, RegionsX = rx, RegionsY = ry };
    }
}
