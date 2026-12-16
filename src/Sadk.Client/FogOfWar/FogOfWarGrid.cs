using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.FogOfWar;

/// <summary>
/// The viewing player's exploration as the original's renderer holds it (sadk-resurrected docs/sim/rendering.md §3.7;
/// docs/remake/renderer.md §4.5), without Godot: the texels of the exploration overlay and the terrain blocks' reveal flags.
/// <para>
/// <b>Overlay</b> ("WorldElevationMap", <c>TerrainMesh::CreateOverlayTexture</c> S 006c0ca0, filled by
/// <c>TerrainMesh::ApplyVisibilityMask</c> S 006bef70): <c>(2W + 1) × H</c> texels; cell <c>(x, y)</c> owns the texels
/// <c>2x</c> and <c>2x + 1</c> of row <c>y</c>, shifted right by one texel on odd rows (the half-cell shift); the one texel
/// left over per row (the last of an even row, the first of an odd one) takes its neighbour cell's value. 255 = explored, 0 =
/// not (the original's alpha 0xff / 0). The original's blue channel (the water's shore fade) is the water layer's own
/// texture here.
/// </para>
/// <para>
/// <b>Blocks</b> (<c>TerrainCell::RevealFromExploreMap</c> S 006b5f80, <c>CTerrainCellMgr::RevealCellsInRect</c>
/// S 006b6ea0): a block of 4 × 4 cells is revealed once any cell of its rectangle <c>4bx .. 4bx + 4</c> × <c>4by .. 4by +
/// 4</c> (inclusive, the corner row and column shared with the next blocks, clamped to the map) is explored, and never
/// hidden again. A map object or a goods pile belongs to the block <c>(x / 4, y / 4)</c> of its cell
/// (<c>CTerrainCellMgr::AddObject</c> S 006b7070) and is drawn only while that block is revealed (<c>TerrainCell::SetVisible</c>
/// S 006b4f80).
/// </para>
/// <para>
/// An update over a rectangle writes what a full rebuild writes (the tests compare them). The original's
/// <c>ApplyVisibilityMask</c> writes the left-over texel of a row on every update, from the rectangle's edge cell (the first
/// texel of an odd row from cell <c>x0</c>, texel <c>2(x1 + 1)</c> of an even row from cell <c>x1</c>), so a partial update
/// may light half a cell beyond an explored cell at the rectangle's right edge until that cell's own update; the remake
/// leaves that out (presentation only) [known] S 006bef70.
/// </para>
/// </summary>
public sealed class FogOfWarGrid
{
    const int BlockCells = MapGeometry.BlockCells;

    /// <summary>
    /// The texel value of an explored cell (alpha 0xff, S 006bef70).
    /// </summary>
    public const byte Explored = 255;

    readonly byte[] cells;

    /// <param name="width">cells across</param>
    /// <param name="height">cells down</param>
    public FogOfWarGrid(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "the map has no cells");
        Width = width;
        Height = height;
        cells = new byte[width * height];
        Overlay = new byte[TexelWidth * height];
        BlocksX = (width + BlockCells - 1) / BlockCells;
        BlocksY = (height + BlockCells - 1) / BlockCells;
        Blocks = new byte[BlocksX * BlocksY];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// The overlay's width in texels: <c>2W + 1</c>.
    /// </summary>
    public int TexelWidth => 2 * Width + 1;

    /// <summary>
    /// The overlay's texels, row by row (<see cref="TexelWidth"/> × <see cref="Height"/>): 255 explored, 0 not.
    /// </summary>
    public byte[] Overlay { get; }

    /// <summary>
    /// Blocks across: <c>ceil(W / 4)</c>.
    /// </summary>
    public int BlocksX { get; }

    /// <summary>
    /// Blocks down: <c>ceil(H / 4)</c>.
    /// </summary>
    public int BlocksY { get; }

    /// <summary>
    /// The blocks' reveal flags, row by row (<see cref="BlocksX"/> × <see cref="BlocksY"/>): 255 revealed, 0 not.
    /// </summary>
    public byte[] Blocks { get; }

    /// <summary>
    /// How many blocks are revealed.
    /// </summary>
    public int RevealedBlocks { get; private set; }

    /// <summary>
    /// Whether a cell is explored (as last read); false outside the map.
    /// </summary>
    public bool IsExplored(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && cells[y * Width + x] != 0;

    /// <summary>
    /// Whether a block (column, row) is revealed; false outside the map.
    /// </summary>
    public bool IsRevealed(int blockX, int blockY) =>
        blockX >= 0 && blockY >= 0 && blockX < BlocksX && blockY < BlocksY && Blocks[blockY * BlocksX + blockX] != 0;

    /// <summary>
    /// Whether the block of a cell (<c>x / 4</c>, <c>y / 4</c>) is revealed; false outside the map.
    /// </summary>
    public bool IsBlockRevealed(int cellX, int cellY) =>
        cellX >= 0 && cellY >= 0 && cellX < Width && cellY < Height && Blocks[cellY / BlockCells * BlocksX + cellX / BlockCells] != 0;

    /// <summary>
    /// Reads every cell (the map is shown; <c>CLandscape::SetFogOfWarOverlay</c> S 0068a120 applies the viewing player's whole
    /// exploration the same way).
    /// </summary>
    public void Rebuild(Func<int, int, bool> explored)
    {
        Array.Clear(Blocks);
        RevealedBlocks = 0;
        Update(explored, GridRect.All(Width, Height));
    }

    /// <summary>
    /// Reads the cells of a rectangle (an exploration change of the viewing player) and writes their texels; the blocks
    /// around it that are not revealed yet are tested again, one block beyond the rectangle (S 006b6ea0). Returns the rows
    /// of the overlay that changed, empty when none did.
    /// </summary>
    public (int Y0, int Y1) Update(Func<int, int, bool> explored, GridRect rect)
    {
        var r = rect.Clamp(Width, Height);
        if (r.IsEmpty) return (0, -1);
        int changedY0 = int.MaxValue, changedY1 = -1;
        for (int y = r.Y0; y <= r.Y1; y++)
        {
            bool changed = false;
            for (int x = r.X0; x <= r.X1; x++)
            {
                byte v = explored(x, y) ? Explored : (byte)0;
                ref byte c = ref cells[y * Width + x];
                if (c == v) continue;
                c = v;
                changed = true;
            }
            if (!changed) continue;
            WriteRow(y, r.X0, r.X1);
            changedY0 = Math.Min(changedY0, y);
            changedY1 = y;
        }
        RevealBlocks(r);
        return changedY1 < 0 ? (0, -1) : (changedY0, changedY1);
    }

    // the texels of cells x0..x1 of row y, and the row's left-over texel when the range reaches its neighbour cell
    void WriteRow(int y, int x0, int x1)
    {
        int row = y * TexelWidth, shift = y & 1;
        for (int x = x0; x <= x1; x++)
        {
            byte v = cells[y * Width + x];
            Overlay[row + 2 * x + shift] = v;
            Overlay[row + 2 * x + shift + 1] = v;
        }
        if (shift == 1 && x0 == 0) Overlay[row] = cells[y * Width];
        if (shift == 0 && x1 == Width - 1) Overlay[row + 2 * Width] = cells[y * Width + Width - 1];
    }

    void RevealBlocks(GridRect cellsRect)
    {
        int bx0 = Math.Max(0, cellsRect.X0 / BlockCells - 1), bx1 = Math.Min(BlocksX - 1, cellsRect.X1 / BlockCells + 1);
        int by0 = Math.Max(0, cellsRect.Y0 / BlockCells - 1), by1 = Math.Min(BlocksY - 1, cellsRect.Y1 / BlockCells + 1);
        for (int by = by0; by <= by1; by++)
            for (int bx = bx0; bx <= bx1; bx++)
            {
                ref byte b = ref Blocks[by * BlocksX + bx];
                if (b != 0) continue;
                if (!AnyExplored(bx, by)) continue;
                b = Explored;
                RevealedBlocks++;
            }
    }

    bool AnyExplored(int bx, int by)
    {
        int x0 = bx * BlockCells, y0 = by * BlockCells;
        int x1 = Math.Min(x0 + BlockCells, Width - 1), y1 = Math.Min(y0 + BlockCells, Height - 1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (cells[y * Width + x] != 0) return true;
        return false;
    }

    /// <summary>
    /// The factor <c>CalcFOW</c> multiplies a colour with (<c>shared.inc</c>, rendering.md §3.7), in the original's gamma
    /// space: <c>c *= a; c = lerp(noise · c, c, a)</c>, so <c>a · lerp(noise, 1, a)</c> with <c>a</c> the overlay's bilinear
    /// alpha (0..1) and <c>noise</c> the grey of <c>fow_noise.tga</c> at sixteen times the overlay's coordinate. The shaders'
    /// <c>fow_factor</c> (<c>shaders/fow/fow.gdshaderinc</c>) computes the same.
    /// </summary>
    public static float Factor(float alpha, float noise) => alpha * (noise + (1 - noise) * alpha);
}
