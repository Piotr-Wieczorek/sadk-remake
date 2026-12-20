using Core.Game.Net;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The base game's settler orders, <see cref="VillageNames.Orders"/>: the original's order system calls (the village's
/// <see cref="VillageSystem.FindSupplierOriginal"/>, the order choice of the node, the settler spawn and the destination link),
/// unchanged.
/// <para>
/// A mod that changes which order a supplier serves first, where a settler good comes from or where a settler of its own kind
/// goes derives from it, wraps the service before it (a constructor taking <see cref="ISettlerOrders"/>,
/// <see cref="StackedPiece{TSelf, TContract}"/>) and overrides the steps it changes, asking the base for the rest: a priority
/// asks <c>base.Select(c, preferred, node)</c> first and <c>base.Select(c, orders, node)</c> when that finds none.
/// </para>
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>OrderSystem_FindSupplierBuilding</term><description>S 00562280, complete (<see cref="FindSupplier"/>)</description></item>
/// <item><term>OrderSystem_CanBuildingSupply</term><description>S 00562440, complete (<see cref="CanSupply"/>)</description></item>
/// <item><term>OrderIterator::SelectOrderForNode</term><description>S 00569430, complete (<see cref="Select"/>)</description></item>
/// <item><term>VillageOrderBucket_SelectLeastLoadedSoldierOrder</term><description>S 00569290, complete (<see cref="Select"/>)</description></item>
/// <item><term>OrderSystem_SpawnSettlerForOrder</term><description>S 005624f0, complete (<see cref="Spawn"/>)</description></item>
/// <item><term>VillageOrder_LinkSettlerToDestination</term><description>S 00561e20, complete (<see cref="Deliver"/>)</description></item>
/// </list>
/// </summary>
[ModApi]
[SlotImplementation(VillageNames.Orders)]
public class SettlerOrderService : StackedPiece<SettlerOrderService, ISettlerOrders>, ISettlerOrders
{
    /// <summary>
    /// The base game's service (or a mod's that replaces it).
    /// </summary>
    public SettlerOrderService() { }

    /// <summary>
    /// A service over the one registered before it.
    /// </summary>
    protected SettlerOrderService(ISettlerOrders below) : base(below) { }

    /// <summary>
    /// <c>OrderSystem_FindSupplierBuilding(player, good, pos, 0, category)</c> S 00562280
    /// (<see cref="VillageSystem.FindSupplierOriginal"/>): a soldier good from the barracks and stores holding one, any other
    /// from the nearest connected depot holding it or its cost list.
    /// </summary>
    public virtual Building? FindSupplier(in OrderContext c, MapPos pos) =>
        Below is { } below ? below.FindSupplier(c, pos) : c.Village.FindSupplierOriginal(c.Player, c.Good, pos, c.Category);

    /// <summary>
    /// <c>OrderSystem_CanBuildingSupply</c> S 00562440 (<see cref="VillageSystem.CanBuildingSupplyOriginal"/>): not while the
    /// spawn cooldown runs; the output stock holds the good (a soldier good: an acceptable level of it), or can afford its cost
    /// list unless the category is a store's (<see cref="Orders.OrderCategory.Restock"/>).
    /// </summary>
    public virtual bool CanSupply(in OrderContext c, Building supplier) =>
        Below is { } below ? below.CanSupply(c, supplier) : c.Village.CanBuildingSupplyOriginal(supplier, c.Good, c.Category);

    /// <summary>
    /// The order served at the node (<see cref="ISettlerOrders.Select"/>): a promotion's category (the original's 1 and 2,
    /// <see cref="Orders.OrderCategory.PromotionZone"/>) the least loaded promotion slot (S 00569290), a store's (3,
    /// <see cref="Orders.OrderCategory.Restock"/>) the highest <c>(now − tick) − 10 × units already in the store</c>, the others
    /// the oldest order, each among the orders whose target flag is in the node's network (S 00569430).
    /// </summary>
    public virtual SettlerOrder? Select(in OrderContext c, IReadOnlyList<SettlerOrder> orders, Flag node) =>
        Below is { } below ? below.Select(c, orders, node)
            : c.Category.PromotionZone != 0 ? c.Village.SelectPromotionOrderOriginal(orders, node, c.Category)
            : c.Village.SelectOrderOriginal(orders, c.Good, node, c.Category);

    /// <summary>
    /// <c>OrderSystem_SpawnSettlerForOrder</c> S 005624f0 (<see cref="VillageSystem.SpawnSettlerForOrderOriginal"/>): a soldier
    /// from the supplier's stocked soldiers, any other settler made of its good at the supplier's entrance.
    /// </summary>
    public virtual EntityId Spawn(in OrderContext c, Building supplier, SettlerOrder order) =>
        Below is { } below ? below.Spawn(c, supplier, order) : c.Village.SpawnSettlerForOrderOriginal(supplier, order);

    /// <summary>
    /// <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20 (<see cref="VillageSystem.LinkSettlerToDestinationOriginal"/>):
    /// a store's settler walks home to it, a worker joins its workplace, a builder its site, a soldier its garrison or slot, a
    /// carrier his street, an expedition's unit its ship. A settler of a kind the base game does not know is left where he is.
    /// </summary>
    public virtual void Deliver(in OrderContext c, EntityId settler, SettlerOrder order)
    {
        if (Below is { } below) below.Deliver(c, settler, order);
        else c.Village.LinkSettlerToDestinationOriginal(settler, order);
    }
}
