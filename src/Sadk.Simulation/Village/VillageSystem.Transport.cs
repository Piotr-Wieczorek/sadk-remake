using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

// The village's side of the transport (ITransportVillage; streets-transport.md §4 "Village"): the depot list, the good flags,
// the settler spawn of a store that sends a ware out with a carrier, the carriers it sent (Depot+0x74), the stocks and the
// delivery (Depot::CollectGoods S 0055aca0).
public sealed partial class VillageSystem : ITransportVillage
{
    TransportSystem? TransportSys => World.TryGetSystem<TransportSystem>(out var t) ? t : null;

    /// <summary>
    /// +0x20: the depot buildings in indexing order.
    /// </summary>
    public IReadOnlyList<Building> Depots => depotBuildings;

    /// <summary>
    /// A building by id (<see cref="ById"/>).
    /// </summary>
    public Building? BuildingById(EntityId id) => ById(id);

    /// <summary>
    /// <c>SettlerSpawn+0x08</c>.
    /// </summary>
    public int SpawnCooldown(Building b) => b.SpawnCooldown;

    /// <summary>
    /// <c>SettlerSpawn::IsReadyToSpawn</c> S 00564580: the cooldown is 0 and fewer than 2 carriers the building sent out with a
    /// ware still exist (<c>Depot+0x74</c>).
    /// </summary>
    public bool IsReadyToSpawn(Building b) => b.SpawnCooldown == 0 && b.DepotSettlers.Count < 2;

    /// <summary>
    /// <c>SettlerSpawn::SpawnCarrier</c> S 005644f0: <c>ConsumeSettlerGood</c> S 00564360, then the carrier at the entrance.
    /// </summary>
    Carrier? ITransportVillage.SpawnCarrier(Building b, RegistryEntry carrierGood) => SettlerSys?.ById(SpawnCarrier(b, carrierGood)) as Carrier;

    /// <summary>
    /// <c>VillageLink_LinkSettlerToDepot</c> S 0053d2b0.
    /// </summary>
    public void LinkSettlerToDepot(Building b, EntityId carrier) => b.DepotSettlers.Add(carrier);

    /// <summary>
    /// <c>VillageLink_UnlinkSettlerFromDepot</c> S 0053d2d0.
    /// </summary>
    public void UnlinkSettlerFromDepot(Building b, EntityId carrier) => b.DepotSettlers.Remove(carrier);

    /// <summary>
    /// One unit leaves the output stock (a ware a store sends out).
    /// </summary>
    public void TakeFromStock(Building b, RegistryEntry good)
    {
        b.OutputStock.RemoveOne(good);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// One unit enters the output stock (a free package returned, a blocked package given up).
    /// </summary>
    public void AddToStock(Building b, RegistryEntry good)
    {
        b.OutputStock.AddOne(good);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Depot::DetachAllSettlers</c> (first in <c>Building::dtor</c> S 0055ce70): the carriers the building sent out forget it.
    /// </summary>
    void DetachAllSettlers(Building b)
    {
        foreach (var id in b.DepotSettlers)
            if (SettlerSys?.ById(id) is Carrier c && c.SendingBuilding == b.Id) c.SendingBuilding = EntityId.None;
        b.DepotSettlers.Clear();
    }
}
