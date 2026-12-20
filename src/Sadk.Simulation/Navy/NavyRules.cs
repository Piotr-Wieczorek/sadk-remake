using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// What <see cref="IRouteCapacityRule"/> is asked: the route, the player who would assign a ship to it, and whether the ship
/// would serve it as a ferry (an idle ship taking up a route of its own player, <c>Harbor::FindOwnRouteForShip</c>
/// S 005b4c50) or for an expedition or a sea attack (every other caller of <c>CanPlayerAssignShip</c> S 005b6d30).
/// </summary>
[ModApi]
public readonly record struct RouteCapacityQuery(ShipRoute Route, int Player, bool Ferry);

/// <summary>
/// How many ships of one player a sea route takes (<c>NavyShipRoute::CanPlayerAssignShip</c> S 005b6d30: a player may assign
/// a ship while fewer of its ships are on the route than the capacity, and it owns an end). The original allows one
/// (<see cref="OriginalRouteCapacity"/>). A harbour exit has two docks, and the base ferry (<see cref="ShipFerry.FindDock"/>)
/// gives a second ship of the same player none: a mod that raises the capacity for ferries says where they dock.
/// </summary>
[ModApi]
[Slot("navy.routeCapacity")]
public interface IRouteCapacityRule
{
    /// <summary>
    /// The number of the player's ships the route takes.
    /// </summary>
    int Capacity(in RouteCapacityQuery q);
}

/// <summary>
/// The original's capacity: one ship per player and route (S 005b6d30, <c>!HasPlayerEntry</c> S 005b6bb0).
/// </summary>
[SlotImplementation]
public sealed class OriginalRouteCapacity : IRouteCapacityRule
{
    /// <inheritdoc/>
    public int Capacity(in RouteCapacityQuery q) => 1;
}

/// <summary>
/// What <see cref="IShipCapacityRule"/> is asked: the ship, its owner and the owner's tribe, its type (<see cref="Ship.Type"/>),
/// the type's stock limit (<c>stockLimit</c>, <see cref="Sadk.Engine.Content.ShipConfigDef.StockLimit"/>) and whether the
/// question is about soldiers (a military mission boarding) or about goods (the cargo's packages).
/// </summary>
/// <param name="Ship">The ship.</param>
/// <param name="Owner">Its owner.</param>
/// <param name="Tribe">The owner's tribe; null without one.</param>
/// <param name="Type">The ship's type.</param>
/// <param name="StockLimit">The type's stock limit.</param>
/// <param name="Soldiers">Whether the capacity asked is for a military mission's soldiers; else for packages.</param>
[ModApi(Since = "0.4")]
public readonly record struct ShipCapacityQuery(Ship Ship, int Owner, Sadk.Engine.Content.TribeDef? Tribe, ShipType Type, int StockLimit, bool Soldiers);

/// <summary>
/// How much a ship takes (<c>NavyCargo_IsFull</c> S 005bcc30: the packages up to the type's stock limit;
/// <c>NNavy::Military::BoardSettlersAtHarbor</c> S 005b9f30: every soldier of its mission, no limit). The cargo's loading stops at
/// the goods' capacity, a mission's boarding at the soldiers'. core.game's (<see cref="CoreGameShipCapacity"/>) is the
/// original's.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class Troopships(IShipCapacityRule below) : ShipCapacityLayer(below)
/// {
///     // a ship carries at most twice its stock limit in soldiers
///     public override int Capacity(in ShipCapacityQuery q) => q.Soldiers ? 2 * q.StockLimit : base.Capacity(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("navy.shipCapacity")]
public interface IShipCapacityRule
{
    /// <summary>
    /// The packages or soldiers the ship takes (<see cref="int.MaxValue"/>: no limit).
    /// </summary>
    int Capacity(in ShipCapacityQuery q);
}

/// <summary>
/// The original's capacity: the type's stock limit for packages (S 005bcc30), no limit for a mission's soldiers (S 005b9f30).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public sealed class CoreGameShipCapacity : IShipCapacityRule
{
    /// <summary>
    /// The one object the navy falls back on without a rule set that holds the rule (tests).
    /// </summary>
    public static CoreGameShipCapacity Instance { get; } = new();

    /// <inheritdoc/>
    public int Capacity(in ShipCapacityQuery q) => q.Soldiers ? int.MaxValue : q.StockLimit;
}

/// <summary>
/// A ship built at a shipyard is finished and its builder back (remake addition, with the original's only signal of it:
/// <c>ConstructShip::Update</c> S 0077d6c0 posts "!Ship constructed" here). The ship then searches a route
/// (<see cref="ShipFerry.FindHomeRoute"/>) after 100 still ticks.
/// </summary>
[ModApi]
public sealed record ShipCompleted(EntityId Ship, int Owner, MapPos Cell) : SimEvent;
