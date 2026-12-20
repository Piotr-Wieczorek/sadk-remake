using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Orders;

/// <summary>
/// The names of the order categories (<see cref="IOrderCategory"/>): the registry and the base game's seven, the original's
/// buckets of the order index (S 00568620) under their numbers 0..6 (<c>VillageOrder_GetCategory</c> S 005686a0).
/// </summary>
[ModApi(Since = "0.4")]
public static class OrderCategoryNames
{
    /// <summary>
    /// The registry of the order categories.
    /// </summary>
    public const string Registry = "village.orderCategory";

    /// <summary>
    /// 0: a building's settler (a building under construction, or one that is no finished store), a street's carrier, a flag's
    /// specialist.
    /// </summary>
    public const string Common = "village.order.common";

    /// <summary>
    /// 1: a promotion of soldier slot 0 at a military building in proximity zone 2 (an enemy nearer than 19); also indexed
    /// under <see cref="PromotionFar"/>.
    /// </summary>
    public const string PromotionNear = "village.order.promotionNear";

    /// <summary>
    /// 2: a promotion of soldier slot 0 at a military building in proximity zone 1 (an enemy 19 to 24 away).
    /// </summary>
    public const string PromotionFar = "village.order.promotionFar";

    /// <summary>
    /// 3: a finished store's settler (a depot, or a barracks for a soldier good).
    /// </summary>
    public const string Restock = "village.order.restock";

    /// <summary>
    /// 4: the kind exchange of soldier slot 1.
    /// </summary>
    public const string KindExchange = "village.order.kindExchange";

    /// <summary>
    /// 5: the replacement of a wounded soldier, soldier slot 2.
    /// </summary>
    public const string Replacement = "village.order.replacement";

    /// <summary>
    /// 6: an expedition's soldier, for a ship.
    /// </summary>
    public const string Expedition = "village.order.expedition";
}

/// <summary>
/// A category of settler orders, a kind of the order system (docs/remake/mods.md §14.6): a bucket per player of the order
/// index (<c>ai::village::OrderIndex</c>, S 00568620), and how the order system treats its orders. Every tick the order system
/// serves the buckets of each player in the order of the categories' <see cref="Id"/>s (<c>OrderSystem::Update</c>
/// S 005626c0). The base game's seven are the original's buckets under its numbers 0..6; a mod adds a category under a name of
/// its own with an id of 7 or more, and orders a settler under it with <see cref="VillageSystem.CreateBuildingOrder(Building,
/// Sadk.Engine.Registry.RegistryEntry, OrderCategory)"/>; its orders are served after the base game's, with the base game's
/// rules for what its flags leave open (the oldest order at the node, the depot's supplier search, the settler's link by its
/// type). A class with a parameterless constructor under a base name replaces that category (its id must stay the same).
/// <code><![CDATA[
/// [SlotImplementation("guild.urgent")]
/// public sealed class Urgent : OrderCategoryKind
/// {
///     public override int Id => 7;     // served after the base game's seven
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(OrderCategoryNames.Registry, Pieces = true)]
public interface IOrderCategory
{
    /// <summary>
    /// The category's number: the original's 0..6 for the base game's, 7 or more for a mod's; the buckets are served in its
    /// order. Unique in the mod set.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The category whose bucket also holds this category's orders, or null (the original's category 1 is indexed under 2 as
    /// well, S 00568620); once an order of this category was served in a player's pass, the other's bucket is skipped in that
    /// pass (S 005626c0). It has a higher id.
    /// </summary>
    string? AlsoIndexedUnder { get; }

    /// <summary>
    /// A finished store's settler (the original's category 3): the supplier search heeds the stores' good flags and looks
    /// for the good itself (its cost list only for the tribe's second carrier, S 00562280), the supply test asks the output
    /// stock only (S 00562440), the order served first is the one with the highest <c>(now − tick) − 10 × units already in the
    /// store</c> (S 00569430), and the settler walks home to the store (S 00561e20).
    /// </summary>
    bool Restock { get; }

    /// <summary>
    /// A promotion's proximity zone (the original's category 1: zone 2, category 2: zone 1), 0 for none: the soldier goods of
    /// the kind from the requested level up are acceptable (S 005619d0) and the least loaded slot of a building in the zone is
    /// served (S 00569290).
    /// </summary>
    int PromotionZone { get; }

    /// <summary>
    /// The original's category 4: when no supplier is found for a node, the waiting soldier of the wrong kind is released
    /// (S 005626c0).
    /// </summary>
    bool ReleasesUnsupplied { get; }

    /// <summary>
    /// The original's category 5: exactly the good is acceptable, a healthy unit of it, from a barracks nearer than
    /// <c>mi_setHealthExchangeDistance</c> (S 005619d0, S 00562280).
    /// </summary>
    bool Replacement { get; }

    /// <summary>
    /// The original's category 6: every soldier of both kinds is acceptable (S 005619d0).
    /// </summary>
    bool EverySoldierKind { get; }
}

/// <summary>
/// The base of an order category (<see cref="IOrderCategory"/>): every flag off, the base game's rules for its orders.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class OrderCategoryKind : IOrderCategory
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual string? AlsoIndexedUnder => null;

    /// <inheritdoc/>
    public virtual bool Restock => false;

    /// <inheritdoc/>
    public virtual int PromotionZone => 0;

    /// <inheritdoc/>
    public virtual bool ReleasesUnsupplied => false;

    /// <inheritdoc/>
    public virtual bool Replacement => false;

    /// <inheritdoc/>
    public virtual bool EverySoldierKind => false;
}

#pragma warning disable CS1591 // each is the original's category of its number (OrderCategoryNames)
[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.Common)]
public sealed class CoreGameCommonOrders : OrderCategoryKind { public override int Id => 0; }

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.PromotionNear)]
public sealed class CoreGamePromotionNearOrders : OrderCategoryKind
{
    public override int Id => 1;
    public override string? AlsoIndexedUnder => OrderCategoryNames.PromotionFar;
    public override int PromotionZone => 2;
}

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.PromotionFar)]
public sealed class CoreGamePromotionFarOrders : OrderCategoryKind
{
    public override int Id => 2;
    public override int PromotionZone => 1;
}

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.Restock)]
public sealed class CoreGameRestockOrders : OrderCategoryKind
{
    public override int Id => 3;
    public override bool Restock => true;
}

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.KindExchange)]
public sealed class CoreGameKindExchangeOrders : OrderCategoryKind
{
    public override int Id => 4;
    public override bool ReleasesUnsupplied => true;
}

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.Replacement)]
public sealed class CoreGameReplacementOrders : OrderCategoryKind
{
    public override int Id => 5;
    public override bool Replacement => true;
}

[ModApi(Since = "0.4"), SlotImplementation(OrderCategoryNames.Expedition)]
public sealed class CoreGameExpeditionOrders : OrderCategoryKind
{
    public override int Id => 6;
    public override bool EverySoldierKind => true;
}
#pragma warning restore CS1591

/// <summary>
/// An order category of the match (<see cref="IOrderCategory"/>), resolved once per world (<see cref="VillageSystem.Categories"/>):
/// its name, its number, its bucket's place in the order index and its flags read into fields.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class OrderCategory
{
    internal OrderCategory(string name, int index, IOrderCategory kind)
    {
        Name = name;
        Index = index;
        Id = kind.Id;
        Restock = kind.Restock;
        PromotionZone = kind.PromotionZone;
        ReleasesUnsupplied = kind.ReleasesUnsupplied;
        Replacement = kind.Replacement;
        EverySoldierKind = kind.EverySoldierKind;
    }

    /// <summary>
    /// The category's name (<see cref="OrderCategoryNames"/>, a mod's own).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// <see cref="IOrderCategory.Id"/>.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// The bucket's place in the order index (the categories in the order of their ids): the id for the base game's seven.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// <see cref="IOrderCategory.AlsoIndexedUnder"/>, resolved.
    /// </summary>
    public OrderCategory? AlsoIndexedUnder { get; internal set; }

    /// <summary>
    /// <see cref="IOrderCategory.Restock"/>.
    /// </summary>
    public bool Restock { get; }

    /// <summary>
    /// <see cref="IOrderCategory.PromotionZone"/>.
    /// </summary>
    public int PromotionZone { get; }

    /// <summary>
    /// <see cref="IOrderCategory.ReleasesUnsupplied"/>.
    /// </summary>
    public bool ReleasesUnsupplied { get; }

    /// <summary>
    /// <see cref="IOrderCategory.Replacement"/>.
    /// </summary>
    public bool Replacement { get; }

    /// <summary>
    /// <see cref="IOrderCategory.EverySoldierKind"/>.
    /// </summary>
    public bool EverySoldierKind { get; }

    /// <summary>
    /// The base game's categories (<see cref="OrderCategoryNames"/>) are the original's seven buckets.
    /// </summary>
    public static int BaseCount => 7;

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";

    /// <summary>
    /// The order categories of a world: every name of <see cref="OrderCategoryNames.Registry"/>, in the order of their ids.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base category is missing, two categories share an id, a mod's id is
    /// below 7, or <see cref="IOrderCategory.AlsoIndexedUnder"/> names no category or one with a lower id</exception>
    internal static OrderCategory[] Resolve(NamedImplementations named)
    {
        var kinds = new List<(string Name, IOrderCategory Kind)>();
        if (named.Registry(OrderCategoryNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IOrderCategory>(OrderCategoryNames.Registry, e.Name, out var kind)) kinds.Add((e.Name, kind));
        kinds.Sort((a, b) => a.Kind.Id.CompareTo(b.Kind.Id));
        var result = new OrderCategory[kinds.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var (name, kind) = kinds[i];
            if (i > 0 && kind.Id == result[i - 1].Id)
                throw new InvalidOperationException($"the order categories {result[i - 1].Name} and {name} share the id {kind.Id}");
            result[i] = new OrderCategory(name, i, kind);
        }
        for (int id = 0; id < BaseCount; id++)
            if (id >= result.Length || result[id].Id != id)
                throw new InvalidOperationException($"the order category {id} of the base game is missing (a mod's category needs an id of {BaseCount} or more)");
        for (int i = 0; i < result.Length; i++)
            if (kinds[i].Kind.AlsoIndexedUnder is { } other)
            {
                var also = Array.Find(result, c => c.Name == other)
                    ?? throw new InvalidOperationException($"the order category {result[i].Name} is also indexed under {other}, which no mod registers");
                if (also.Index <= i)
                    throw new InvalidOperationException($"the order category {result[i].Name} is also indexed under {other}, which is served before it (it must have a higher id)");
                result[i].AlsoIndexedUnder = also;
            }
        return result;
    }
}
