using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village.Orders;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's part of an expedition (navy.md §3.10; the navy's Expeditions calls it): the soldier order linked to a ship, the
/// supply status at a position (also the military's), and the expedition building of a colony.
/// </para>
/// </remarks>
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
        Announce(o);
        return o;
    }

    /// <summary>
    /// <c>OrderSystem::GetSupplyStatus(player, good, pos)</c> S 00562820 at a position (the expedition's harbour flag cell,
    /// <c>Expedition::GatherCargo</c> S 005b8470; the military's door cell, <c>Military::Update</c> S 005609b0): 0 a supplier of the
    /// good is reachable (<c>OrderSystem_FindSupplierBuilding</c> S 00562280, soldier goods through the barracks); otherwise 2 when
    /// <c>FindNearestReachable_ListDef54_AnyDist</c> S 005586d0 finds a building, 1 when not. [known] S 00562820 -> S 005586d0 ->
    /// S 00557fe0 mode 0 -> S 00557ef0: always the depot list (def+0x54), for soldier goods too; the player's own flag on the
    /// position (none: 1), then any finished depot (both remaining construction values &lt;= 0) whose flag is in that flag's
    /// layer-1 net component; no owner test beyond that.
    /// </summary>
    public int GetSupplyStatus(int player, RegistryEntry good, MapPos pos)
    {
        var common = CategoryTable[0];              // the original asks with category 0 (OrderCategoryNames.Common)
        var supplier = IsSoldierGood(good) ? FindSoldierSupplier(player, good, pos, common) : FindSupplierBuilding(player, good, pos, common);
        if (supplier is not null) return 0;
        return Homes.FindNearest(player, pos, HomeList.Depot, -2, HomeSearch.Connected).Id.IsValid ? 2 : 1;
    }

    /// <summary>
    /// <c>NVillage::System::PlaceExpeditionBuilding(player, cell)</c> S 0055a820 (navy.md §3.10), in this order: a territory source of
    /// radius 4 at the cell (<c>MapModifier::AddTerritorySource</c>, no notice), so that the building can stand on land that was
    /// nobody's; the tribe's expedition building placed (<see cref="PlaceBuilding"/>); its construction completed
    /// (<c>Construction::Complete</c>); its territory updater activated (<c>TerritoryUpdater::Activate</c> S 00565350: its own source
    /// and its sight). Null when the tribe has no expedition building (the original's lookup is fatal then).
    /// </summary>
    public Building? PlaceExpeditionBuilding(int player, MapPos cell, RegistryEntry type)
    {
        var map = World.System<MapSystem>();
        map.AddTerritorySource(cell, 4, player, false);
        var b = PlaceBuilding(World.System<PlayerTable>()[player], type, cell);
        CompleteConstruction(b);
        ActivateTerritory(b, map);
        return b;
    }
}
