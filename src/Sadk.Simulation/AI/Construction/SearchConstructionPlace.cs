using Core.Game.Net;
using Core.Game.AI.Save;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// <c>NAI::SearchConstructionPlace</c> (ai-player.md §3.6; read 2026-10-16): a site search in one AI cell (cell mode,
/// <c>StartCellSearch</c> S 005a9010) or in hex rings around a position (ring mode, <c>StartRingSearch</c> S 005a8e40), up to
/// 10 candidates per step (<c>Update</c> S 005a91e0), each rated by <see cref="SiteScore.Score"/> weighted by the walking
/// distance from the search origin (<c>EvaluateCell</c> S 005a9080).
/// </summary>
public sealed class SearchConstructionPlace
{
    readonly AiPlayer player;

    internal SearchConstructionPlace(AiPlayer player) => this.player = player;

    public int BuildingType { get; private set; } = -1;
    public bool CellMode { get; private set; }

    /// <summary>
    /// The cell iterator (<c>CellGrid16</c>): the AI cell (−1 when done), the current map cell, column and row.
    /// </summary>
    public GridPos IterCell { get; private set; } = GridPos.None;
    public MapPos IterPos { get; private set; } = MapPos.None;
    public int Column { get; private set; }
    public int Row { get; private set; }

    /// <summary>
    /// The ring iterator (<c>HexSpiralIterator</c>): max radius, radius, side, step, cursor.
    /// </summary>
    public int RingMax { get; private set; }
    public int Ring { get; private set; }
    public int Side { get; private set; } = 6;
    public int Step { get; private set; }
    public MapPos RingCursor { get; private set; } = MapPos.None;

    public uint LastFullEvalRing { get; private set; }
    public MapPos PathOrigin { get; private set; } = MapPos.None;
    public MapPos BestCell { get; private set; } = MapPos.None;
    public float BestScore { get; private set; }
    public int MaxDistance { get; private set; }

    /// <summary>
    /// S 005a9010: type, max distance 8 (<see cref="Sadk.Engine.Content.AiLimitsSection.SiteSearchDistance"/>), the path origin = the cell's centre, the iterator at <c>(16 cx, 16 cy)</c>.
    /// </summary>
    public void StartCellSearch(int type, GridPos cell)
    {
        BuildingType = type;
        MaxDistance = player.Limits.SiteSearchDistance;
        BestCell = MapPos.None;
        PathOrigin = player.Cells.At(cell)?.Centre ?? MapPos.None;
        IterCell = cell;
        Column = Row = 0;
        IterPos = new MapPos(cell.X << 4, cell.Y << 4);
        BestScore = 0f;
        CellMode = true;
    }

    /// <summary>
    /// S 005a8e40: type, origin (also the path origin), max distance; the spiral on the origin with side 6, so the first step
    /// moves on to ring 1.
    /// </summary>
    public void StartRingSearch(int type, MapPos origin, int maxDistance)
    {
        BuildingType = type;
        MaxDistance = maxDistance;
        BestCell = MapPos.None;
        PathOrigin = origin;
        LastFullEvalRing = 0;
        RingMax = maxDistance;
        Ring = 0;
        Side = 6;
        Step = 0;
        RingCursor = origin;
        BestScore = 0f;
        CellMode = false;
    }

    internal void Reset()
    {
        BuildingType = -1;
        IterCell = GridPos.None;
        Ring = 1;
        RingMax = 0;
    }

    /// <summary>
    /// The test of <c>BuildingConstruction::Update</c> state 2: a type, and the ring within its maximum or the cell iterator
    /// within its 16 rows.
    /// </summary>
    public bool HasCellsToEvaluate => BuildingType != -1 && (CellMode ? Row < 16 && IterCell.X > -1 : Ring <= RingMax);

    /// <summary>
    /// S 005a91e0: up to 10 candidates (<see cref="Sadk.Engine.Content.AiLimitsSection.SiteSearchSteps"/>); a cheap rejection lets the next one follow in the same step, a full evaluation ends it.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Update()
    {
        bool keepGoing = true;
        int steps = player.Limits.SiteSearchSteps;
        for (int step = 0; step < steps && keepGoing; step++)
        {
            keepGoing = false;
            if (!HasCellsToEvaluate) continue;
            if (!CellMode)
            {
                int ring = Ring;
                keepGoing = EvaluateCell(RingCursor);
                if (!keepGoing) LastFullEvalRing = (uint)ring;
                if (!NextRingCell())
                {
                    RingMax = 0;
                    Ring = 1;
                }
            }
            else
            {
                keepGoing = EvaluateCell(IterPos);
                if (!NextCellInBlock()) IterCell = GridPos.None;
            }
        }
    }

    /// <summary>
    /// <c>CellGrid16_StepNext</c> S 005a8ad0: column + 1; past 15 the next row from the block's first column.
    /// </summary>
    public bool NextCellInBlock()
    {
        int dx = 1;
        Column++;
        if (Column > 15)
        {
            Row++;
            IterPos = new MapPos(IterPos.X, IterPos.Y + 1);
            dx = 1 - Column;
            Column = 0;
        }
        IterPos = new MapPos(IterPos.X + dx, IterPos.Y);
        return Row < 16;
    }

    /// <summary>
    /// <c>MapRingIterator_Next</c> S 00600e90: past side 5 one step in direction 4 to the next ring; within the maximum one step
    /// in the side's direction, the side advancing after <c>radius</c> steps.
    /// </summary>
    public bool NextRingCell()
    {
        if (Side > 5)
        {
            RingCursor = HexGrid.Step(RingCursor, 4);
            Ring++;
            Side = 0;
            Step = 0;
        }
        if (Ring > RingMax) return false;
        RingCursor = HexGrid.Step(RingCursor, Side);
        Step++;
        if (Ring <= Step)
        {
            Side++;
            Step = 0;
        }
        return true;
    }

    /// <summary>
    /// S 005a9080: off the map, not fitting the construction flags (<see cref="FitsCellFlags"/>) or without a free owned cell
    /// at the flag (<see cref="HasFreeNeighbourAtFlag"/>) is a cheap rejection (true). Otherwise the site's score; when it beats
    /// the best, the walking path from the origin (0 on the origin; the map's search, or the AI's construction path search with
    /// <c>waterStreets</c>; 1000000 without a path) weights it by <c>(2D − length) / 2D</c> for a length below <c>2D</c>; a
    /// strictly higher weighted score is the new best. Answers false.
    /// </summary>
    public bool EvaluateCell(MapPos cell)
    {
        var map = player.Map;
        if (!map.InMap(cell)) return true;
        if (!FitsCellFlags(player, BuildingType, cell) || !HasFreeNeighbourAtFlag(cell)) return true;
        float s = player.System.ScoreSite(player.GamePlayer.Index, BuildingType, cell);
        if (!(BestScore < s)) return false;
        int length = 0;
        if (PathOrigin != cell) length = PathLength(PathOrigin, cell);
        if (length < MaxDistance * 2)
        {
            float d2 = MaxDistance + (float)MaxDistance;
            float weighted = (d2 - length) / d2 * s;
            if (BestScore < weighted)
            {
                BestScore = weighted;
                BestCell = cell;
            }
        }
        return false;
    }

    /// <summary>
    /// <c>NMap::AStar::FindPath(origin, cell, 0)</c> S 00676900 and <c>GetPathStepCount</c> (<see cref="PathStepCount"/>), as
    /// <c>EvaluateCell</c> S 005a9080 calls them: the map's search, or with <c>waterStreets</c> the AI's construction path
    /// analyzer (S 005893a0: water costs 1 when shallow, a deposit cell is blocked; <see cref="ConstructionStepCost"/>). The
    /// search gives up at <see cref="SearchLimit"/>, where no path it could still find has fewer than <c>2D</c> steps, the
    /// length <c>EvaluateCell</c> refuses: a candidate that cannot be reached, or only by a long way round, no longer floods
    /// the whole land (the original searches to the end: on a 1024 × 1024 map about 600,000 cells a candidate). The decisions
    /// are the original's. The search is the system's (<see cref="ComputerPlayerSystem.MapSearch"/>, as the original uses the
    /// map's one A*), not one of its own: a construction makes a new place search, and a map-sized node grid each was garbage.
    /// The bound takes its step costs from the world's walking table (<c>terrain.walk</c>, <see cref="MapSystem.Walk"/>), which
    /// the step costs read too, so a mod's dearer table bounds the search as far out as the original's.
    /// </summary>
    public int PathLength(MapPos from, MapPos to)
    {
        var map = player.Map;
        if (!map.InMap(from)) return 1000000;
        var search = player.System.MapSearch;
        IAStarStepCost cost = player.WaterStreets ? WaterCost() : walkCost ??= new FreeWalkStepCost(map.Grid, map.Grid);
        int limit = SearchLimit(map.Walk, player.WaterStreets, MaxDistance);
        if (search.FindPath(MapGrid.Of(from), MapGrid.Of(to), cost, 0, limit) != AStarState.Found) return 1000000;
        return PathStepCount(search, map.Grid);
    }

    /// <summary>
    /// The <c>f</c> from which the place search's A* gives up (<see cref="AStar.FindPath(GridCell, GridCell, IAStarStepCost, int, int)"/>):
    /// <c>B = cMax × (2D − 1) + 2 − cMin</c> for the maximum distance <c>D</c> and step costs between <c>cMin</c> (1 or more)
    /// and <c>cMax</c>, 0 for <c>D</c> of 0 or less. Whatever the search would still find has a step count of <c>2D</c> or more,
    /// so <c>EvaluateCell</c> (S 005a9080) refuses it as it refuses no path.
    /// <para>
    /// Why, for a step cost whose answer "allowed" depends on the cell entered alone (the free walk's and the construction
    /// analyzer's): the search runs from the candidate <c>to</c> and ends when it first offers <c>from</c>, while it expands
    /// <c>P</c>, a neighbour of <c>from</c> (h = 1); so <c>G = g(from) = f(P) − 1 + c</c> with <c>cMin ≤ c ≤ cMax</c>. With costs of
    /// 1 or more the hex distance is a consistent estimate and the expanded <c>f</c> never decreases, and every node still open
    /// has <c>f ≥ f(P)</c>. The step count walks from <c>from</c> to <c>to</c>, at every cell to the neighbour <c>q</c> with the
    /// least best cost below its own; at the walk's <c>i</c>-th cell <c>c</c>, <c>g(c) ≤ G − i</c> and <c>q</c> lies within
    /// <c>i + 1</c> cells of <c>from</c>. If <c>q</c> is open or is <c>P</c>, <c>g(q) ≥ f(P) − (i + 1)</c>, so
    /// <c>g(c) − g(q) ≤ G − f(P) + 1 ≤ cMax</c>. Else <c>q</c> was expanded with its last cost, and offered <c>c</c> (the step
    /// into a reached cell is allowed from anywhere; <c>from</c> itself is offered first by <c>P</c>), so again
    /// <c>g(c) ≤ g(q) + cMax</c>. The walk thus loses at most <c>cMax</c> a step on its way from <c>G</c> to 0: it takes at least
    /// <c>G / cMax</c> steps. A search past the bound ends, if at all, with <c>f(P) ≥ B</c>, so
    /// <c>G ≥ B − 1 + cMin = cMax × (2D − 1) + 1</c> and the count is <c>2D</c> or more.
    /// </para>
    /// <para>
    /// A cheapest step below 1 (a mod's walking table that makes a step free) leaves the search unbounded
    /// (<see cref="int.MaxValue"/>): the bound rests on steps of 1 or more.
    /// </para>
    /// </summary>
    public static int SearchLimit(int maxDistance, int minStepCost, int maxStepCost)
    {
        if (minStepCost < 1) return int.MaxValue;
        long bound = (long)maxStepCost * (2L * maxDistance - 1) + 2 - minStepCost;
        return (int)Math.Clamp(bound, 0, int.MaxValue);
    }

    /// <summary>
    /// The bound of the place search's A* (<see cref="SearchLimit(int, int, int)"/>) for the world's walking table
    /// (<c>terrain.walk</c>, <see cref="TerrainWalk"/>): the free walk's cheapest and dearest steps, or with
    /// <paramref name="waterStreets"/> those of the construction analyzer (<see cref="ConstructionStepCost"/>: shallow water
    /// costs 1, land the table's, its deposit cells blocked). With the original's table 3 and 9, or 1 and 9.
    /// </summary>
    public static int SearchLimit(TerrainWalk walk, bool waterStreets, int maxDistance) => waterStreets
        ? SearchLimit(maxDistance, Math.Min(ConstructionStepCost.MinStepCost, walk.MinStepCost), Math.Max(ConstructionStepCost.MinStepCost, walk.MaxStepCost))
        : SearchLimit(maxDistance, walk.MinStepCost, walk.MaxStepCost);

    // the step costs of the place search, kept (both are stateless but for the water depth the street net gives)
    FreeWalkStepCost? walkCost;
    ConstructionStepCost? waterCost;

    ConstructionStepCost WaterCost()
    {
        int depth = player.World.TryGetSystem<StreetNetSystem>(out var net) ? net.MaxWaterStreetDepth : 0;
        if (waterCost is null || waterCost.MaxDepth != depth) waterCost = ConstructionStepCost.For(player);
        return waterCost;
    }

    /// <summary>
    /// <c>NMap::AStar::GetPathStepCount</c> S 00676a90 after a found search: the steps of the walk from <c>From</c> to <c>To</c>
    /// that takes at every cell the lowest descending direction (the previous one when none descends); 1 for neighbouring ends.
    /// It draws nothing.
    /// </summary>
    public static int PathStepCount(AStar search, MapGrid grid)
    {
        var (from, to) = search.Query;
        if (grid.Distance(to, from) == 1) return 1;
        var p = from;
        int dir = 0, steps = 0, guard = grid.Width * grid.Height;
        do
        {
            search.GetDescentDirections(p, out int mask);
            for (int d = 0; d < 6; d++)
                if ((mask & (1 << d)) != 0)
                {
                    dir = d;
                    break;
                }
            p = grid.Step(p, dir);
            steps++;
            // the original walks on without a bound; a found search always descends to To
            if (--guard < 0) throw new InvalidOperationException("the site path walk did not reach its end");
        }
        while (p != to);
        return steps;
    }

    /// <summary>
    /// <c>GameQuery_BuildingTypeFitsCellFlags</c> S 0052eab0: a type with the military bit (0x40 of its size) needs the
    /// cell's 0x40; then the low six bits of the cell's construction flags and of the size must overlap
    /// (<see cref="PlacementClassSet.FitsFlags"/>, with a mod's class bits above them). The remake adds the
    /// type's placement rules (<see cref="PlacementRules.Allow"/>, docs/remake/mods.md §14.1), which the place command asks
    /// too (<c>GameQuery.CanPlaceBuildingTypeAt</c>), so the computer player never picks a site a rule refuses; a type without
    /// rules (every type of the original) takes the original's test alone.
    /// </summary>
    public static bool FitsCellFlags(AiPlayer player, int type, MapPos cell)
    {
        var d = player.Data.Building(type);
        if (d is null || !player.Map.InMap(cell)) return false;
        if (!PlacementClassSet.FitsFlags(player.Map.ConstructionFlagsAt(cell, player.GamePlayer.Index), d.Size)) return false;
        return PlacementRules.Allow(player.World, d, cell, player.GamePlayer.Index);
    }

    /// <summary>
    /// <c>SearchConstructionPlace::HasFreeNeighbourAtFlag</c> S 005a8ee0: from the flag cell (direction 1 of the site), the cursor
    /// on its direction-4 neighbour steps in the directions 0..4 and tests <c>IsOwnedCellFree</c> after each step (the starting
    /// neighbour is never tested).
    /// </summary>
    public bool HasFreeNeighbourAtFlag(MapPos cell)
    {
        var flag = HexGrid.Step(cell, 1);
        var c = HexGrid.Step(flag, 4);
        var q = player.Map.Query;
        for (int dir = 0; dir < 5; dir++)
        {
            c = HexGrid.Step(c, dir);
            if (player.Map.InMap(c) && q.IsOwnedCellFree(c, player.GamePlayer.Index, false)) return true;
        }
        return false;
    }

    /// <summary>
    /// <c>SearchConstructionPlace::Store</c> S 005a9270.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    /// <summary>
    /// <c>SearchConstructionPlace::Store</c> S 005a9270: the tag <c>AI SearchConstructionPlace</c> v0; the building type; the cell
    /// mode; the cell iterator (<c>CellPositionItertator::Store</c> S 005a8b00: the tag <c>AI CellPositionItertator</c> v0, the AI
    /// cell, the map cell, column, row); the ring's maximum, radius, side and step; the ring cursor, the best cell and the path
    /// origin; the last fully evaluated ring; the best score; the maximum distance.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI SearchConstructionPlace", 0);
        w.Int32(BuildingType);
        w.Bool(CellMode);
        w.Section("AI CellPositionItertator", 0);
        AiSave.Grid(w, IterCell);
        w.Cell(IterPos);
        w.Int32(Column);
        w.Int32(Row);
        w.UInt32((uint)RingMax);
        w.UInt32((uint)Ring);
        w.Int32(Side);
        w.UInt32((uint)Step);
        w.Cell(RingCursor);
        w.Cell(BestCell);
        w.Cell(PathOrigin);
        w.UInt32(LastFullEvalRing);
        w.Single(BestScore);
        w.Int32(MaxDistance);
    }

    /// <summary>
    /// <c>SearchConstructionPlace::Load</c> S 005a9330, the mirror of <see cref="Save"/>; the path search is transient
    /// (ai-player.md §7: A* results are not stored).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI SearchConstructionPlace", 0);
        BuildingType = r.Int32();
        CellMode = r.Bool();
        r.Section("AI CellPositionItertator", 0);
        IterCell = AiSave.Grid(r);
        IterPos = r.Cell();
        Column = r.Int32();
        Row = r.Int32();
        RingMax = (int)r.UInt32();
        Ring = (int)r.UInt32();
        Side = r.Int32();
        Step = (int)r.UInt32();
        RingCursor = r.Cell();
        BestCell = r.Cell();
        PathOrigin = r.Cell();
        LastFullEvalRing = r.UInt32();
        BestScore = r.Single();
        MaxDistance = r.Int32();
    }
}
