using System.Numerics;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The levels of detail the terrain draws with under one <see cref="TerrainDetail"/> setting (docs/remake/renderer.md
/// §10.3): per level the subdivision of a cell triangle, the distance where the level ends, and for the refined settings
/// the distance range over which its vertices blend into the next coarser level (geomorphing).
/// <para>
/// The original's levels (rendering.md §3.3) are the fine grid (a cell triangle split four times), every second fine
/// vertex (twice) and the cell corners (once), chosen per block from <c>lodDistance = &lt;Landscape lodDistance&gt; ·
/// (groundDetail · 5 + 0.25) + 1.15 · √((4 · stepX)² + (4 · stepZ)²)</c>: level 0 below half of it, level 1 below one
/// and a half, level 2 beyond. Faithful draws exactly those. The refined settings put 4 × k subdivisions near the camera
/// (k = 2, 3, 4), each finer level reaching as far as its triangles keep the fine grid's size on screen (half the
/// original's level-0 band per doubling), then step down through the original's levels.
/// </para>
/// </summary>
public sealed class TerrainLodChain
{
    /// <summary>
    /// A distance no level reaches (the last level's end, and the morph range of levels that do not blend).
    /// </summary>
    public const float Never = 60000;

    /// <summary>
    /// The refined settings' hysteresis: a block steps to a coarser level only this far past its level's end (one block).
    /// </summary>
    public const float Hysteresis = 24;

    /// <summary>
    /// The part of a refined level's band over which its vertices blend into the next coarser level.
    /// </summary>
    public const float MorphPart = 0.4f;

    public TerrainDetail Detail { get; }
    public bool Faithful => Detail == TerrainDetail.Faithful;
    public SurfaceMode Mode => Faithful ? SurfaceMode.Flat : SurfaceMode.Smooth;

    /// <summary>
    /// The original's <c>lodDistance</c> for the chain's ground detail.
    /// </summary>
    public float LodDistance { get; }

    /// <summary>
    /// Per level, finest first: how often a cell triangle's edges are split (4 = the fine grid).
    /// </summary>
    public IReadOnlyList<int> Resolutions { get; }

    /// <summary>
    /// Per level: the distance from the selection point where it ends (the last level: <see cref="Never"/>).
    /// </summary>
    public IReadOnlyList<float> BandEnds { get; }

    /// <summary>
    /// Per level: the distances over which a vertex blends into the next coarser level (<see cref="Never"/> twice: no
    /// blend; the faithful levels and every chain's last level).
    /// </summary>
    public IReadOnlyList<(float Start, float End)> Morph { get; }

    public int Count => Resolutions.Count;

    /// <summary>
    /// The level the water mirror draws in place of every finer one (renderer.md §8.3, §10.6): the chain's first level not
    /// finer than the fine grid (<see cref="TerrainLayer.FineResolution"/>, the original's finest). 0 where the chain starts
    /// there (the faithful look, Low): the mirror draws the main view's levels, as the original's reflection pass does
    /// (rendering.md §3.3: the levels are chosen once per frame, for the main camera).
    /// </summary>
    public int MirrorLevel { get; }

    TerrainLodChain(TerrainDetail detail, float lodDistance, int[] resolutions, float[] bandEnds, (float, float)[] morph)
    {
        Detail = detail;
        LodDistance = lodDistance;
        Resolutions = resolutions;
        BandEnds = bandEnds;
        Morph = morph;
        MirrorLevel = resolutions.TakeWhile(n => n > TerrainLayer.FineResolution).Count();
    }

    /// <summary>
    /// The level and stitch bits the mirror draws a block at that the main view draws at <paramref name="level"/> with
    /// <paramref name="stitch"/>: a block finer than <see cref="MirrorLevel"/> at that level without stitches (the refined
    /// selection keeps neighbours within one level, so its neighbours are drawn at that level in the mirror too, and a block
    /// at that level stitches only toward coarser ones), every other block as the main view draws it.
    /// </summary>
    public (int Level, int Stitch) InMirror(int level, int stitch) => level < MirrorLevel ? (MirrorLevel, 0) : (level, stitch);

    /// <summary>
    /// The chain as a mesh's vertex shader reads it (the global <see cref="TerrainLayer.ChainGlobal"/>,
    /// <c>shaders/terrain/drawn.gdshaderinc</c>): x the resolutions, finest first, five bits each
    /// (<see cref="GroundLevels.MaxLevels"/> of at most 31); y how many levels; z <see cref="MirrorLevel"/>.
    /// </summary>
    public Godot.Vector4I GlobalValue()
    {
        if (Count > GroundLevels.MaxLevels) throw new InvalidOperationException($"a chain of {Count} levels: the global carries {GroundLevels.MaxLevels}");
        int packed = 0;
        for (int l = 0; l < Count; l++)
        {
            if (Resolutions[l] is < 1 or > 31) throw new InvalidOperationException($"a level of resolution {Resolutions[l]}: the global carries 1 to 31");
            packed |= Resolutions[l] << (5 * l);
        }
        return new Godot.Vector4I(packed, Count, MirrorLevel, 0);
    }

    /// <summary>
    /// The chain of a setting. <c>lodDistanceSetting</c> is <c>graphics.xml &lt;Landscape lodDistance&gt;</c>;
    /// <c>groundDetail</c> the original's quality preset value (0 .. 1; the top preset's 1 unless a setting says otherwise).
    /// </summary>
    public static TerrainLodChain For(TerrainDetail detail, float lodDistanceSetting, float stepX, float stepZ, float groundDetail = 1)
    {
        float l = lodDistanceSetting * (Math.Clamp(groundDetail, 0, 1) * 5 + 0.25f)
                  + 1.15f * MathF.Sqrt(16 * stepX * stepX + 16 * stepZ * stepZ);
        // the levels nest: every vertex of a coarser level is one of the finer level's (k = 3 steps from 12 to 4)
        int[] r = detail switch
        {
            TerrainDetail.Moderate => new[] { 8, 4, 2, 1 },
            TerrainDetail.High => new[] { 12, 4, 2, 1 },
            TerrainDetail.VeryHigh => new[] { 16, 8, 4, 2, 1 },
            _ => new[] { 4, 2, 1 },
        };
        float BandEnd(int n) => n switch
        {
            1 => Never,
            2 => 1.5f * l,
            _ => 0.5f * l * 4 / n,          // n ≥ 4: the original's level-0 band, halved per doubling
        };
        var ends = r.Select(BandEnd).ToArray();
        var morph = new (float, float)[r.Length];
        for (int i = 0; i < r.Length; i++)
        {
            if (detail == TerrainDetail.Faithful || i == r.Length - 1) { morph[i] = (Never, Never); continue; }
            float prev = i == 0 ? 0 : ends[i - 1];
            morph[i] = (ends[i] - MorphPart * (ends[i] - prev), ends[i]);
        }
        return new TerrainLodChain(detail, l, r, ends, morph);
    }

    /// <summary>
    /// The original's level from the distance between the selection point and a block's box centre
    /// (<c>TerrainCell::UpdateLOD</c> S 006b55e0): <c>min(2, trunc(d / lodDistance + 0.5))</c>, 0 when lodDistance ≤ 0.
    /// </summary>
    public int OriginalLevel(float d) => LodDistance <= 0 ? 0 : Math.Min(2, (int)(d / LodDistance + 0.5f));

    /// <summary>
    /// The point the levels are measured from: 70 % of the way from the camera to the point it looks at, as the
    /// original's (rendering.md §3.3).
    /// </summary>
    public static Vector2 SelectionPoint(Vector3 camera, Vector3 target)
    {
        var e = camera + 0.7f * (target - camera);
        return new Vector2(e.X, e.Z);
    }
}

/// <summary>
/// The terrain's blocks as the level selection sees them: 4 × 4 cells each (clamped at the map's last row and column),
/// in rows; their boxes' centres and their x, z rectangles in Godot's axes; the four neighbours (x − 1, x + 1, y − 1,
/// y + 1: sides 0 to 3).
/// </summary>
public sealed class TerrainBlockGrid
{
    public int Columns { get; }
    public int Rows { get; }
    public int Count => Columns * Rows;
    public Vector2[] Centres { get; }
    public (Vector2 Min, Vector2 Max)[] Rects { get; }

    public TerrainBlockGrid(int columns, int rows, Vector2[] centres, (Vector2, Vector2)[] rects)
    {
        Columns = columns;
        Rows = rows;
        Centres = centres;
        Rects = rects;
    }

    /// <summary>
    /// The neighbour of a block on a side (0: x − 1, 1: x + 1, 2: y − 1, 3: y + 1), or -1 at the map's edge.
    /// </summary>
    public int Neighbour(int block, int side)
    {
        int bx = block % Columns, by = block / Columns;
        (bx, by) = side switch { 0 => (bx - 1, by), 1 => (bx + 1, by), 2 => (bx, by - 1), _ => (bx, by + 1) };
        return bx < 0 || by < 0 || bx >= Columns || by >= Rows ? -1 : by * Columns + bx;
    }

    /// <summary>
    /// The distance in x, z from a point to the nearest point of a block's rectangle.
    /// </summary>
    public float NearestDistance(int block, Vector2 p)
    {
        var (min, max) = Rects[block];
        var q = Vector2.Clamp(p, min, max);
        return Vector2.Distance(p, q);
    }
}

/// <summary>
/// Chooses every block's level once per frame (renderer.md §10.3) and which of its edges stitch to a coarser neighbour.
/// Faithful follows the original exactly (rendering.md §3.3): the level from the box centre's distance, no hysteresis,
/// and of two neighbours with different levels the finer stitches, levels 0 and 1 only. The refined settings measure to
/// the block's nearest point, step to a coarser level only <see cref="TerrainLodChain.Hysteresis"/> past its end, keep
/// neighbours within one level of each other, and stitch every finer block to its coarser neighbours.
/// </summary>
public sealed class TerrainLodSelector
{
    readonly TerrainBlockGrid grid;
    readonly TerrainLodChain chain;
    readonly TerrainLodScales? scales;
    readonly int[] levels;
    readonly int[] stitch;

    /// <summary>
    /// Every block's chosen level (an index into the chain).
    /// </summary>
    public IReadOnlyList<int> Levels => levels;

    /// <summary>
    /// Every block's stitch bits: bit s set when its side s takes the coarser neighbour's edge.
    /// </summary>
    public IReadOnlyList<int> Stitch => stitch;

    /// <param name="grid">the blocks</param>
    /// <param name="chain">the levels</param>
    /// <param name="scales">with the setting <c>Terrain lod="Shape"</c>: how far each block's bands reach beyond the chain's
    /// (<see cref="TerrainLodScales"/>); null: the chain's bands, as the original</param>
    public TerrainLodSelector(TerrainBlockGrid grid, TerrainLodChain chain, TerrainLodScales? scales = null)
    {
        this.grid = grid;
        this.chain = chain;
        this.scales = scales;
        levels = new int[grid.Count];
        stitch = new int[grid.Count];
        Array.Fill(levels, chain.Count - 1);
    }

    /// <summary>
    /// Chooses the levels for a selection point; returns whether any level or stitch bit changed.
    /// </summary>
    public bool Update(Vector2 eye)
    {
        bool changed = false;
        int last = chain.Count - 1;
        for (int b = 0; b < levels.Length; b++)
        {
            int l;
            if (chain.Faithful)
            {
                float d = Vector2.Distance(grid.Centres[b], eye);
                if (scales is null) l = chain.OriginalLevel(d);
                else
                {
                    // the original's rule with the block's own band ends (OriginalLevel: level 0 below 0.5 L, 1 below 1.5 L)
                    l = 0;
                    while (l < last && chain.LodDistance > 0 && d >= chain.BandEnds[l] * scales.Scale(b, l)) l++;
                }
            }
            else
            {
                float d = grid.NearestDistance(b, eye);
                l = levels[b];
                while (l < last && d >= chain.BandEnds[l] * Band(b, l) + TerrainLodChain.Hysteresis) l++;
                while (l > 0 && d < chain.BandEnds[l - 1] * Band(b, l - 1)) l--;
            }
            if (l != levels[b]) { levels[b] = l; changed = true; }
        }
        if (!chain.Faithful || scales is not null)
        {
            // neighbours within one level: a coarse block next to a fine one is drawn one level finer; its vertices beyond
            // that level's end are blended fully into the next one, so it still shows its own level's shape. The faithful
            // levels by shape too: a rock's block may stay fine far out, and the original's stitching closes only a step of
            // one level (rendering.md §3.3)
            for (bool again = true; again;)
            {
                again = false;
                for (int b = 0; b < levels.Length; b++)
                    for (int s = 0; s < 4; s++)
                    {
                        int n = grid.Neighbour(b, s);
                        if (n >= 0 && levels[b] > levels[n] + 1) { levels[b] = levels[n] + 1; again = changed = true; }
                    }
            }
        }
        for (int b = 0; b < levels.Length; b++)
        {
            int mask = 0;
            for (int s = 0; s < 4; s++)
            {
                int n = grid.Neighbour(b, s);
                if (n < 0 || levels[b] >= levels[n]) continue;
                if (chain.Faithful && levels[b] > 1) continue;
                mask |= 1 << s;
            }
            if (mask != stitch[b]) { stitch[b] = mask; changed = true; }
        }
        return changed;
    }

    // a refined block's band scale: the largest of its vertices' (its own and its neighbours', which share its edges), so the
    // block keeps a level while any of its vertices still blends within it
    float Band(int b, int level) => scales?.SelectionScale(b, level) ?? 1;
}

/// <summary>
/// How far each block's bands reach beyond the chain's (renderer.md §10.3), per block and level, for two needs of the remake's
/// own:
/// <list type="bullet">
/// <item>The setting <c>&lt;Terrain lod="Shape"&gt;</c>: the levels keep the terrain's shape. The original chooses a block's
/// level by distance alone (rendering.md §3.3), so a block whose coarser level loses a tall, narrow formation (a rock needle a
/// few fine vertices wide; the shipped maps have blocks losing 5 to 13 units at their first change, sp05_icebound and C09 among
/// them) shows it at full height near the camera and without it beyond the band's end; the shape changes as the camera moves.
/// Here every block's band ends where the height its coarser level loses stays below <see cref="Tolerance"/> on screen:
/// <c>end = max(chain end, error / Tolerance)</c>, as a scale of the chain's end per block and level. Blocks whose coarser
/// level loses little keep the original's bands.</item>
/// <item>Kept ground (<see cref="Keep"/>, every refined detail): a block under a building's or a harbour's plot
/// (<see cref="KeptGround"/>) is never drawn coarser than the fine grid, the finest level that keeps every height sample,
/// and its vertices at that level, those on its edges included, never blend into the next one, so the levelled samples a house
/// stands on do not move with the camera; its finer levels keep the chain's bands and blends, as the plot's decal is projected
/// onto the level drawn there. Its neighbours keep their own bands: an edge toward a coarser neighbour is
/// stitched to that neighbour's (unblended) edge, which changes the kept block only in its triangles along that edge, so the
/// blocks kept for a plot are those under its box grown by one fine step (<see cref="TerrainMesher.BlocksUnder"/>).</item>
/// </list>
/// <para>
/// The error of a level is the largest height difference between its vertices and the next coarser level's triangles there
/// (what the switch, or the refined settings' blend, takes away), for the levels up to the fine grid; the denser levels are
/// subdivisions of the smooth surface and keep the chain's bands. A vertex blends with the largest scale of the blocks that
/// hold it (<see cref="VertexScale"/>), so the blocks sharing an edge move it alike; a block is selected with the largest
/// measured scale of itself and its eight neighbours (<see cref="SelectionScale"/>), so it keeps a level while any of its
/// vertices still needs it, and a kept block with the kept scale.
/// </para>
/// </summary>
public sealed class TerrainLodScales
{
    /// <summary>
    /// The height a level change may take away, as an angle seen from the selection point: 0.01 rad, about 20 pixels on a
    /// 1920-pixel-wide picture at the camera's 50° [the remake's own], the pop the original's first band shows for a block
    /// losing 1.36 units. A block losing up to that keeps the original's first band (135.8 units at the top preset), one
    /// losing 6 units (a rock needle) stays at the fine grid up to 600 units. On the shipped maps 4 to 40 % of the blocks
    /// lose more than 1.36 units at their first change, 0 to 11 % more than 2.7.
    /// </summary>
    public const float Tolerance = 0.01f;

    readonly TerrainMesher mesher;
    readonly TerrainLodChain chain;
    readonly bool shape;
    readonly float[] errors, scales, selection;
    // per block and level the measured scale (Terrain lod="Shape"; else 1); per block how many owners keep its ground (Keep),
    // and how many blocks are kept
    readonly int[] kept;
    int keptBlocks;
    readonly int levels;

    /// <param name="mesher">the map's blocks and surface</param>
    /// <param name="chain">the levels</param>
    /// <param name="shape">the setting <c>Terrain lod="Shape"</c>: the bands from the height the levels lose; false: the
    /// chain's bands but where ground is kept</param>
    public TerrainLodScales(TerrainMesher mesher, TerrainLodChain chain, bool shape = true)
    {
        this.mesher = mesher;
        this.chain = chain;
        this.shape = shape;
        levels = chain.Count;
        int n = mesher.Grid.Count * levels;
        errors = new float[n];
        scales = new float[n];
        selection = new float[n];
        kept = new int[mesher.Grid.Count];
        Array.Fill(scales, 1f);
        Array.Fill(selection, 1f);
        if (!shape) return;
        var all = Enumerable.Range(0, mesher.Grid.Count).ToArray();
        Parallel.For(0, all.Length, ParallelWork.Options, b => Measure(b));
        for (int b = 0; b < all.Length; b++) Select(b);
    }

    /// <summary>
    /// The largest height difference between a block's level and the next coarser level (0 for the last level and the
    /// levels finer than the fine grid).
    /// </summary>
    public float Error(int block, int level) => errors[block * levels + level];

    /// <summary>
    /// How far beyond the chain's end a block's level reaches (1: the chain's end; a kept block's fine grid level:
    /// <see cref="TerrainLodChain.Never"/>).
    /// </summary>
    public float Scale(int block, int level) =>
        kept[block] > 0 ? MathF.Max(scales[block * levels + level], KeepScale(level)) : scales[block * levels + level];

    /// <summary>
    /// The largest measured <see cref="Scale"/> of a block and its eight neighbours, the kept scale for a kept block: how far
    /// the block keeps a level.
    /// </summary>
    public float SelectionScale(int block, int level) => selection[block * levels + level];

    /// <summary>
    /// The ground of these blocks changed: their errors are measured again. Returns the blocks whose vertices blend
    /// differently now (a block whose scale changed and its eight neighbours), to be rebuilt with them.
    /// </summary>
    public IReadOnlyCollection<int> Update(IEnumerable<int> blocks)
    {
        var changed = new HashSet<int>();
        if (!shape) return changed;
        foreach (int b in blocks)
        {
            var before = scales.AsSpan(b * levels, levels).ToArray();
            Measure(b);
            if (!before.AsSpan().SequenceEqual(scales.AsSpan(b * levels, levels))) changed.Add(b);
        }
        return Reselect(changed);
    }

    /// <summary>
    /// Owners keep (<paramref name="add"/> true) or let go of the ground of these blocks (<see cref="KeptGround"/>): a kept
    /// block is never drawn coarser than the fine grid and its vertices at that level, those on its edges included, never blend
    /// into the next one. Counted per
    /// block, so overlapping owners keep a block until the last lets go. Returns the blocks whose vertices blend differently now
    /// (a block whose state changed and its eight neighbours, which share its edge vertices), to be rebuilt. The faithful
    /// chain keeps the original's levels: nothing.
    /// </summary>
    public IReadOnlyCollection<int> Keep(IEnumerable<int> blocks, bool add)
    {
        var changed = new HashSet<int>();
        if (chain.Faithful) return changed;
        foreach (int b in blocks)
        {
            bool was = kept[b] > 0;
            kept[b] = Math.Max(0, kept[b] + (add ? 1 : -1));
            if (was == kept[b] > 0) continue;
            keptBlocks += add ? 1 : -1;
            changed.Add(b);
        }
        return Reselect(changed);
    }

    /// <summary>
    /// Whether owners keep a block's ground (<see cref="Keep"/>).
    /// </summary>
    public bool Kept(int block) => kept[block] > 0;

    // the scale a kept block's level takes: the fine grid's level (the finest that keeps every height sample) is kept at every
    // distance, its band and its blend start reaching Never; the finer levels keep the chain's bands
    float KeepScale(int level)
    {
        if (chain.Resolutions[level] != TerrainLayer.FineResolution) return 1;
        var (start, _) = chain.Morph[level];
        return start >= TerrainLodChain.Never || start <= 0 ? 1 : TerrainLodChain.Never / start;
    }

    // the blocks around those whose scales changed select anew
    HashSet<int> Reselect(HashSet<int> changed)
    {
        var again = new HashSet<int>();
        foreach (int b in changed)
            foreach (int n in Around(mesher.Grid, b)) again.Add(n);
        foreach (int b in again) Select(b);
        return again;
    }

    /// <summary>
    /// The scale a vertex of a level blends with: the largest of the blocks that hold every cell it lies between (a vertex
    /// inside a block: that block; on a block edge: both blocks; at a block corner: up to four). <c>cells</c> are the cell
    /// triangle's corners, <c>weights</c> the vertex's barycentric weights on them.
    /// </summary>
    public float VertexScale(ReadOnlySpan<Cell> cells, ReadOnlySpan<float> weights, int level)
    {
        if (!shape && keptBlocks == 0) return 1;
        float best = 1;
        // the blocks of the first cell with a weight, kept when they hold every other such cell too
        int first = -1;
        for (int k = 0; k < cells.Length; k++) if (weights[k] > 1e-5f) { first = k; break; }
        if (first < 0) return 1;
        // the blocks whose cell rectangles (shared corners included) hold the first cell (a loop per vertex: no iterator)
        var c = cells[first];
        var grid = mesher.Grid;
        for (int by = Math.Max(0, c.Y / MapGeometry.BlockCells - 1); by <= Math.Min(grid.Rows - 1, c.Y / MapGeometry.BlockCells); by++)
            for (int bx = Math.Max(0, c.X / MapGeometry.BlockCells - 1); bx <= Math.Min(grid.Columns - 1, c.X / MapGeometry.BlockCells); bx++)
            {
                int b = by * grid.Columns + bx;
                if (!Holds(b, c)) continue;
                bool all = true;
                for (int k = 0; k < cells.Length && all; k++)
                    if (k != first && weights[k] > 1e-5f && !Holds(b, cells[k])) all = false;
                if (all) best = MathF.Max(best, Scale(b, level));
            }
        return best;
    }

    bool Holds(int block, Cell c)
    {
        var (x0, y0, x1, y1) = mesher.CellRect(block);
        return c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1;
    }

    static IEnumerable<int> Around(TerrainBlockGrid grid, int b)
    {
        int bx = b % grid.Columns, by = b / grid.Columns;
        for (int y = Math.Max(0, by - 1); y <= Math.Min(grid.Rows - 1, by + 1); y++)
            for (int x = Math.Max(0, bx - 1); x <= Math.Min(grid.Columns - 1, bx + 1); x++)
                yield return y * grid.Columns + x;
    }

    void Select(int b)
    {
        for (int l = 0; l < levels; l++)
        {
            float m = 1;
            foreach (int n in Around(mesher.Grid, b)) m = MathF.Max(m, scales[n * levels + l]);
            selection[b * levels + l] = kept[b] > 0 ? MathF.Max(m, KeepScale(l)) : m;
        }
    }

    // a block's errors and scales per level: its cell triangles' lattice points at the level against the next coarser
    // level's triangle there (the flat interpolation the refined settings blend toward and the switch shows)
    void Measure(int b)
    {
        var (x0, y0, x1, y1) = mesher.CellRect(b);
        var surface = mesher.Surface;
        for (int l = 0; l < levels; l++)
        {
            int n = chain.Resolutions[l];
            float e = 0;
            if (n <= 4 && l + 1 < levels)
            {
                int nc = chain.Resolutions[l + 1];
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        for (int t = 0; t < 2; t++)
                        {
                            var c = TerrainMesher.Triangle(x, y, t);
                            Vector2 a = TerrainMesher.Corner(c[0]), ab = TerrainMesher.Corner(c[1]) - a, ac = TerrainMesher.Corner(c[2]) - a;
                            for (int j = 0; j <= n; j++)
                                for (int i = 0; i <= n - j; i++)
                                {
                                    float h = surface.At(a + ab * ((float)i / n) + ac * ((float)j / n), SurfaceMode.Flat).Height;
                                    e = MathF.Max(e, MathF.Abs(h - Coarser(surface, a, ab, ac, (float)i * nc / n, (float)j * nc / n, nc)));
                                }
                        }
            }
            errors[b * levels + l] = e;
            scales[b * levels + l] = chain.BandEnds[l] >= TerrainLodChain.Never ? 1 : MathF.Max(1, e / (Tolerance * chain.BandEnds[l]));
        }
    }

    // the coarser level's flat triangle at lattice coordinates (ci, cj) of resolution nc
    static float Coarser(TerrainSurface surface, Vector2 a, Vector2 ab, Vector2 ac, float ci, float cj, int nc)
    {
        int i0 = (int)MathF.Floor(ci + 1e-4f), j0 = (int)MathF.Floor(cj + 1e-4f);
        float fi = Math.Max(0, ci - i0), fj = Math.Max(0, cj - j0);
        float H(int i, int j) => surface.At(a + ab * ((float)i / nc) + ac * ((float)j / nc), SurfaceMode.Flat).Height;
        if (fi + fj <= 1 + 1e-4f)
            return (1 - fi - fj) * H(i0, j0) + (fi > 1e-5f ? fi * H(i0 + 1, j0) : 0) + (fj > 1e-5f ? fj * H(i0, j0 + 1) : 0);
        return (fi + fj - 1) * H(i0 + 1, j0 + 1) + (1 - fi) * H(i0, j0 + 1) + (1 - fj) * H(i0 + 1, j0);
    }
}
