using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The navy, as <see cref="ISeaStreet"/> is asked about one of its sea routes.
/// </summary>
/// <param name="Navy">The navy system.</param>
[ModApi(Since = "0.4")]
public readonly record struct SeaStreetContext(NavySystem Navy)
{
    /// <summary>
    /// The sea routes: their ships, ends and streets.
    /// </summary>
    public SeaRoutes Routes => Navy.SeaRoutes;
}

/// <summary>
/// <c>navy.seaStreet</c>: who a sea route serves (navy.md §3.4): whether its sea street stays a player's (the street the
/// carriers walk across the water, kept while it is valid, <c>NavyShipRoute::UpdateSeaStreet</c> S 005b71d0) and whether a
/// player may assign a ship to it (the end test of <c>NavyShipRoute::CanPlayerAssignShip</c> S 005b6d30; the number of ships is
/// the rule <c>navy.routeCapacity</c>). The routes (<see cref="SeaRoutes"/>) ask it; registered by name, extend it through
/// <see cref="SeaStreet"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match. Asked on the simulation thread, when a ship
/// joins or leaves a route, a harbour changes hands and an idle ship, an expedition or a sea attack looks for a route.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(NavyNames.SeaStreetRegistry, Pieces = true)]
public interface ISeaStreet
{
    /// <summary>
    /// Whether the route's sea street stays the player's (<c>NavyShipRoute::IsStreetValidForPlayer</c> S 005b6d80); a street
    /// that is not is removed, and a route without one gets one for the first ship's owner it is valid for.
    /// </summary>
    bool IsValidFor(in SeaStreetContext c, ShipRoute route, int player);

    /// <summary>
    /// Whether the player may assign a ship to the route at all (the end test of <c>NavyShipRoute::CanPlayerAssignShip</c>
    /// S 005b6d30), before the route's capacity for it (<see cref="IRouteCapacityRule"/>).
    /// </summary>
    bool CanServe(in SeaStreetContext c, ShipRoute route, int player);
}

/// <summary>
/// The base game's sea street, <see cref="NavyNames.SeaStreet"/> (<see cref="ISeaStreet"/>): the original's tests at the
/// addresses each step names.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the sea street before
/// it (a constructor taking <see cref="ISeaStreet"/>) keeps every step of the mods below it that it does not override, and
/// <c>base.Step</c> goes one mod down.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(NavyNames.SeaStreet)]
/// public sealed class AlliedFerries(ISeaStreet below) : SeaStreet(below)
/// {
///     // an ally's harbour at the other end lets a player serve the route
///     public override bool CanServe(in SeaStreetContext c, ShipRoute route, int player) =>
///         base.CanServe(c, route, player) || IsAlliedRoute(c, route, player);
/// }
/// ]]></code>
/// <para>
/// Completeness: S 005b6d80 complete; the end test of S 005b6d30 complete (the ship count is <see cref="SeaRoutes.CanPlayerAssignShip"/>'s).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(NavyNames.SeaStreet)]
public class SeaStreet : StackedPiece<SeaStreet, ISeaStreet>, ISeaStreet
{
    /// <summary>
    /// The base game's sea street (or a mod's that replaces it).
    /// </summary>
    public SeaStreet() { }

    /// <summary>
    /// A sea street over the one registered before it.
    /// </summary>
    protected SeaStreet(ISeaStreet below) : base(below) { }

    /// <summary>
    /// The one object a navy falls back on when no mod of the set registers <see cref="NavyNames.SeaStreet"/>.
    /// </summary>
    internal static SeaStreet Base { get; } = new();

    /// <summary>
    /// <c>NavyShipRoute::IsStreetValidForPlayer</c> S 005b6d80: a street exists, both ends belong to the player
    /// (<see cref="SeaRoutes.OwnsBothEnds"/>) and the player has a ship on the route (<see cref="SeaRoutes.HasPlayerShip"/>).
    /// </summary>
    public virtual bool IsValidFor(in SeaStreetContext c, ShipRoute route, int player) =>
        Below?.IsValidFor(c, route, player)
        ?? (c.Navy.Net?.FindStreet(route.Street) is not null && c.Routes.OwnsBothEnds(route, player) && c.Routes.HasPlayerShip(route, player));

    /// <summary>
    /// The end test of <c>NavyShipRoute::CanPlayerAssignShip</c> S 005b6d30: the player owns at least one end.
    /// </summary>
    public virtual bool CanServe(in SeaStreetContext c, ShipRoute route, int player) =>
        Below?.CanServe(c, route, player)
        ?? (c.Navy.HarbourById(route.HarbourA)?.Owner == player || c.Navy.HarbourById(route.HarbourB)?.Owner == player);
}
