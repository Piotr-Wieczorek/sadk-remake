using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// What the transport asks of the village (streets-transport.md §4 "Village"): the depot list, a building's stock, good flags
/// and settler spawn, the carrier a building sends out with a ware, and the delivery into a building. The first system in
/// tick order that implements it serves it: core.game's <see cref="VillageSystem"/>.
/// </summary>
public interface ITransportVillage
{
    /// <summary>
    /// <c>NVillage::System+0x20</c>: the buildings whose type has <c>depot</c>, in the order they were indexed
    /// (<c>IndexBuilding</c> S 00559940): the list of every supplier, storehouse and home search.
    /// </summary>
    IReadOnlyList<Building> Depots { get; }

    /// <summary>
    /// A building by id, null when it is gone.
    /// </summary>
    Building? BuildingById(EntityId id);

    /// <summary>
    /// The depot's good flag for the good is enabled (<c>GoodFlags::IsEnabled</c>, after the second-carrier redirect).
    /// </summary>
    bool IsGoodFlagEnabled(Building b, RegistryEntry good);

    /// <summary>
    /// <c>SettlerSpawn+0x08</c> <c>spawnCooldown</c>.
    /// </summary>
    int SpawnCooldown(Building b);

    /// <summary>
    /// <c>SettlerSpawn::IsReadyToSpawn</c> S 00564580: the cooldown is 0 and fewer than 2 carriers the building sent out with a
    /// ware still exist (<c>Depot+0x74</c> <c>settlerRefs</c>).
    /// </summary>
    bool IsReadyToSpawn(Building b);

    /// <summary>
    /// <c>SettlerSpawn::SpawnCarrier</c> S 005644f0 with the carrier good: <c>ConsumeSettlerGood</c> S 00564360 (cooldown 10,
    /// one unit of the good from the output stock, made from its cost list first when there is none), then the carrier made at
    /// the building; null when no settler could be made.
    /// </summary>
    Carrier? SpawnCarrier(Building b, RegistryEntry carrierGood);

    /// <summary>
    /// <c>VillageLink_LinkSettlerToDepot</c> S 0053d2b0: the carrier into the depot's <c>settlerRefs</c>.
    /// </summary>
    void LinkSettlerToDepot(Building b, EntityId carrier);

    /// <summary>
    /// <c>VillageLink_UnlinkSettlerFromDepot</c> S 0053d2d0.
    /// </summary>
    void UnlinkSettlerFromDepot(Building b, EntityId carrier);

    /// <summary>
    /// One unit of the good leaves the building's output stock (<c>Depot+0x28</c>).
    /// </summary>
    void TakeFromStock(Building b, RegistryEntry good);

    /// <summary>
    /// One unit of the good enters the building's output stock (<c>Stock::AddOne</c> on <c>Depot+0x28</c>): a free package
    /// returned, a blocked package given up.
    /// </summary>
    void AddToStock(Building b, RegistryEntry good);

    /// <summary>
    /// <c>NVillage::Depot::CollectGoods(package)</c> S 0055aca0: a delivered unit taken in (a site's stock, a workshop's input,
    /// a store's stock) and the building's request for it removed (<see cref="TransportSystem.CancelRequest"/>).
    /// </summary>
    void CollectGoods(Building b, RegistryEntry good);

    /// <summary>
    /// A package is on its way for a request (<c>TransportLink_LinkPackageToOrder</c> S 0053c8c0 links it into the
    /// building's <c>NeedGoods</c> element): the village marks its request (<see cref="NeedGood.Request"/>) as served.
    /// </summary>
    void RequestServed(NeedGood need) { }
}
