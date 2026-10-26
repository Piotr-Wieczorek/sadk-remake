using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

// The village's side of the settlers' homes and walks (SettlerServices.cs; settlers-jobs.md §3.2..§3.4): the two building
// searches of BuildingList_FindNearestReachable S 00557fe0 / BuildingList_FindNearestConnected S 00557ef0, a home resolved,
// the stores' acceptance and the settler entering one, a building's flag and door.
public sealed partial class VillageSystem : ISettlerHomes, ISettlerBuildings
{
    IReadOnlyList<Building> HomeListOf(HomeList list) => list == HomeList.Casern ? casernBuildings : depotBuildings;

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
                || EntranceFlagOf(b) is { } flag && World.System<StreetNetSystem>().NetContinents.Contains(continent, flag.NetContinent(1));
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
        Building? best = null;
        int bestCost = -1;
        foreach (var b in list)
        {
            if (!b.Finished || EntranceFlagOf(b) is not { } to || to.NetContinent(netKind) != from.NetContinent(netKind)) continue;
            int cost = FlagPathCost(from, to, netKind);
            if (best is null || cost < bestCost) (best, bestCost) = (b, cost);
        }
        return best;
    }

    /// <summary>
    /// A settler's home reference resolved (<c>ReferenceBuilding::GetBuilding</c>).
    /// </summary>
    public HomeBuilding Resolve(EntityId building) => Home(ById(building));

    /// <summary>
    /// <c>SettlerSpawn::CanAcceptSettler</c> S 00564520 of the building anchored on the cell (<see cref="CanAcceptSettler(Building, RegistryEntry)"/>).
    /// </summary>
    public bool CanAcceptSettler(MapPos cell, Settler settler) => BuildingAt(cell) is { } b && CanAcceptSettler(b, settler.Profession);

    /// <summary>
    /// <c>SettlerSpawn::OnSettlerEntered</c> S 00564eb0 (<see cref="OnSettlerEntered(Building, RegistryEntry)"/>).
    /// </summary>
    public void OnSettlerEntered(EntityId building, Settler settler)
    {
        if (ById(building) is { } b) OnSettlerEntered(b, settler.Profession, settler);
    }

    /// <summary>
    /// The building's own flag (<c>building +0xa0</c>).
    /// </summary>
    public EntityId FlagOfBuilding(EntityId building) => ById(building)?.EntranceFlag ?? EntityId.None;

    /// <summary>
    /// The building's door offset direction for its variant's tribe (<c>bp_setDoorOffsetDirection</c>), −1 without one.
    /// </summary>
    public int EntranceDirection(EntityId building)
    {
        if (ById(building) is not { } b || b.Tribe?.Definition is not TribeDef tribe) return -1;
        return b.Definition.Construction.DoorOffsetDirection.TryGetValue(tribe, out int dir) ? dir : -1;
    }
}
