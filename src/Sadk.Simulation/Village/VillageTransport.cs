using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Work;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The village's side of the transport (<see cref="ITransportVillage"/>; streets-transport.md §4 "Village"), owned by the
/// <see cref="VillageSystem"/>: the depot list, the good flags, the settler spawn of a store that sends a ware out with a
/// carrier, the carriers it sent (<c>Depot+0x74</c>), the stocks and the delivery (<c>Depot::CollectGoods</c> S 0055aca0).
/// </summary>
/// <param name="village">The village: its buildings, their stocks, good flags and settler spawn.</param>
/// <param name="settlers">The settlers the carriers are; null without a settler system.</param>
public sealed class VillageTransport(VillageSystem village, SettlerSystem? settlers) : ITransportVillage
{
    /// <summary>
    /// +0x20: the depot buildings in indexing order.
    /// </summary>
    public IReadOnlyList<Building> Depots => village.DepotBuildings;

    /// <summary>
    /// A building by id (<see cref="VillageSystem.ById"/>).
    /// </summary>
    public Building? BuildingById(EntityId id) => village.ById(id);

    /// <inheritdoc/>
    public IWorkBehaviour WorkOf(Building b) => village.WorkOf(b);

    /// <inheritdoc/>
    public bool IsGoodFlagEnabled(Building b, RegistryEntry good) => village.IsGoodFlagEnabled(b, good);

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
    public Carrier? SpawnCarrier(Building b, RegistryEntry carrierGood) => settlers?.ById(village.SpawnCarrier(b, carrierGood)) as Carrier;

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
        village.World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// One unit enters the output stock (a free package returned, a blocked package given up).
    /// </summary>
    public void AddToStock(Building b, RegistryEntry good)
    {
        b.OutputStock.AddOne(good);
        village.World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <inheritdoc/>
    public void CollectGoods(Building b, RegistryEntry good) => village.CollectGoods(b, good);

    /// <summary>
    /// <c>Depot::DetachAllSettlers</c> (first in <c>Building::dtor</c> S 0055ce70): the carriers the building sent out forget it.
    /// [decision: closed — a step of RemoveBuilding, which a mod calls]
    /// </summary>
    internal void DetachAllSettlers(Building b)
    {
        foreach (var id in b.DepotSettlers)
            if (settlers?.ById(id) is Carrier c && c.SendingBuilding == b.Id) c.SendingBuilding = EntityId.None;
        b.DepotSettlers.Clear();
    }
}
