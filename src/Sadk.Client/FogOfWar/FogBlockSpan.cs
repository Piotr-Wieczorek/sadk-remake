namespace Core.Game.Rendering.FogOfWar;

/// <summary>
/// The terrain blocks a batch of drawn things stands on, as the fog of war's block rule finds them (docs/remake/renderer.md
/// §4.5): an inclusive rectangle of blocks (<see cref="MapGeometry.BlockCells"/> cells a side), grown by each member's place and
/// never shrunk while the batch lives. A batch none of whose blocks is drawn as revealed is not submitted for drawing at all
/// (<see cref="AnyShown"/>); within a drawn batch the shaders' <c>fow_block_shown</c> still hides each member by its own block.
/// <para>
/// The original hides every object attached to a terrain block (map objects, goods piles, flags, buildings;
/// <c>CTerrainCellMgr::AddObject</c> S 006b7070 attaches to the block of the object's cell / 4) unless the block is both in view
/// and revealed (<c>TerrainCell::SetVisible</c> S 006b4f80). The default span is empty.
/// </para>
/// </summary>
public struct FogBlockSpan
{
    bool set;

    /// <summary>
    /// The first block's column.
    /// </summary>
    public int X0 { readonly get; private set; }

    /// <summary>
    /// The first block's row.
    /// </summary>
    public int Y0 { readonly get; private set; }

    /// <summary>
    /// The last block's column (inclusive).
    /// </summary>
    public int X1 { readonly get; private set; }

    /// <summary>
    /// The last block's row (inclusive).
    /// </summary>
    public int Y1 { readonly get; private set; }

    /// <summary>
    /// Whether no block was added.
    /// </summary>
    public readonly bool IsEmpty => !set;

    /// <summary>
    /// Grows the span by a block; true when it grew.
    /// </summary>
    public bool Add(int bx, int by)
    {
        if (!set)
        {
            set = true;
            X0 = X1 = bx;
            Y0 = Y1 = by;
            return true;
        }
        if (bx >= X0 && bx <= X1 && by >= Y0 && by <= Y1) return false;
        X0 = Math.Min(X0, bx);
        X1 = Math.Max(X1, bx);
        Y0 = Math.Min(Y0, by);
        Y1 = Math.Max(Y1, by);
        return true;
    }

    /// <summary>
    /// Grows the span by another; true when it grew.
    /// </summary>
    public bool Add(in FogBlockSpan other)
    {
        if (other.IsEmpty) return false;
        bool grew = Add(other.X0, other.Y0);
        return Add(other.X1, other.Y1) | grew;
    }

    /// <summary>
    /// Whether any block of the span is drawn as revealed (<see cref="IFogOfWar.ShowsBlock"/>; every block while the fog of war
    /// is not drawn). False for an empty span.
    /// </summary>
    public readonly bool AnyShown(IFogOfWar fog)
    {
        if (!set) return false;
        for (int by = Y0; by <= Y1; by++)
            for (int bx = X0; bx <= X1; bx++)
                if (fog.ShowsBlock(bx, by)) return true;
        return false;
    }

    // how near a row or column coordinate may lie to the half between two cells and still be counted for both: the shaders
    // round on the graphics processor, whose float steps and ties may differ from the processor's (the remake's own margin)
    const float Tie = 1e-3f;

    /// <summary>
    /// The blocks of the cell the shaders test for a point in the original's axes (<c>fow_cell</c> in
    /// <c>shaders/fow/fow.gdshaderinc</c>: the row rounded from z, then the column rounded from x less the odd row's half cell,
    /// both clamped to the map), with both cells counted where a coordinate lies at a tie. <paramref name="grid"/> is the cells'
    /// grid as the shaders read it (<c>sadk_fow_grid</c>: origin x, origin z, step x, step z; a cell is four steps).
    /// </summary>
    public static FogBlockSpan At(float x, float z, (float OriginX, float OriginZ, float StepX, float StepZ) grid, int width,
        int height)
    {
        var span = default(FogBlockSpan);
        if (width <= 0 || height <= 0) return span;
        float fy = (z - grid.OriginZ) / (4f * grid.StepZ);
        int ya = Math.Clamp((int)MathF.Round(fy - Tie), 0, height - 1), yb = Math.Clamp((int)MathF.Round(fy + Tie), 0, height - 1);
        for (int cy = ya; cy <= yb; cy++)
        {
            float shift = (cy & 1) * 2f * grid.StepX;
            float fx = (x - grid.OriginX - shift) / (4f * grid.StepX);
            int xa = Math.Clamp((int)MathF.Round(fx - Tie), 0, width - 1), xb = Math.Clamp((int)MathF.Round(fx + Tie), 0, width - 1);
            span.Add(xa / MapGeometry.BlockCells, cy / MapGeometry.BlockCells);
            span.Add(xb / MapGeometry.BlockCells, cy / MapGeometry.BlockCells);
        }
        return span;
    }
}
