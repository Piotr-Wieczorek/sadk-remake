using System.Runtime.InteropServices;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// The map's grids for the read model (docs/remake/sim-boundary.md §4.4): beside the engine's heights, patterns and territory,
/// core.game publishes the grid states, the ground resources, the continents, the exploration and construction flags per player
/// and the five object layers as grid patches (<see cref="PublishedGrid"/>). The ground resources, the continents, the
/// exploration and the construction flags announce their changes with <see cref="MapChanged"/>; the grid states and the object
/// layers are written a cell at a time without a notice (the original's <c>MapModifier</c> bit and object writers), so the map
/// tracks the cells they change (<see cref="DirtyCells"/>) and hands the changed tiles to their grids after each record. The
/// tracking is no state of the game: neither saved nor in the state hash, and the simulation never reads it.
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    readonly DirtyCells statesDirty = new();
    readonly DirtyCells[] objectsDirty = [new(), new(), new(), new(), new()];

    void ResizeTracking()
    {
        statesDirty.Resize(Width, Height);
        foreach (var d in objectsDirty) d.Resize(Width, Height);
    }

    internal ReadOnlySpan<CellResource> ResourceCells => resources;
    internal ReadOnlySpan<int> ContinentCells => continents;
    internal ReadOnlySpan<byte> ExplorationOf(int player) => (uint)player < (uint)exploration.Length ? exploration[player] : default;
    internal ReadOnlySpan<uint> ConstructionOf(int player) => (uint)player < (uint)construction.Length ? construction[player] : default;
    internal ReadOnlySpan<EntityId> ObjectCells(CellLayer layer) => layers[(int)layer];
    internal void TakeStateChanges(List<GridChange> into) => statesDirty.Take(into);
    internal void TakeObjectChanges(CellLayer layer, List<GridChange> into) => objectsDirty[(int)layer].Take(into);
}

/// <summary>
/// The cells of a grid changed since the last <see cref="Take"/>, kept as tiles of 16 × 16 cells: a write marks its tile, and the
/// changed tiles are handed over as rectangles (a run of changed tiles in a tile row each). Bounded by the map whatever is
/// written, and a write costs one store.
/// </summary>
sealed class DirtyCells
{
    const int Shift = 4;
    bool[] tiles = [];
    int columns, rows, width, height;
    bool any, all;

    public void Resize(int width, int height)
    {
        this.width = width;
        this.height = height;
        columns = (width + (1 << Shift) - 1) >> Shift;
        rows = (height + (1 << Shift) - 1) >> Shift;
        tiles = new bool[columns * rows];
        any = all = false;
    }

    public void Mark(int x, int y)
    {
        int cx = x >> Shift, cy = y >> Shift;
        if ((uint)cx < (uint)columns && (uint)cy < (uint)rows) tiles[cy * columns + cx] = true;
        else all = true;
        any = true;
    }

    public void Mark(GridRect r)
    {
        r = r.Clamp(width, height);
        if (r.IsEmpty) return;
        for (int cy = r.Y0 >> Shift; cy <= r.Y1 >> Shift; cy++)
            for (int cx = r.X0 >> Shift; cx <= r.X1 >> Shift; cx++) tiles[cy * columns + cx] = true;
        any = true;
    }

    public void Take(List<GridChange> into)
    {
        if (!any) return;
        any = false;
        if (all)
        {
            all = false;
            Array.Clear(tiles);
            if (width > 0 && height > 0) into.Add(new GridChange(GridRect.All(width, height)));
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
                into.Add(new GridChange(new GridRect(start * size, cy * size, Math.Min((cx + 1) * size, width) - 1, Math.Min((cy + 1) * size, height) - 1)));
            }
        }
    }
}

/// <summary>
/// A grid of the map system's cells read as a span, one value per cell (or per cell and player).
/// </summary>
abstract class MapCellsGrid<T>(MapLayer layer, bool perPlayer = false)
    : PublishedGrid(layer, System.Runtime.CompilerServices.Unsafe.SizeOf<T>(), perPlayer) where T : unmanaged
{
    protected abstract ReadOnlySpan<T> Values(MapSystem map, int player);

    protected static MapSystem? MapOf(IWorldView live) => live.Map as MapSystem;

    public override (int Width, int Height) Size(IWorldView live) => MapOf(live) is { } m ? (m.Width, m.Height) : (0, 0);

    public override void Copy(IWorldView live, GridRect rect, int player, Span<byte> into)
    {
        var map = MapOf(live)!;
        var values = Values(map, player);
        var target = MemoryMarshal.Cast<byte, T>(into);
        int w = rect.X1 - rect.X0 + 1;
        for (int y = rect.Y0, row = 0; y <= rect.Y1; y++, row += w)
        {
            if (values.IsEmpty) target.Slice(row, w).Clear();
            else values.Slice(y * map.Width + rect.X0, w).CopyTo(target.Slice(row, w));
        }
    }
}

[PublishedGrid]
sealed class GridStatesGrid() : MapCellsGrid<uint>(MapLayer.GridStates)
{
    protected override ReadOnlySpan<uint> Values(MapSystem map, int player) => map.GridStates;

    public override void TakeChanges(IWorldView live, List<GridChange> into) => MapOf(live)?.TakeStateChanges(into);
}

[PublishedGrid]
sealed class GroundResourcesGrid() : MapCellsGrid<CellResource>(MapLayer.GroundResources)
{
    protected override ReadOnlySpan<CellResource> Values(MapSystem map, int player) => map.ResourceCells;
}

[PublishedGrid]
sealed class ContinentsGrid() : MapCellsGrid<int>(MapLayer.Continents)
{
    protected override ReadOnlySpan<int> Values(MapSystem map, int player) => map.ContinentCells;
}

[PublishedGrid]
sealed class ExplorationGrid() : MapCellsGrid<byte>(MapLayer.Exploration, perPlayer: true)
{
    protected override ReadOnlySpan<byte> Values(MapSystem map, int player) => map.ExplorationOf(player);
}

[PublishedGrid]
sealed class ConstructionFlagsGrid() : MapCellsGrid<uint>(MapLayer.ConstructionFlags, perPlayer: true)
{
    protected override ReadOnlySpan<uint> Values(MapSystem map, int player) => map.ConstructionOf(player);
}

/// <summary>
/// One of the five object layers (<see cref="CellLayer"/>).
/// </summary>
abstract class ObjectLayerGrid(CellLayer layer) : MapCellsGrid<EntityId>(MapLayer.Objects(layer))
{
    protected override ReadOnlySpan<EntityId> Values(MapSystem map, int player) => map.ObjectCells(layer);

    public override void TakeChanges(IWorldView live, List<GridChange> into) => MapOf(live)?.TakeObjectChanges(layer, into);
}

[PublishedGrid]
sealed class FlagObjectsGrid() : ObjectLayerGrid(CellLayer.Flag);

[PublishedGrid]
sealed class BuildingObjectsGrid() : ObjectLayerGrid(CellLayer.Building);

[PublishedGrid]
sealed class StreetObjectsGrid() : ObjectLayerGrid(CellLayer.Street);

[PublishedGrid]
sealed class DepositObjectsGrid() : ObjectLayerGrid(CellLayer.Deposit);

[PublishedGrid]
sealed class DigReservationObjectsGrid() : ObjectLayerGrid(CellLayer.DigReservation);
