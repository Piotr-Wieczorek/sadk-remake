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
    AStar? search;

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
    /// S 005a9010: type, max distance 8, the path origin = the cell's centre, the iterator at <c>(16 cx, 16 cy)</c>.
    /// </summary>
    internal void StartCellSearch(int type, GridPos cell)
    {
        BuildingType = type;
        MaxDistance = 8;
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
    internal void StartRingSearch(int type, MapPos origin, int maxDistance)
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
    /// S 005a91e0: up to 10 candidates; a cheap rejection lets the next one follow in the same step, a full evaluation ends it.
    /// </summary>
    internal void Update()
    {
        bool keepGoing = true;
        for (int step = 0; step < 10 && keepGoing; step++)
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
    bool NextCellInBlock()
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
    bool NextRingCell()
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
    bool EvaluateCell(MapPos cell)
    {
        var map = player.Map;
        if (!map.InMap(cell)) return true;
        if (!FitsCellFlags(player, BuildingType, cell) || !HasFreeNeighbourAtFlag(cell)) return true;
        float s = SiteScore.Score(player.System, player.GamePlayer.Index, BuildingType, cell);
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
    /// <c>NMap::AStar::FindPath(origin, cell, 0)</c> and <c>GetPathStepCount</c> (<see cref="PathStepCount"/>). With <c>waterStreets</c> the original uses the
    /// AI's construction path analyzer (S 005893a0: water costs 1 when shallow, a deposit cell is blocked); its step cost is
    /// the expansion's (<see cref="ConstructionStepCost"/>).
    /// </summary>
    int PathLength(MapPos from, MapPos to)
    {
        var map = player.Map;
        if (!map.InMap(from)) return 1000000;
        search ??= new AStar(map.Grid);
        IAStarStepCost cost = player.WaterStreets ? ConstructionStepCost.For(player) : new FreeWalkStepCost(map.Grid, map.Grid);
        if (search.FindPath(MapGrid.Of(from), MapGrid.Of(to), cost, 0) != AStarState.Found) return 1000000;
        return PathStepCount(search, map.Grid);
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
    /// cell's 0x40; then the low six bits of the cell's construction flags and of the size must overlap. The remake adds the
    /// type's placement rules (<see cref="PlacementRules.Allow"/>, docs/remake/mods.md §14.1), which the place command asks
    /// too (<c>GameQuery.CanPlaceBuildingTypeAt</c>), so the computer player never picks a site a rule refuses; a type without
    /// rules (every type of the original) takes the original's test alone.
    /// </summary>
    public static bool FitsCellFlags(AiPlayer player, int type, MapPos cell)
    {
        var d = player.Data.Building(type);
        if (d is null || !player.Map.InMap(cell)) return false;
        uint f = player.Map.ConstructionFlagsAt(cell, player.GamePlayer.Index);
        uint size = (uint)d.Size;
        if ((f & 0x40) == 0 && (size & 0x40) != 0) return false;
        if ((f & size & 0x3f) == 0) return false;
        return PlacementRules.Allow(player.World, d, cell, player.GamePlayer.Index);
    }

    /// <summary>
    /// <c>SearchConstructionPlace::HasFreeNeighbourAtFlag</c> S 005a8ee0: from the flag cell (direction 1 of the site), the cursor
    /// on its direction-4 neighbour steps in the directions 0..4 and tests <c>IsOwnedCellFree</c> after each step (the starting
    /// neighbour is never tested).
    /// </summary>
    bool HasFreeNeighbourAtFlag(MapPos cell)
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
        search = null;
    }

    internal void Write(ChecksumWriter w)
    {
        w.Int32(BuildingType);
        w.Bool(CellMode);
        AiState.Pos(w, IterCell);
        AiState.Pos(w, IterPos);
        w.Int32(Column);
        w.Int32(Row);
        w.UInt32((uint)RingMax);
        w.UInt32((uint)Ring);
        w.Int32(Side);
        w.UInt32((uint)Step);
        AiState.Pos(w, RingCursor);
        AiState.Pos(w, BestCell);
        AiState.Pos(w, PathOrigin);
        w.UInt32(LastFullEvalRing);
        w.Single(BestScore);
        w.Int32(MaxDistance);
    }
}
