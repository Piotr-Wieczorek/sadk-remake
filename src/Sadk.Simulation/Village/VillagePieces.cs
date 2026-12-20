using Core.Game.Net;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The names of the village's named pieces (docs/remake/mods.md §14.4): the production cycle and the settler orders, each a
/// base class of the original's code that a mod derives from and registers under the same name (SDK guide, "Production and
/// orders").
/// </summary>
[ModApi]
public static class VillageNames
{
    /// <summary>
    /// The registry of <see cref="IProductionCycle"/> (<see cref="SlotRegistries.ProductionCycle"/>), whose pieces a building
    /// type names (<see cref="ProductionSection.Cycle"/>).
    /// </summary>
    public const string ProductionRegistry = SlotRegistries.ProductionCycle;

    /// <summary>
    /// The production cycle of a building whose worker produces (<see cref="ProductionCycle"/>): the cycle of every type that
    /// names none and trains no soldiers.
    /// </summary>
    public const string Production = "village.production";

    /// <summary>
    /// The production cycle of a building that trains soldiers (<see cref="TrainingCycle"/>, the barracks and the castle): the
    /// cycle of every type that names none and is a <see cref="MilitarySection.Casern"/>.
    /// </summary>
    public const string Training = "village.training";

    /// <summary>
    /// The registry of <see cref="ISettlerOrders"/>.
    /// </summary>
    public const string OrdersRegistry = "settlerOrders";

    /// <summary>
    /// How the village serves its settler orders (<see cref="SettlerOrderService"/>).
    /// </summary>
    public const string Orders = "village.orders";
}

/// <summary>
/// The production cycle of a finished building (<c>NVillage::Production</c>, village-buildings.md §3.7, §3.8): whether the
/// worker can start a cycle, what the start takes, how long it runs, what its end delivers, and the input requests around it.
/// A building type names its cycle (<see cref="ProductionSection.Cycle"/>, a piece of this registry); one that names none runs
/// <see cref="VillageNames.Production"/> (<see cref="ProductionCycle"/>), or <see cref="VillageNames.Training"/>
/// (<see cref="TrainingCycle"/>, the soldier training) when it trains soldiers. The village resolves each type's cycle once per
/// world (<see cref="VillageSystem.CycleOf(BuildingDef)"/>) and asks it every production call of the building.
/// </summary>
[ModApi]
[Slot(VillageNames.ProductionRegistry, Pieces = true)]
public interface IProductionCycle
{
    /// <summary>
    /// <c>Production::CanStartProduction</c> S 00565bd0: the worker may start a cycle now.
    /// </summary>
    bool CanStart(in ProductionContext c);

    /// <summary>
    /// <c>Production::StartProductionCycle</c> S 005657c0: the cycle runs, its inputs leave the input stock.
    /// </summary>
    void Start(in ProductionContext c);

    /// <summary>
    /// <c>Production::GetProductionDuration</c> S 00565ed0: the cycle's length in ticks.
    /// </summary>
    float Duration(in ProductionContext c);

    /// <summary>
    /// <c>Production::OnProductionFinished</c> S 00565f80: the cycle ends; returns what it delivered into the output stock.
    /// </summary>
    IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(in ProductionContext c);

    /// <summary>
    /// <c>Production::RequestAllInputs</c> S 00565a70: the inputs requested up to the stock limit (the first occupancy, the
    /// switch turned on).
    /// </summary>
    void RequestInputs(in ProductionContext c);

    /// <summary>
    /// <c>Production::RebalanceInputRequests</c> S 00565f00: the inputs' requests fitted to the hit-point-scaled stock limit (a
    /// change of the hit points).
    /// </summary>
    void RebalanceInputs(in ProductionContext c);
}

/// <summary>
/// The building whose cycle is asked about and the recipe the cycle works with: the type's (<see cref="Kernels.ProductionRules.RecipeOf"/>,
/// its product's costs or its own <c>Recipe</c>) when the village asks. A piece asks the one below it with another recipe
/// (<c>base.CanStart(c with { Recipe = other })</c>) to run the base game's rules over an alternative input.
/// </summary>
[ModApi]
public readonly record struct ProductionContext(VillageSystem Village, Building Building, IReadOnlyList<GoodAmount> Recipe)
{
    /// <summary>
    /// The building's type.
    /// </summary>
    public BuildingDef Type => Building.Definition;

    /// <summary>
    /// The world of the match.
    /// </summary>
    public World World => Village.World;
}

/// <summary>
/// Registers a production cycle (<see cref="IProductionCycle"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class ProductionCycleAttribute(string name) : NamedAttribute(name);

/// <summary>
/// How the village serves its settler orders (<c>NVillage::OrderSystem</c>, village-buildings.md §2.6, §3.12), registered as
/// <see cref="VillageNames.Orders"/> (<see cref="SettlerOrdersAttribute"/>): which building supplies a settler good, whether
/// it can now, which of the waiting orders it serves first, how the settler is made and where he goes. The order system's
/// loop around them (players, categories, goods, networks, the spawn cooldown) is the village's (<c>OrderSystem::Update</c>
/// S 005626c0).
/// </summary>
[ModApi]
[Slot(VillageNames.OrdersRegistry, Pieces = true)]
public interface ISettlerOrders
{
    /// <summary>
    /// <c>OrderSystem_FindSupplierBuilding</c> S 00562280: the building that supplies the good to a position, null for none.
    /// The village, the military and the expeditions ask it.
    /// </summary>
    Building? FindSupplier(in OrderContext c, MapPos pos);

    /// <summary>
    /// <c>OrderSystem_CanBuildingSupply</c> S 00562440: the supplier can release a settler of the good now.
    /// </summary>
    bool CanSupply(in OrderContext c, Building supplier);

    /// <summary>
    /// <c>OrderIterator::SelectOrderForNode</c> S 00569430 (categories 0, 3, 4, 5, 6) and
    /// <c>VillageOrderBucket_SelectLeastLoadedSoldierOrder</c> S 00569290 (categories 1 and 2): which of
    /// <paramref name="orders"/> (the open orders of the good, in creation order) the supplier serves at the network of
    /// <paramref name="node"/>; null for none there. The promotion choice keeps a load weight per slot, so it changes state
    /// each time it is asked.
    /// </summary>
    SettlerOrder? Select(in OrderContext c, IReadOnlyList<SettlerOrder> orders, Flag node);

    /// <summary>
    /// <c>OrderSystem_SpawnSettlerForOrder</c> S 005624f0: the settler made at the supplier for the order (its good taken from
    /// the supplier's stock); none when it could not be made.
    /// </summary>
    EntityId Spawn(in OrderContext c, Building supplier, SettlerOrder order);

    /// <summary>
    /// <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20: the settler linked to the order's destination (a store, a
    /// workplace, a construction site, a garrison, a street, a ship).
    /// </summary>
    void Deliver(in OrderContext c, EntityId settler, SettlerOrder order);
}

/// <summary>
/// The order system's question: the player searched for (the order's network's owner), the settler good and the category of
/// the order bucket (<see cref="OrderCategory"/>; the original's <see cref="OrderCategoryNames"/>: 0 a building's or street's
/// settler, 1 and 2 promotions, 3 a store's settler, 4 and 5 soldier exchanges, 6 an expedition's; a mod's after them).
/// </summary>
[ModApi]
public readonly record struct OrderContext(VillageSystem Village, int Player, RegistryEntry Good, OrderCategory Category)
{
    /// <summary>
    /// The world of the match.
    /// </summary>
    public World World => Village.World;
}

/// <summary>
/// Registers how settler orders are served (<see cref="ISettlerOrders"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class SettlerOrdersAttribute(string name) : NamedAttribute(name);
