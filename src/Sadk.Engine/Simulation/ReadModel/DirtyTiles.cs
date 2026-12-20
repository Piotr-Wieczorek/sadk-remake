namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The cells of a grid changed since the last <see cref="Take"/>, kept as tiles of 16 × 16 cells: a write marks its tile, and the
/// changed tiles are handed over as rectangles (a run of changed tiles in a tile row each). Bounded by the grid whatever is
/// written, and a write costs one store. The dirty tracking of a grid whose writers announce nothing
/// (<see cref="PublishedGrid.TakeChanges"/>): the map's grid states and object layers, a declared grid layer
/// (<see cref="GridLayer"/>), a mod's own published grid. No state of the game: neither saved nor in a checksum.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class DirtyTiles
{
    const int Shift = 4;
    bool[] tiles = [];
    int columns, rows, width, height;
    bool any, all;

    /// <summary>
    /// Tracks a grid of <paramref name="width"/> × <paramref name="height"/>, with nothing changed.
    /// </summary>
    public void Resize(int width, int height)
    {
        this.width = width;
        this.height = height;
        columns = (width + (1 << Shift) - 1) >> Shift;
        rows = (height + (1 << Shift) - 1) >> Shift;
        tiles = new bool[columns * rows];
        any = all = false;
    }

    /// <summary>
    /// The cell (x, y) changed; one outside the grid makes the next <see cref="Take"/> hand over the whole grid.
    /// </summary>
    public void Mark(int x, int y)
    {
        int cx = x >> Shift, cy = y >> Shift;
        if ((uint)cx < (uint)columns && (uint)cy < (uint)rows) tiles[cy * columns + cx] = true;
        else all = true;
        any = true;
    }

    /// <summary>
    /// The cells of a rectangle changed (cut to the grid).
    /// </summary>
    public void Mark(GridRect r)
    {
        r = r.Clamp(width, height);
        if (r.IsEmpty) return;
        for (int cy = r.Y0 >> Shift; cy <= r.Y1 >> Shift; cy++)
            for (int cx = r.X0 >> Shift; cx <= r.X1 >> Shift; cx++) tiles[cy * columns + cx] = true;
        any = true;
    }

    /// <summary>
    /// The changed rectangles added to <paramref name="into"/> (for <paramref name="player"/>'s plane of a per-player grid, −1
    /// otherwise) and forgotten.
    /// </summary>
    public void Take(List<GridChange> into, int player = -1)
    {
        if (!any) return;
        any = false;
        if (all)
        {
            all = false;
            Array.Clear(tiles);
            if (width > 0 && height > 0) into.Add(new GridChange(GridRect.All(width, height), player));
            return;
        }
        int size = 1 << Shift;
        for (int cy = 0; cy < rows; cy++)
        {
            int row = cy * columns;
            for (int cx = 0; cx < columns; cx++)
            {
                if (!tiles[row + cx]) continue;
                int start = cx;
                while (cx + 1 < columns && tiles[row + cx + 1]) cx++;
                tiles.AsSpan(row + start, cx - start + 1).Clear();
                into.Add(new GridChange(new GridRect(start * size, cy * size, Math.Min((cx + 1) * size, width) - 1, Math.Min((cy + 1) * size, height) - 1), player));
            }
        }
    }
}
