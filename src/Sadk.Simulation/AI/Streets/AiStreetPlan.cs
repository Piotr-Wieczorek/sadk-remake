using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>ai::ai::AiStreetPlan</c> (ctor S 005a99a0; ai-player.md §3.7): one street plan and the step cost of its searches: the
/// flag it is bound to (the analyzer's +0x5c in the original: the plan's end flag, whose owner the cells must belong to), the
/// latch (+0x58) and the latched street (+0x48), the cells it must not enter (+0x60) and the water mode (+0x70); after a
/// search the found cell path, its length, a validity flag, and for <see cref="PlanBetweenFlags"/> the street the route ends
/// on and that street's far end cell. The plans share the AI system's search (<see cref="StreetPathAnalyzer.Search"/>).
/// <list type="bullet">
/// <item><c>CanSearch</c> S 005895f0: the search's <c>To</c> cell takes a flag of the player and already carries a street
/// (bit 0x2), or holds an object in layer 0 (a flag).</item>
/// <item><c>GetStepCost</c> S 005898a0: −1 for a cell farther from <c>To</c> than 4 × the distance of the two ends, or among
/// the excluded cells (the search's <c>From</c> cell excepted); a water cell (bit 0x4) in water mode goes to
/// <see cref="WaterStepCost"/> S 005896d0, every other cell to <see cref="DefaultStepCost"/> S 005894a0.</item>
/// <item><c>PrepareSearch</c> is the empty stub S 005657b0 in the original; here it computes the search's constant terms.</item>
/// </list>
/// </summary>
public sealed class AiStreetPlan : IAStarStepCost
{
    readonly ComputerPlayerSystem system;
    readonly StreetPathAnalyzer shared;
    readonly MapSystem map;
    readonly MapGrid grid;
    readonly GameQuery query;
    readonly StreetNetSystem net;
    readonly List<GridCell> cells = new();
    readonly List<MapPos> excluded = new();
    int excludedVersion;
    // the constant terms of the prepared search
    AStarQuery prepared;
    bool hasPrepared;
    MapPos preparedTo;
    int preparedReach;
    int[] stamps = Array.Empty<int>();
    int stampGeneration;

    /// <summary>
    /// A plan bound to no flag, not valid (the state <see cref="PlanBetweenFlags"/> starts from).
    /// </summary>
    public AiStreetPlan(ComputerPlayerSystem system)
    {
        this.system = system;
        shared = system.StreetPathAnalyzer;
        map = system.Map;
        grid = map.Grid;
        query = map.Query;
        net = system.World.System<StreetNetSystem>();
    }

    /// <summary>
    /// <c>AiStreetPlan::Begin(from, to)</c> S 005a9670 at once: a plan bound to <paramref name="to"/>, valid and active.
    /// </summary>
    public AiStreetPlan(ComputerPlayerSystem system, Flag? to) : this(system) => Begin(to);

    /// <summary>
    /// The AI system's analyzer, whose search the plan runs.
    /// </summary>
    public StreetPathAnalyzer Analyzer => shared;

    /// <summary>
    /// +0x5c: the flag the plan's searches belong to (<c>SetFlag</c> S 00589430), null when unbound (<c>ClearFlag</c>).
    /// </summary>
    public Flag? Flag { get; set; }

    /// <summary>
    /// +0x58 (<c>SetLatchEnabled</c> S 00589450).
    /// </summary>
    public bool LatchEnabled { get; private set; }

    /// <summary>
    /// +0x48: the latched street (<c>SetTargetUnique</c> S 00589470), <see cref="EntityId.None"/> for none.
    /// </summary>
    public EntityId TargetStreet { get; set; } = EntityId.None;

    /// <summary>
    /// +0x70: water mode (the argument of <see cref="PlanPath"/>).
    /// </summary>
    public bool Water { get; set; }

    /// <summary>
    /// +0x60: the cells the searches must not enter (<c>SetExcludedCells</c> S 00589a60).
    /// </summary>
    public IReadOnlyList<MapPos> ExcludedCells => excluded;

    public bool Active { get; private set; }

    public bool Valid { get; private set; }

    /// <summary>
    /// The length of the last plan: the step count (<see cref="PlanPath"/>) or the cell count (<see cref="PlanBetweenFlags"/>).
    /// </summary>
    public int PathLength { get; private set; }

    /// <summary>
    /// The latched street of <see cref="PlanBetweenFlags"/>.
    /// </summary>
    public Street? Street { get; private set; }

    /// <summary>
    /// The far end cell of <see cref="Street"/> seen from the plan's end flag.
    /// </summary>
    public MapPos EndCell { get; private set; } = MapPos.None;

    /// <summary>
    /// A copy of the cells of the last found path, from the search's <c>From</c> to its <c>To</c> (a later search of the plan
    /// overwrites the plan's own list; <see cref="CopyPathTo"/> fills a list of the caller's).
    /// </summary>
    public IReadOnlyList<MapPos> Path
    {
        get
        {
            var list = new List<MapPos>(cells.Count);
            CopyPathTo(list);
            return list;
        }
    }

    /// <summary>
    /// The cells of the last found path into <paramref name="target"/> (cleared first).
    /// </summary>
    public void CopyPathTo(List<MapPos> target)
    {
        target.Clear();
        for (int i = 0; i < cells.Count; i++) target.Add(MapGrid.Of(cells[i]));
    }

    /// <summary>
    /// S 00589450: disabling the latch also forgets the latched street; enabling it keeps whatever is latched.
    /// </summary>
    public void SetLatchEnabled(bool enabled)
    {
        LatchEnabled = enabled;
        if (!enabled) TargetStreet = EntityId.None;
    }

    /// <summary>
    /// <c>SetExcludedCells</c> S 00589a60.
    /// </summary>
    public void SetExcludedCells(IEnumerable<MapPos> list)
    {
        excluded.Clear();
        excluded.AddRange(list);
        excludedVersion++;
    }

    public void ClearExcludedCells()
    {
        excluded.Clear();
        excludedVersion++;
    }

    /// <summary>
    /// <c>AiStreetPlan::Begin(from, to)</c> S 005a9670: bound to <paramref name="to"/>; valid and active.
    /// </summary>
    public void Begin(Flag? to)
    {
        Flag = to;
        Valid = true;
        Active = true;
    }

    /// <summary>
    /// The plan as a new one: every parameter and result cleared, then bound to <paramref name="to"/> (valid and active, as
    /// <see cref="Begin"/>) or, with null, unbound and not valid (the state <see cref="PlanBetweenFlags"/> starts from). A
    /// caller that keeps one plan for its successive plans restarts it before each.
    /// </summary>
    public void Restart(Flag? to)
    {
        Reset();
        LatchEnabled = false;
        Water = false;
        EndCell = MapPos.None;
        hasPrepared = false;
        if (to is not null) Begin(to);
    }

    /// <summary>
    /// <c>AiStreetPlan::End</c> S 005a9690: unbound; not valid, not active.
    /// </summary>
    public void End()
    {
        Flag = null;
        Valid = false;
        Active = false;
    }

    /// <summary>
    /// <c>AIStreetPlan_Reset</c> S 005a9930: the excluded cells, latched street and flag cleared; the path, length and street
    /// cleared; not valid, not active.
    /// </summary>
    public void Reset()
    {
        ClearExcludedCells();
        TargetStreet = EntityId.None;
        Flag = null;
        cells.Clear();
        PathLength = 0;
        Street = null;
        Valid = false;
        Active = false;
    }

    /// <summary>
    /// S 005895f0.
    /// </summary>
    public bool CanSearch(AStarQuery q, int arg)
    {
        if (Flag is not { } flag) return false;
        var to = MapGrid.Of(q.To);
        if (!map.InMap(to)) return false;
        if (query.CanPlaceFlagAt(to, flag.Owner, false) && map.HasBits(to, GridBits.Street)) return true;
        return map.ObjectAt(to, CellLayer.Flag).IsValid;
    }

    /// <summary>
    /// The search's constant terms: its <c>To</c>, the reach <c>4 · HexDistance(From, To)</c> and the excluded cells as stamps
    /// on the analyzer's grid. <see cref="GetStepCost"/> prepares a query it was not prepared for itself.
    /// </summary>
    public void PrepareSearch(AStarQuery q)
    {
        prepared = q;
        hasPrepared = true;
        preparedTo = MapGrid.Of(q.To);
        preparedReach = HexGrid.Distance(MapGrid.Of(q.From), preparedTo) * 4;
        if (excluded.Count > 0) stamps = shared.StampExcluded(this, excludedVersion, excluded, grid, out stampGeneration);
    }

    /// <summary>
    /// S 005898a0.
    /// </summary>
    public int GetStepCost(AStarQuery q, GridCell a, GridCell b, int arg)
    {
        if (!hasPrepared || prepared != q) PrepareSearch(q);
        // the stamps may belong to another plan's list since this search was prepared (a plan used between two asks)
        else if (excluded.Count > 0) stamps = shared.StampExcluded(this, excludedVersion, excluded, grid, out stampGeneration);
        var cell = MapGrid.Of(b);
        if (preparedReach < HexGrid.Distance(cell, preparedTo)) return -1;
        bool isStart = b == q.From;
        if (!isStart && excluded.Count > 0 && stamps[b.Y * grid.Width + b.X] == stampGeneration) return -1;
        if (Water && map.HasBits(cell, GridBits.Water)) return WaterStepCost(cell, isStart, arg);
        return DefaultStepCost(q, a, b, isStart, arg);
    }

    /// <summary>
    /// <c>GetStepCostDefault</c> S 005894a0: the cell must be free and owned by the flag's player (<c>IsOwnedCellFree</c>, no
    /// border). With the latch on, a cell with the street bit whose layer-2 street starts or ends at the bound flag latches
    /// that street, while none is latched. A cell with the street bit passes only as the start cell or when it holds the
    /// latched street; a cell with an object in layer 0 only as the start cell. Cost: the free walkers' base cost
    /// <c>a → b</c> plus <c>b → a</c> (S 00676840, <see cref="FreeWalkStepCost"/>), −1 when the first is −1.
    /// </summary>
    int DefaultStepCost(AStarQuery q, GridCell a, GridCell b, bool isStart, int arg)
    {
        // [deviation: crash] S 005894a0: the original reads the player through the bound flag unguarded
        if (Flag is not { } flag) return -1;
        var cell = MapGrid.Of(b);
        if (!query.IsOwnedCellFree(cell, flag.Owner, false)) return -1;
        bool street = map.HasBits(cell, GridBits.Street);
        var onCell = map.ObjectAt(cell, CellLayer.Street);
        if (LatchEnabled && street && onCell.IsValid && !TargetStreet.IsValid)
        {
            // [deviation: crash] S 005894a0: FindStreetById is dereferenced unguarded in the original; a street bit always comes
            // with its street
            if (net.FindStreet(onCell) is { } s && (s.StartFlag == flag.Id || s.EndFlag == flag.Id)) TargetStreet = onCell;
        }
        if (street && !(TargetStreet.IsValid && onCell.IsValid && TargetStreet == onCell) && !isStart) return -1;
        if (map.ObjectAt(cell, CellLayer.Flag).IsValid && !isStart) return -1;
        return WalkBothWays(q, a, b, arg);
    }

    /// <summary>
    /// <see cref="FreeWalkStepCost.GetStepCost"/> <c>a → b</c> plus <c>b → a</c>, the two heights read once: −1 when <c>b</c>
    /// is not walkable and not the search's <c>From</c> (with <c>arg</c> 0); when <c>a</c> is not, the way back's −1 is added
    /// to the way there. A step costs 7, 5, 4 for the slope classes −3, −2, −1 and 3 for any other, 2 more onto a cell with
    /// the deposit bit.
    /// </summary>
    int WalkBothWays(AStarQuery q, GridCell a, GridCell b, int arg)
    {
        if (arg == 0 && !grid.IsWalkable(b) && b != q.From) return -1;
        int ha = grid.VertexHeight(grid.CenterOf(a)), hb = grid.VertexHeight(grid.CenterOf(b));
        int ab = WalkCost(SlopeRules.SlopeClass(hb - ha)) + (grid.HasDepositBit(b) ? 2 : 0);
        // the way back adds its −1 as a cost (S 005894a0 adds the second answer unchecked)
        if (arg == 0 && !grid.IsWalkable(a) && a != q.From) return ab - 1;
        return ab + WalkCost(SlopeRules.SlopeClass(ha - hb)) + (grid.HasDepositBit(a) ? 2 : 0);
    }

    // FreeWalkStepCost's cost of a slope class
    static int WalkCost(int slopeClass) => slopeClass switch
    {
        -3 => 7,
        -2 => 5,
        -1 => 4,
        _ => 3,
    };

    /// <summary>
    /// <c>GetStepCostWaterCell</c> S 005896d0: of the six neighbours of the cell (from the direction-4 neighbour, then one step
    /// in each of the directions 0..4), one must be a map cell without the water bit that holds an object in layer 0 or takes
    /// a flag of the player; then the cell must have no street bit, no layer-0 object (unless it is the start cell), no
    /// border 0x20, no logic object 0x400 (unless <c>arg</c>, the search's ignore-terrain argument, is set), no ship tile
    /// 0x10000, and belong to the player: 8 with the shore bit 0x8, else 5 on shallow water, else −1.
    /// </summary>
    int WaterStepCost(MapPos cell, bool isStart, int arg)
    {
        if (Flag is not { } flag) return -1;
        int player = flag.Owner;
        var probe = HexGrid.Step(cell, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            if (map.InMap(probe) && !map.HasBits(probe, GridBits.Water)
                && (map.ObjectAt(probe, CellLayer.Flag).IsValid || query.CanPlaceFlagAt(probe, player, false)))
            {
                uint bits = map.GridStateAt(cell);
                if ((bits & GridBits.Street) != 0) return -1;
                if ((!map.ObjectAt(cell, CellLayer.Flag).IsValid || isStart) && (bits & GridBits.Border) == 0
                    && ((bits & GridBits.LogicObject) == 0 || arg != 0) && (bits & GridBits.ShipTile) == 0 && map.TerritoryAt(cell) == player)
                {
                    if ((bits & GridBits.Shore) != 0) return 8;
                    return StreetRules.IsShallowWaterCell(map, cell, net.MaxWaterStreetDepth) ? 5 : -1;
                }
                return -1;
            }
            probe = HexGrid.Step(probe, dir);
        }
        return -1;
    }

    /// <summary>
    /// <c>AiStreetPlan::PlanPath(from, to, water)</c> S 005a96b0: the water mode set; the search <c>FindPath(from, to, 0)</c>;
    /// found: the length is the step count (<see cref="PathStepCount"/>), the path is built with <c>BuildPath(randomize =
    /// true)</c> (logic random draws, ai-player.md §8) and the plan is valid when <c>steps &lt;= 2 · HexDistance(from, to)</c>
    /// (<see cref="AcceptSteps"/>); not found: not valid.
    /// </summary>
    public void PlanPath(MapPos from, MapPos to, bool water)
    {
        Water = water;
        var s = shared.Search;
        if (!map.InMap(from) || !map.InMap(to) || s.FindPath(MapGrid.Of(from), MapGrid.Of(to), this, 0) != AStarState.Found)
        {
            Valid = false;
            return;
        }
        PathLength = StepCount(s, grid);
        if (PathLength < 0 || !s.TryBuildPath(cells, true, system.World.Random))
        {
            Valid = false;
            NotFound("PlanPath", from, to);
            return;
        }
        Valid = AcceptSteps(PathLength, HexGrid.Distance(from, to));
    }

    /// <summary>
    /// A found search whose path does not descend to its end (<see cref="PathStepCount"/>, <see cref="AStar.TryBuildPath"/>):
    /// only a mod's step cost that answers differently between two asks gets here. The plan ends as one not found (its
    /// validity as the not-found branch leaves it, no cells, length 0), with a diagnostic once per world
    /// (<see cref="World.WarnOnce"/>); the original would have looped or crashed. A debug build throws, to find the step cost.
    /// </summary>
    void NotFound(string plan, MapPos from, MapPos to)
    {
        cells.Clear();
        PathLength = 0;
        string message = $"an AI street plan ({plan} from {from} to {to}) found a path that does not lead to its end: a step cost answered differently between two asks; the plan counts as not found";
#if DEBUG
        throw new InvalidOperationException(message);
#else
        system.World.WarnOnce("ai.streetPlan.noDescent", message);
#endif
    }

    /// <summary>
    /// <c>AiStreetPlan::PlanBetweenFlags(targetFlag, startFlag)</c> S 005a97d0: active; bound to <paramref name="startFlag"/>
    /// with the latch on and the water mode off; <c>FindPath(startFlag, targetFlag, 0)</c> (the search expands from
    /// <paramref name="targetFlag"/>); the latched street read and the latch switched off. With a latched street and a found
    /// path: the path built (<c>BuildPath(randomize = true)</c>); when its cell count − 1 is at most 2 · the hex distance of the
    /// two flags (unsigned, <see cref="AcceptCells"/>): the length is the cell count, the street is the latched one, which the
    /// plan keeps latched (with the latch off its cells stay passable) together with the path as excluded cells, the end is
    /// the latched street's last cell when the street starts at <paramref name="startFlag"/>, else its first, and the plan is
    /// valid.
    /// </summary>
    public void PlanBetweenFlags(Flag targetFlag, Flag startFlag)
    {
        Active = true;
        Flag = startFlag;
        SetLatchEnabled(true);
        Water = false;
        var s = shared.Search;
        var state = s.FindPath(MapGrid.Of(startFlag.Cell), MapGrid.Of(targetFlag.Cell), this, 0);
        var end = TargetStreet;
        SetLatchEnabled(false);
        if (!end.IsValid || state != AStarState.Found) return;
        if (!s.TryBuildPath(cells, true, system.World.Random))
        {
            NotFound("PlanBetweenFlags", startFlag.Cell, targetFlag.Cell);
            return;
        }
        if (!AcceptCells(cells.Count, HexGrid.Distance(targetFlag.Cell, startFlag.Cell))) return;
        // [deviation: crash] S 005a97d0: the original dereferences the found street unguarded
        if (net.FindStreet(end) is not { } street) return;
        PathLength = cells.Count;
        Street = street;
        TargetStreet = end;
        excluded.Clear();
        for (int i = 0; i < cells.Count; i++) excluded.Add(MapGrid.Of(cells[i]));
        excludedVersion++;
        EndCell = street.StartFlag == startFlag.Id ? street.LastCell : street.Path[0];
        Valid = true;
    }

    /// <summary>
    /// <c>NMap::AStar::GetPathStepCount</c> S 00676a90 after a found search of the plan: the steps from <c>From</c> to
    /// <c>To</c>, each in the lowest descending direction (the previous direction when none descends); 1 for neighbouring ends.
    /// </summary>
    /// <returns>the step count; −1 when the walk does not reach <c>To</c> (<see cref="PathWalker"/>)</returns>
    public int PathStepCount() => StepCount(shared.Search, grid);

    /// <summary>
    /// <c>NMap::AStar::GetPathTravelCost</c> S 00676b50 after a found search of the plan: along the walk of
    /// <see cref="PathStepCount"/>, the float32 sum of <c>Movement_GetRoundTripCostBetweenCells</c> S 0052e320 (the street
    /// length term of <see cref="StreetLength.StepTerm"/>) per step, truncated once.
    /// </summary>
    /// <exception cref="InvalidOperationException">the walk does not reach <c>To</c>: asked after a plan that is not valid</exception>
    public int PathTravelCost() => TravelCost(shared.Search, grid);

    internal static int StepCount(AStar search, MapGrid grid)
    {
        var walk = new PathWalker(search, grid);
        int steps = 0;
        while (walk.TryNext(out _, out _)) steps++;
        return walk.Reached ? steps : -1;
    }

    internal static int TravelCost(AStar search, MapGrid grid)
    {
        var walk = new PathWalker(search, grid);
        float total = 0f;
        while (walk.TryNext(out var a, out var b))
        {
            var step = new StreetStep(SlopeRules.CellSlopeClass(grid, grid, a, b), SlopeRules.CellSlopeClass(grid, grid, b, a),
                grid.IsWater(a) || grid.IsWater(b));
            total += StreetLength.StepTerm(step);
        }
        // a valid plan's walk reached its end (PlanPath walked it first)
        if (!walk.Reached) throw new InvalidOperationException("the AI street path walk did not reach its end");
        return (int)total;
    }

    /// <summary>
    /// The accept test of <c>PlanPath</c> S 005a96b0: <c>steps &lt;= 2 · distance</c> (signed).
    /// </summary>
    public static bool AcceptSteps(int steps, int hexDistance) => steps <= hexDistance * 2;

    /// <summary>
    /// The accept test of <c>PlanBetweenFlags</c> S 005a97d0 and <c>AIStreetConstruction_BuildStreetTo</c> S 005a3050:
    /// <c>cells − 1 &lt;= 2 · distance</c> compared unsigned, so an empty path (0 − 1 wraps) is never accepted.
    /// </summary>
    public static bool AcceptCells(int cells, int hexDistance) => unchecked((uint)(cells - 1) <= (uint)(hexDistance * 2));
}

/// <summary>
/// The walk of <c>NMap::AStar::GetPathStepCount</c> S 00676a90 after a found search, step by step: from the search's
/// <c>From</c> in the lowest descending direction (the previous direction when none descends) until <c>To</c>; neighbouring
/// ends are one step. It stops without reaching <c>To</c> (<see cref="Reached"/> false) after as many steps as the grid has
/// cells (the original walks on without a bound). A found search always descends to <c>To</c>, unless a mod's step cost
/// answered differently between the searches that reached the cells.
/// </summary>
public struct PathWalker
{
    readonly AStar search;
    readonly MapGrid grid;
    readonly GridCell to;
    GridCell p;
    int dir, guard;
    // 0 walking, 1 one step between neighbouring ends left, 2 done
    int state;

    public PathWalker(AStar search, MapGrid grid)
    {
        this.search = search;
        this.grid = grid;
        var (from, end) = search.Query;
        to = end;
        p = from;
        dir = 0;
        guard = grid.Width * grid.Height;
        state = grid.Distance(end, from) == 1 ? 1 : 0;
        Reached = state == 1;
    }

    /// <summary>
    /// Whether the walk got to <c>To</c> (when it is done).
    /// </summary>
    public bool Reached { get; private set; }

    /// <summary>
    /// The next step <c>a → b</c>; false when the walk is done.
    /// </summary>
    public bool TryNext(out GridCell a, out GridCell b)
    {
        if (state == 2)
        {
            a = b = default;
            return false;
        }
        if (state == 1)
        {
            a = p;
            b = to;
            state = 2;
            return true;
        }
        search.GetDescentDirections(p, out int mask);
        for (int d = 0; d < 6; d++)
            if ((mask & (1 << d)) != 0)
            {
                dir = d;
                break;
            }
        var next = grid.Step(p, dir);
        a = p;
        b = next;
        p = next;
        if (--guard < 0)
        {
            state = 2;
            Reached = false;
        }
        else if (p == to)
        {
            state = 2;
            Reached = true;
        }
        return true;
    }
}
