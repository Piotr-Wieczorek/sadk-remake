using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// The construction map (ConstructionMap, map-resources.md §2.3, §3.5): a u32 per cell and player, computed from the
/// placement predicates (GameQuery) whenever the map-update batch hands over a dirty area. Not stored, not in the checksum.
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    GameQuery? query;
    PlacementClassSet? placementClasses;

    /// <summary>
    /// The placement predicates over this map (<c>ai::game::GameQuery</c>).
    /// </summary>
    public GameQuery Query => query ??= new GameQuery(this);

    /// <summary>
    /// The placement classes of the match (<see cref="IPlacementClass"/>, resolved once from its pieces): the original's five and
    /// a mod's after them. The placement predicates, the construction flags and the footprints read them.
    /// </summary>
    public PlacementClassSet PlacementClasses => placementClasses ?? ResolvePlacementClasses();

    // one set for every thread that asks first (the read is pure: two threads would make equal sets)
    PlacementClassSet ResolvePlacementClasses()
    {
        var resolved = PlacementClassSet.Resolve(World.Named);
        return Interlocked.CompareExchange(ref placementClasses, resolved, null) ?? resolved;
    }

    /// <summary>
    /// <c>RecomputeConstructionMapRect</c> / <c>ConstructionMap_RecomputeAll</c> S 00675790 (S 00675880): the batch's dirty
    /// rectangle, or the whole map, recomputed for every active player (slots 0..7) with
    /// <see cref="GameQuery.ComputeCellFlags"/>, each player's change announced.
    /// </summary>
    void IMapBatchHandler.FlushConstruction(MapBatchFlush flush) =>
        RecomputeConstruction(flush.AllConstruction ? All : flush.ConstructionCells.Clamp(Width, Height));

    /// <summary>
    /// Recomputes the construction flags of a rectangle of cells for every active player, row by row (the original: column by
    /// column; the order does not change the result: the predicate does not read the construction map); a player's plane is
    /// made at its first computation.
    /// </summary>
    public void RecomputeConstruction(GridRect rect)
    {
        if (rect.IsEmpty || Width == 0) return;
        if (!World.TryGetSystem<PlayerTable>(out var players)) return;
        var q = Query;
        foreach (var p in players.ActivePlayers)
        {
            var grid = PlaneToWrite(ref construction, p.Index);
            for (int y = rect.Y0; y <= rect.Y1; y++)
                for (int x = rect.X0; x <= rect.X1; x++)
                    grid[y * Width + x] = q.ComputeCellFlags(new MapPos(x, y), p.Index);
            World.Emit(new MapChanged(MapLayer.ConstructionFlags, rect, p.Index));
        }
    }
}
