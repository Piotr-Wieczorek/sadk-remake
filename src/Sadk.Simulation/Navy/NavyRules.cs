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
[GameRule("navy.routeCapacity")]
public interface IRouteCapacityRule
{
    /// <summary>
    /// The number of the player's ships the route takes.
    /// </summary>
    int Capacity(in RouteCapacityQuery q);
}

/// <summary>
/// The base of a layer of <c>navy.routeCapacity</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class RouteCapacityLayer(IRouteCapacityRule below) : StackedRule<IRouteCapacityRule>(below), IRouteCapacityRule
{
    /// <inheritdoc cref="IRouteCapacityRule.Capacity"/>
    public virtual int Capacity(in RouteCapacityQuery q) => Below.Capacity(q);
}

/// <summary>
/// The original's capacity: one ship per player and route (S 005b6d30, <c>!HasPlayerEntry</c> S 005b6bb0).
/// </summary>
[Rule]
public sealed class OriginalRouteCapacity : IRouteCapacityRule
{
    /// <inheritdoc/>
    public int Capacity(in RouteCapacityQuery q) => 1;
}

/// <summary>
/// A ship built at a shipyard is finished and its builder back (remake addition, with the original's only signal of it:
/// <c>ConstructShip::Update</c> S 0077d6c0 posts "!Ship constructed" here). The ship then searches a route
/// (<see cref="ShipFerry.FindHomeRoute"/>) after 100 still ticks.
/// </summary>
[ModApi]
public sealed record ShipCompleted(EntityId Ship, int Owner, MapPos Cell) : SimEvent;
