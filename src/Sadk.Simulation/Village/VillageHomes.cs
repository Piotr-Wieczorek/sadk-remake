using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The village's side of the settlers' homes and walks (<see cref="ISettlerHomes"/>, <see cref="ISettlerBuildings"/>;
/// settlers-jobs.md §3.2..§3.4), owned by the <see cref="VillageSystem"/>: the two building searches of
/// <c>BuildingList_FindNearestReachable</c> S 00557fe0 / <c>BuildingList_FindNearestConnected</c> S 00557ef0, a home resolved,
/// the stores' acceptance and the settler entering one, a building's flag and door, and the home links of the settlers
/// (<c>Settler_LinkDestinationReference</c> S 0053bf50, <c>Settler_UnlinkHomeBuilding</c> S 0053bf80).
/// </summary>
/// <param name="village">The village: its buildings, their flags and stores.</param>
/// <param name="settlers">The settlers whose home references the links set; null without a settler system.</param>
public sealed class VillageHomes(VillageSystem village, SettlerSystem? settlers) : ISettlerHomes, ISettlerBuildings
{
    World World => village.World;

    IReadOnlyList<Building> HomeListOf(HomeList list) => list == HomeList.Casern ? village.CasernBuildings : village.DepotBuildings;

    static HomeBuilding Home(Building? b) => b is null ? HomeBuilding.None : new HomeBuilding(b.Id, b.Cell, b.EntranceFlag);

    /// <summary>
    /// <c>BuildingList_FindNearestReachable(list, player, pos, maxDist, mode, layer 1)</c> S 00557fe0 (settlers-jobs.md §3.4).
    /// Mode 0: the player's flag on the position, then <see cref="FindNearestConnected"/>. Mode 1: of the player's finished
    /// buildings of the list in order whose continent is linked with the position's for the player
    /// (<c>Navy_AreContinentsConnectedForPlayer</c> S 0052eba0, <see cref="NavySystem.AreContinentsConnectedForPlayer"/>: the
    /// same continent, or a harbour of the player on one of them with a valid sea route to a harbour on the other; without a
    /// navy system only the same continent) or whose flag's walking net reaches the position's continent, the one nearest by
    /// hex distance within the limit (−2: none), the earlier on a tie.
    /// </summary>
    public HomeBuilding FindNearest(int player, MapPos pos, HomeList list, int maxDistance, HomeSearch mode)
    {
        var buildingsOfList = HomeListOf(list);
        if (mode == HomeSearch.Connected)
        {
            if (!World.TryGetSystem<StreetNetSystem>(out var streets) || streets.FindFlagAt(player, pos) is not { } from) return HomeBuilding.None;
            return Home(FindNearestConnected(buildingsOfList, from, 1));
        }
        var map = World.System<MapSystem>();
        if (!map.InMap(pos)) return HomeBuilding.None;
        int continent = map.ContinentAt(pos);
        var navy = World.TryGetSystem<NavySystem>(out var n) ? n : null;
        Building? best = null;
        int bestDistance = 0;
        foreach (var b in buildingsOfList)
        {
            if (b.Owner != player || !b.Finished) continue;
            bool connected = map.InMap(b.Cell) && (navy?.AreContinentsConnectedForPlayer(player, continent, map.ContinentAt(b.Cell))
                                                    ?? map.ContinentAt(b.Cell) == continent)
                || village.EntranceFlagOf(b) is { } flag && World.System<StreetNetSystem>().NetContinents.Contains(continent, flag.NetContinent(1));
            if (!connected) continue;
            int distance = HexGrid.Distance(b.Cell, pos);
            if (maxDistance != -2 && distance > maxDistance) continue;
            if (best is null || distance < bestDistance) (best, bestDistance) = (b, distance);
        }
        return Home(best);
    }

    /// <summary>
    /// <c>BuildingList_FindNearestConnected(list, flag, layer)</c> S 00557ef0: of the finished buildings of the list in order whose
    /// entrance flag is in the net continent of <paramref name="from"/> for the net kind, the lowest path cost, the earlier on a
    /// tie. No owner test of its own.
    /// </summary>
    public Building? FindNearestConnected(IReadOnlyList<Building> list, Flag from, int netKind)
    {
        candidates.Clear();
        candidateFlags.Clear();
        foreach (var b in list)
        {
            if (!b.Finished || village.EntranceFlagOf(b) is not { } to || to.NetContinent(netKind) != from.NetContinent(netKind)) continue;
            candidates.Add(b);
            candidateFlags.Add(to);
        }
        // the candidates' costs in one call, with what the original's calls one by one leave (StreetNetSystem.GetFlagPathCosts)
        Span<int> costs = candidates.Count <= 256 ? stackalloc int[candidates.Count] : new int[candidates.Count];
        World.System<StreetNetSystem>().GetFlagPathCosts(from, candidateFlags, netKind, costs);
        Building? best = null;
        int bestCost = -1;
        for (int i = 0; i < candidates.Count; i++)
            if (best is null || costs[i] < bestCost) (best, bestCost) = (candidates[i], costs[i]);
        candidates.Clear();
        candidateFlags.Clear();
        return best;
    }

    // the scratch of FindNearestConnected (no search nests in it); it grows with the longest building list
    readonly List<Building> candidates = new();
    readonly List<Flag> candidateFlags = new();

    /// <summary>
    /// A settler's home reference resolved (<c>ReferenceBuilding::GetBuilding</c>).
    /// </summary>
    public HomeBuilding Resolve(EntityId building) => Home(village.ById(building));

    /// <summary>
    /// <c>SettlerSpawn::CanAcceptSettler</c> S 00564520 of the building anchored on the cell
    /// (<see cref="VillageSystem.CanAcceptSettler(Building, Sadk.Engine.Registry.RegistryEntry)"/>).
    /// </summary>
    public bool CanAcceptSettler(MapPos cell, Settler settler) => village.BuildingAt(cell) is { } b && village.CanAcceptSettler(b, settler.Profession);

    /// <summary>
    /// <c>SettlerSpawn::OnSettlerEntered</c> S 00564eb0
    /// (<see cref="VillageSystem.OnSettlerEntered(Building, Sadk.Engine.Registry.RegistryEntry)"/>).
    /// </summary>
    public void OnSettlerEntered(EntityId building, Settler settler)
    {
        if (village.ById(building) is { } b) village.OnSettlerEntered(b, settler.Profession, settler);
    }

    /// <summary>
    /// The building's own flag (<c>building +0xa0</c>).
    /// </summary>
    public EntityId FlagOfBuilding(EntityId building) => village.ById(building)?.EntranceFlag ?? EntityId.None;

    /// <summary>
    /// The building's door offset direction for its variant's tribe (<c>bp_setDoorOffsetDirection</c>), −1 without one.
    /// </summary>
    public int EntranceDirection(EntityId building)
    {
        if (village.ById(building) is not { } b || b.Tribe?.Definition is not TribeDef tribe) return -1;
        return b.Definition.Construction.DoorOffsetDirection.TryGetValue(tribe, out int dir) ? dir : -1;
    }

    /// <summary>
    /// <c>Settler_LinkDestinationReference</c> S 0053bf50: the settler's home reference (<c>+0xd8</c>), the store it walks into,
    /// set, and the settler appended to the building's home settlers (<c>ReferencesSettler::Add</c> on
    /// <c>BuildingOrderingComp+0x04</c>, <see cref="Building.HomeSettlers"/>). A previous home keeps its entry, as in the original
    /// (the reference is overwritten, not unlinked). [known] The only caller is <c>VillageOrder_LinkSettlerToDestination</c>
    /// S 00561e20, in its category-3 branch (<c>VillageOrder_GetCategory</c> S 005686a0: a target building not under construction
    /// with def+0x54, the depot flag, or def+0xf1 and a soldier good); nothing else writes settler+0xd8 but the reference's load
    /// and clear.
    /// The home link's operation: a mod's order that sends a settler into a store links it here; <see cref="UnlinkHome"/> undoes it.
    /// </summary>
    public void SetDestination(EntityId settler, EntityId building)
    {
        if (settlers?.ById(settler) is not { } s || village.ById(building) is not { } b) return;
        s.Home = building;
        b.HomeSettlers.Add(settler);
    }

    /// <summary>
    /// <c>Settler_UnlinkHomeBuilding(settler, building)</c> S 0053bf80: the settler's home reference cleared
    /// (<c>NLogicReference_ClearIds</c> on <c>+0xd8</c>) and the first entry of the settler erased from the building's home
    /// settlers (<c>AiReferences_RemoveByUniqueId</c>).
    /// [decision: closed — the unlink's body under UnlinkHome and the building's removal, which a mod calls]
    /// </summary>
    static void UnlinkHomeBuilding(Settler? settler, EntityId settlerId, Building b)
    {
        if (settler is not null) settler.Home = EntityId.None;
        b.HomeSettlers.Remove(settlerId);
    }

    /// <summary>
    /// <c>BuildingOrderingComp::Destroy</c> S 00563c10 (from <c>Building::dtor</c> S 0055ce70): while the building has home
    /// settlers, the last one is unlinked (<see cref="UnlinkHomeBuilding"/>), so every settler walking to the torn-down store
    /// loses its home reference and <c>MoveToHome</c> takes the no-home branch. An id whose settler no longer exists is
    /// erased as well, a guard for an unreachable state: [known] home links are made only by <c>Settler_LinkDestinationReference</c>
    /// S 0053bf50 ← <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20 ← <c>AssignOrderToSettler</c> S 00562580 (from
    /// <c>OrderSystem::Update</c> S 005626c0 with a freshly spawned settler, S 005624f0, or from
    /// <c>Soldier::TryCompleteOrderAtCurrentPos</c> S 0065a340 only when the home is invalid, S 00777700), so a settler never holds
    /// two home links; with <c>Settler::dtor</c> S 006568b0 and this destroy, home lists never hold dead settlers.
    /// [decision: closed — a step of the building's removal (RemoveBuilding, open)]
    /// </summary>
    internal void ReleaseHomeSettlers(Building b)
    {
        while (b.HomeSettlers.Count > 0)
        {
            var id = b.HomeSettlers[^1];
            UnlinkHomeBuilding(settlers?.ById(id), id, b);
        }
    }

    /// <summary>
    /// The home half of <c>NSettlers::Settler::dtor</c> S 006568b0 (after the carried package's discard): a valid home reference
    /// is unlinked from its building (<see cref="UnlinkHomeBuilding"/>). A building that no longer exists leaves only the
    /// reference to clear, a guard for an unreachable state: [known] <c>BuildingOrderingComp::Destroy</c> S 00563c10 unlinks every
    /// listed settler (<c>Settler_UnlinkHomeBuilding</c> S 0053bf80 clears +0xd8), so no home reference outlives its building.
    /// </summary>
    public void UnlinkHome(Settler settler)
    {
        if (!settler.Home.IsValid) return;
        if (village.ById(settler.Home) is { } b) UnlinkHomeBuilding(settler, settler.Id, b);
        else settler.Home = EntityId.None;
    }
}
