using Core.Game.AI.Streets;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The street tools the original keeps once on NAI::System (ai-player.md §2.1, §3.7): the street path analyzer (+0x58), the
/// street planner the AI builds its streets with (ai::logic::StreetPlanner; the remake's planner has a fixed owner, so there
/// is one per owner), the flood fill of the flag searches (NMap::System +0x40's visited grid in the original), the map search
/// of the route optimiser (NMap::System's AStar) and a flag path finder (NNet::System +0x1c8). None of them is saved; the
/// flag path finder writes the flags' search marks exactly as the street net's own does.
/// </para>
/// </remarks>
public sealed partial class ComputerPlayerSystem
{
    StreetPathAnalyzer? streetPathAnalyzer;
    readonly StreetPlanner?[] aiStreetPlanners = new StreetPlanner?[PlayerTable.SlotCount];
    FloodFill? streetFlagFill;
    AStar? mapSearch;
    FlagPathFinder<Flag, Street, NetLinkCosts>? flagPathFinder;

    /// <summary>
    /// <c>NAI::System+0x58</c>: the street path analyzer every AI street plan uses.
    /// </summary>
    public StreetPathAnalyzer StreetPathAnalyzer => streetPathAnalyzer ??= new StreetPathAnalyzer(this);

    StreetNetSystem StreetNet => World.System<StreetNetSystem>();

    internal FloodFill StreetFlagFill => streetFlagFill ??= new FloodFill(Map.Grid);

    FloodFill? depositFill;

    /// <summary>
    /// The flood fill of the site scores' deposit counts (<see cref="Construction.SiteScore.CountDepositsInRange"/>), kept like
    /// the map's own (<c>NMap::System +0x40</c>): its visited grid is the map's size and every search raises its generation.
    /// </summary>
    internal FloodFill DepositFill => depositFill ??= new FloodFill(Map.Grid);

    internal AStar MapSearch => mapSearch ??= new AStar(Map.Grid);

    internal FlagPathFinder<Flag, Street, NetLinkCosts> FlagPathFinder => flagPathFinder ??= new FlagPathFinder<Flag, Street, NetLinkCosts>(p => StreetNet.FlagsOf(p), StreetNet.LinkCosts);

    /// <summary>
    /// <c>AIStreetConstruction_BuildStreetTo(fromFlag, target, type)</c> S 005a3050 (read 2026-10-16): the AI's street planner
    /// starts a street at the flag (<see cref="StreetPlanner.BuildStreet"/>: one street id drawn) and, when that worked, extends
    /// it to the target (<see cref="StreetPlanner.ExtendTo"/>, the planner's own search, no random draw). When it can be
    /// completed the path is taken (the construction cancelled) and, when its cell count − 1 is at most 2 · the hex distance
    /// of the flag and the target (<see cref="AiStreetPlan.AcceptCells"/>), built through <see cref="StreetNetSystem.BuildStreet"/>
    /// (one more id): true, whatever the net answers. Otherwise the construction is cancelled and the answer is false. The kind
    /// laid is the one <see cref="StreetKindFor"/> answers for <paramref name="type"/> (<c>ai.streetKind</c>; the plan's in the
    /// base game).
    /// </summary>
    public bool BuildStreetTo(Flag from, MapPos target, StreetType type)
    {
        type = StreetKindFor(from.Owner, from.Cell, target, type);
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
    public Flag? FindStreetFlag(AiFlagSearch query) => StreetFlagFill.Run(MapGrid.Of(query.Origin), new AiFlagSearch.Direct(query)) ? query.Found : null;

    AiFlagSearch? flagSearch;

    /// <summary>
    /// The system's one <see cref="AiFlagSearch"/>, set up for the question (<see cref="AiFlagSearch.Reset"/>): the searches run
    /// one at a time on the simulation thread, so the computer players share it and a search allocates nothing.
    /// </summary>
    public AiFlagSearch FlagSearch(MapPos origin, int player, IReadOnlyList<MapPos> tried, EntityId sourceContinent, bool allowShallowWater, int radius) =>
        flagSearch is null ? flagSearch = new AiFlagSearch(Map, StreetNet, origin, player, tried, sourceContinent, allowShallowWater, radius)
            : flagSearch.Reset(origin, player, tried, sourceContinent, allowShallowWater, radius);
}
