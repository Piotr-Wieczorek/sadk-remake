using Sadk.Engine;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The two building lists a settler may go home to (<c>NVillage::System</c>, village-buildings.md §2.2): the depots
/// (<c>depotBuildings</c>, <c>+0x20</c>, types with <c>bp_setDepot</c>) for every settler but soldiers, the barracks
/// (<c>casernBuildings</c>, <c>+0x74</c>, types with <c>bp_setCasern</c>) for soldiers (S 005586d0, S 00558700).
/// </summary>
/// <remarks>
/// <para>
/// What the settlers need from the village, the street net and the transport. Those systems are built by other parts of
/// core.game; each implements the interface of its side, a named service (<see cref="ServiceAttribute"/>), and the settler
/// system asks the world for each once (<see cref="World.Service{T}"/>, SettlerSystem.Start): a mod's system that implements a
/// side replaces core.game's or wraps it (<see cref="World.ServiceBelow{T}(T)"/>). With none, the
/// settlers behave as in a world without buildings, flags, streets and packages: every lookup finds nothing, so a settler
/// without a job goes home, finds no home, strays and dies (settlers-jobs.md §3.4).
/// </para>
/// </remarks>
[ModApi]
public enum HomeList
{
    Depot = 0,
    Casern = 1,
}

/// <summary>
/// The two modes of <c>BuildingList_FindNearestReachable</c> S 00557fe0 (settlers-jobs.md §3.4).
/// </summary>
[ModApi]
public enum HomeSearch
{
    /// <summary>
    /// Mode 0: needs a flag of the player on the position; the qualifying building with the smallest walking-net path cost
    /// from that flag (<c>BuildingList_FindNearestConnected</c> S 00557ef0); the distance limit is not used.
    /// </summary>
    Connected = 0,

    /// <summary>
    /// Mode 1: the player's qualifying building with the smallest hex distance to the position, within the limit unless the
    /// limit is −2; continents connected for the player.
    /// </summary>
    ByDistance = 1,
}

/// <summary>
/// A building a settler may go home to, as the settler code reads it: its id, its anchor (<c>building +0x20</c>) and its
/// flag (<c>building +0xa0</c>, none when invalid).
/// </summary>
[ModApi]
public readonly record struct HomeBuilding(EntityId Id, MapPos Anchor, EntityId Flag)
{
    public static HomeBuilding None => new(EntityId.None, MapPos.None, EntityId.None);

    public bool Found => Id.IsValid;
}

/// <summary>
/// The village's side of going home (settlers-jobs.md §3.2, §3.3, §3.4), implemented by the system that holds the
/// buildings.
/// </summary>
[ModApi]
[Service("settlers.homes")]
public interface ISettlerHomes
{
    /// <summary>
    /// <c>BuildingList_FindNearestReachable(list, player, pos, maxDist, mode, layer 1)</c> S 00557fe0: the nearest qualifying
    /// building of the list (both remaining-work floats <c>&lt;= 0</c>), first in list order on a tie; <see cref="HomeBuilding.None"/>
    /// when there is none. <paramref name="maxDistance"/> −2 means no limit (mode 1 only).
    /// </summary>
    HomeBuilding FindNearest(int player, MapPos pos, HomeList list, int maxDistance, HomeSearch mode);

    /// <summary>
    /// A settler's home reference resolved (<c>ReferenceBuilding::GetBuilding</c>); none when the building is gone.
    /// </summary>
    HomeBuilding Resolve(EntityId building);

    /// <summary>
    /// <c>SettlerSpawn::CanAcceptSettler</c> S 00564520 of the building on the cell (barracks accept soldiers; a barracks that
    /// is not also depot and territory building accepts nothing else; a building with <c>spawn</c> accepts any non-soldier);
    /// false when no building stands there.
    /// </summary>
    bool CanAcceptSettler(MapPos cell, Settler settler);

    /// <summary>
    /// <c>SettlerSpawn::OnSettlerEntered</c> S 00564eb0: a settler in state 2 is erased and returns its value (its cost list,
    /// or a soldier as its own good with its hit points) to the building.
    /// </summary>
    void OnSettlerEntered(EntityId building, Settler settler);

    /// <summary>
    /// The home half of <c>NSettlers::Settler::dtor</c> S 006568b0: a valid home reference (<c>+0xd8</c>) unlinked from its
    /// building (<c>Settler_UnlinkHomeBuilding</c> S 0053bf80: the reference cleared, the settler erased from the building's
    /// home settlers).
    /// </summary>
    void UnlinkHome(Settler settler);
}

/// <summary>
/// The village's side of walking: what the free path search and the enter and leave movies ask about buildings.
/// </summary>
[ModApi(Since = "0.4")]
[Service("settlers.buildings")]
public interface ISettlerBuildings
{
    /// <summary>
    /// The flag a building names as its own (<c>building +0xb0/+0xb4</c>), none when invalid: the building-to-own-flag step of
    /// <c>FreePath::FindPath</c> S 00775170.
    /// </summary>
    EntityId FlagOfBuilding(EntityId building);

    /// <summary>
    /// The building's door offset direction for its owner's tribe (<c>bp_setDoorOffsetDirection</c>), −1 when its type has
    /// none (<c>EnterBuilding::Update</c> S 00778c20).
    /// </summary>
    int EntranceDirection(EntityId building);
}

/// <summary>
/// The street net's side of walking (settlers-jobs.md §3.8.5, §3.8.6): flags by cell, the nearest linked flag, and the
/// street-route provider of each player that <c>StartStreetMoveTo</c> and <c>AdvanceStreetRoute</c> plan against.
/// </summary>
[ModApi(Since = "0.4")]
[Service("settlers.streets")]
public interface ISettlerStreets
{
    /// <summary>
    /// <c>NNet::System::FindFlagAt(player, cell)</c>: the player's flag on the cell, none otherwise.
    /// </summary>
    EntityId OwnFlagAt(int player, MapPos cell);

    /// <summary>
    /// <c>NNet::System::FindNearestFlagWithLink(player, pos, flag +0x50, 1)</c> S 00663f50: the cell of the nearest flag of the
    /// walking net of <paramref name="flag"/> on the land mass of <paramref name="pos"/>, <see cref="MapPos.None"/> when none.
    /// </summary>
    MapPos FindNearestFlagWithLink(int player, MapPos pos, EntityId flag);

    /// <summary>
    /// The street net as a street walk of the player's settlers sees it (<c>StreetRoutePlan::Plan</c> S 007735b0,
    /// <c>StreetPath::ComputeRoute</c> S 007741e0, the street bit and the player's flags); null = the player has none.
    /// </summary>
    IStreetNetwork? StreetsOf(int player);

    /// <summary>
    /// The flag queue and ship side of a street walk (<c>BeginWaitAtFlag</c>, the wait states, <c>WaitForShip</c>); null =
    /// nobody queues.
    /// </summary>
    IFlagQueue? FlagQueue { get; }
}

/// <summary>
/// The transport's side of the settler base.
/// </summary>
[ModApi(Since = "0.4")]
[Service("settlers.transport")]
public interface ISettlerTransport
{
    /// <summary>
    /// <c>Transport_DiscardHeldPackage</c> (<c>LeaveMap::Start</c> S 00776d00, the base destructor S 006568b0): the package
    /// in the settler's hands is discarded; the transport clears it with <see cref="Settler.SetPackage"/>.
    /// </summary>
    void DiscardPackage(Settler settler);
}

/// <summary>
/// The navy's side of a builder (<c>NSettlers::Constructor</c>): the link to the ship it builds.
/// </summary>
[ModApi(Since = "0.4")]
[Service("settlers.ships")]
public interface ISettlerShips
{
    /// <summary>
    /// <c>NavyLink_UnlinkShipConstructor(ship, constructor)</c> S 0053c360, for a builder whose ship reference
    /// (<c>+0x120</c>) is valid (<c>Constructor::Update</c> S 0065ea20 without a site, <c>Constructor::dtor</c> S 0065e600): the
    /// ship construction's constructor reference and the builder's ship reference cleared.
    /// </summary>
    void UnlinkShipConstructor(Constructor builder);
}

/// <summary>
/// The village's side of a settler's end: the class destructors unlink a worker from its workplace
/// (<c>VillageLink_UnlinkWorker</c> S 0053c440, so the building orders a new one) and a builder from its site.
/// </summary>
[ModApi(Since = "0.4")]
[Service("settlers.workplaces")]
public interface ISettlerWorkplaces
{
    /// <summary>
    /// The settler is destroyed (<c>System::RemoveSettler</c>, the erase of <c>UpdateSettlerVector</c>): its links to
    /// buildings go.
    /// </summary>
    void SettlerDestroyed(Settler settler);
}
