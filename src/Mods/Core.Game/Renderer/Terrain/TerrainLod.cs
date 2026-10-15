using System.Numerics;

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

    TerrainLodChain(TerrainDetail detail, float lodDistance, int[] resolutions, float[] bandEnds, (float, float)[] morph)
    {
        Detail = detail;
        LodDistance = lodDistance;
        Resolutions = resolutions;
        BandEnds = bandEnds;
        Morph = morph;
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

    public TerrainLodSelector(TerrainBlockGrid grid, TerrainLodChain chain)
    {
        this.grid = grid;
        this.chain = chain;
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
            if (chain.Faithful) l = chain.OriginalLevel(Vector2.Distance(grid.Centres[b], eye));
            else
            {
                float d = grid.NearestDistance(b, eye);
                l = levels[b];
                while (l < last && d >= chain.BandEnds[l] + TerrainLodChain.Hysteresis) l++;
                while (l > 0 && d < chain.BandEnds[l - 1]) l--;
            }
            if (l != levels[b]) { levels[b] = l; changed = true; }
        }
        if (!chain.Faithful)
        {
            // neighbours within one level: a coarse block next to a fine one is drawn one level finer; its vertices beyond
            // that level's end are blended fully into the next one, so it still shows its own level's shape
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
}
