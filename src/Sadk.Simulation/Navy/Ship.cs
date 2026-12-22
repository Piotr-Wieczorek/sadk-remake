using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Settlers.Kernels;
using Core.Game.Village.Orders;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>EShipState</c> (<c>Ship +0x28</c>, navy.md §2.4; names of 0..4 from the debug overlay strings S 0061a5c0).
/// </summary>
[ModApi]
public static class ShipStates
{
    public const int SearchShipRoute = 0, WaitForPassengers = 1, Loading = 2, Unloading = 3, Expedition = 4, MilitaryMission = 5,
        Sinking = 6, Sunk = 7, SinkScheduled = 8;
}

/// <summary>
/// <c>ENavyMovementState</c> (<c>Movement +0xa4</c>, navy.md §2.6; the names are the remake's).
/// </summary>
[ModApi]
public static class ShipMoveStates
{
    // set by Movement::MoveToHarbor S 005b97f0 and Movement::AdvanceRouteLeg S 005b99d0 (navy.md §3.4)
    public const int Idle = 0, ToRouteEntry = 1, AlongRoute = 2, ToDock = 3, AtHarbour = 4;
}

/// <summary>
/// A ship's movement (<c>NNavy::Movement</c>, 0xa8 bytes, vftable S 007eb4ec, derived from <c>NMovement::Base</c>; navy.md §2.6):
/// the cells of the base, its interpolator, the path (<c>NNavy::Path</c>: the cells stored reversed, popped from the end), the
/// stop request, the reserved anchorage, the harbour it is docked at or heading for, the route, the anchorage search cooldown
/// and the route state. The rules are <see cref="ShipNavigation"/>'s.
/// </summary>
[ModApi]
public sealed class ShipMovement
{
    /// <summary>
    /// +0x04: the ship's cell.
    /// </summary>
    public MapPos Cell { get; internal set; }

    /// <summary>
    /// +0x0c: the destination of the current move.
    /// </summary>
    public MapPos Target { get; internal set; }

    /// <summary>
    /// +0x14: the cell being sailed to; (−1, −1) before the first step.
    /// </summary>
    public MapPos Next { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0x1c: progress (−1 = not under way), carry and step rate, float32.
    /// </summary>
    public Interpolator Interpolator { get; } = new();

    /// <summary>
    /// +0x30 (<c>NMovement::PathBase</c> cells, +0x0c): destination first, the start last.
    /// </summary>
    public List<MapPos> Path { get; } = new();

    /// <summary>
    /// Path +0x18: the index of the cell popped last.
    /// </summary>
    public uint PathIndex { get; internal set; }

    /// <summary>
    /// Path +0x1c: the last plan found a path.
    /// </summary>
    public bool PathValid { get; internal set; }

    /// <summary>
    /// Path +0x1d: set by a new plan, cleared when a cell is reached.
    /// </summary>
    public bool PathNew { get; internal set; }

    /// <summary>
    /// Path +0x04: a plan was made and not reset.
    /// </summary>
    public bool PathActive { get; internal set; }

    /// <summary>
    /// +0x54: stop at the next cell; cleared only when the next path is planned.
    /// </summary>
    public bool Interrupted { get; internal set; }

    /// <summary>
    /// +0x58: the anchorage this ship reserved (grid bit 0x10000); (−1, −1) none.
    /// </summary>
    public MapPos MarkedTile { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0x60: the harbour the ship is docked at or heading for.
    /// </summary>
    public EntityId TargetHarbour { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x80: the route the ship is assigned to.
    /// </summary>
    public EntityId Route { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0xa0: ticks until the next anchorage search.
    /// </summary>
    public int AnchorSearchCooldown { get; internal set; }

    /// <summary>
    /// +0xa4: <see cref="ShipMoveStates"/>.
    /// </summary>
    public int State { get; internal set; }

    /// <summary>
    /// The direction of the last step begun, for the presentation's heading (0 until the first step).
    /// </summary>
    public int Heading { get; internal set; }

    /// <summary>
    /// Under way: <c>progress &gt;= 0</c>.
    /// </summary>
    public bool UnderWay => Interpolator.IsMoving;

    /// <summary>
    /// Lying still: not under way and the route state 0 or 4 (S 005bb500, S 005bb010, S 005b3450).
    /// </summary>
    public bool LyingStill => !UnderWay && State is ShipMoveStates.Idle or ShipMoveStates.AtHarbour;
}

/// <summary>
/// A ship (<c>NNavy::Ship</c>, 0x50 bytes, vftable S 007eb56c, navy.md §2.4) with its parts flattened (navy.md §9): the construction
/// (+0x20, §2.5), the movement (+0x24), the state and its counter, the expedition (+0x30, §2.8), the name number, the cargo
/// (+0x38, §2.7), the condition (+0x3c) and the military mission (+0x40, §2.9), and the sinking timer (+0x44, not saved). Its cell
/// is the movement's cell.
/// <para>
/// Its state by role (mod-surface.md P14): <see cref="ShipNumber"/> and <see cref="Type"/> are identity; the route and the
/// harbour it docks at are links (<see cref="ShipNavigation.SetRoute"/>, <see cref="ShipNavigation.ClearRoute"/>,
/// <see cref="HarbourLinks.LinkMovementDocking"/>, <see cref="HarbourLinks.UnlinkMovementDocking"/>), as are its builder and
/// shipyard and its mission's fight (<see cref="NavySystem.LinkMilitaryFight"/>, <see cref="NavySystem.UnlinkMilitaryFight"/>);
/// <see cref="State"/>, <see cref="ExpeditionState"/> and <see cref="MilitaryState"/> are transitions
/// (<see cref="FerryContext.Enter"/>, <see cref="ExpeditionContext.Enter"/>, <see cref="MissionContext.Enter"/>), as are
/// <see cref="ExpeditionActive"/> and <see cref="MilitaryActive"/> (<see cref="Expeditions.AssignNearestIdleShip"/>,
/// <see cref="Expeditions.ReleaseAndDeactivate"/>, <see cref="NavySystem.ActivateMilitary"/>, <see cref="NavySystem.FinishMilitary"/>)
/// and the sinking with its timer (<see cref="NavySystem.BeginSinking"/>, the type's <c>SinkingTime</c>);
/// <see cref="StateCountdown"/> and <see cref="Condition"/> are counters of the ferry's states (<c>navy.ferry</c>'s handlers run
/// them); the movement's cells and path flags are the navigation's (<see cref="ShipNavigation"/>). None is free state, so none
/// has a public setter.
/// </para>
/// </summary>
[ModApi]
public sealed partial class Ship : MapEntity, IShipView
{
    public override EntityKind Kind => EntityKind.Ship;

    // ── Construction (+0x20, NNavy::Construction 0x58) ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Construction +0x48</c>: the planking phase, 1 → 0. A source of the ship's render inputs: a change marks the ship
    /// (<see cref="NavySystem.MarkRenderInputs"/>).
    /// </summary>
    public float RemainingMain
    {
        get => remainingMain;
        internal set
        {
            if (remainingMain == value) return;
            remainingMain = value;
            Navy?.MarkRenderInputs(this);
        }
    }

    float remainingMain = 1f;

    /// <summary>
    /// <c>Construction +0x4c</c>: the frame phase, 1 → 0, consumed first. A change marks the ship as
    /// <see cref="RemainingMain"/> does.
    /// </summary>
    public float RemainingFrame
    {
        get => remainingFrame;
        internal set
        {
            if (remainingFrame == value) return;
            remainingFrame = value;
            Navy?.MarkRenderInputs(this);
        }
    }

    float remainingFrame = 1f;

    /// <summary>
    /// <c>Construction +0x08</c>: the constructor working on the ship.
    /// </summary>
    public EntityId Constructor { get; internal set; } = EntityId.None;

    /// <summary>
    /// <c>Construction +0x28</c>: the ship-building site.
    /// </summary>
    public EntityId Shipyard { get; internal set; } = EntityId.None;

    /// <summary>
    /// <c>Construction +0x50</c>: the shore cell where the constructor hammers; (−1, −1) for a ship not built at a site.
    /// </summary>
    public MapPos BuildCell { get; internal set; } = MapPos.None;

    /// <summary>
    /// Finished: both remaining-work values ≤ 0 (S 005bb500, S 0059cae0).
    /// </summary>
    public bool Finished => RemainingMain <= 0f && RemainingFrame <= 0f;

    // ── Movement (+0x24), state (+0x28), counter (+0x2c) ───────────────────────────────────────────────────────────

    /// <summary>
    /// +0x24.
    /// </summary>
    public ShipMovement Movement { get; } = new();

    /// <summary>
    /// +0x28: <see cref="ShipStates"/>. A change marks the ship as <see cref="RemainingMain"/> does.
    /// </summary>
    public int State
    {
        get => state;
        internal set
        {
            if (state == value) return;
            state = value;
            Navy?.MarkRenderInputs(this);
        }
    }

    int state;

    /// <summary>
    /// +0x2c: the state machine's counter (counts up in states 0..2, down in 8).
    /// </summary>
    public int StateCountdown { get; internal set; }

    // ── Expedition (+0x30, NNavy::Expedition 0x50) ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Expedition +0x08</c>.
    /// </summary>
    public bool ExpeditionActive { get; internal set; }

    /// <summary>
    /// <c>Expedition +0x4c</c>: <c>EExpeditionState</c> 0, 2..8 (<see cref="ExpeditionStates"/>, a mod's a
    /// <see cref="ModState"/>), set by <see cref="ExpeditionContext.Enter"/> and the expedition's operations
    /// (<see cref="Expeditions.AssignNearestIdleShip"/>).
    /// </summary>
    public int ExpeditionState { get; internal set; }

    /// <summary>
    /// <c>Expedition +0x38</c>: the soldiers that answered the order.
    /// </summary>
    public List<EntityId> ExpeditionUnits { get; } = new();

    /// <summary>
    /// <c>Expedition +0x0c</c> (<c>NVillage::OrderContainer</c>): the open soldier orders linked to the ship.
    /// </summary>
    public List<SettlerOrder> ExpeditionOrders { get; } = new();

    // ── Name (+0x34) ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// +0x34: the name number 0..20.
    /// </summary>
    public uint ShipNumber { get; internal set; }

    int IShipView.ShipNumber => (int)ShipNumber;

    // ── Cargo (+0x38, ai::navy::NavyCargo 0x30) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NavyCargo +0x04</c>: the packages aboard, in loading order.
    /// </summary>
    public List<EntityId> Packages { get; } = new();

    /// <summary>
    /// <c>NavyCargo +0x1c</c>: every settler linked to the ship, aboard or still on the way.
    /// </summary>
    public List<EntityId> Settlers { get; } = new();

    // ── The type (the remake's) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ship's type (<see cref="NavySystem.Types"/>, docs/remake/mods.md §14.6): its speed, cargo, wait, sinking and
    /// construction times and its expedition's building, which the rules read here where the original read the one ship
    /// configuration. The base type for every ship of the base game; a mod's type comes from the shipyard that names it
    /// (<see cref="Sadk.Engine.Content.ShipTypeDef.Shipyards"/>) or <see cref="NavySystem.CreateShip(int, MapPos, ShipType)"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public new ShipType Type => type ?? OwnNavy.BaseType;

    // null for the base type, which neither the save nor the state hash names
    ShipType? type;

    internal void SetType(ShipType? value) => type = value is { IsBase: false } ? value : null;

    /// <summary>
    /// Whether the ship is of a mod's type (the save's tail and the state hash name it).
    /// </summary>
    internal ShipType? ModType => type;

    // ── Condition (+0x3c), military (+0x40), sinking timer (+0x44) ─────────────────────────────────────────────────

    /// <summary>
    /// <c>NavyCondition +0x04</c>: 100 at the start.
    /// </summary>
    public int Condition { get; internal set; } = 100;

    /// <summary>
    /// <c>Military +0x08</c>.
    /// </summary>
    public bool MilitaryActive { get; internal set; }

    /// <summary>
    /// <c>Military +0x40</c>: the mission state (<see cref="MissionStates"/>, a mod's a <see cref="ModState"/>), set by
    /// <see cref="MissionContext.Enter"/> and the mission's operations (<see cref="NavySystem.ActivateMilitary"/>).
    /// </summary>
    public int MilitaryState { get; internal set; }

    /// <summary>
    /// <c>Military +0x0c</c>: the mission's soldiers.
    /// </summary>
    public List<EntityId> MilitarySoldiers { get; } = new();

    /// <summary>
    /// <c>Military +0x20</c>: the fight the mission serves.
    /// </summary>
    public EntityId MilitaryFight { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x44: the sinking timer's id; −1 none. Not saved.
    /// </summary>
    public int SinkTimerId { get; internal set; } = -1;

    /// <summary>
    /// +0x48: the sinking timer's ticks left, the only field counted down and tested.
    /// </summary>
    public int SinkTimerLeft { get; internal set; }

    /// <summary>
    /// +0x4c: the sinking timer's initial count; written by <c>BeginSinking</c> only.
    /// </summary>
    public int SinkTimerInitial { get; internal set; }

    MapPos IShipView.BuildCell => BuildCell;

    EntityId IShipView.Route => Movement.Route;
    EntityId IShipView.Shipyard => Shipyard;
    bool IShipView.LyingStill => Movement.LyingStill;
    IReadOnlyList<EntityId> IShipView.Packages => Packages;
    IReadOnlyList<EntityId> IShipView.CargoSettlers => Settlers;
    IReadOnlyList<EntityId> IShipView.MilitarySoldiers => MilitarySoldiers;
    IReadOnlyList<EntityId> IShipView.ExpeditionUnits => ExpeditionUnits;
    IReadOnlyList<Sadk.Engine.Registry.RegistryEntry> IShipView.ExpeditionOrders => ExpeditionOrders.Select(o => o.Good).ToArray();

    bool IShipView.CargoEmpty => CargoEmptyCache;

    /// <summary>
    /// <see cref="IShipView.CargoEmpty"/>, kept by the navy after each tick (no package and no settler aboard).
    /// </summary>
    internal bool CargoEmptyCache { get; set; } = true;

    /// <summary>
    /// The last motion sample handed out (<see cref="NavySystem.CollectMotion"/>).
    /// </summary>
    internal MotionSample? LastSample { get; set; }

    /// <summary>
    /// The render inputs the stream announced last (<see cref="NavySystem.AnnounceRenderInputs"/>, docs/remake/mod-api.md §5.3):
    /// the presentation's bookkeeping, neither saved nor hashed; a new ship's (<c>default</c>) has announced nothing.
    /// </summary>
    internal Sadk.Engine.Simulation.ReadModel.StreamSlot<ShipRenderInputs> InputsSlot;

    /// <summary>
    /// The ship waits in the navy's marked list for the next announcement (<see cref="NavySystem.MarkRenderInputs"/>): bookkeeping
    /// as <see cref="InputsSlot"/>.
    /// </summary>
    internal bool RenderMarked { get; set; }

    public override EntityAdded Added(AddReason reason)
    {
        // the presentation makes the ship again with its added event: its render inputs are announced anew
        InputsSlot = default;
        Navy?.MarkRenderInputs(this);
        return base.Added(reason);
    }

    internal void SyncCell()
    {
        Cell = Movement.Cell;
        FinePos = Cell.SampleVertex;
    }

    public override string ToString() => $"ship {Id} of {Owner} at {Cell}, state {State}";
}
