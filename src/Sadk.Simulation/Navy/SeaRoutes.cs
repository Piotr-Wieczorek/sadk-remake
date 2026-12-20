using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The sea-route network (navy.md §2.3, §3.12; <c>ai::navy::NavyShipRoute</c> and the route <c>NavyLink_*</c> functions): the ships
/// assigned to a route, the one-ship-per-player rule, the sea street a route gets for a player who owns both ends, and the
/// landmasses the sea streets connect.
/// </summary>
public sealed class SeaRoutes(NavySystem navy) : NavyPart(navy)
{
    // the navy's street planner (NNavy::System +0x64), one per player here: the original's takes the player as an argument
    readonly Dictionary<int, StreetPlanner> planners = new();

    ShipNavigation Navigation => Navy.Navigation;

    Expeditions Expeditions => Navy.Expeditions;

    /// <summary>
    /// The navy's street planner for the player (made at first use).
    /// </summary>
    internal StreetPlanner PlannerFor(StreetNetSystem net, int player)
    {
        if (!planners.TryGetValue(player, out var p)) planners[player] = p = new StreetPlanner(net, player);
        return p;
    }

    /// <summary>
    /// <c>NavyShipRoute::HasPlayerEntry</c> S 005b6bb0: a ship of the player is in the route's list.
    /// </summary>
    [ModApi]
    public bool HasPlayerShip(ShipRoute r, int player)
    {
        foreach (var id in r.Ships)
            if (ShipById(id) is { } s && s.Owner == player) return true;
        return false;
    }

    /// <summary>
    /// The player's first ship in the route's list, or null.
    /// </summary>
    [ModApi]
    public Ship? PlayerShipOn(ShipRoute r, int player)
    {
        foreach (var id in r.Ships)
            if (ShipById(id) is { } s && s.Owner == player) return s;
        return null;
    }

    /// <summary>
    /// The number of the player's ships in the route's list.
    /// </summary>
    [ModApi]
    public int CountPlayerShips(ShipRoute r, int player)
    {
        int n = 0;
        foreach (var id in r.Ships)
            if (ShipById(id) is { } s && s.Owner == player) n++;
        return n;
    }

    /// <summary>
    /// <c>NavyShipRoute::CanPlayerAssignShip</c> S 005b6d30: the player has fewer ships on the route than the route takes
    /// (<see cref="IRouteCapacityRule"/>, the original's one: no ship, <c>HasPlayerEntry</c> S 005b6bb0) and may serve it
    /// (<c>navy.seaStreet</c>'s <see cref="ISeaStreet.CanServe"/>: the original's owns at least one end). <paramref name="ferry"/>:
    /// the ship would take up ferry service (<c>Harbor::FindOwnRouteForShip</c> S 005b4c50).
    /// </summary>
    [ModApi]
    public bool CanPlayerAssignShip(ShipRoute r, int player, bool ferry = false) =>
        CountPlayerShips(r, player) < Navy.RouteCapacity.Capacity(new RouteCapacityQuery(r, player, ferry))
        && Navy.SeaStreet.CanServe(new SeaStreetContext(Navy), r, player);

    /// <summary>
    /// <c>NavyShipRoute::IsStreetValidForPlayer</c> S 005b6d80: <c>navy.seaStreet</c>'s answer (<see cref="ISeaStreet.IsValidFor"/>:
    /// a street exists, both ends belong to the player and the player has a ship on the route).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsStreetValidForPlayer(ShipRoute r, int player) => Navy.SeaStreet.IsValidFor(new SeaStreetContext(Navy), r, player);

    /// <summary>
    /// Both ends of the route belong to the player (the owner test of <see cref="IsStreetValidForPlayer"/> and
    /// <see cref="UpdateSeaStreet"/>).
    /// </summary>
    [ModApi]
    public bool OwnsBothEnds(ShipRoute r, int player) =>
        HarbourById(r.HarbourA)?.Owner == player && HarbourById(r.HarbourB)?.Owner == player;

    /// <summary>
    /// <c>NavyShipRoute::UpdateSeaStreet</c> S 005b71d0 (read 2026-10-16), when a ship joins or leaves the route and when a flag is
    /// attached to an end harbour: a street that exists and is no longer valid for its owner is removed; with no street, the first
    /// ship in the list whose owner owns both ends gets one: the navy's planner from harbour A's cell (type 3), extended to A's exit
    /// for this route, B's exit and B's cell, the path taken and built (<c>NNet::System::BuildStreet(player, path, 3)</c>), the street
    /// and the route linked (<c>NavyLink_LinkStreetShipRoute</c>). The street net announces a street it builds or removes.
    /// </summary>
    [ModApi]
    public void UpdateSeaStreet(ShipRoute r)
    {
        if (Net is not { } net) return;
        if (r.Street.IsValid)
        {
            if (net.FindStreet(r.Street) is { } existing)
            {
                if (!IsStreetValidForPlayer(r, existing.Owner)) net.RemoveStreet(r.Street);
                return;
            }
            // the original's cached pointer would dangle here; the reference goes as the street's destructor would have cleared it
            r.Street = EntityId.None;
        }
        if (HarbourById(r.HarbourA) is not { } a || HarbourById(r.HarbourB) is not { } b) return;
        foreach (var id in r.Ships)
        {
            if (ShipById(id) is not { } ship) continue;
            int player = ship.Owner;
            if (a.Owner != player || a.Owner != b.Owner) continue;
            // [deviation: crash] S 005b71d0: the original reads both exits unchecked; a route is always bound to an exit of each
            // end in map data
            if (a.ExitForRoute(r.Id) is not { } exitA || b.ExitForRoute(r.Id) is not { } exitB) return;
            var planner = PlannerFor(net, player);
            planner.BuildStreet(a.Cell, StreetType.Sea);
            planner.ExtendTo(exitA.Cell);
            planner.ExtendTo(exitB.Cell);
            planner.ExtendTo(b.Cell);
            var path = planner.TakePath();
            if (net.BuildStreet(player, path, StreetType.Sea) is { } street)
            {
                street.ShipRoute = r.Id;
                r.Street = street.Id;
            }
            return;
        }
    }

    /// <summary>
    /// The street net removed a sea street (<c>NNet::Street::dtor</c> S 00669210, its last step: the ship route unlinked).
    /// [decision: closed — the street net's removal of a sea street (IStreetNetHooks), a step of RemoveStreet]
    /// </summary>
    internal void SeaStreetRemoved(Street street)
    {
        if (RouteById(street.ShipRoute) is { } r && r.Street == street.Id) r.Street = EntityId.None;
        street.ShipRoute = EntityId.None;
    }

    /// <summary>
    /// <c>NavyShipRoute::AddMovementRef</c> S 005b73a0: the ship appended to the route's list; with no street the sea street is
    /// updated.
    /// </summary>
    public void AddRouteShip(ShipRoute r, Ship s)
    {
        r.Ships.Add(s.Id);
        if (!r.Street.IsValid) UpdateSeaStreet(r);
    }

    /// <summary>
    /// <c>NavyShipRoute::RemoveMovementRef</c> S 005b73d0: the ship taken out of the list; with a street the sea street is updated.
    /// </summary>
    public void RemoveRouteShip(ShipRoute r, Ship s)
    {
        r.Ships.Remove(s.Id);
        if (r.Street.IsValid) UpdateSeaStreet(r);
    }

    /// <summary>
    /// <c>NavyLink_LinkMovementRoute</c> S 0053c3d0: <see cref="ShipNavigation.SetRoute"/>, then <see cref="AddRouteShip"/> (the
    /// ship into the route's list; with no street the sea street is updated). [TODO] No event announces the ship's new route
    /// (mod-surface.md P16).
    /// </summary>
    [ModApi]
    public void LinkMovementRoute(Ship s, ShipRoute r)
    {
        Navigation.SetRoute(s, r);
        AddRouteShip(r, s);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMovementRoute</c> S 0053c3f0: <see cref="ShipNavigation.ClearRoute"/>, then <see cref="RemoveRouteShip"/>
    /// (the ship out of the route's list; with a street the sea street is updated). The ship keeps its state; a ship whose
    /// service ends with its route is <see cref="NavySystem.TakeOffRoute"/>. [TODO] No event announces the ship's lost route
    /// (mod-surface.md P16).
    /// </summary>
    [ModApi]
    public void UnlinkMovementRoute(Ship s, ShipRoute r)
    {
        Navigation.ClearRoute(s);
        RemoveRouteShip(r, s);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkExpeditionRoute</c> S 0053c040: <see cref="RemoveRouteShip"/>, <see cref="ShipNavigation.ClearRoute"/>, then
    /// the expedition released and deactivated.
    /// </summary>
    public void UnlinkExpeditionRoute(ShipRoute r, Ship s)
    {
        RemoveRouteShip(r, s);
        Navigation.ClearRoute(s);
        Expeditions.ReleaseAndDeactivate(s);
    }

    /// <summary>
    /// <c>NavyShipRoute::UnlinkMovementsOfPlayer</c> S 005b7050: over a copy of the list, every ship of the player taken off the route
    /// (an active expedition through <see cref="UnlinkExpeditionRoute"/>, others through <see cref="UnlinkMovementRoute"/>).
    /// </summary>
    public void UnlinkMovementsOfPlayer(ShipRoute r, int player)
    {
        foreach (var id in r.Ships.ToArray())
        {
            if (ShipById(id) is not { } s || s.Owner != player) continue;
            if (s.ExpeditionActive) UnlinkExpeditionRoute(r, s);
            else UnlinkMovementRoute(s, r);
        }
    }

    /// <summary>
    /// <c>Navy_AreContinentsConnectedForPlayer(player, a, b)</c> S 0052eba0 (navy.md §3.12): <c>a == b</c>, or a harbour of the player
    /// (list order) on landmass <c>a</c> or <c>b</c> has a routed exit whose sea street is valid for the player and whose other end
    /// lies on <c>a</c> or <c>b</c> and on another landmass than the first.
    /// </summary>
    public bool AreContinentsConnectedForPlayer(int player, int a, int b)
    {
        if (a == b) return true;
        var map = Map;
        var harbours = Navy.Harbours;
        for (int i = 0; i < harbours.Count; i++)
        {
            var h = harbours[i];
            if (h.Owner != player || !map.InMap(h.Cell)) continue;
            int c = map.ContinentAt(h.Cell);
            if (c != a && c != b) continue;
            foreach (var e in h.Exits)
            {
                if (RouteById(e.Route) is not { } r || !IsStreetValidForPlayer(r, player)) continue;
                if (HarbourById(r.Opposite(h.Id)) is not { } other || !map.InMap(other.Cell)) continue;
                int oc = map.ContinentAt(other.Cell);
                if ((oc == a || oc == b) && oc != c) return true;
            }
        }
        return false;
    }
}
