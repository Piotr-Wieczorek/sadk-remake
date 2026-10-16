using Core.Game.AI;
using Core.Game.Map.Kernels;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The street tools the original keeps once on NAI::System (ai-player.md §2.1, §3.7): the street path analyzer (+0x58), the
// street planner the AI builds its streets with (ai::logic::StreetPlanner; the remake's planner has a fixed owner, so there is
// one per owner), the flood fill of the flag searches (NMap::System +0x40's visited grid in the original), the map search of
// the route optimiser (NMap::System's AStar) and a flag path finder (NNet::System +0x1c8). None of them is saved; the flag
// path finder writes the flags' search marks exactly as the street net's own does.
public sealed partial class ComputerPlayerSystem
{
    StreetPathAnalyzer? streetPathAnalyzer;
    readonly StreetPlanner?[] aiStreetPlanners = new StreetPlanner?[PlayerTable.SlotCount];
    FloodFill? streetFlagFill;
    AStar? mapSearch;
    FlagPathFinder<Flag, Street>? flagPathFinder;

    /// <summary>
    /// <c>NAI::System+0x58</c>: the street path analyzer every AI street plan uses.
    /// </summary>
    public StreetPathAnalyzer StreetPathAnalyzer => streetPathAnalyzer ??= new StreetPathAnalyzer(this);

    StreetNetSystem StreetNet => World.System<StreetNetSystem>();

    internal FloodFill StreetFlagFill => streetFlagFill ??= new FloodFill(Map.Grid);

    internal AStar MapSearch => mapSearch ??= new AStar(Map.Grid);

    internal FlagPathFinder<Flag, Street> FlagPathFinder => flagPathFinder ??= new FlagPathFinder<Flag, Street>(p => StreetNet.FlagsOf(p));

    /// <summary>
    /// <c>AIStreetConstruction_BuildStreetTo(fromFlag, target, type)</c> S 005a3050 (read 2026-10-16): the AI's street planner
    /// starts a street at the flag (<see cref="StreetPlanner.BuildStreet"/>: one street id drawn) and, when that worked, extends
    /// it to the target (<see cref="StreetPlanner.ExtendTo"/>, the planner's own search, no random draw). When it can be
    /// completed the path is taken (the construction cancelled) and, when its cell count − 1 is at most 2 · the hex distance
    /// of the flag and the target (<see cref="AiStreetPlan.AcceptCells"/>), built through <see cref="StreetNetSystem.BuildStreet"/>
    /// (one more id): true, whatever the net answers. Otherwise the construction is cancelled and the answer is false.
    /// </summary>
    public bool BuildStreetTo(Flag from, MapPos target, StreetType type)
    {
        var planner = aiStreetPlanners[from.Owner] ??= new StreetPlanner(StreetNet, from.Owner);
        planner.BuildStreet(from.Cell, type);
        if (!planner.IsActive) return false;
        planner.ExtendTo(target);
        if (!planner.CanComplete)
        {
            planner.Cancel();
            return false;
        }
        var path = planner.TakePath();
        if (!AiStreetPlan.AcceptCells(path.Count, HexGrid.Distance(from.Cell, target))) return false;
        StreetNet.BuildStreet(from.Owner, path, type);
        return true;
    }

    /// <summary>
    /// <c>FloodFillSearch::Run_StreetFlag</c> S 005a2db0 with an <see cref="AiFlagSearch"/>: the breadth-first search from the
    /// cell for a target flag; the flag or null.
    /// </summary>
    internal Flag? FindStreetFlag(AiFlagSearch query) => StreetFlagFill.Run(MapGrid.Of(query.Origin), query) ? query.Found : null;
}

/// <summary>
/// <c>ai::ai::AiFlagSearchQuery</c> (<c>Init</c> S 005a94a0; ai-player.md §3.7): the predicate of the AI's flag flood fill.
/// <list type="bullet">
/// <item><c>CanExpandCell</c> S 005a94e0: the start cell always; another cell must not have the deposit bit 0x80, must be
/// walkable (<c>Map_IsCellWalkable</c>) or, with <see cref="AllowShallowWater"/>, shallow water, and lie within hex distance
/// 10 of the origin.</item>
/// <item><c>IsTargetFlag</c> S 005a9580: a flag of the player on the cell (<c>GetFlagAtPos</c>, any owner, then the owner
/// test) whose walking net continent (kind 1, flag +0x50) differs from <see cref="SourceContinent"/> (the test is skipped
/// when that id is not valid) and whose cell is not in <see cref="Tried"/>.</item>
/// </list>
/// </summary>
public sealed class AiFlagSearch : IFloodFillPredicate
{
    readonly MapSystem map;
    readonly StreetNetSystem net;

    public AiFlagSearch(MapSystem map, StreetNetSystem net, MapPos origin, int player, IReadOnlyList<MapPos> tried, EntityId sourceContinent,
        bool allowShallowWater)
    {
        this.map = map;
        this.net = net;
        Origin = origin;
        Player = player;
        Tried = tried;
        SourceContinent = sourceContinent;
        AllowShallowWater = allowShallowWater;
    }

    public MapPos Origin { get; }
    public int Player { get; }
    public IReadOnlyList<MapPos> Tried { get; }
    public EntityId SourceContinent { get; }
    public bool AllowShallowWater { get; }

    /// <summary>
    /// +0x10: the flag the search stopped at.
    /// </summary>
    public Flag? Found { get; private set; }

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        var c = MapGrid.Of(to);
        if (map.HasBits(c, GridBits.Deposit)) return false;
        if (!map.Grid.IsWalkable(to) && !(AllowShallowWater && StreetRules.IsShallowWaterCell(map, c, net.MaxWaterStreetDepth))) return false;
        return HexGrid.Distance(c, Origin) <= 10;
    }

    public bool Visit(GridCell cell)
    {
        var c = MapGrid.Of(cell);
        if (net.FlagAt(c) is not { } f || f.Owner != Player) return false;
        if (SourceContinent.IsValid && f.NetContinent(1) == SourceContinent) return false;
        if (Tried.Contains(c)) return false;
        Found = f;
        return true;
    }
}
