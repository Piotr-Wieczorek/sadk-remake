using Godot;
using Sadk.Formats.Map;

namespace Core.Game.Rendering;

/// <summary>
/// One flat water rectangle in Godot's x and z, at the water level.
/// </summary>
public readonly record struct WaterRect(float X0, float Z0, float X1, float Z1);

/// <summary>
/// One segment of the map's border skirt (<c>MapBorderSegment</c>, S 006a7fa0) in the original's x and z (Godot's z is its
/// negation): the box's x and z as coded (corner 0xc's z range is inverted) and the sides it lies on (<c>edgeFlags</c>: 1
/// the first row, 2 the last column, 4 the last row, 8 the first column; the corners 9, 3, 0xc and 6).
/// </summary>
public readonly record struct BorderSegment(float MinX, float MinZ, float MaxX, float MaxZ, int Flags);

/// <summary>
/// Where the water lies (sadk-resurrected docs/sim/rendering.md §3.5): one flat quad per terrain block of 4 × 4 cells whose
/// lowest vertex lies below the water level, at the water height, grouped by region (docs/remake/renderer.md §4.3, §11);
/// and the map's border skirt. Apart from Godot's meshes so it can be tested.
/// <para>
/// A block is the original's <c>TerrainCell</c> (<c>CTerrainCellMgr::CreateTerrainCells</c> S 006b73b0,
/// <c>TerrainCell::Init</c> S 006b61f0): cells <c>x0 = 4 bx</c> .. <c>x1 = min(x0 + 4, W − 1)</c> (rows likewise), with an
/// overhang of <c>x0 + 5 − W</c> cells when <c>x0 + 4 ≥ W</c> (the same for rows), <c>(W + 3) / 4</c> blocks across. Its box
/// in x and z runs from the first cell's sample vertex to the last one's, the x end two vertex steps further on an even
/// last row (<c>Map_GetDoubleTileStepX</c> S 00686fd0) and <c>overhang × stepX</c> further; the row overhang goes into the
/// box's height, not its z (S 006b6266: <c>stepZ × overhangY</c> is added to the maximum's y, which
/// <c>TerrainCell::UpdateHeightRange</c> S 006b62b0 then overwrites).
/// </para>
/// </summary>
public static class WaterMesher
{
    /// <summary>
    /// How far the border skirt reaches beyond the map's edge: 200.0 [known] S 006a7fa0 (double at S 007e2a78), measured
    /// from the edge blocks' boxes; each segment also reaches into the map by multiples of <c>Map_GetDoubleTileStepX</c>
    /// S 00686fd0 (two vertex steps).
    /// </summary>
    public const float BorderReach = 200;

    /// <summary>
    /// The water quads by region (region = by / regionBlocks * regionsX + bx / regionBlocks over the 4 × 4 cell blocks).
    /// Quads meet edge to edge, so no water is blended twice.
    /// </summary>
    public static SortedDictionary<int, List<WaterRect>> Blocks(MapGeometry g, int regionBlocks)
    {
        var result = new SortedDictionary<int, List<WaterRect>>();
        var (columns, rows) = BlockCount(g);
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++)
            {
                if (Block(g, bx, by) is not { } rect) continue;
                int region = RegionOf(g, bx, by, regionBlocks);
                if (!result.TryGetValue(region, out var list)) result[region] = list = new List<WaterRect>();
                list.Add(rect);
            }
        return result;
    }

    /// <summary>
    /// The 4 × 4 cell blocks across and down: <c>(W − 1 + 4) / 4</c> and <c>(H − 1 + 4) / 4</c> (S 006b73b0).
    /// </summary>
    public static (int Columns, int Rows) BlockCount(MapGeometry g) => (BlocksAcross(g.Map.Width), BlocksAcross(g.Map.Height));

    static int BlocksAcross(int cells) => (cells + MapGeometry.BlockCells - 1) / MapGeometry.BlockCells;

    /// <summary>
    /// The region of a block (<see cref="Blocks"/>).
    /// </summary>
    public static int RegionOf(MapGeometry g, int bx, int by, int regionBlocks)
    {
        regionBlocks = Math.Max(1, regionBlocks);
        int side = MapGeometry.BlockCells * regionBlocks;
        int regionsX = (g.Map.Width + side - 1) / side;
        return by / regionBlocks * regionsX + bx / regionBlocks;
    }

    /// <summary>
    /// The grid vertices a block's lowest height is taken over (<c>TerrainCell::UpdateHeightRange</c> S 006b62b0): x from the
    /// first cell's sample vertex (<c>4 x0</c>, two more on an odd first row) to the last one's (<c>4 x1</c>, two more on an odd
    /// last row) on every row from <c>4 y0</c> to <c>4 y1</c>, clipped to the grid.
    /// </summary>
    public static (int X0, int Y0, int X1, int Y1) BlockVertices(MapGeometry g, int bx, int by)
    {
        var m = g.Map;
        var (x0, y0, x1, y1, _) = BlockCells(g, bx, by);
        return (4 * x0 + 2 * (y0 & 1), 4 * y0, Math.Min(4 * x1 + 2 * (y1 & 1), m.VertexWidth - 1), Math.Min(4 * y1, m.VertexHeight - 1));
    }

    /// <summary>
    /// A block's cells and its column overhang (S 006b73b0).
    /// </summary>
    static (int X0, int Y0, int X1, int Y1, int OverhangX) BlockCells(MapGeometry g, int bx, int by)
    {
        int W = g.Map.Width, H = g.Map.Height;
        const int b = MapGeometry.BlockCells;
        int x0 = b * bx, y0 = b * by, x1 = x0 + b, y1 = y0 + b, ox = 0;
        if (W <= x1) { ox = x1 - W + 1; x1 = W - 1; }
        if (H <= y1) y1 = H - 1;
        return (x0, y0, x1, y1, ox);
    }

    /// <summary>
    /// A block's box in the original's x and z (<c>TerrainCell::Init</c> S 006b61f0, see the class).
    /// </summary>
    public static (float MinX, float MinZ, float MaxX, float MaxZ) BlockBox(MapGeometry g, int bx, int by)
    {
        var (x0, y0, x1, y1, ox) = BlockCells(g, bx, by);
        float s = DoubleStep(g);
        float maxX = g.D3DX(4 * x1 + 2 * (y1 & 1), 0);
        if ((y1 & 1) == 0) maxX = s + maxX;
        maxX = ox * g.StepX + maxX;
        return (g.D3DX(4 * x0 + 2 * (y0 & 1), 0), g.D3DZ(4 * y0), maxX, g.D3DZ(4 * y1));
    }

    /// <summary>
    /// <c>Map_GetDoubleTileStepX</c> S 00686fd0: <c>stepX · 0.5 · 4.0</c>.
    /// </summary>
    public static float DoubleStep(MapGeometry g) => 2 * g.StepX;

    /// <summary>
    /// One block's water quad, or null when its lowest vertex does not lie below the water level. The original asks twice:
    /// <c>TerrainCell::IsMinHeightAtOrBelowSeaLevel</c> S 006b4f60 (<c>minHeight ≤ seaLevel</c>, in
    /// <c>CMapRenderer::RenderObjectsAndWater</c> S 006889d0), then <c>WorldRenderer::AddWaterTileQuad</c> S 006a7de0 draws only
    /// when the box's lowest y lies strictly below the water level (<c>WorldRenderer +0x4a0</c>, -100 from the constructor
    /// S 006a925d, times the height scale; FCOMPP with C0|C3 clear), so a block whose lowest vertex is exactly at the
    /// water level has none. The quad is <c>EmitWaterQuad</c> S 006a6a40 over the box: x from its minimum to its maximum less
    /// two vertex steps, z over the box.
    /// </summary>
    public static WaterRect? Block(MapGeometry g, int bx, int by)
    {
        var m = g.Map;
        var (vx0, vy0, vx1, vy1) = BlockVertices(g, bx, by);
        int min = int.MaxValue;
        for (int vy = vy0; vy <= vy1; vy++)
            for (int vx = vx0; vx <= vx1; vx++) min = Math.Min(min, m.HeightAt(vx, vy));
        if (min >= g.SeaLevel) return null;
        var (minX, minZ, maxX, maxZ) = BlockBox(g, bx, by);
        return new WaterRect(minX, -maxZ, maxX - DoubleStep(g), -minZ);
    }

    // ── The border skirt ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The skirt's one height: the lowest <c>GetCellHeight</c> S 00687220 (the cell's sample vertex times the height scale)
    /// over the cells of all four edges, from <c>FLT_MAX</c> (<c>WorldRenderer::ComputeMapEdgeExtents</c> S 006a77d0, again on
    /// every height or map change that reaches an edge cell, S 006a79c0 from S 006882e0 and S 00688360).
    /// </summary>
    public static float MinEdgeHeight(MapGeometry g)
    {
        var m = g.Map;
        int W = m.Width, H = m.Height;
        float h = float.MaxValue;
        float Cell(int x, int y) => m.HeightAt(4 * x + 2 * (y & 1), 4 * y) * g.HeightScale;
        for (int y = 0; y < H; y++) { h = MathF.Min(h, Cell(0, y)); h = MathF.Min(h, Cell(W - 1, y)); }
        for (int x = 0; x < W; x++) { h = MathF.Min(h, Cell(x, 0)); h = MathF.Min(h, Cell(x, H - 1)); }
        return h;
    }

    /// <summary>
    /// The skirt's segments in the original's order (<c>WorldRenderer::BuildMapBorderSegments</c> S 006a7fa0), from the
    /// blocks' boxes (<see cref="BlockBox"/>) with <c>r</c> = <see cref="BorderReach"/> and <c>s</c> = <see cref="DoubleStep"/>:
    /// corner 9 <c>(minX − r, minZ − r)..(minX + s, minZ + s)</c> of block (0, 0); per block of the first row, flag 1,
    /// <c>(minX, minZ − r)..(maxX, minZ + s)</c>; corner 3 <c>(maxX − s, minZ − r)..(maxX + r, minZ + s)</c> of the last block
    /// of that row; corner 0xc <c>(minX − r, maxZ + r − s)..(minX + s, maxZ)</c> of the first block of the last row; per block
    /// of the last row, flag 4, <c>(minX, maxZ − s)..(maxX, maxZ + r)</c>; corner 6 <c>(maxX − s, maxZ − s)..(maxX + r,
    /// maxZ + r + s)</c> of the last block; per block of the first column, flag 8, <c>(minX − r, minZ)..(minX + 3s, maxZ)</c>
    /// (3.0 at S 007e5358); per block of the last column, flag 2, <c>(maxX − 4s, minZ)..(maxX + r, maxZ)</c> (4.0 at
    /// S 007e5b38). The boxes keep these values unordered (<c>AABB::Set</c> S 006ea2c0 stores both points as given).
    /// </summary>
    public static List<BorderSegment> BorderSegments(MapGeometry g)
    {
        var (columns, rows) = BlockCount(g);
        float r = BorderReach, s = DoubleStep(g);
        var list = new List<BorderSegment>(4 + 2 * (columns + rows));
        var b = BlockBox(g, 0, 0);
        list.Add(new(b.MinX - r, b.MinZ - r, s + b.MinX, s + b.MinZ, 9));
        for (int i = 0; i < columns; i++) { b = BlockBox(g, i, 0); list.Add(new(b.MinX, b.MinZ - r, b.MaxX, s + b.MinZ, 1)); }
        b = BlockBox(g, columns - 1, 0);
        list.Add(new(b.MaxX - s, b.MinZ - r, b.MaxX + r, s + b.MinZ, 3));
        b = BlockBox(g, 0, rows - 1);
        list.Add(new(b.MinX - r, b.MaxZ + r - s, s + b.MinX, b.MaxZ, 0xc));
        for (int i = 0; i < columns; i++) { b = BlockBox(g, i, rows - 1); list.Add(new(b.MinX, b.MaxZ - s, b.MaxX, b.MaxZ + r, 4)); }
        b = BlockBox(g, columns - 1, rows - 1);
        list.Add(new(b.MaxX - s, b.MaxZ - s, b.MaxX + r, s + (b.MaxZ + r), 6));
        for (int j = 0; j < rows; j++) { b = BlockBox(g, 0, j); list.Add(new(b.MinX - r, b.MinZ, s * 3 + b.MinX, b.MaxZ, 8)); }
        for (int j = 0; j < rows; j++) { b = BlockBox(g, columns - 1, j); list.Add(new(b.MaxX - s * 4, b.MinZ, b.MaxX + r, b.MaxZ, 2)); }
        return list;
    }

    /// <summary>
    /// The heights of a segment's four quad corners in <c>WorldRenderer::RenderMapBorder</c> S 006a7400's first pass (corner
    /// order of <see cref="QuadCorners"/>): every corner at <c>minEdgeHeight</c>, the outward ones at the water level less 1.0
    /// (double at S 007d8a08): flag 1 corners 2 and 3, else flag 4 corners 0 and 1; then flag 2 corners 1 and 3, else flag 8
    /// corners 0 and 2.
    /// </summary>
    public static (float H0, float H1, float H2, float H3) SkirtHeights(int flags, float minEdgeHeight, float waterY)
    {
        float outer = waterY - 1f;
        float h0 = minEdgeHeight, h1 = minEdgeHeight, h2 = minEdgeHeight, h3 = minEdgeHeight;
        if ((flags & 1) != 0) { h2 = outer; h3 = outer; }
        else if ((flags & 4) != 0) { h0 = outer; h1 = outer; }
        if ((flags & 2) != 0) { h1 = outer; h3 = outer; }
        else if ((flags & 8) != 0) { h0 = outer; h2 = outer; }
        return (h0, h1, h2, h3);
    }

    /// <summary>
    /// <c>WorldRenderer::EmitWaterQuad</c> S 006a6a40 (the shader-level ≥ 2 path) over a box in the original's x and z:
    /// corner 0 <c>(minX, maxZ)</c>, 1 <c>(maxX − s, maxZ)</c>, 2 <c>(minX, minZ)</c>, 3 <c>(maxX − s, minZ)</c> with
    /// <c>s</c> = <see cref="DoubleStep"/>; the triangles 0-3-1 and 3-0-2.
    /// </summary>
    public static ((float X, float Z) C0, (float X, float Z) C1, (float X, float Z) C2, (float X, float Z) C3) QuadCorners(
        MapGeometry g, float minX, float minZ, float maxX, float maxZ)
    {
        float x1 = maxX - DoubleStep(g);
        return ((minX, maxZ), (x1, maxZ), (minX, minZ), (x1, minZ));
    }

    /// <summary>
    /// The overlay "WorldElevationMap" (rendering.md §3.7): (2W + 1) × H texels, cell (x, y) owns texels 2x and 2x + 1 of
    /// row y, one texel further right on odd rows; the value is 1 − the relative depth below the water level (the
    /// texture's blue channel). Row-major, <c>result[y * (2W + 1) + t]</c>.
    /// </summary>
    public static float[] ElevationOverlay(MapGeometry g)
    {
        var blue = new float[(2 * g.Map.Width + 1) * g.Map.Height];
        ElevationOverlay(g, blue, 0, g.Map.Height - 1);
        return blue;
    }

    /// <summary>
    /// Rows <c>y0</c> .. <c>y1</c> of the overlay (<see cref="ElevationOverlay(MapGeometry)"/>) into <c>blue</c>: the rows of
    /// the cells whose sample vertices changed.
    /// </summary>
    public static void ElevationOverlay(MapGeometry g, float[] blue, int y0, int y1) =>
        ElevationOverlay(g, blue, y0, y1, 0, 2 * g.Map.Width);

    /// <summary>
    /// Texels <c>t0</c> .. <c>t1</c> of rows <c>y0</c> .. <c>y1</c> of the overlay (<see cref="ElevationOverlay(MapGeometry)"/>)
    /// into <c>blue</c>: with <see cref="OverlayColumns"/> the texels whose sample vertices lie in a change's columns.
    /// </summary>
    public static void ElevationOverlay(MapGeometry g, float[] blue, int y0, int y1, int t0, int t1)
    {
        var m = g.Map;
        int W = m.Width, H = m.Height, tw = 2 * W + 1;
        for (int y = Math.Max(0, y0); y <= Math.Min(H - 1, y1); y++)
            for (int t = Math.Max(0, t0); t <= Math.Min(tw - 1, t1); t++)
            {
                int x = Math.Clamp(((y & 1) != 0 ? t - 1 : t) / 2, 0, W - 1);
                var (vx, vy) = Sadk.Engine.Simulation.HexGrid.SampleVertex(new Sadk.Engine.Simulation.MapPos(x, y));
                float h = m.HeightAt(vx, vy);
                blue[y * tw + t] = 1 - Math.Clamp((h - g.SeaLevel) / (float)(g.DeepWaterLevel - g.SeaLevel), 0, 1);
            }
    }

    /// <summary>
    /// The overlay's texels across (of <c>2 × width + 1</c>) whose sample vertex can lie in the grid vertex columns
    /// <paramref name="vx0"/> .. <paramref name="vx1"/>: texel <c>t</c> of row <c>y</c> reads cell <c>x</c> =
    /// <c>((y odd ? t − 1 : t) / 2)</c> clamped to the map, whose sample vertex is column <c>4x + 2 (y &amp; 1)</c>, so a texel left
    /// of <c>2 (vx0 / 4) − 2</c> or right of <c>2 ((vx1 + 3) / 4) + 3</c> reads a vertex outside them, the clamped edge texels
    /// included (a change there reaches the edge column and with it the range's end). The texels outside keep their values
    /// while those vertices keep their heights.
    /// </summary>
    public static (int T0, int T1) OverlayColumns(MapGeometry g, int vx0, int vx1) =>
        (Math.Max(0, 2 * (Math.Max(0, vx0) / 4) - 2), Math.Min(2 * g.Map.Width, 2 * ((vx1 + 3) / 4) + 3));

    /// <summary>
    /// The mirror request's box of a terrain block (<c>WaterLayer</c>): the block's bounds up to the water's height when it
    /// lies at or below the sea level, else none.
    /// </summary>
    public static Aabb? MirrorBox(TerrainBlock b, int seaLevel, float waterY)
    {
        if (b.LowestHeight > seaLevel) return null;
        var end = b.Bounds.End;
        end.Y = MathF.Max(end.Y, waterY);
        return new Aabb(b.Bounds.Position, end - b.Bounds.Position);
    }

    /// <summary>
    /// Fills <paramref name="boxes"/> (cleared first) with the mirror boxes of the blocks in block order (<see cref="MirrorBox"/>)
    /// and <paramref name="at"/> (one per block) with each block's place in it, −1 for none.
    /// </summary>
    public static void MirrorBoxes(IReadOnlyList<TerrainBlock> blocks, int seaLevel, float waterY, List<Aabb> boxes, int[] at)
    {
        boxes.Clear();
        for (int i = 0; i < blocks.Count; i++)
        {
            if (MirrorBox(blocks[i], seaLevel, waterY) is not { } box)
            {
                at[i] = -1;
                continue;
            }
            at[i] = boxes.Count;
            boxes.Add(box);
        }
    }

    /// <summary>
    /// The mirror boxes (<see cref="MirrorBoxes"/>) after the blocks <paramref name="changed"/> took new bounds, the others
    /// kept: each changed block's box written in its place; false, with nothing written, when a block came to lie at or below
    /// the sea level or left it (the boxes are to be filled again, their places move).
    /// </summary>
    public static bool MirrorBoxesChanged(IReadOnlyList<TerrainBlock> blocks, int seaLevel, float waterY, List<int> changed,
        List<Aabb> boxes, int[] at)
    {
        foreach (int i in changed)
            if (blocks[i].LowestHeight <= seaLevel != at[i] >= 0) return false;
        foreach (int i in changed)
            if (MirrorBox(blocks[i], seaLevel, waterY) is { } box) boxes[at[i]] = box;
        return true;
    }

    /// <summary>
    /// The overlay's lookup in the water shader: u = x · a + b, v = z · c + d in the original's axes.
    /// </summary>
    public static Vector4 OverlayMapping(MapGeometry g)
    {
        int W = g.Map.Width, H = g.Map.Height;
        return new Vector4(1f / (4 * W * g.StepX), 0.5f / (2 * W + 1) + 0.5f, 1f / (4 * H * g.StepZ), 0.5f / H + 0.5f);
    }
}
