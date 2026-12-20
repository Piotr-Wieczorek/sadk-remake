using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The names of the navy's named pieces.
/// </summary>
[ModApi]
public static class NavyNames
{
    /// <summary>
    /// The registry of the ship state machines (<see cref="IShipFerry"/>).
    /// </summary>
    public const string FerryRegistry = "shipFerry";

    /// <summary>
    /// The ships' state machine, <c>NNavy::Ship::Update</c> S 005bb500 (<see cref="ShipFerry"/>).
    /// </summary>
    public const string Ferry = "navy.ferry";

    /// <summary>
    /// The registry of the ships' military missions (<see cref="IMilitaryMission"/>).
    /// </summary>
    public const string MilitaryMissionRegistry = "militaryMission";

    /// <summary>
    /// The ships' military mission, <c>NNavy::Military::Update</c> S 005ba250 (<see cref="Navy.MilitaryMission"/>).
    /// </summary>
    public const string MilitaryMission = "navy.militaryMission";

    /// <summary>
    /// The registry of the ships' expeditions (<see cref="IShipExpedition"/>).
    /// </summary>
    public const string ExpeditionRegistry = "shipExpedition";

    /// <summary>
    /// The ships' expedition, <c>NNavy::Expedition::Update</c> S 005b8ac0 (<see cref="ShipExpedition"/>).
    /// </summary>
    public const string Expedition = "navy.expedition";

    /// <summary>
    /// The registry of the sea routes' street and service tests (<see cref="ISeaStreet"/>).
    /// </summary>
    public const string SeaStreetRegistry = "seaStreet";

    /// <summary>
    /// Who a sea route serves, <c>NavyShipRoute::IsStreetValidForPlayer</c> S 005b6d80 and the end test of S 005b6d30
    /// (<see cref="SeaStreet"/>).
    /// </summary>
    public const string SeaStreet = "navy.seaStreet";
}

/// <summary>
/// What a ship does each tick in its state (<see cref="Ship.State"/>), and where it docks at a harbour exit; registered by
/// name (<see cref="FerryAttribute"/>). Extend it through <see cref="ShipFerry"/>.
/// </summary>
[ModApi]
[Slot(NavyNames.FerryRegistry, Pieces = true)]
public interface IShipFerry
{
    /// <summary>
    /// One tick of a ship (<c>NNavy::Ship::Update</c> S 005bb500).
    /// </summary>
    void Update(in FerryContext c);

    /// <summary>
    /// The docking position of the exit a ship reserves, or none (<c>HarborExit::FindNearestFreeDockingPosition</c> S 005bc060).
    /// </summary>
    DockingPosition? FindDock(in FerryContext c, HarbourExit exit);

    /// <summary>
    /// The own harbour and route an idle ship takes up, or none (<c>HarborList::FindNearestHomeHarborForShip</c> S 005b6370).
    /// </summary>
    (Harbour Harbour, ShipRoute Route)? FindHomeRoute(in FerryContext c);
}

/// <summary>
/// The navy and one of its ships.
/// </summary>
[ModApi]
public readonly record struct FerryContext(NavySystem Navy, Ship Ship)
{
    /// <summary>
    /// The ship enters a state: one of <see cref="ShipStates"/>, or a mod's own (<see cref="ModState"/>).
    /// Its countdown is left as it is, as the original's state changes leave it.
    /// </summary>
    public void Enter(int state) => Ship.State = state;
}

/// <summary>
/// Registers a ship state machine (<see cref="IShipFerry"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class FerryAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The base game's ship, <see cref="NavyNames.Ferry"/>: <c>NNavy::Ship::Update</c> S 005bb500 (navy.md §3.7) with one virtual
/// handler per state of the original's switch (<see cref="UpdateState"/>), the route an idle ship takes up S 005b6370
/// (<see cref="FindHomeRoute"/>) and the docking choice S 005bc060 (<see cref="FindDock"/>).
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the ferry before
/// it (a constructor taking <see cref="IShipFerry"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every step of the
/// mods below it that it does not override (<c>base.Step</c> goes one mod down). Its own states are
/// <see cref="ModState"/>s, numbered by their names (<see cref="ModStates"/>): it enters one (<see cref="FerryContext.Enter"/>) and handles it in an override of
/// <see cref="UpdateState"/>, passing every other state to the base. A ship without a route in a state that
/// <see cref="NeedsRoute"/> leaves its service (the original's every state but 0 and 8); a mod's state that keeps a ship off
/// the routes (docked) answers false there. What a state needs to remember lives in the mod's own system.
/// </para>
/// <para>
/// Completeness: S 005bb500 complete; <c>NavyCondition::Update</c> S 005bdc30 complete (the step <see cref="UpdateCondition"/>);
/// S 005b6370, S 005b4c50 and S 005bc060 complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(NavyNames.Ferry)]
public class ShipFerry : StackedPiece<ShipFerry, IShipFerry>, IShipFerry
{
    /// <summary>
    /// The base game's ferry (or a mod's that replaces it).
    /// </summary>
    public ShipFerry() { }

    /// <summary>
    /// A ferry over the one registered before it.
    /// </summary>
    protected ShipFerry(IShipFerry below) : base(below) { }

    /// <inheritdoc/>
    public virtual void Update(in FerryContext c)
    {
        if (Below is { } below)
        {
            below.Update(c);
            return;
        }
        var navy = c.Navy;
        var s = c.Ship;
        if (s.State is ShipStates.Sinking or ShipStates.Sunk)
        {
            // PhaseTimer::Tick S 00775fd0: with a timer, one tick down; at < 1 the timer ends (id −1, left 0)
            if (s.SinkTimerId != -1)
            {
                s.SinkTimerLeft--;
                if (s.SinkTimerLeft < 1)
                {
                    s.SinkTimerId = -1;
                    s.SinkTimerLeft = 0;
                }
            }
            if (s.SinkTimerLeft < 1) s.State = ShipStates.Sunk;
            return;
        }
        if (!s.Finished) return;
        var m = s.Movement;
        if (!m.Route.IsValid && Top.NeedsRoute(c, s.State)) navy.LeaveService(s);
        var previous = m.Cell;
        navy.Navigation.UpdateMovement(s);
        if (!m.LyingStill)
        {
            if (m.Cell != previous && navy.Map.HasUnexploredInRadius(m.Cell, s.Owner, 3)) navy.Map.ExploreArea(m.Cell, 3, s.Owner);
            if (s.State == ShipStates.Unloading && navy.Phase(s, 11)) navy.Cargo.AssignWaitingSettlers(s);
            return;
        }
        if (s.State == ShipStates.SinkScheduled)
        {
            s.StateCountdown--;
            if (s.StateCountdown < 1) navy.BeginSinking(s);
            return;
        }
        if (!Top.UpdateCondition(c)) return;
        Top.UpdateState(c, s.State);
    }

    /// <summary>
    /// <c>ai::navy::NavyCondition::Update</c> S 005bdc30, for a finished ship lying still and afloat: without an anchorage tile and
    /// a route it loses one point of condition, otherwise it gains one up to 100 (<see cref="NavySystem.ChangeCondition"/>, which
    /// announces it); below 1 it begins to sink (<see cref="NavySystem.BeginSinking"/>) and the state's handler does not run
    /// (false).
    /// </summary>
    protected virtual bool UpdateCondition(in FerryContext c)
    {
        if (Lower is { } lower) return lower.UpdateCondition(c);
        var navy = c.Navy;
        var s = c.Ship;
        var m = s.Movement;
        if (m.MarkedTile.IsNone && !m.Route.IsValid) navy.ChangeCondition(s, -1, EntityId.None);
        else if (s.Condition < 100) navy.ChangeCondition(s, 1, EntityId.None);
        if (s.Condition >= 1) return true;
        navy.BeginSinking(s);
        return false;
    }

    /// <summary>
    /// Whether a ship in the state leaves its service when it has no route (its pending passengers unassigned, its expedition
    /// and mission ended, state 0): every state but <c>SearchShipRoute</c> (0) and <c>SinkScheduled</c> (8).
    /// </summary>
    protected virtual bool NeedsRoute(in FerryContext c, int state) =>
        Lower?.NeedsRoute(c, state) ?? (state != ShipStates.SearchShipRoute && state != ShipStates.SinkScheduled);

    /// <summary>
    /// The switch of S 005bb500 over the ship's state, for a finished ship lying still and afloat.
    /// </summary>
    protected virtual void UpdateState(in FerryContext c, int state)
    {
        if (Lower is { } lower)
        {
            lower.UpdateState(c, state);
            return;
        }
        var top = Top;
        switch (state)
        {
            case ShipStates.SearchShipRoute: top.OnSearchShipRoute(c); return;
            case ShipStates.WaitForPassengers: top.OnWaitForPassengers(c); return;
            case ShipStates.Loading: top.OnLoading(c); return;
            case ShipStates.Unloading: top.OnUnloading(c); return;
            case ShipStates.Expedition: top.OnExpedition(c); return;
            case ShipStates.MilitaryMission: top.OnMilitaryMission(c); return;
        }
    }

    /// <summary>
    /// State 0: an active expedition (4) or mission (5) taken up; else, holding an anchorage, one passenger set ashore per tick,
    /// and after 100 still ticks the nearest own route (<see cref="NavySystem.ReturnToOwnHarbour"/>).
    /// </summary>
    protected virtual void OnSearchShipRoute(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnSearchShipRoute(c);
            return;
        }
        var s = c.Ship;
        if (s.ExpeditionActive)
        {
            s.State = ShipStates.Expedition;
            return;
        }
        if (s.MilitaryActive)
        {
            s.State = ShipStates.MilitaryMission;
            return;
        }
        if (s.Movement.MarkedTile.IsNone) return;
        c.Navy.Cargo.DisembarkOneSettler(s);
        if (s.StateCountdown > 100)
        {
            s.StateCountdown = 0;
            c.Navy.ReturnToOwnHarbour(s);
            return;
        }
        s.StateCountdown++;
    }

    /// <summary>
    /// State 1: every 102 ticks, cargo pending here for the other end or aboard → loading (2); else cargo pending there for
    /// here → to the other end, unloading (3).
    /// </summary>
    protected virtual void OnWaitForPassengers(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnWaitForPassengers(c);
            return;
        }
        var navy = c.Navy;
        var s = c.Ship;
        var m = s.Movement;
        if (s.StateCountdown < 101)
        {
            s.StateCountdown++;
            return;
        }
        s.StateCountdown = 0;
        if (navy.HarbourById(m.TargetHarbour) is not { } here || navy.RouteById(m.Route) is not { } r) return;
        if (navy.HarbourById(r.Opposite(here.Id)) is not { } there) return;
        var hereFlag = navy.Net?.FlagById(here.Flag);
        var thereFlag = navy.Net?.FlagById(there.Flag);
        if ((hereFlag is not null && thereFlag is not null && navy.Cargo.HasPendingCargoFor(hereFlag, thereFlag)) || !navy.Cargo.IsEmpty(s))
        {
            s.State = ShipStates.Loading;
            return;
        }
        if (hereFlag is not null && thereFlag is not null && navy.Cargo.HasPendingCargoFor(thereFlag, hereFlag))
        {
            navy.Navigation.MoveToHarbour(s, there);
            s.State = ShipStates.Unloading;
        }
    }

    /// <summary>
    /// State 2: loading and unloading at the harbour; when nothing moves and the wait (<c>waitTime</c>, at once when full) is
    /// over, with cargo aboard to the other end (3), else back to waiting (1).
    /// </summary>
    protected virtual void OnLoading(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnLoading(c);
            return;
        }
        var navy = c.Navy;
        var s = c.Ship;
        if (navy.Cargo.LoadAtHarbour(s) || navy.Cargo.UnloadOnePackage(s, true)) return;
        int wait = s.Type.Values.WaitTime;
        if (s.StateCountdown <= wait)
        {
            s.StateCountdown += navy.Cargo.IsFull(s) ? wait + 1 : 1;
            return;
        }
        if (!navy.Cargo.IsEmpty(s))
        {
            navy.Navigation.SailToOppositeRouteEnd(s);
            s.State = ShipStates.Unloading;
            return;
        }
        s.State = ShipStates.WaitForPassengers;
    }

    /// <summary>
    /// State 3: unloading step by step; done → waiting (1) with the countdown at 100.
    /// </summary>
    protected virtual void OnUnloading(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnUnloading(c);
            return;
        }
        var s = c.Ship;
        if (!c.Navy.Cargo.UnloadStep(s))
        {
            s.State = ShipStates.WaitForPassengers;
            s.StateCountdown = 100;
        }
    }

    /// <summary>
    /// State 4: the expedition's step (the named piece <c>navy.expedition</c>, <see cref="NavySystem.Expedition"/>); done →
    /// waiting (1) on a route, else searching (0).
    /// </summary>
    protected virtual void OnExpedition(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnExpedition(c);
            return;
        }
        var s = c.Ship;
        if (c.Navy.Expedition.Update(new ExpeditionContext(c.Navy, s))) s.State = s.Movement.Route.IsValid ? ShipStates.WaitForPassengers : ShipStates.SearchShipRoute;
    }

    /// <summary>
    /// State 5: the mission's step (the named piece <c>navy.militaryMission</c>, <see cref="NavySystem.Mission"/>); done →
    /// searching (0) and back to the nearest own route.
    /// </summary>
    protected virtual void OnMilitaryMission(in FerryContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnMilitaryMission(c);
            return;
        }
        var s = c.Ship;
        if (c.Navy.Mission.Update(new MissionContext(c.Navy, s)))
        {
            s.State = ShipStates.SearchShipRoute;
            c.Navy.ReturnToOwnHarbour(s);
        }
    }

    /// <summary>
    /// <c>HarborList::FindNearestHomeHarborForShip</c> S 005b6370 (asked by <see cref="NavySystem.ReturnToOwnHarbour"/>): of the
    /// harbours of the ship's player with an own route for it (<see cref="FindOwnRoute"/>), the one whose exit for that route is
    /// nearest to the ship, the first in list order on ties; none: the ship stays where it is.
    /// </summary>
    public virtual (Harbour Harbour, ShipRoute Route)? FindHomeRoute(in FerryContext c)
    {
        if (Below is { } below) return below.FindHomeRoute(c);
        var navy = c.Navy;
        var s = c.Ship;
        (Harbour, ShipRoute)? best = null;
        int bestDistance = int.MaxValue;
        foreach (var h in navy.Harbours)
        {
            if (h.Owner != s.Owner || Top.FindOwnRoute(c, h) is not { } exit) continue;
            int d = HexGrid.Distance(exit.Cell, s.Movement.Cell);
            if (d < bestDistance && navy.RouteById(exit.Route) is { } r)
            {
                best = (h, r);
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Harbor::FindOwnRouteForShip</c> S 005b4c50: the first exit of the harbour whose route has both ends owned by the ship's
    /// player and takes a ferry of it (<see cref="SeaRoutes.CanPlayerAssignShip"/>; the original's water-body test compares the
    /// ship's cell with itself: always true).
    /// </summary>
    protected virtual HarbourExit? FindOwnRoute(in FerryContext c, Harbour h)
    {
        if (Lower is { } lower) return lower.FindOwnRoute(c, h);
        var navy = c.Navy;
        foreach (var e in h.Exits)
        {
            if (navy.RouteById(e.Route) is not { } r) continue;
            if (navy.HarbourById(r.HarbourA)?.Owner != c.Ship.Owner || navy.HarbourById(r.HarbourB)?.Owner != c.Ship.Owner) continue;
            if (navy.SeaRoutes.CanPlayerAssignShip(r, c.Ship.Owner, ferry: true)) return e;
        }
        return null;
    }

    /// <summary>
    /// <c>HarborExit::FindNearestFreeDockingPosition</c> S 005bc060: the docking positions in order; one occupied by a ship of
    /// the same player → none; of the free ones the nearest to the ship's cell, the first on ties.
    /// </summary>
    public virtual DockingPosition? FindDock(in FerryContext c, HarbourExit exit)
    {
        if (Below is { } below) return below.FindDock(c, exit);
        DockingPosition? best = null;
        int bestDistance = int.MaxValue;
        foreach (var d in exit.Docks)
        {
            if (d.Ship.IsValid)
            {
                if (c.Navy.ShipById(d.Ship) is { } other && other.Owner == c.Ship.Owner) return null;
                continue;
            }
            int distance = HexGrid.Distance(d.Cell, c.Ship.Movement.Cell);
            if (distance < bestDistance)
            {
                best = d;
                bestDistance = distance;
            }
        }
        return best;
    }
}
