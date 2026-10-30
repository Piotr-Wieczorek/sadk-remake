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
