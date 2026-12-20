using Core.Game.Village.Orders;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The order categories of a mod (VillageTests.AModsOrderCategory…), as a mod of owner "test" brings them.

/// <summary>
/// A mod's category: its orders are served after the base game's seven, with the base game's rules.
/// </summary>
[SlotImplementation(Name)]
public sealed class UrgentOrders : OrderCategoryKind
{
    public const string Name = "test.urgent";

    public override int Id => 7;
}

/// <summary>
/// A mod's category under a base game's number: refused when the categories are resolved.
/// </summary>
[SlotImplementation("test.clash")]
public sealed class ClashingOrders : OrderCategoryKind
{
    public override int Id => 3;
}
