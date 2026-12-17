using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>NAI::StreetPathAnalyzer</c> (<c>NAI::System+0x58</c>, vftable S 007e9f08; ai-player.md §3.7): the computer players' street
/// search over <c>NMap::AStar</c>, one shared instance per AI system. It is bound to a flag (+0x5c: the plan's end flag; its
/// owner is the player the cells must belong to), can latch the first street met that is attached to that flag (+0x58, the
/// latched street +0x48), keeps a list of cells it must not enter (+0x60) and has a water mode (+0x70).
/// <list type="bullet">
/// <item><c>CanSearch</c> S 005895f0: the search's <c>To</c> cell takes a flag of the player and already carries a street
/// (bit 0x2), or holds an object in layer 0 (a flag).</item>
/// <item><c>GetStepCost</c> S 005898a0: −1 for a cell farther from <c>To</c> than 4 × the distance of the two ends, or in the
/// excluded list (the search's <c>From</c> cell excepted); a water cell (bit 0x4) in water mode goes to
/// <see cref="WaterStepCost"/> S 005896d0, every other cell to <see cref="DefaultStepCost"/> S 005894a0.</item>
/// <item><c>PrepareSearch</c> is the empty stub S 005657b0.</item>
/// </list>
/// The analyzer is left clean by every plan (<see cref="AiStreetPlan.End"/>, <see cref="AiStreetPlan.Reset"/>), so sharing it
/// between the players carries no state from one plan to the next.
/// </summary>
public sealed class StreetPathAnalyzer : IAStarStepCost
{
    readonly ComputerPlayerSystem system;
    readonly List<MapPos> excluded = new();
    AStar? search;
    FreeWalkStepCost? walk;

    internal StreetPathAnalyzer(ComputerPlayerSystem system) => this.system = system;

    MapSystem Map => system.Map;

    StreetNetSystem Net => system.World.System<StreetNetSystem>();

    /// <summary>
    /// The analyzer's own <c>NMap::AStar</c> base, sized to the map.
    /// </summary>
    public AStar Search => search ??= new AStar(Map.Grid);

    FreeWalkStepCost Walk => walk ??= new FreeWalkStepCost(Map.Grid, Map.Grid);

    /// <summary>
    /// +0x5c: the flag the search belongs to (<c>SetFlag</c> S 00589430), null when unbound (<c>ClearFlag</c>).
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
    /// +0x70: water mode (the plan's argument of <c>PlanPath</c>).
    /// </summary>
    public bool SpecialCellMode { get; set; }

    /// <summary>
    /// +0x60: the cells the search must not enter (<c>SetExcludedCells</c> S 00589a60).
    /// </summary>
    public IReadOnlyList<MapPos> ExcludedCells => excluded;

    /// <summary>
    /// S 00589450: disabling the latch also forgets the latched street; enabling it keeps whatever is latched.
    /// </summary>
    public void SetLatchEnabled(bool enabled)
    {
        LatchEnabled = enabled;
        if (!enabled) TargetStreet = EntityId.None;
    }

    public void SetExcludedCells(IEnumerable<MapPos> cells)
    {
        excluded.Clear();
        excluded.AddRange(cells);
    }

    public void ClearExcludedCells() => excluded.Clear();

    /// <summary>
    /// S 005895f0. Without a bound flag the original reads through a null pointer; here the search does not start.
    /// </summary>
    public bool CanSearch(AStarQuery query, int arg)
    {
        if (Flag is not { } flag) return false;
        var to = MapGrid.Of(query.To);
        if (!Map.InMap(to)) return false;
        if (Map.Query.CanPlaceFlagAt(to, flag.Owner, false) && Map.HasBits(to, GridBits.Street)) return true;
        return Map.ObjectAt(to, CellLayer.Flag).IsValid;
    }

    public void PrepareSearch(AStarQuery query) { }

    /// <summary>
    /// S 005898a0.
    /// </summary>
    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var from = MapGrid.Of(query.From);
        var to = MapGrid.Of(query.To);
        var cell = MapGrid.Of(b);
        if (HexGrid.Distance(from, to) * 4 < HexGrid.Distance(cell, to)) return -1;
        bool isStart = b == query.From;
        if (!isStart && excluded.Contains(cell)) return -1;
        if (SpecialCellMode && Map.HasBits(cell, GridBits.Water)) return WaterStepCost(cell, isStart, arg);
        return DefaultStepCost(query, a, b, isStart, arg);
    }

    /// <summary>
    /// <c>GetStepCostDefault</c> S 005894a0: the cell must be free and owned by the flag's player (<c>IsOwnedCellFree</c>, no
    /// border). With the latch on, a cell with the street bit whose layer-2 street starts or ends at the bound flag latches
    /// that street, while none is latched. A cell with the street bit passes only as the start cell or when it holds the
    /// latched street; a cell with an object in layer 0 only as the start cell. Cost: the free walkers' base cost
    /// <c>a → b</c> plus <c>b → a</c> (S 00676840), −1 when the first is −1.
    /// </summary>
    int DefaultStepCost(AStarQuery query, GridCell a, GridCell b, bool isStart, int arg)
    {
        // [deviation: crash] S 005894a0: the original reads the player through the bound flag unguarded
        if (Flag is not { } flag) return -1;
        var cell = MapGrid.Of(b);
        if (!Map.Query.IsOwnedCellFree(cell, flag.Owner, false)) return -1;
        bool street = Map.HasBits(cell, GridBits.Street);
        var onCell = Map.ObjectAt(cell, CellLayer.Street);
        if (LatchEnabled && street && onCell.IsValid && !TargetStreet.IsValid)
        {
            // [deviation: crash] S 005894a0: FindStreetById is dereferenced unguarded in the original; a street bit always comes
            // with its street
            if (Net.FindStreet(onCell) is { } s && (s.StartFlag == flag.Id || s.EndFlag == flag.Id)) TargetStreet = onCell;
        }
        if (street && !(TargetStreet.IsValid && onCell.IsValid && TargetStreet == onCell) && !isStart) return -1;
        if (Map.ObjectAt(cell, CellLayer.Flag).IsValid && !isStart) return -1;
        int cost = Walk.GetStepCost(query, a, b, arg);
        if (cost != -1) cost += Walk.GetStepCost(query, b, a, arg);
        return cost;
    }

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
            if (Map.InMap(probe) && !Map.HasBits(probe, GridBits.Water)
                && (Map.ObjectAt(probe, CellLayer.Flag).IsValid || Map.Query.CanPlaceFlagAt(probe, player, false)))
            {
                uint bits = Map.GridStateAt(cell);
                if ((bits & GridBits.Street) != 0) return -1;
                if ((!Map.ObjectAt(cell, CellLayer.Flag).IsValid || isStart) && (bits & GridBits.Border) == 0
                    && ((bits & GridBits.LogicObject) == 0 || arg != 0) && (bits & GridBits.ShipTile) == 0 && Map.TerritoryAt(cell) == player)
                {
                    if ((bits & GridBits.Shore) != 0) return 8;
                    return StreetRules.IsShallowWaterCell(Map, cell, Net.MaxWaterStreetDepth) ? 5 : -1;
                }
                return -1;
            }
            probe = HexGrid.Step(probe, dir);
        }
        return -1;
    }

    /// <summary>
    /// <c>NMap::AStar::GetPathStepCount</c> S 00676a90 after a found search: the steps from <c>From</c> to <c>To</c>, each in the
    /// lowest descending direction (the previous direction when none descends); 1 for neighbouring ends.
    /// </summary>
    /// <returns>the step count; −1 when the walk does not reach <c>To</c> (<see cref="WalkPath"/>)</returns>
    public int PathStepCount()
    {
        int steps = 0;
        return WalkPath((_, _) => steps++) ? steps : -1;
    }

    /// <summary>
    /// <c>NMap::AStar::GetPathTravelCost</c> S 00676b50 after a found search: along the walk of <see cref="PathStepCount"/>, the
    /// float32 sum of <c>Movement_GetRoundTripCostBetweenCells</c> S 0052e320 (the street length term of
    /// <see cref="StreetLength.StepTerm"/>) per step, truncated once.
    /// </summary>
    /// <exception cref="InvalidOperationException">the walk does not reach <c>To</c>: asked after a plan that is not valid</exception>
    public int PathTravelCost()
    {
        float total = 0f;
        var grid = Map.Grid;
        bool reached = WalkPath((a, b) =>
        {
            var step = new StreetStep(SlopeRules.CellSlopeClass(grid, grid, a, b), SlopeRules.CellSlopeClass(grid, grid, b, a),
                grid.IsWater(a) || grid.IsWater(b));
            total += StreetLength.StepTerm(step);
        });
        // a valid plan's walk reached its end (AiStreetPlan.PlanPath walked it first)
        if (!reached) throw new InvalidOperationException("the AI street path walk did not reach its end");
        return (int)total;
    }

    /// <summary>
    /// The walk of <c>GetPathStepCount</c> S 00676a90 from <c>From</c> to <c>To</c>; false when it does not get there within as
    /// many steps as the grid has cells (the original walks on without a bound). A found search always descends to
    /// <c>To</c>, unless a mod's step cost answered differently between the searches that reached the cells.
    /// </summary>
    bool WalkPath(Action<GridCell, GridCell> step)
    {
        var s = Search;
        var (from, to) = s.Query;
        var grid = Map.Grid;
        if (grid.Distance(to, from) == 1)
        {
            step(from, to);
            return true;
        }
        var p = from;
        int dir = 0, guard = grid.Width * grid.Height;
        do
        {
            s.GetDescentDirections(p, out int mask);
            for (int d = 0; d < 6; d++)
                if ((mask & (1 << d)) != 0)
                {
                    dir = d;
                    break;
                }
            var next = grid.Step(p, dir);
            step(p, next);
            p = next;
            if (--guard < 0) return false;
        }
        while (p != to);
        return true;
    }
}

/// <summary>
/// <c>ai::ai::AiStreetPlan</c> (ctor S 005a99a0; ai-player.md §3.7): one street plan over the shared
/// <see cref="StreetPathAnalyzer"/>: the found cell path, its length, a validity flag, and for <see cref="PlanBetweenFlags"/>
/// the street the route ends on and that street's far end cell.
/// </summary>
public sealed class AiStreetPlan
{
    readonly ComputerPlayerSystem system;
    readonly List<GridCell> cells = new();

    public AiStreetPlan(ComputerPlayerSystem system)
    {
        this.system = system;
        Analyzer = system.StreetPathAnalyzer;
    }

    public StreetPathAnalyzer Analyzer { get; }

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
    /// The cells of the last found path, from the search's <c>From</c> to its <c>To</c>.
    /// </summary>
    public IReadOnlyList<MapPos> Path => cells.Select(MapGrid.Of).ToList();

    /// <summary>
    /// <c>AiStreetPlan::Begin(from, to)</c> S 005a9670: the analyzer bound to <paramref name="to"/>; valid and active.
    /// </summary>
    public void Begin(Flag? to)
    {
        Analyzer.Flag = to;
        Valid = true;
        Active = true;
    }

    /// <summary>
    /// <c>AiStreetPlan::End</c> S 005a9690: the analyzer unbound; not valid, not active.
    /// </summary>
    public void End()
    {
        Analyzer.Flag = null;
        Valid = false;
        Active = false;
    }

    /// <summary>
    /// <c>AIStreetPlan_Reset</c> S 005a9930: the analyzer's excluded cells, latched street and flag cleared; the path, length and
    /// street cleared; not valid, not active.
    /// </summary>
    public void Reset()
    {
        Analyzer.ClearExcludedCells();
        Analyzer.TargetStreet = EntityId.None;
        Analyzer.Flag = null;
        cells.Clear();
        PathLength = 0;
        Street = null;
        Valid = false;
        Active = false;
    }

    /// <summary>
    /// <c>AiStreetPlan::PlanPath(from, to, water)</c> S 005a96b0: the analyzer's water mode set; the search
    /// <c>FindPath(from, to, 0)</c>; found: the length is the step count (<see cref="StreetPathAnalyzer.PathStepCount"/>), the
    /// path is built with <c>BuildPath(randomize = true)</c> (logic random draws, ai-player.md §8) and the plan is valid when
    /// <c>steps &lt;= 2 · HexDistance(from, to)</c> (<see cref="AcceptSteps"/>); not found: not valid.
    /// </summary>
    public void PlanPath(MapPos from, MapPos to, bool water)
    {
        Analyzer.SpecialCellMode = water;
        var s = Analyzer.Search;
        if (!system.Map.InMap(from) || !system.Map.InMap(to) || s.FindPath(MapGrid.Of(from), MapGrid.Of(to), Analyzer, 0) != AStarState.Found)
        {
            Valid = false;
            return;
        }
        PathLength = Analyzer.PathStepCount();
        if (PathLength < 0 || !s.TryBuildPath(cells, true, system.World.Random))
        {
            Valid = false;
            NotFound("PlanPath", from, to);
            return;
        }
        Valid = AcceptSteps(PathLength, HexGrid.Distance(from, to));
    }

    /// <summary>
    /// A found search whose path does not descend to its end (<see cref="StreetPathAnalyzer.PathStepCount"/>,
    /// <see cref="AStar.TryBuildPath"/>): only a mod's step cost that answers differently between two asks gets here. The
    /// plan ends as one not found (its validity as the not-found branch leaves it, no cells, length 0), with a diagnostic once
    /// per world (<see cref="World.WarnOnce"/>); the original would have looped or crashed. A debug build throws, to find the
    /// step cost.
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
    /// <c>AiStreetPlan::PlanBetweenFlags(targetFlag, startFlag)</c> S 005a97d0: active; the analyzer bound to
    /// <paramref name="startFlag"/> with the latch on and the water mode off; <c>FindPath(startFlag, targetFlag, 0)</c> (the
    /// search expands from <paramref name="targetFlag"/>); the latched street read and the latch switched off. With a latched
    /// street and a found path: the path built (<c>BuildPath(randomize = true)</c>); when its cell count − 1 is at most
    /// 2 · the hex distance of the two flags (unsigned, <see cref="AcceptCells"/>): the length is the cell count, the street is
    /// the latched one, which the analyzer keeps latched (with the latch off its cells stay passable) together with the path
    /// as excluded cells, the end is the latched street's last cell when the street starts at <paramref name="startFlag"/>,
    /// else its first, and the plan is valid.
    /// </summary>
    public void PlanBetweenFlags(Flag targetFlag, Flag startFlag)
    {
        Active = true;
        Analyzer.Flag = startFlag;
        Analyzer.SetLatchEnabled(true);
        Analyzer.SpecialCellMode = false;
        var s = Analyzer.Search;
        var state = s.FindPath(MapGrid.Of(startFlag.Cell), MapGrid.Of(targetFlag.Cell), Analyzer, 0);
        var end = Analyzer.TargetStreet;
        Analyzer.SetLatchEnabled(false);
        if (!end.IsValid || state != AStarState.Found) return;
        if (!s.TryBuildPath(cells, true, system.World.Random))
        {
            NotFound("PlanBetweenFlags", startFlag.Cell, targetFlag.Cell);
            return;
        }
        if (!AcceptCells(cells.Count, HexGrid.Distance(targetFlag.Cell, startFlag.Cell))) return;
        // [deviation: crash] S 005a97d0: the original dereferences the found street unguarded
        if (system.World.System<StreetNetSystem>().FindStreet(end) is not { } street) return;
        PathLength = cells.Count;
        Street = street;
        Analyzer.TargetStreet = end;
        Analyzer.SetExcludedCells(cells.Select(MapGrid.Of));
        EndCell = street.StartFlag == startFlag.Id ? street.LastCell : street.Path[0];
        Valid = true;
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
