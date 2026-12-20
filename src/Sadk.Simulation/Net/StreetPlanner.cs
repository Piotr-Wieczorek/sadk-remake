using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// A player's street planner (<c>ai::logic::StreetPlanner</c>, 0x10 bytes, game-commands.md §2.6) with its street constructor
/// (<c>NNet::StreetConstructorStreet</c>, vftable S 007f87b8): the id of a real, unattached street under construction in the
/// street net, the planner's own street search (<c>NLogic::AStarStreet</c> over its own <see cref="AStar"/>) and its state.
/// <para>
/// States: 1 the last extension found no route, 2 part of the path committed, 3 extended, 4 path taken (handed to the net
/// as a finished street), 5 construction started, 6 cancelled; 0 before the first command.
/// </para>
/// </summary>
public sealed partial class StreetPlanner
{
    readonly StreetNetSystem net;
    readonly List<GridCell> route = new();
    AStar? search;
    StreetSearch? costs;

    [ModApi]
    public StreetPlanner(StreetNetSystem net, int player)
    {
        this.net = net;
        Player = player;
    }

    /// <summary>
    /// The owner (<c>GetOwner</c>, slot 7).
    /// </summary>
    public int Player { get; }

    /// <summary>
    /// +8: the planner's state.
    /// </summary>
    public int State { get; private set; }

    /// <summary>
    /// The street under construction (the constructor's id, +0x10), <see cref="EntityId.None"/> when none.
    /// </summary>
    public EntityId StreetId { get; private set; } = EntityId.None;

    /// <summary>
    /// Slot 2, <c>IsActive</c> S 00526eb0: the constructor's street id is valid.
    /// </summary>
    public bool IsActive => StreetId.IsValid;

    /// <summary>
    /// The street under construction (<c>FindStreetById</c>), or null when it no longer exists.
    /// </summary>
    public Street? Street => net.FindStreet(StreetId);

    /// <summary>
    /// Slot 4, <c>IsValid</c> S 00668750: the street under construction still exists.
    /// </summary>
    public bool IsValid => Street is not null;

    /// <summary>
    /// Slot 5, <c>CanComplete</c> S 00668770 (<see cref="StreetNetSystem.CanCompleteStreet"/>): the street exists, its start
    /// cell holds a flag, its end cell a flag or a possible split, and the two differ ("ready").
    /// </summary>
    public bool CanComplete => Street is { } s && net.CanCompleteStreet(s.Owner, s.StreetType, s.Path);

    /// <summary>
    /// Slot 6, <c>GetPath</c>: the cells of the street under construction, empty when none.
    /// </summary>
    public IReadOnlyList<MapPos> Path => Street?.Path ?? Array.Empty<MapPos>();

    /// <summary>
    /// Slot 8, <c>GetStreetType</c>: the street under construction's type (land when none).
    /// </summary>
    public StreetType StreetType => Street?.StreetType ?? StreetType.Land;

    StreetSearch Costs => costs ??= new StreetSearch(net);

    /// <summary>
    /// <c>StreetPlanner::BuildStreet(player, cell, kind)</c> S 006636e0: the player's flag on the cell (for a water street one
    /// that may take it, <c>CanConnectWaterStreet</c>), then <c>Begin</c> S 00668830: a street under construction made at the
    /// flag (<see cref="StreetNetSystem.CreateStreetAtFlag"/>), its id kept and the search set from it; state 5. On failure the
    /// state is left as it was.
    /// </summary>
    public void BuildStreet(MapPos cell, StreetType kind)
    {
        var flag = net.FindFlagAt(Player, cell);
        if (flag is null) return;
        if (net.StreetKinds.Of(kind).OnWater && flag.WaterStreetBlockReason(net.Map) != 0) return;
        var street = net.CreateStreetAtFlag(Player, cell, kind);
        if (street is null) return;
        StreetId = street.Id;
        Costs.SetFrom(Player, kind, street.Path, street.Id);
        State = 5;
    }

    /// <summary>
    /// <c>StreetPlanner::CancelConstruction</c> S 00663740: when active, the street under construction is cancelled
    /// (<c>StreetConstructorStreet::Cancel</c> S 00668880: removed from the net when it still exists, the search parameters
    /// cleared, the id reset); state 6.
    /// </summary>
    public void Cancel()
    {
        if (!IsActive) return;
        CancelConstructor();
        State = 6;
    }

    void CancelConstructor()
    {
        if (Street is not null) net.RemoveStreet(StreetId);
        Costs.Clear();
        StreetId = EntityId.None;
    }

    /// <summary>
    /// StreetConstructorStreet::AddPoints S 006688d0.
    /// [decision: closed — a step of the planner's BuildStreet, which a mod calls]
    /// </summary>
    bool AddPoints(IReadOnlyList<MapPos> points)
    {
        if (Street is not { } s) return false;
        net.AddPoints(s, points);
        return true;
    }

    /// <summary>
    /// <c>StreetPlanner::ExtendTo(cell)</c> S 00663bf0: a cell already on the path is committed (<see cref="CommitPathTo"/>);
    /// otherwise the street search from the path's last cell to the cell (<c>NMap::AStar::FindPath(end, cell, 0)</c>): found,
    /// the route (<c>BuildPath(randomize = false)</c>: no random draw; the end first, the cell last) is appended when it is not
    /// empty, state 3; not found, state 1. A water street whose crossing would grow beyond what the match's
    /// <c>net.waterStreet</c> allows (<see cref="IWaterStreetRule.AllowsLength"/>, a remake question; the base allows any) is
    /// not extended, state 1.
    /// </summary>
    public void ExtendTo(MapPos cell)
    {
        var path = Path;
        if (path.Contains(cell))
        {
            CommitPathTo(cell);
            return;
        }
        if (path.Count == 0)
        {
            State = 1;
            return;
        }
        search ??= new AStar(net.Map.Grid, net.Map.SearchNodes);
        if (search.FindPath(MapGrid.Of(path[^1]), MapGrid.Of(cell), Costs, 0) == AStarState.Found)
        {
            search.BuildPath(route, false, net.World.Random);
            if (Street is { StreetKind.OnWater: true } s && !AllowsCrossing(s, route))
            {
                State = 1;
                return;
            }
            if (route.Count != 0) AddPoints(route.Select(MapGrid.Of).ToList());
            State = 3;
        }
        else State = 1;
    }

    // the remake's length question of a water street (net.waterStreet, IWaterStreetRule.AllowsLength): the water cells of the
    // path with the route appended; the original has none
    bool AllowsCrossing(Street s, List<GridCell> extension)
    {
        int water = 0;
        foreach (var c in s.Path) if (net.Map.HasBits(c, GridBits.Water)) water++;
        foreach (var c in extension) if (net.Map.HasBits(MapGrid.Of(c), GridBits.Water)) water++;
        return net.WaterStreet.AllowsLength(new WaterStreetLengthQuery(s.Owner, water));
    }

    /// <summary>
    /// <c>StreetPlanner::CommitPathTo(cell)</c> S 00663a00: the path cut back to end on the cell, inside one map-update batch;
    /// the construction cancelled (state 6) and started again from the path's first cell with the same owner and type
    /// (<see cref="BuildStreet"/>, one new street id), the cut path added; state 2.
    /// </summary>
    public void CommitPathTo(MapPos cell)
    {
        var path = Path.ToList();
        if (path.Count == 0) return;
        net.World.MapBatch.Begin();
        while (path.Count > 0 && path[^1] != cell) path.RemoveAt(path.Count - 1);
        var kind = StreetType;
        if (IsActive)
        {
            CancelConstructor();
            State = 6;
        }
        if (path.Count > 0)
        {
            BuildStreet(path[0], kind);
            AddPoints(path);
        }
        net.World.MapBatch.End();
        State = 2;
    }

    /// <summary>
    /// <c>StreetPlanner::TakePath</c> S 00663ba0: the path copied out, the construction cancelled when active, state 4.
    /// </summary>
    public List<MapPos> TakePath()
    {
        var path = Path.ToList();
        if (IsActive)
        {
            CancelConstructor();
            State = 6;
        }
        State = 4;
        return path;
    }

    /// <summary>
    /// <c>StreetPlanner::IsPathValid</c> S 00663900: the street under construction exists, every cell passes
    /// <see cref="StreetRules.IsOwnedCellFreeAllowWater"/> for the owner (water allowed for a water street), and the owner
    /// still has a flag on the first cell.
    /// </summary>
    public bool IsPathValid()
    {
        if (Street is not { } s) return false;
        foreach (var cell in s.Path)
            if (!StreetRules.IsOwnedCellFreeAllowWater(net.Map, cell, s.Owner, s.StreetKind.OnWater)) return false;
        return s.Path.Count > 0 && net.FindFlagAt(s.Owner, s.Path[0]) is not null;
    }

    /// <summary>
    /// The planner's state for the presentation (<see cref="StreetPlannerChanged"/>).
    /// </summary>
    internal StreetPlannerChanged Changed(int command) =>
        new(Player, State, Path.ToArray(), StreetType, StreetId, command);
}
