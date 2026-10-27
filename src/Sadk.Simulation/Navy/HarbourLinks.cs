using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The harbours' links (navy.md §3.1; <c>ai::navy::Harbor</c>, <c>HarborExit</c> and their <c>NavyLink_*</c> functions): the flag on
/// the harbour cell and the owner it gives, the loss of that flag, and the docking positions of the exits a ship reserves.
/// </summary>
public sealed class HarbourLinks(NavySystem navy) : NavyPart(navy)
{
    SeaRoutes SeaRoutes => Navy.SeaRoutes;

    /// <summary>
    /// <c>Harbor::PlaceFlagAndRevealExitsForCellOwner</c> S 005b5670 (read 2026-10-16), every tick for every harbour (and after an
    /// expedition founds its building): only while the harbour has no flag; the owner of its cell in the territory grid, none on a
    /// border cell (bit 0x20); with an owner, a flag placed for it when no flag stands on the cell (<c>Logic_PlaceFlag</c>, which
    /// links the harbour, <see cref="AttachFlag"/>), then radius 1 explored for the owner around every exit that has a route.
    /// </summary>
    internal void PlaceFlagAndRevealExitsForCellOwner(Harbour h)
    {
        if (h.Flag.IsValid) return;
        var map = Map;
        if (!map.InMap(h.Cell)) return;
        int owner = -1;
        if (!map.HasBits(h.Cell, GridBits.Border)) owner = map.TerritoryAt(h.Cell);
        if (owner == -1 || !PlayerTable.IsSlot(owner)) return;
        if (!map.ObjectAt(h.Cell, CellLayer.Flag).IsValid) Net?.LogicPlaceFlag(owner, h.Cell);
        foreach (var e in h.Exits)
            if (e.Route.IsValid) map.ExploreArea(e.Cell, 1, owner);
    }

    /// <summary>
    /// <c>NavyLink_LinkHarborBuilding</c> S 0053c1d0 from <c>Logic_PlaceFlag</c> S 00538cd0 when a harbour stands on the flag's
    /// cell: <c>Harbor::AttachFlag</c> S 005b49f0 (the harbour's flag reference, the flag owner's index as the harbour's owner,
    /// and the sea street of every exit's route refreshed, <see cref="SeaRoutes.UpdateSeaStreet"/>, in exit order), then
    /// <c>Flag::LinkNavyObject</c> S 00669e60: the flag's harbour reference and the computer players told
    /// (<c>AIPlayers_NotifyHarborAdded</c> S 0053be50, <see cref="INavyAi"/>). The remake sets the flag's reference first; nothing
    /// between reads it.
    /// </summary>
    public void AttachFlag(Harbour h, Flag flag)
    {
        flag.Harbour = h.Id;
        h.Flag = flag.Id;
        h.SetOwner(flag.Owner);
        World.Emit(new HarbourLinked(h.Id, flag.Id, h.Owner));
        foreach (var e in h.Exits)
            if (RouteById(e.Route) is { } r) SeaRoutes.UpdateSeaStreet(r);
        Navy.Ai?.HarborAdded(flag);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkHarborBuilding</c> S 0053c1f0 from the flag's destructor: <c>Harbor::DetachFlag</c> S 005b5370: the flag
    /// reference cleared, <c>UnlinkExitOwnerShips</c> S 005b5110 (per exit, <c>NavyHarborExit_UnlinkOwnerShips</c> S 005bc1c0: every
    /// docked ship of the harbour's owner released from its docking position, then the owner's ships taken off the exit's route,
    /// <see cref="SeaRoutes.UnlinkMovementsOfPlayer"/>), the owner −1.
    /// </summary>
    public void DetachFlag(Harbour h)
    {
        h.Flag = EntityId.None;
        foreach (var e in h.Exits)
        {
            foreach (var d in e.Docks)
                if (ShipById(d.Ship) is { } ship && ship.Owner == h.Owner) UnlinkMovementDocking(ship, h);
            if (RouteById(e.Route) is { } r) SeaRoutes.UnlinkMovementsOfPlayer(r, h.Owner);
        }
        h.SetOwner(-1);
        World.Emit(new HarbourLinked(h.Id, EntityId.None, -1));
    }

    // ── Docking positions ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Harbor::FindDockingPositionForShip</c> S 005b4a90 (navy.md §3.1 rule 3): the ship's route bound to an exit of this harbour
    /// → that exit's answer (possibly none); otherwise the first exit with a route that yields a position (the original's
    /// water-body test compares the ship's cell with itself).
    /// </summary>
    DockingPosition? FindDockingPositionForShip(Harbour h, Ship ship)
    {
        if (ship.Movement.Route.IsValid && h.ExitForRoute(ship.Movement.Route) is { } own) return FindNearestFreeDockingPosition(own, ship);
        foreach (var e in h.Exits)
            if (e.Route.IsValid && FindNearestFreeDockingPosition(e, ship) is { } d) return d;
        return null;
    }

    /// <summary>
    /// <c>HarborExit::FindNearestFreeDockingPosition</c> S 005bc060: the docking positions in order; one occupied by a ship of the
    /// same player → none; of the free ones the nearest to the ship's cell, the first on ties.
    /// </summary>
    DockingPosition? FindNearestFreeDockingPosition(HarbourExit exit, Ship ship)
    {
        DockingPosition? best = null;
        int bestDistance = int.MaxValue;
        foreach (var d in exit.Docks)
        {
            if (d.Ship.IsValid)
            {
                if (ShipById(d.Ship) is { } other && other.Owner == ship.Owner) return null;
                continue;
            }
            int distance = HexGrid.Distance(d.Cell, ship.Movement.Cell);
            if (distance < bestDistance)
            {
                best = d;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Harbor::FindDockingPositionOf</c> S 005b4da0: the position the ship reserved; null where the original returns its static
    /// empty position (cell (−1, −1)).
    /// </summary>
    static DockingPosition? FindDockingPositionOf(Harbour h, Ship ship)
    {
        foreach (var e in h.Exits)
            foreach (var d in e.Docks)
                if (d.Ship == ship.Id) return d;
        return null;
    }

    /// <summary>
    /// The cell of the docking position the ship reserved at the harbour; (−1, −1) without a harbour or a reservation.
    /// </summary>
    internal static MapPos DockCellOf(Harbour? h, Ship ship) => h is not null && FindDockingPositionOf(h, ship) is { } d ? d.Cell : MapPos.None;

    /// <summary>
    /// <c>NavyLink_LinkMovementDocking</c> S 0053c2d0: the ship's harbour reference, then the docking position the harbour chooses
    /// for it (<see cref="FindDockingPositionForShip"/>) takes the ship. The original writes through the result without a test
    /// (navy.md §3.1 rule 3); the game's rules do not reach the empty case, the remake reserves nothing then.
    /// </summary>
    internal void LinkMovementDocking(Ship ship, Harbour h)
    {
        ship.Movement.TargetHarbour = h.Id;
        if (FindDockingPositionForShip(h, ship) is { } d) d.Ship = ship.Id;
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMovementDocking</c> S 0053c300: the ship's harbour reference and its docking position cleared.
    /// </summary>
    internal static void UnlinkMovementDocking(Ship ship, Harbour h)
    {
        ship.Movement.TargetHarbour = EntityId.None;
        if (FindDockingPositionOf(h, ship) is { } d) d.Ship = EntityId.None;
    }
}
