using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// What the village asks of the systems that are built beside it (village-buildings.md §5.3). Each side is an interface; the
// village uses the first system in tick order that implements it (as the world finds its INewPlayerHandlers). Without one
// the village behaves as the original does in a world without that subsystem: no flag is
// connected to another, no package is made, no resource is found, every sacrifice factor is neutral. The settlers are
// core.game's SettlerSystem, called directly (VillageSystem.Settlers.cs).

/// <summary>
/// The street net's side of the village (streets-transport.md §3.3, §3.5): the path cost between two flags and the removal of
/// a building's entrance flag.
/// </summary>
public interface IVillageNet
{
    /// <summary>
    /// <c>NNet::System::GetFlagPathCost(from, to, kind)</c> S 00667f30 (kind 0 goods, 1 walking); −2 when not connected.
    /// </summary>
    int FlagPathCost(Flag from, Flag to, int netKind);

    /// <summary>
    /// The test of <c>RemoveBuilding</c> S 00559db0 on the flag at the anchor stepped in direction 1:
    /// <c>Flag::CanBeRemoved</c> S 0066a350 (remove block reason 0), all package stacks empty and no street link.
    /// </summary>
    bool CanRemoveEntranceFlag(Flag flag);

    /// <summary>
    /// <c>NNet::System::RemoveFlag(flag, 0)</c> S 00665c10.
    /// </summary>
    void RemoveFlag(Flag flag);

    /// <summary>
    /// A carrier ordered for a street arrived (<c>VillageOrder_LinkSettlerToDestination</c> S 00561e20):
    /// <c>StreetLink_LinkCarrierSlot98</c> when the street's slot +0x78 is taken, else <c>StreetLink_LinkCarrierSlot78</c>.
    /// </summary>
    void LinkCarrierToStreet(EntityId street, EntityId carrier);
}

/// <summary>
/// The transport's side of the village (streets-transport.md §3.11; village-buildings.md §3.5, §3.19): packages on a flag and
/// the needs behind a building's ware requests.
/// </summary>
public interface IVillageTransport
{
    /// <summary>
    /// <c>FlagPackageStacks::IsFullForGood</c> S 0066b6f0.
    /// </summary>
    bool IsFlagFullForGood(Flag flag, RegistryEntry good);

    /// <summary>
    /// One unit as a new package on the flag (<c>CreatePackageAt</c> S 0064cd90 for a paused site; the create, attach, route
    /// and free-package steps of <c>SpillGoodsOntoFlag</c> S 0064d9d0 for a removal).
    /// </summary>
    void PutPackageOnFlag(Flag flag, RegistryEntry good);

    /// <summary>
    /// A ware request was filed (<c>NeedGoods::AddRequest</c> S 0064eb80 → <c>NeedSystem::CreateNeed</c> S 00652420): the
    /// transport makes its need.
    /// </summary>
    void RequestAdded(Building building, WareRequest request);

    /// <summary>
    /// A ware request went (cancelled, cleared, served): the transport removes its need and, for a request with a package on
    /// its way, releases the package to the free packages (<c>NeedGoods::CancelRequest</c> S 0064e3a0).
    /// </summary>
    void RequestRemoved(Building building, WareRequest request);
}

/// <summary>
/// The resources' side of the village (map-resources.md §3.9; village-buildings.md §3.8, §3.9).
/// </summary>
public interface IVillageResources
{
    /// <summary>
    /// <c>Resources_FindNearestFreeDeposit(anchor, good, radius)</c> S 00540870; none when there is none.
    /// </summary>
    EntityId FindNearestFreeDeposit(MapPos anchor, RegistryEntry miningGood, int radius);

    /// <summary>
    /// <c>Resources_FindNearestHuntableAnimal</c> S 005407a0 for the owner; none when there is none.
    /// </summary>
    EntityId FindNearestHuntableAnimal(int player, RegistryEntry? tribe, MapPos anchor, int radius);

    /// <summary>
    /// The mine resource search (S 00540660 → S 0053f940): the first cell of the flood fill within the radius whose map
    /// resource type is the mining good's; <see cref="MapPos.None"/> when there is none.
    /// </summary>
    MapPos FindResourceCell(MapPos anchor, RegistryEntry miningGood, int radius);

    /// <summary>
    /// <c>VillageLink_LinkDeposit</c> / its unlink: the deposit's owner reference.
    /// </summary>
    void SetDepositOwner(EntityId deposit, EntityId building);

    /// <summary>
    /// <c>VillageLink_LinkHuntedAnimal</c> / <c>VillageLink_UnlinkHuntedAnimal</c>: the animal's hunter reservation.
    /// </summary>
    void SetAnimalHunter(EntityId animal, EntityId building);

    /// <summary>
    /// <c>AnimalAreas::GetCountAt</c> for the 16 × 16-cell block of the anchor, animals counted by their home cell
    /// (S 00582430, S 005424c0).
    /// </summary>
    int AnimalsInBlock(MapPos anchor);
}

/// <summary>
/// The sacrifices' side of the village (properties-data.md §3.9; village-buildings.md §3.7, §3.8, §3.14): the owner's
/// sacrifice modifiers (<c>SacrificeModifiers</c> S 006634f0).
/// </summary>
public interface IVillageSacrifices
{
    /// <summary>
    /// <c>effective[4]</c> (<c>Effect_ProductionSpeed</c>, S 00663390): the factor of a production cycle of modes 6 and 10;
    /// 1.0 by default.
    /// </summary>
    float ProductionSpeedFactor(int player);

    /// <summary>
    /// <c>flags[12]</c> (<c>Effect_CornDoubleProduction</c>, S 00663450): 0 by default.
    /// </summary>
    int CornDoublingFlag(int player);

    /// <summary>
    /// <c>flags[7]</c> (<c>Effect_MinerNeedNoFood</c>, S 00663430): 0 by default.
    /// </summary>
    int MinerNeedNoFoodFlag(int player);

    /// <summary>
    /// <c>flags[14]</c> (<c>Effect_ExpandTerritory</c>, S 006634d0): added to a territory range; 0 by default.
    /// </summary>
    int TerritoryBonus(int player);
}
