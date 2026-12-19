using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// What an expedition does on its ship's still ticks (<c>NNavy::Expedition::Update</c> S 005b8ac0), called by the ferry in ship
/// state 4 (<see cref="ShipFerry"/>), with the expedition building (<c>ShipConfig::GetExpeditionBuilding</c> S 00555510) and its
/// position at a harbour (<c>Expedition::FindBuildingPosition</c> S 005b7e50); registered by name
/// (<see cref="ExpeditionAttribute"/>). Extend it through <see cref="ShipExpedition"/>.
/// </summary>
[ModApi]
[Slot(NavyNames.ExpeditionRegistry, Pieces = true)]
public interface IShipExpedition
{
    /// <summary>
    /// One still tick of a ship's expedition; true when the expedition is over (the ferry then puts the ship to waiting on its
    /// route, or to searching without one).
    /// </summary>
    bool Update(in ExpeditionContext c);

    /// <summary>
    /// The building the expedition founds its colony with, or null (the original's fatal error).
    /// </summary>
    RegistryEntry? BuildingType(in ExpeditionContext c);

    /// <summary>
    /// Where <paramref name="player"/>'s building of the type stands at the harbour; (−1, −1) when nowhere. Asked without a ship
    /// too (<see cref="Expeditions.FindBuildingPosition(Harbour, BuildingDef, int)"/>).
    /// </summary>
    MapPos FindBuildingPosition(NavySystem navy, Harbour harbour, BuildingDef type, int player);
}

/// <summary>
/// The navy and a ship with its expedition.
/// </summary>
[ModApi]
public readonly record struct ExpeditionContext(NavySystem Navy, Ship Ship)
{
    /// <summary>
    /// The ship's route (<c>Movement +0x80</c>), or null.
    /// </summary>
    public ShipRoute? Route => Navy.RouteById(Ship.Movement.Route);

    /// <summary>
    /// The harbour the ship lies at or sails to (<c>Movement +0x60</c>), or null: on the way out the target, in state 7 and 8
    /// the start harbour.
    /// </summary>
    public Harbour? Target => Navy.HarbourById(Ship.Movement.TargetHarbour);

    /// <summary>
    /// The expedition enters a state: one of <see cref="ExpeditionStates"/>, or a mod's own from
    /// <see cref="ShipExpedition.FirstModState"/>. Only the state changes, as the original's transitions change only it; the
    /// expedition's activity is <see cref="Expeditions.AssignNearestIdleShip"/>'s and <see cref="Expeditions.ReleaseAndDeactivate"/>'s.
    /// </summary>
    public void Enter(int state) => Ship.ExpeditionState = state;
}

/// <summary>
/// What an expedition does on arriving at its target harbour (<c>NNavy::Expedition::Update</c> S 005b8ac0 state 4).
/// </summary>
[ModApi]
public enum ExpeditionArrival
{
    /// <summary>
    /// <c>!Ship waiting for Orders</c>, state 5: the harbour is open for a colony.
    /// </summary>
    WaitForOrders,

    /// <summary>
    /// <c>!Harbor is already captured!</c>, state 7: the harbour is owned.
    /// </summary>
    Captured,

    /// <summary>
    /// <c>!No Valid Position for Building found!</c>, state 7: the harbour has no room for the expedition building (the
    /// original's message of state 6, given on arrival).
    /// </summary>
    NoPosition,
}

/// <summary>
/// Registers a ship's expedition (<see cref="IShipExpedition"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class ExpeditionAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The base game's expedition, <see cref="NavyNames.Expedition"/>: <c>NNavy::Expedition::Update</c> S 005b8ac0 (navy.md §3.10,
/// navy-and-military.md §6) with one virtual handler per state of the original's switch (<see cref="UpdateState"/>), the
/// arrival (<see cref="ArrivalAt"/>), the founding (<see cref="FoundColony"/>, <see cref="PlaceColonyBuilding"/>), the building
/// (<see cref="BuildingType"/>, S 00555510) and its position (<see cref="FindBuildingPosition"/>, S 005b7e50). The loading steps
/// the states call are the navy's operations (<see cref="Expeditions"/>).
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the expedition
/// before it (a constructor taking <see cref="IShipExpedition"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every
/// step of the mods below it that it does not override (<c>base.Step</c> goes one mod down). Its own states are numbered from
/// <see cref="FirstModState"/>: it enters one (<see cref="ExpeditionContext.Enter"/>), handles it in an override of
/// <see cref="UpdateState"/>, passing every other state to the base, and answers false in <see cref="ReturnsOnOwnRoute"/> for
/// a state that goes on when both route ends are the player's. What a state needs to remember lives in the mod's own system;
/// the state number is the ship's and saved with it.
/// </para>
/// <para>
/// Completeness: S 005b8ac0 complete (one crash guard marked [deviation: crash]); S 005b7e50 complete; S 00555510 complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(NavyNames.Expedition)]
public class ShipExpedition : StackedPiece<ShipExpedition, IShipExpedition>, IShipExpedition
{
    /// <summary>
    /// The base game's expedition (or a mod's that replaces it).
    /// </summary>
    public ShipExpedition() { }

    /// <summary>
    /// An expedition over the one registered before it.
    /// </summary>
    protected ShipExpedition(IShipExpedition below) : base(below) { }

    /// <summary>
    /// The first state number a mod's expedition may use; the original's are 0 and 2..8 (<see cref="ExpeditionStates"/>).
    /// </summary>
    public const int FirstModState = 0x100;

    /// <summary>
    /// <c>NNavy::Expedition::Update</c> S 005b8ac0 (navy.md §3.10), on still ticks in ship state 4; true when the expedition is
    /// over. Nothing while inactive or not lying still. In a state that <see cref="ReturnsOnOwnRoute"/> (all but 7 and 8), both
    /// route ends the player's → 7; then the state's handler (<see cref="UpdateState"/>).
    /// </summary>
    public virtual bool Update(in ExpeditionContext c)
    {
        if (Below is { } below) return below.Update(c);
        var s = c.Ship;
        if (!s.ExpeditionActive || !s.Movement.LyingStill) return false;
        var top = Top;
        if (top.ReturnsOnOwnRoute(c, s.ExpeditionState) && c.Route is { } r && c.Navy.SeaRoutes.OwnsBothEnds(r, s.Owner))
            c.Enter(ExpeditionStates.Return);
        return top.UpdateState(c, s.ExpeditionState);
    }

    /// <summary>
    /// Whether an expedition in the state turns back (7) when both route ends are the player's: every state but
    /// <c>Return</c> (7) and <c>WaitReturnIdle</c> (8).
    /// </summary>
    protected virtual bool ReturnsOnOwnRoute(in ExpeditionContext c, int state) =>
        Lower?.ReturnsOnOwnRoute(c, state) ?? state is not (ExpeditionStates.Return or ExpeditionStates.WaitReturnIdle);

    /// <summary>
    /// The switch of S 005b8ac0 over the expedition's state: 0 sail to the start harbour → 2; 2 unload, idle → 3; 3 gather,
    /// ready → sail to the other end → 4; 4 explore radius 10 around the target, then the arrival (<see cref="ArrivalAt"/>) → 5
    /// or 7; 5 wait, captured → 7; 6 owned → 5, else found the colony, no position → 7; 7 release units and orders, sail to the
    /// start harbour → 8; 8 unload, idle → <see cref="Expeditions.Finish"/>, over. Any other state: nothing.
    /// </summary>
    protected virtual bool UpdateState(in ExpeditionContext c, int state)
    {
        if (Lower is { } lower) return lower.UpdateState(c, state);
        var top = Top;
        switch (state)
        {
            case ExpeditionStates.SailToStart: return top.OnSailToStart(c);
            case ExpeditionStates.WaitStartIdle: return top.OnWaitStartIdle(c);
            case ExpeditionStates.GatherCargo: return top.OnGatherCargo(c);
            case ExpeditionStates.SailToTarget: return top.OnSailToTarget(c);
            case ExpeditionStates.WaitingForOrders: return top.OnWaitingForOrders(c);
            case ExpeditionStates.FoundColony: return top.OnFoundColony(c);
            case ExpeditionStates.Return: return top.OnReturn(c);
            case ExpeditionStates.WaitReturnIdle: return top.OnWaitReturnIdle(c);
        }
        return false;
    }

    /// <summary>
    /// State 0: to the start harbour (<see cref="Expeditions.ChooseStartHarbour"/>) → 2.
    /// </summary>
    protected virtual bool OnSailToStart(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnSailToStart(c);
        var s = c.Ship;
        // [deviation: crash] S 005b8ac0: the original sails to ChooseStartHarbor's result unchecked; with no own end the ship
        // stays
        if (c.Navy.Expeditions.ChooseStartHarbour(s) is { } start) c.Navy.Navigation.MoveToHarbour(s, start);
        c.Enter(ExpeditionStates.WaitStartIdle);
        return false;
    }

    /// <summary>
    /// State 2: one unload step; idle → 3.
    /// </summary>
    protected virtual bool OnWaitStartIdle(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnWaitStartIdle(c);
        if (!c.Navy.Cargo.UnloadStep(c.Ship)) c.Enter(ExpeditionStates.GatherCargo);
        return false;
    }

    /// <summary>
    /// State 3: one gathering step (<see cref="Expeditions.GatherCargo"/>); ready → to the other route end → 4.
    /// </summary>
    protected virtual bool OnGatherCargo(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnGatherCargo(c);
        var s = c.Ship;
        if (c.Navy.Expeditions.GatherCargo(s))
        {
            c.Navy.Navigation.SailToOppositeRouteEnd(s);
            c.Enter(ExpeditionStates.SailToTarget);
        }
        return false;
    }

    /// <summary>
    /// State 4, arrived: radius 10 explored around the target harbour (<see cref="Expeditions.ArrivalExploreRadius"/>), then the
    /// arrival's message and state (<see cref="ArrivalAt"/>). Nothing without a target harbour.
    /// </summary>
    protected virtual bool OnSailToTarget(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnSailToTarget(c);
        if (c.Target is not { } target) return false;
        var s = c.Ship;
        var expeditions = c.Navy.Expeditions;
        c.Navy.Map.ExploreArea(target.Cell, Expeditions.ArrivalExploreRadius, s.Owner);
        switch (Top.ArrivalAt(c, target))
        {
            case ExpeditionArrival.WaitForOrders:
                expeditions.ExpeditionMessage(s, "!Ship waiting for Orders");
                c.Enter(ExpeditionStates.WaitingForOrders);
                break;
            case ExpeditionArrival.NoPosition:
                expeditions.ExpeditionMessage(s, "!No Valid Position for Building found!");
                c.Enter(ExpeditionStates.Return);
                break;
            default:
                expeditions.ExpeditionMessage(s, "!Harbor is already captured!");
                c.Enter(ExpeditionStates.Return);
                break;
        }
        return false;
    }

    /// <summary>
    /// What the expedition does at the harbour it arrived at (state 4): the base waits for orders at an unowned harbour, else it
    /// is captured.
    /// </summary>
    protected virtual ExpeditionArrival ArrivalAt(in ExpeditionContext c, Harbour harbour)
    {
        if (Lower is { } lower) return lower.ArrivalAt(c, harbour);
        return harbour.Owner == -1 ? ExpeditionArrival.WaitForOrders : ExpeditionArrival.Captured;
    }

    /// <summary>
    /// State 5, waiting for the order (<see cref="Expeditions.OrderPlayerExpeditionFoundColony"/>): the target harbour owned →
    /// <c>!Harbor is already captured!</c> → 7.
    /// </summary>
    protected virtual bool OnWaitingForOrders(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnWaitingForOrders(c);
        if (c.Target is { Owner: not -1 })
        {
            c.Navy.Expeditions.ExpeditionMessage(c.Ship, "!Harbor is already captured!");
            c.Enter(ExpeditionStates.Return);
        }
        return false;
    }

    /// <summary>
    /// State 6, ordered: the target harbour owned → 5 (no message); else the colony at the building position
    /// (<see cref="Expeditions.FindBuildingPosition(Ship)"/>, <see cref="FoundColony"/>), over; not founded →
    /// <c>!No Valid Position for Building found!</c> → 7.
    /// </summary>
    protected virtual bool OnFoundColony(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnFoundColony(c);
        var s = c.Ship;
        if (c.Target is { Owner: not -1 })
        {
            c.Enter(ExpeditionStates.WaitingForOrders);
            return false;
        }
        if (Top.FoundColony(c, c.Navy.Expeditions.FindBuildingPosition(s))) return true;
        c.Navy.Expeditions.ExpeditionMessage(s, "!No Valid Position for Building found!");
        c.Enter(ExpeditionStates.Return);
        return false;
    }

    /// <summary>
    /// State 7: units and orders released (<see cref="Expeditions.ReleaseUnitsAndOrders"/>), back to the start harbour → 8.
    /// </summary>
    protected virtual bool OnReturn(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnReturn(c);
        var s = c.Ship;
        c.Navy.Expeditions.ReleaseUnitsAndOrders(s);
        if (c.Navy.Expeditions.ChooseStartHarbour(s) is { } home) c.Navy.Navigation.MoveToHarbour(s, home);
        c.Enter(ExpeditionStates.WaitReturnIdle);
        return false;
    }

    /// <summary>
    /// State 8: one unload step; idle → <see cref="Expeditions.Finish"/>, over.
    /// </summary>
    protected virtual bool OnWaitReturnIdle(in ExpeditionContext c)
    {
        if (Lower is { } lower) return lower.OnWaitReturnIdle(c);
        var s = c.Ship;
        if (c.Navy.Cargo.UnloadStep(s)) return false;
        c.Navy.Expeditions.Finish(s);
        return true;
    }

    /// <summary>
    /// <c>ShipConfig::GetExpeditionBuilding</c> S 00555510 for the ship owner's tribe (<see cref="Expeditions.ExpeditionBuilding"/>).
    /// </summary>
    public virtual RegistryEntry? BuildingType(in ExpeditionContext c)
    {
        if (Below is { } below) return below.BuildingType(c);
        return c.Navy.Expeditions.ExpeditionBuilding(c.Ship.Owner);
    }

    /// <summary>
    /// <c>Expedition::FindBuildingPosition</c> S 005b7e50 (navy-and-military.md §6): hex rings 1 .. <c>territoryRange − 1</c> around
    /// the harbour (<c>MapRingIterator_Next</c> S 00600e90: each ring starts one step in direction 4 and walks the directions
    /// 0..5; the harbour cell itself is not tested); the first cell on the harbour's landmass whose entrance (one step in
    /// direction 1) is more than one cell from the harbour and where the building may stand for nobody with the player as the
    /// alternative owner, borders allowed (<c>GameQuery::CanPlaceBuildingAt</c>). None: (−1, −1).
    /// </summary>
    public virtual MapPos FindBuildingPosition(NavySystem navy, Harbour harbour, BuildingDef type, int player)
    {
        if (Below is { } below) return below.FindBuildingPosition(navy, harbour, type, player);
        var map = navy.Map;
        var h = harbour;
        // the original's (uint)(range - 1) loops forever for a range of 0; no ring is walked then
        int max = type.Military.TerritoryRange - 1;
        if (max < 1) return MapPos.None;
        int region = map.InMap(h.Cell) ? map.ContinentAt(h.Cell) : -1;
        int ring = 0, dir = 6, step = 0;
        var cur = h.Cell;
        while (Next())
        {
            if (map.InMap(cur) && map.ContinentAt(cur) == region && HexGrid.Distance(HexGrid.Step(cur, 1), h.Cell) > 1
                && map.Query.CanPlaceBuildingTypeAt(type, cur, -1, false, player, true))
                return cur;
        }
        return MapPos.None;

        bool Next()
        {
            if (dir > 5)
            {
                cur = HexGrid.Step(cur, 4);
                ring++;
                dir = 0;
                step = 0;
            }
            if (ring > max) return false;
            cur = HexGrid.Step(cur, dir);
            if (++step >= ring)
            {
                dir++;
                step = 0;
            }
            return true;
        }
    }

    /// <summary>
    /// Expedition state 6, founding (navy.md §3.10), in this order: the building position (none → false); the expedition
    /// building (<see cref="BuildingType"/>, <see cref="PlaceColonyBuilding"/>); the harbour's flag for its cell's owner
    /// (<see cref="HarbourLinks.PlaceFlagAndRevealExitsForCellOwner"/>); a street from the harbour cell to the building's
    /// entrance flag (the navy's planner, type 0); <c>Distances::UpdateBuilding</c>; each unit unlinked from the ship and, while
    /// the building wants a garrison, made its soldier, unlinked from the cargo and disembarked; each package aboard whose good
    /// the building still needs (<c>frameCost ++ cost</c>) discarded; <see cref="Expeditions.Finish"/>. True when founded.
    /// </summary>
    protected virtual bool FoundColony(in ExpeditionContext c, MapPos pos)
    {
        if (Lower is { } lower) return lower.FoundColony(c, pos);
        var navy = c.Navy;
        var s = c.Ship;
        if (pos.X == -1) return false;
        if (Top.BuildingType(c) is not { } typeEntry || navy.Village is null) return false;
        var b = Top.PlaceColonyBuilding(c, pos, typeEntry);
        if (b is null) return false;
        if (c.Target is { } h)
        {
            navy.HarbourLinks.PlaceFlagAndRevealExitsForCellOwner(h);
            if (navy.Net is { } net && net.FlagById(b.EntranceFlag) is { } entrance)
            {
                var planner = navy.SeaRoutes.PlannerFor(net, s.Owner);
                planner.BuildStreet(h.Cell, StreetType.Land);
                planner.ExtendTo(entrance.Cell);
                var path = planner.TakePath();
                net.BuildStreet(s.Owner, path, StreetType.Land);
            }
        }
        var military = navy.World.TryGetSystem<MilitarySystem>(out var ms) ? ms : null;
        military?.EnemyDistances.UpdateBuildingDistances(b);
        var cargo = navy.Cargo;
        foreach (var id in s.ExpeditionUnits.ToArray())
        {
            if (cargo.SettlerOf(id) is not { } unit)
            {
                s.ExpeditionUnits.Remove(id);
                continue;
            }
            Expeditions.UnlinkShipUnit(unit, s);
            if (military is not null && military.Garrisons.WantedGarrison(b) != 0 && unit is Soldier soldier)
            {
                military.Garrisons.LinkSoldier(b, soldier);
                ShipCargo.UnlinkCargoSettler(s, unit);
                cargo.DisembarkAt(unit, s);
            }
        }
        var cost = Expeditions.BuildingCost(b.Definition);
        foreach (var id in s.Packages.ToArray())
        {
            if (cargo.PackageOf(id) is not { } p) continue;
            int i = cost.FindIndex(x => ReferenceEquals(x.Good, p.Good) && x.Count > 0);
            if (i < 0) continue;
            Expeditions.RemoveAmount(cost, p.Good, 1);
            navy.Transport!.DiscardCargoPackage(s, p);
        }
        navy.Expeditions.Finish(s);
        return true;
    }

    /// <summary>
    /// The colony's building placed at the position (<c>NVillage::System::PlaceExpeditionBuilding</c> S 0055a820,
    /// <see cref="VillageSystem.PlaceExpeditionBuilding"/>), or null when it cannot be.
    /// </summary>
    protected virtual Building? PlaceColonyBuilding(in ExpeditionContext c, MapPos pos, RegistryEntry type)
    {
        if (Lower is { } lower) return lower.PlaceColonyBuilding(c, pos, type);
        return c.Navy.Village?.PlaceExpeditionBuilding(c.Ship.Owner, pos, type);
    }
}
