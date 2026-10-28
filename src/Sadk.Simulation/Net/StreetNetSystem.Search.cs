using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// The path search over the flag graph (streets-transport.md §3.6, §3.13): the one path finder, the checksummed path-cost
/// cache, the next hop of a package and the street walks of settlers.
/// </summary>
public sealed partial class StreetNetSystem
{
    FlagPathFinder<Flag, Street> finder = null!;
    readonly PathCostCache cache = new();

    /// <summary>
    /// +0x1d0: the path costs by player and net kind; saved and hashed.
    /// </summary>
    public PathCostCache PathCosts => cache;

    /// <summary>
    /// <c>NNet::System::GetFlagPathCost(from, to, kind)</c> S 00667f30: the cached cost (from the <b>from</b> flag's owner's
    /// cache, <c>[from][to]</c> then <c>[to][from]</c>), else a search with the carrier penalty, stored under
    /// <c>[from][to]</c>; −2 when not connected. Simulation code only: a query from the presentation would fill the cache
    /// at another tick than on the other machines.
    /// </summary>
    [ModApi]
    public int GetFlagPathCost(Flag from, Flag to, int netKind) => finder.GetFlagPathCost(cache, from, to, netKind);

    /// <summary>
    /// <c>NNet::System::GetNextHopFlagCell(start, target, kind, penalty)</c> S 006666d0: the cell of the flag after
    /// <paramref name="start"/> on the route (the start's own cell when it is the target), <see cref="MapPos.None"/> when
    /// not connected; never reads or fills the cache.
    /// </summary>
    [ModApi]
    public MapPos GetNextHopFlagCell(Flag start, Flag target, int netKind, bool carrierPenalty) =>
        finder.GetNextHopFlag(start, target, netKind, carrierPenalty)?.Cell ?? MapPos.None;

    /// <summary>
    /// <c>NNet::System::FindNearestFlagWithLink(player, pos, netContinent, kind)</c> S 00663f50 (a settler's way home): of the
    /// player's flags in list order whose net continent of the kind is <paramref name="netContinent"/>, the first with the
    /// smallest hex distance to <paramref name="pos"/>; when the map continent of <paramref name="pos"/> is not −1, only flags
    /// on that continent. Null when none.
    /// </summary>
    [ModApi]
    public Flag? FindNearestFlagWithLink(int player, MapPos pos, EntityId netContinent, int netKind)
    {
        int area = Map.InMap(pos) ? Map.ContinentAt(pos) : -1;
        Flag? best = null;
        int bestDistance = 0;
        foreach (var f in flagsByPlayer[player])
        {
            if (f.NetContinent(netKind) != netContinent) continue;
            int d = HexGrid.Distance(f.Cell, pos);
            if (best is not null && d >= bestDistance) continue;
            if (area != -1 && Map.ContinentAt(f.Cell) != area) continue;
            best = f;
            bestDistance = d;
        }
        return best;
    }

    /// <summary>
    /// The street net as one player's street walkers see it (<see cref="IStreetNetwork"/>, the settlers' street walk).
    /// </summary>
    public IStreetNetwork NetworkOf(int player) => new PlayerNetwork(this, player);

    // ── StreetRoutePlan::Plan S 007735b0 ───────────────────────────────────────────────────────────────────────────

    // an end of a route: the owner's flag on the cell, or the attached street on the cell represented by its start flag
    (Flag? Flag, Street? Street) ResolveEnd(int player, MapPos cell)
    {
        if (FindFlagAt(player, cell) is { } f) return (f, null);
        if (Map.InMap(cell) && FindStreet(Map.ObjectAt(cell, CellLayer.Street)) is { Attached: true } s) return (s.Start, s);
        return (null, null);
    }

    /// <summary>
    /// <c>StreetRoutePlan::Plan(player, from, to, currentStreet)</c> S 007735b0 (streets-transport.md §3.13, settlers-jobs.md
    /// §3.8.5): each end resolves to the owner's flag on its cell, or to the attached street there represented by its start
    /// flag. Same flag at both ends: kind 0 (both on the same street), 1 (only the start on a street: to the flag), 2 (only
    /// the end: to the cell); both on the flag: no route. Otherwise a kind-1 search without the carrier penalty, the
    /// current street preferred (cost 1): kind 1 (start on a street) or 3 (start on a flag), next = the following flag.
    /// An end on a street drops its flag when the street's other flag is the next one of the route (S 007735b0 on the
    /// target-first flag vector: the start flag popped from the back when element <c>n−2</c> is the start street's end flag
    /// <c>+0x58</c>; the target flag erased from the front when the size is above 1 and element 1 is the end street's end flag).
    /// </summary>
    StreetRoutePlan Plan(int player, MapPos from, MapPos to, long currentStreet)
    {
        var (fromFlag, fromStreet) = ResolveEnd(player, from);
        var (toFlag, toStreet) = ResolveEnd(player, to);
        if (fromFlag is null || toFlag is null) return StreetRoutePlan.None;
        if (ReferenceEquals(fromFlag, toFlag)) return PlanSameFlag(fromFlag, fromStreet, toStreet, to);
        var preferred = currentStreet >= 0 ? (ulong?)currentStreet : null;
        if (!finder.Search(fromFlag, toFlag, FlagPathFinder<Flag, Street>.WalkingNet, false, preferred)) return StreetRoutePlan.None;
        var flags = finder.CollectPath();
        flags.Reverse();
        // an end on a street between the first two (or the last two) flags of the route: that flag is not walked to
        if (fromStreet is not null && flags.Count >= 2 && IsStreetBetween(fromStreet, flags[0], flags[1])) flags.RemoveAt(0);
        if (toStreet is not null && flags.Count >= 2 && IsStreetBetween(toStreet, flags[^2], flags[^1])) flags.RemoveAt(flags.Count - 1);
        if (flags.Count == 1) return PlanSameFlag(flags[0], fromStreet, toStreet, to);
        return fromStreet is not null
            ? new StreetRoutePlan(true, 1, MapGrid.Of(flags[0].Cell))
            : new StreetRoutePlan(true, 3, MapGrid.Of(flags[1].Cell));
    }

    static bool IsStreetBetween(Street s, Flag a, Flag b) =>
        (ReferenceEquals(s.Start, a) && ReferenceEquals(s.End, b)) || (ReferenceEquals(s.Start, b) && ReferenceEquals(s.End, a));

    // PlanSameFlag S 00773520
    static StreetRoutePlan PlanSameFlag(Flag flag, Street? fromStreet, Street? toStreet, MapPos to)
    {
        if (fromStreet is not null && toStreet is not null && ReferenceEquals(fromStreet, toStreet)) return new(true, 0, MapGrid.Of(to));
        if (fromStreet is not null) return new(true, 1, MapGrid.Of(flag.Cell));
        if (toStreet is not null) return new(true, 2, MapGrid.Of(to));
        return StreetRoutePlan.None;
    }

    /// <summary>
    /// <c>StreetPath::ComputeRoute</c> S 007741e0: the cells of one leg in walking order, from <paramref name="from"/> to the
    /// leg's end. Kind 0 along the shared street; 1 along the start street to the planned flag; 2 along the end street from
    /// its flag to the cell; 3 along the street from the start flag to the next flag, the walker's current street when it
    /// joins the two, else the shortest link (<see cref="Flag.FindShortestLinkToFlag"/>).
    /// </summary>
    bool ComputeLeg(int player, MapPos from, MapPos waypoint, long currentStreet, List<GridCell> cells)
    {
        cells.Clear();
        var plan = Plan(player, from, waypoint, currentStreet);
        if (!plan.Planned) return false;
        var next = MapGrid.Of(plan.Next);
        Street? street;
        switch (plan.Kind)
        {
            case 0:
            case 1:
                street = ResolveEnd(player, from).Street;
                break;
            case 2:
                street = ResolveEnd(player, waypoint).Street;
                break;
            default:
                var a = FindFlagAt(player, from);
                var b = FindFlagAt(player, next);
                if (a is null || b is null) return false;
                var current = FindStreet(new EntityId(currentStreet));
                street = current is not null && IsStreetBetween(current, a, b) ? current : a.FindShortestLinkToFlag(b);
                break;
        }
        if (street is null) return false;
        int i = IndexOn(street, from), j = IndexOn(street, next);
        if (i < 0 || j < 0) return false;
        int step = j >= i ? 1 : -1;
        for (int k = i; ; k += step)
        {
            cells.Add(MapGrid.Of(street.Path[k]));
            if (k == j) break;
        }
        return true;
    }

    static int IndexOn(Street s, MapPos cell)
    {
        for (int i = 0; i < s.Path.Count; i++)
            if (s.Path[i] == cell) return i;
        return -1;
    }

    sealed class PlayerNetwork(StreetNetSystem net, int player) : IStreetNetwork
    {
        public StreetRoutePlan Plan(GridCell from, GridCell to, long currentStreet) => net.Plan(player, MapGrid.Of(from), MapGrid.Of(to), currentStreet);

        public bool ComputeLeg(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells) =>
            net.ComputeLeg(player, MapGrid.Of(from), MapGrid.Of(waypoint), currentStreet, cells);

        public bool HasStreetBit(GridCell c) => net.Map.InMap(MapGrid.Of(c)) && net.Map.HasBits(MapGrid.Of(c), GridBits.Street);

        public bool HasOwnFlag(GridCell c) => net.FindFlagAt(player, MapGrid.Of(c)) is not null;
    }
}
