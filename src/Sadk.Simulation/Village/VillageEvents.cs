using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// A finished production cycle delivered goods into the building's output stock (<c>DeliverProducts</c> S 00565990, the
/// goods as the production cycle gave them, in slot order); sent after <see cref="ProductionChanged"/>.
/// </summary>
[ModApi]
public sealed record ProductsDelivered(EntityId Building, IReadOnlyList<(RegistryEntry Good, int Amount)> Goods) : SimEvent;

/// <summary>
/// A settler order was made (<c>OrderSystem::CreateOrder</c> S 00562940): its id (<see cref="VillageSystem.OrderById"/>), the
/// settler good wanted and the bucket category it was indexed under (−1 when it is not indexed: an owner outside the eight
/// player slots).
/// </summary>
[ModApi]
public sealed record SettlerOrderCreated(EntityId Order, RegistryEntry Good, int Category) : SimEvent;

/// <summary>
/// A supplier served a settler order (<c>OrderSystem::Update</c> S 005626c0): the order's building (none for a street's, a
/// flag's or a ship's order), the supplier and the settler it released for it, already linked to the order's destination; the
/// order is removed right after (<see cref="SettlerOrderRemoved"/>).
/// </summary>
[ModApi]
public sealed record SettlerOrderServed(EntityId Order, RegistryEntry Good, EntityId Building, EntityId Supplier, EntityId Settler) : SimEvent;

/// <summary>
/// A settler order was removed (<c>OrderSystem::RemoveOrder</c> S 00562140): served, or cancelled with its building, its
/// street, its slot or its good flag.
/// </summary>
[ModApi]
public sealed record SettlerOrderRemoved(EntityId Order, RegistryEntry Good) : SimEvent;

/// <summary>
/// A building is occupied for the first time and its territory updater activates (docs/remake/mod-api.md M5, api-27;
/// <c>TerritoryUpdater::ActivateIfOccupied</c> S 005653d0, <c>Building::IsOccupied</c> S 0055c400): a soldier stands in a
/// building with a soldier limit, or a worker has arrived in one with workers, or a building with neither is placed. Emitted
/// after the owner's message (<c>!Military building occupied!</c>, <c>!Watchtower occupied!</c>) and before the land is taken
/// (<see cref="BuildingTerritoryChanged"/>). A building placed whole (a map's at its start, a script's, batch editing) raises
/// none: there <c>Building::ctor_Place</c> S 0055d980 calls <c>TerritoryUpdater::Activate</c> S 00565350 directly, without the
/// occupancy test, and its later updates (<c>Building::Update</c> S 0055e2f0) find the updater active; its first sign is
/// <see cref="BuildingTerritoryChanged"/> with <c>Active</c> (for a type with a territory range). Made while wanted
/// (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Owner">its owner</param>
/// <param name="Type">its type</param>
[ModApi(Since = "0.4")]
public sealed record BuildingOccupied(EntityId Building, int Owner, RegistryEntry? Type) : SimEvent;

/// <summary>
/// A building took its land or gave it back (docs/remake/mod-api.md M5, api-27, the list's <c>TerritoryChanged</c>): a type with
/// a territory range adds its territory source at its anchor (<c>TerritoryUpdater::Activate</c> S 00565350,
/// <see cref="Active"/>) or removes it (<c>TerritoryUpdater::dtor</c> S 00565270), after the map recomputed the owners. The
/// map's own announcement of the cells whose owner changed is <see cref="MapChanged"/> of <see cref="MapLayer.Territory"/>.
/// Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Owner">its owner</param>
/// <param name="Cell">its anchor, the source's centre</param>
/// <param name="Radius">the source's radius (<c>Building.TerritoryRange</c>)</param>
/// <param name="Active">true when the land was taken, false when it was given back</param>
[ModApi(Since = "0.4")]
public sealed record BuildingTerritoryChanged(EntityId Building, int Owner, MapPos Cell, int Radius, bool Active) : SimEvent;

/// <summary>
/// A settler order began to wait without a supplier (docs/remake/mod-api.md M5, api-27): the first visit of its node by
/// <c>OrderSystem::Update</c> S 005626c0 that found no supplier for it (<c>OrderSystem_FindSupplierBuilding</c> S 00562280). The
/// original visits every node every tick and changes nothing there; the remake keeps a mark on the order
/// (<see cref="Core.Game.Village.Orders.SettlerOrder.IsUnserved"/>, saved and hashed), so the event comes once per spell: not
/// again while the order waits, again after <see cref="OrderSupplierFound"/> when its node once more finds none. The spell
/// ends with <see cref="OrderSupplierFound"/> or with the order's <see cref="SettlerOrderRemoved"/>. An order indexed under two
/// categories (the original's promotion, 1 also under 2) is visited under each with its own search and has a spell under each.
/// Made while wanted (<see cref="World.Wants{T}"/>); the mark is kept whether anything wants it or not.
/// </summary>
/// <param name="Order">the order (<see cref="VillageSystem.OrderById"/>)</param>
/// <param name="Player">the node's owner, whose supplier search found none</param>
/// <param name="Good">the settler good the order wants</param>
/// <param name="Category">the id of the category it was visited under (<see cref="Core.Game.Village.Orders.OrderCategory.Id"/>)</param>
/// <param name="Node">the node: the target flag of the first of the entry's orders in the order's goods network</param>
[ModApi(Since = "0.4")]
public sealed record OrderUnserved(EntityId Order, int Player, RegistryEntry Good, int Category, EntityId Node) : SimEvent;

/// <summary>
/// A settler order that waited without a supplier (<see cref="OrderUnserved"/>) has one again (docs/remake/mod-api.md M5,
/// api-27): the first visit of its node under the same category that found a supplier (<c>OrderSystem::Update</c> S 005626c0),
/// before that supplier is asked whether it can supply and releases the settler (<see cref="SettlerOrderServed"/>, which may
/// follow in the same visit). Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Order">the order</param>
/// <param name="Player">the node's owner</param>
/// <param name="Good">the settler good the order wants</param>
/// <param name="Category">the id of the category it was visited under</param>
/// <param name="Node">the node</param>
/// <param name="Supplier">the supplier the search found</param>
[ModApi(Since = "0.4")]
public sealed record OrderSupplierFound(EntityId Order, int Player, RegistryEntry Good, int Category, EntityId Node, EntityId Supplier)
    : SimEvent;

/// <summary>
/// A building's goods were spilled onto its entrance flag (docs/remake/mod-api.md M5, api-27): at its removal
/// (<c>Village_SpillBuildingGoodsOnRemoval</c> S 005594e0: the halved refund of its construction, an unused site stock, the plain
/// wares of its stocks) or when an upgrade is cancelled (S 00567320: the upgrade's refund), by
/// <c>NTransport::System::SpillGoodsOntoFlag</c> S 0064d9d0, which stops at the first good the flag is full for. Emitted after
/// the packages were placed. Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Owner">its owner</param>
/// <param name="Flag">its entrance flag</param>
/// <param name="Placed">the goods placed on the flag as packages, in ascending good order</param>
/// <param name="Lost">the goods the full flag did not take, lost</param>
/// <param name="UpgradeCancelled">the spill of a cancelled upgrade, not of a removal</param>
[ModApi(Since = "0.4")]
public sealed record GoodsSpilled(EntityId Building, int Owner, EntityId Flag, IReadOnlyList<(RegistryEntry Good, int Amount)> Placed,
    IReadOnlyList<(RegistryEntry Good, int Amount)> Lost, bool UpgradeCancelled) : SimEvent;

/// <summary>
/// A builder's stroke on a construction site or an upgrade (docs/remake/mod-api.md M5, api-27; <c>Construct::Update</c>
/// S 0077fb50 with <c>Construction::AdvanceWork</c> S 0055eff0): one stroke's work done, after the site's
/// <see cref="ConstructionChanged"/> (or <see cref="UpgradeChanged"/>). About 121 strokes build one unit of the cost; made while
/// wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Building">the site</param>
/// <param name="Owner">its owner</param>
/// <param name="Builder">the builder; none where the caller named none</param>
/// <param name="Work">the work of the stroke (<c>ConstructWork.WorkPerStroke</c>)</param>
/// <param name="Completed">the stroke completed the site</param>
[ModApi(Since = "0.4")]
public sealed record ConstructionStroke(EntityId Building, int Owner, EntityId Builder, float Work, bool Completed) : SimEvent;
