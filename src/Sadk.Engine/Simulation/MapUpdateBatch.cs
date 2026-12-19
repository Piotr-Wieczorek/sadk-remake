namespace Sadk.Engine.Simulation;

/// <summary>
/// What a closing map-update batch hands its handlers (map-resources.md §2.4, §3.5): the cells whose doodads are to be
/// checked (or all of them), the cells whose construction flags are to be recomputed (or the whole map), and whether the
/// continents are to be rebuilt.
/// </summary>
public sealed class MapBatchFlush
{
    public GridRect DoodadCells { get; init; } = GridRect.Empty;
    public bool AllDoodads { get; init; }
    public GridRect ConstructionCells { get; init; } = GridRect.Empty;
    public bool AllConstruction { get; init; }
    public bool RebuildContinents { get; init; }
}

/// <summary>
/// A system that takes part in the map-update batch (<see cref="MapUpdateBatch"/>): the map's elevation batch opens and
/// closes with every bracket, and the outermost close hands the collected work to the handlers, in the original's order
/// (doodads, construction flags, continents), each step to every handler in tick order. With no batch open the same
/// work is done at once through the same methods.
/// </summary>
public interface IMapBatchHandler
{
    /// <summary>
    /// A bracket opened while the world runs (<c>MapModifier_BeginElevationBatch</c>).
    /// </summary>
    void BatchOpened() { }

    /// <summary>
    /// A bracket closes while the world runs, before a flush (<c>MapModifier_EndElevationBatch</c>).
    /// </summary>
    void BatchClosing() { }

    /// <summary>
    /// Remove the doodads something now stands on (<c>RemoveObstructedInRect</c> / <c>RemoveObstructedAll</c>).
    /// </summary>
    void FlushDoodads(MapBatchFlush flush) { }

    /// <summary>
    /// Doodads on one vertex, with no batch open (<c>RemoveObstructedAtFinePos</c> S 00544ad0).
    /// </summary>
    void CheckDoodadsAt(FinePos v) { }

    /// <summary>
    /// Recompute the construction flags (<c>RecomputeConstructionMapRect</c> / <c>MapModifier_RecomputeConstructionMapAll</c>).
    /// </summary>
    void FlushConstruction(MapBatchFlush flush) { }

    /// <summary>
    /// Rebuild the continents (<c>MapModifier::RebuildContinents</c>).
    /// </summary>
    void FlushContinents(MapBatchFlush flush) { }
}

/// <summary>
/// The bracket that collects the map's dirty areas (the object at <c>NLogic::System + 0x44</c>; <c>MapUpdateBatch_Begin</c>
/// S 00532180, <c>MapUpdateBatch_End</c> S 005321c0, map-resources.md §2.4). <see cref="Begin"/> lowers a nesting counter and,
/// on reaching 0, forgets the collected state; <see cref="End"/> raises it and, when it is then above 0, flushes. The
/// counter is 0 when the world is made; the set-up closes one bracket, so it rests at 1 between ticks: a bracket opened
/// inside the tick's own bracket (steps 5..8) nests without flushing, while one opened by a command or the world build
/// flushes when it closes. Work requested while no bracket is open is done at once.
/// </summary>
public sealed class MapUpdateBatch
{
    readonly World world;
    GridRect doodads = GridRect.Empty, construction = GridRect.Empty;
    bool allDoodads, allConstruction, continents;

    internal MapUpdateBatch(World world) => this.world = world;

    /// <summary>
    /// The nesting counter (+0x2c): below 1 while a bracket is open.
    /// </summary>
    public int Counter { get; private set; }

    public bool IsOpen => Counter < 1;

    /// <summary>
    /// Whether the outermost close checks every doodad (a deposit was created inside the bracket, <see cref="CheckDoodadsAt"/>).
    /// </summary>
    public bool AllDoodadsPending => allDoodads;

    /// <summary>
    /// The cells whose doodads the outermost close checks (<see cref="MarkDoodads"/>); empty when none.
    /// </summary>
    public GridRect PendingDoodadCells => doodads;

    IMapBatchHandler[]? handlers;

    // the systems that handle the batch, in tick order: taken once, as the systems are fixed once the world is made and a
    // tick opens and closes brackets often
    IMapBatchHandler[] Handlers => handlers ??= world.Systems.OfType<IMapBatchHandler>().ToArray();

    /// <summary>
    /// <c>MapUpdateBatch_Begin</c> S 00532180.
    /// </summary>
    public void Begin()
    {
        Counter--;
        if (world.Running)
            foreach (var h in Handlers) h.BatchOpened();
        if (Counter != 0) return;
        doodads = construction = GridRect.Empty;
        allDoodads = allConstruction = continents = false;
    }

    /// <summary>
    /// <c>MapUpdateBatch_End</c> S 005321c0.
    /// </summary>
    public void End()
    {
        Counter++;
        if (world.Running)
            foreach (var h in Handlers) h.BatchClosing();
        if (Counter <= 0) return;
        var flush = new MapBatchFlush
        {
            DoodadCells = doodads, AllDoodads = allDoodads, ConstructionCells = construction, AllConstruction = allConstruction,
            RebuildContinents = continents,
        };
        if (allDoodads || !doodads.IsEmpty)
            foreach (var h in Handlers) h.FlushDoodads(flush);
        if (allConstruction || !construction.IsEmpty)
            foreach (var h in Handlers) h.FlushConstruction(flush);
        if (continents)
            foreach (var h in Handlers) h.FlushContinents(flush);
    }

    /// <summary>
    /// <c>MapUpdateBatch::InvalidateConstructionRadius</c> S 005322b0: with a bracket open the in-map cells of the spiral of
    /// <c>radius</c> join the dirty rectangle; else they are recomputed at once.
    /// </summary>
    public void InvalidateConstruction(MapPos center, int radius, int width, int height)
    {
        var area = GridRect.Empty;
        for (int y = Math.Max(0, center.Y - radius); y <= Math.Min(height - 1, center.Y + radius); y++)
        {
            var (x0, x1) = HexGrid.RowWithin(center, radius, y);
            var row = new GridRect(Math.Max(0, x0), y, Math.Min(width - 1, x1), y);
            if (!row.IsEmpty) area = area.Union(row);
        }
        if (area.IsEmpty) return;
        if (IsOpen)
        {
            construction = construction.Union(area);
            return;
        }
        var flush = new MapBatchFlush { ConstructionCells = area };
        foreach (var h in Handlers) h.FlushConstruction(flush);
    }

    /// <summary>
    /// The radius-4 invalidation every map-changing event at a cell requests (<c>InvalidateConstructionAroundCell</c>
    /// S 00532400).
    /// </summary>
    public void InvalidateConstructionAround(MapPos cell, int width, int height) => InvalidateConstruction(cell, 4, width, height);

    /// <summary>
    /// The whole construction map, at the outermost close or at once.
    /// </summary>
    public void InvalidateAllConstruction()
    {
        if (IsOpen)
        {
            allConstruction = true;
            return;
        }
        var flush = new MapBatchFlush { AllConstruction = true };
        foreach (var h in Handlers) h.FlushConstruction(flush);
    }

    /// <summary>
    /// Cells whose doodads the outermost close checks (a placed building's footprint, map-resources.md §3.11).
    /// </summary>
    public void MarkDoodads(GridRect cells)
    {
        if (IsOpen) doodads = doodads.Union(cells);
        else
        {
            var flush = new MapBatchFlush { DoodadCells = cells };
            foreach (var h in Handlers) h.FlushDoodads(flush);
        }
    }

    /// <summary>
    /// The doodads on a vertex something was put on (S 00532140, a created deposit): with a bracket open the close checks
    /// every doodad; else the vertex is checked at once.
    /// </summary>
    public void CheckDoodadsAt(FinePos v)
    {
        if (IsOpen)
        {
            allDoodads = true;
            return;
        }
        foreach (var h in Handlers) h.CheckDoodadsAt(v);
    }

    /// <summary>
    /// The continents are rebuilt at the outermost close (S 00532120; only debug tools request it in the original).
    /// </summary>
    public void RequestContinentRebuild()
    {
        if (IsOpen)
        {
            continents = true;
            return;
        }
        foreach (var h in Handlers) h.FlushContinents(new MapBatchFlush { RebuildContinents = true });
    }
}
