using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The village's part of an expedition (navy.md §3.10): the soldier order linked to a ship, its supply status at the harbour flag,
// and the expedition building of a colony.
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>OrderSystem::CreateOrder(good)</c> S 00562940 with <c>OrderLink_LinkShip</c> S 0053cd20 (<c>Expedition::GatherCargo</c>):
    /// a new order (its id drawn by <c>Order::ctor</c>) appended to the order vector, its ship reference set, added to the
    /// expedition's order container and indexed for the ship's owner (category 6, the target flag the ship's harbour flag).
    /// </summary>
    public SettlerOrder CreateShipOrder(Ship ship, RegistryEntry good)
    {
        var o = new SettlerOrder(World.Ids.NewId(), good, World.Tick) { Ship = ship.Id };
        orders.Add(o);
        ship.ExpeditionOrders.Add(o);
        IndexOrder(o, ship.Owner);
        return o;
    }

    /// <summary>
    /// <c>OrderSystem::GetSupplyStatus(player, good, pos)</c> S 00562820 at a position (the expedition's harbour flag): 0 a supplier
    /// of the good is reachable; 2 none, but a barracks (a soldier good) or a depot of the player shares the position flag's walking
    /// net; 1 nothing. [inferred: the building form above reads the same lists from the building's flag]
    /// </summary>
    internal int GetSupplyStatus(int player, RegistryEntry good, Flag at)
    {
        var supplier = IsSoldierGood(good) ? FindSoldierSupplier(player, good, at.Cell, 0) : FindSupplierBuilding(player, good, at.Cell, 0);
        if (supplier is not null) return 0;
        foreach (var other in IsSoldierGood(good) ? casernBuildings : depotBuildings)
            if (other.Owner == player && EntranceFlagOf(other) is { } of && of.NetContinent(1) == at.NetContinent(1)) return 2;
        return 1;
    }

    /// <summary>
    /// <c>NVillage::System::PlaceExpeditionBuilding(player, cell)</c> S 0055a820 (navy.md §3.10), in this order: a territory source of
    /// radius 4 at the cell (<c>MapModifier::AddTerritorySource</c>, no notice), so that the building can stand on land that was
    /// nobody's; the tribe's expedition building placed (<see cref="PlaceBuilding"/>); its construction completed
    /// (<c>Construction::Complete</c>); its territory updater activated (<c>TerritoryUpdater::Activate</c> S 00565350: its own source
    /// and its sight). Null when the tribe has no expedition building (the original's lookup is fatal then).
    /// </summary>
    internal Building? PlaceExpeditionBuilding(int player, MapPos cell, RegistryEntry type)
    {
        var map = World.System<MapSystem>();
        map.AddTerritorySource(cell, 4, player, false);
        var b = PlaceBuilding(World.System<PlayerTable>()[player], type, cell);
        CompleteConstruction(b);
        ActivateTerritory(b, map);
        return b;
    }
}
