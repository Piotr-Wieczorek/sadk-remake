using System.Numerics;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// What a layer laid on the terrain (the streets, their crossings and door paths, the street previews) needs to lie on the
/// level of detail the terrain draws under it (docs/remake/renderer.md §10.3, §15.1). Such a layer is laid once on the drawn
/// surface (<see cref="MapGeometry.HeightAt"/>), while the terrain draws each 4 × 4 cell block at a level chosen by its
/// distance (<see cref="TerrainLodSelector"/>), stitches its edges toward coarser neighbours and, with the refined details,
/// blends each level into the next coarser one: over concave ground a coarser level lies above the surface and the layer
/// would be drawn under it, over convex ground below.
/// <para>
/// So every vertex carries (<see cref="Vertex"/>, <see cref="At"/>) how far each level of the chain lies above or below the
/// surface at its place, the block that draws the ground there, and for the faithful levels 0 and 1 how far the original's
/// stitch moves that level's surface there for each side of the block (<see cref="TerrainMesher.FaithfulStitch"/>: an odd
/// vertex of a stitched edge takes its two edge neighbours' average, the next level's edge). The terrain layer keeps a
/// texture with one texel per block (<see cref="Texel"/>): the level it is drawn at, the distances over which that level
/// blends into the next one (as the block's inner vertices blend) and its faithful stitch bits. The vertex shader
/// (<c>shaders/terrain/lod.gdshaderinc</c>, <see cref="Offset"/> on the CPU) moves the vertex by its offset at that level,
/// stitched, blended toward the next level's as the terrain's vertices blend. The original pulls its streets toward the eye
/// by about 9 % of the view depth instead (<c>SetNearPlaneOffset</c> S 004d9e10 in <c>StreetRenderer::Render</c> S 006c3ab0),
/// which also draws them over what stands on them; the remake's streets keep their small pull (street.gdshader) and lie on
/// the ground drawn.
/// </para>
/// <para>
/// [inferred] The refined stitch (<see cref="TerrainMesher.RefinedStitch"/>) and an edge vertex's blend, which takes the
/// larger scale of the blocks sharing the edge, change the terrain's triangles along a block's edge from the block's own
/// level; a vertex there follows its block's level (a few hundredths of a unit on hilly ground,
/// <c>GroundLevelsTests</c>).
/// </para>
/// </summary>
public static class GroundLevels
{
    /// <summary>
    /// The levels a vertex carries (the longest chain, <see cref="TerrainDetail.VeryHigh"/>'s).
    /// </summary>
    public const int MaxLevels = 5;

    /// <summary>
    /// <c>CUSTOM1.w</c> of a vertex that carries its levels: 2, because a mesh without the attribute reads 0 or 1 there.
    /// </summary>
    public const float Carries = 2;

    /// <summary>
    /// What a vertex carries: <see cref="Offsets"/> (<c>CUSTOM0</c>) the offsets of the levels 0 to 3 from the surface;
    /// <see cref="Extra"/> (<c>CUSTOM1</c>) level 4's offset, the block's column and row, and <see cref="Carries"/>;
    /// <see cref="Stitch0"/> and <see cref="Stitch1"/> (<c>CUSTOM2</c>, <c>CUSTOM3</c>) how far the faithful stitch of each
    /// side of the block (x − 1, x + 1, y − 1, y + 1) moves level 0's and level 1's surface at the vertex.
    /// </summary>
    public readonly record struct Vertex(Vector4 Offsets, Vector4 Extra, Vector4 Stitch0, Vector4 Stitch1)
    {
        /// <summary>
        /// The floats of a vertex (<see cref="CopyTo(Span{float})"/>).
        /// </summary>
        public const int Floats = 16;

        /// <summary>
        /// The four vectors' components in order (<c>CUSTOM0</c> to <c>CUSTOM3</c>).
        /// </summary>
        public void CopyTo(List<float> into)
        {
            Span<float> floats = stackalloc float[Floats];
            CopyTo(floats);
            foreach (float f in floats) into.Add(f);
        }

        /// <summary>
        /// The four vectors' components in order into <paramref name="into"/> (<see cref="Floats"/> of them).
        /// </summary>
        public void CopyTo(Span<float> into)
        {
            Offsets.CopyTo(into);
            Extra.CopyTo(into[4..]);
            Stitch0.CopyTo(into[8..]);
            Stitch1.CopyTo(into[12..]);
        }
    }

    /// <summary>
    /// What the vertex at Godot's <paramref name="x"/>, <paramref name="z"/> carries (<see cref="Vertex"/>). Thread-safe: it
    /// reads the surface only.
    /// </summary>
    public static Vertex At(TerrainSurface surface, TerrainLodChain chain, int mapWidth, int mapHeight, float x, float z)
    {
        if (chain.Count > MaxLevels) throw new ArgumentException($"a chain of {chain.Count} levels: a vertex carries {MaxLevels}");
        var p = surface.ToGrid(x, z);
        float h = surface.Height(p, chain.Mode);
        Span<float> d = stackalloc float[MaxLevels];
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        for (int l = 0; l < chain.Count; l++)
        {
            // the levels up to the fine grid have their vertices on height samples, where every surface mode passes, and are
            // flat between them
            int n = chain.Resolutions[l];
            d[l] = surface.LevelHeight(p, n, n <= TerrainLayer.FineResolution ? SurfaceMode.Flat : chain.Mode, corners, weights) - h;
        }
        var (bx, by) = BlockAt(surface, p, mapWidth, mapHeight);
        Span<float> stitch = stackalloc float[8];
        if (chain.Faithful) FaithfulStitches(surface, chain, p, bx, by, mapWidth, mapHeight, stitch);
        return new Vertex(new Vector4(d[0], d[1], d[2], d[3]), new Vector4(d[4], bx, by, Carries),
            new Vector4(stitch[0], stitch[1], stitch[2], stitch[3]), new Vector4(stitch[4], stitch[5], stitch[6], stitch[7]));
    }

    // per faithful level 0 and 1 (stitch[4 l + side]): the point's weight on each vertex of its level's triangle that is an odd
    // vertex of one of its block's sides, times how far the stitch moves that vertex (to the next level's edge)
    static void FaithfulStitches(TerrainSurface surface, TerrainLodChain chain, Vector2 p, int bx, int by, int mapWidth, int mapHeight,
        Span<float> stitch)
    {
        int x0 = bx * MapGeometry.BlockCells, y0 = by * MapGeometry.BlockCells;
        int x1 = Math.Min(x0 + MapGeometry.BlockCells, mapWidth - 1), y1 = Math.Min(y0 + MapGeometry.BlockCells, mapHeight - 1);
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        Span<Vector2> c2 = stackalloc Vector2[3];
        Span<float> w2 = stackalloc float[3];
        // the original stitches the levels 0 and 1 only (TerrainLodSelector)
        for (int l = 0; l < Math.Min(2, chain.Count - 1); l++)
        {
            int n = chain.Resolutions[l];
            surface.LevelTriangle(p, n, corners, weights);
            for (int k = 0; k < 3; k++)
            {
                if (weights[k] <= 1e-6f) continue;
                int side = StitchedSide(corners[k], n, x0, y0, x1, y1);
                if (side < 0) continue;
                var q = corners[k];
                float moved = surface.LevelHeight(q, chain.Resolutions[l + 1], SurfaceMode.Flat, c2, w2) - surface.Height(q, SurfaceMode.Flat);
                stitch[4 * l + side] += weights[k] * moved;
            }
        }
    }

    /// <summary>
    /// The side of the block with cells <paramref name="x0"/> .. <paramref name="x1"/>, <paramref name="y0"/> ..
    /// <paramref name="y1"/> whose stitch moves the lattice point <paramref name="q"/> (grid space) of a level of resolution
    /// <paramref name="n"/> (0: column x0, 1: column x1, 2: row y0, 3: row y1), or −1: a point of a cell edge along that side,
    /// odd along it (<see cref="TerrainMesher.FaithfulStitch"/>; its block edges are <c>AddTriangle</c>'s).
    /// </summary>
    public static int StitchedSide(Vector2 q, int n, int x0, int y0, int x1, int y1)
    {
        const float eps = 1e-3f;
        static bool Odd(float steps) => ((int)MathF.Round(steps) & 1) == 1;
        // a row: the cells' sample vertices 4 grid steps apart
        for (int side = 2; side <= 3; side++)
        {
            int row = side == 2 ? y0 : y1;
            if (MathF.Abs(q.Y - 4 * row) > eps) continue;
            float from = TerrainMesher.Corner(new Cell(x0, row)).X, to = TerrainMesher.Corner(new Cell(x1, row)).X;
            if (q.X < from - eps || q.X > to + eps) continue;
            if (Odd((q.X - from) * n / 4)) return side;
        }
        // a column: from cell (x, y) to (x, y + 1), shifted 2 steps on odd rows
        int y = (int)MathF.Floor(q.Y / 4 + eps);
        float t = (q.Y - 4 * y) / 4;
        if (y < y0 || y >= y1 || t < eps || !Odd(t * n)) return -1;
        for (int side = 0; side <= 1; side++)
        {
            int column = side == 0 ? x0 : x1;
            var a = TerrainMesher.Corner(new Cell(column, y));
            var b = TerrainMesher.Corner(new Cell(column, y + 1));
            if (MathF.Abs(q.X - (a.X + (b.X - a.X) * t)) <= eps) return side;
        }
        return -1;
    }

    /// <summary>
    /// The block whose triangles hold a grid-space point (<see cref="TerrainMesher.CellRect"/>: block (bx, by) holds the
    /// cell quads x0 ≤ x &lt; x1, y0 ≤ y &lt; y1): the cell triangle under it, whose corners' smallest x and y are its quad's.
    /// </summary>
    public static (int X, int Y) BlockAt(TerrainSurface surface, Vector2 p, int mapWidth, int mapHeight)
    {
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        surface.LevelTriangle(p, 1, corners, weights);
        int qx = int.MaxValue, qy = int.MaxValue;
        foreach (var c in corners)
        {
            var cell = TerrainMesher.CellAt(c);
            qx = Math.Min(qx, cell.X);
            qy = Math.Min(qy, cell.Y);
        }
        var (columns, rows) = TerrainMesher.BlockCounts(mapWidth, mapHeight);
        return (Math.Clamp(qx / MapGeometry.BlockCells, 0, columns - 1), Math.Clamp(qy / MapGeometry.BlockCells, 0, rows - 1));
    }

    /// <summary>
    /// A block's texel: the level it is drawn at; the distances from the selection point over which that level blends into
    /// the next coarser one as <see cref="TerrainMesher.BuildBlock"/> gives them to the block's inner vertices (the chain's, by
    /// the block's <see cref="TerrainLodScales.Scale"/>), <see cref="TerrainLodChain.Never"/> twice where the level does not
    /// blend (the faithful levels, the last level, kept ground); the stitch bits it is drawn with where the faithful stitch
    /// applies (levels 0 and 1), else 0.
    /// </summary>
    public static Vector4 Texel(TerrainLodChain chain, TerrainLodScales? scales, int block, int level, int stitch)
    {
        var (start, end) = chain.Morph[level];
        if (chain.Faithful) return new Vector4(level, TerrainLodChain.Never, TerrainLodChain.Never, level <= 1 ? stitch : 0);
        if (level + 1 >= chain.Count || start >= TerrainLodChain.Never)
            return new Vector4(level, TerrainLodChain.Never, TerrainLodChain.Never, 0);
        float sc = scales?.Scale(block, level) ?? 1;
        return new Vector4(level, start * sc, end * sc, 0);
    }

    /// <summary>
    /// The height a vertex moves by (<c>sadk_ground_level_offset</c>, shaders/terrain/lod.gdshaderinc): its offset at its
    /// block's level with the block's faithful stitches, blended toward the next level's by the vertex's x, z distance from the
    /// selection point while the refined blend runs (<paramref name="morph"/>); 0 for a vertex that carries no levels.
    /// </summary>
    public static float Offset(Vertex v, Vector4 texel, Vector2 eye, Vector2 xz, bool morph)
    {
        if (v.Extra.W < Carries - 0.5f) return 0;
        Span<float> o = stackalloc float[] { v.Offsets.X, v.Offsets.Y, v.Offsets.Z, v.Offsets.W, v.Extra.X };
        int l = Math.Clamp((int)(texel.X + 0.5f), 0, MaxLevels - 1);
        float h = o[l];
        int mask = (int)(texel.W + 0.5f);
        var bits = new Vector4(mask & 1, (mask >> 1) & 1, (mask >> 2) & 1, (mask >> 3) & 1);
        if (l == 0) h += Vector4.Dot(v.Stitch0, bits);
        else if (l == 1) h += Vector4.Dot(v.Stitch1, bits);
        if (!morph) return h;
        float m = Math.Clamp((Vector2.Distance(xz, eye) - texel.Y) / MathF.Max(texel.Z - texel.Y, 1e-3f), 0, 1);
        return h + (o[Math.Min(l + 1, MaxLevels - 1)] - h) * m;
    }
}
