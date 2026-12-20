namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation and the panels read of one ship (<c>NNavy::Ship</c>, navy.md §2.4; sim-boundary.md §6.1): what the
/// original's renderer reads of the logic (navy.md §9, "Rendering needs"): its state, whether it is finished, the two
/// remaining-work values and the cell the constructor hammers at, whether its cargo is empty, its name number. Its position
/// comes as motion samples (<see cref="IMotionSource"/>).
/// </summary>
[ModApi]
public interface IShipView : IEntityView
{
    /// <summary>
    /// <c>EShipState</c> (<c>Ship +0x28</c>): 0 idle, 1 waiting for passengers, 2 loading, 3 unloading, 4 expedition, 5 military
    /// mission, 6 sinking, 7 sunk, 8 sinking scheduled.
    /// </summary>
    int State { get; }

    /// <summary>
    /// Both remaining-work values are at or below 0 (<c>Construction</c>, navy.md §2.5): the ship is no longer on the slipway.
    /// </summary>
    bool Finished { get; }

    /// <summary>
    /// <c>Construction +0x4c</c>, the frame phase: 1 → 0, consumed first.
    /// </summary>
    float RemainingFrame { get; }

    /// <summary>
    /// <c>Construction +0x48</c>, the planking phase: 1 → 0.
    /// </summary>
    float RemainingMain { get; }

    /// <summary>
    /// <c>Construction +0x50</c>: the shore cell the constructor hammers at; (−1, −1) for a ship not built at a site.
    /// </summary>
    MapPos BuildCell { get; }

    /// <summary>
    /// <c>NavyCargo::IsEmpty</c> S 005bcc60: no package and no settler aboard.
    /// </summary>
    bool CargoEmpty { get; }

    /// <summary>
    /// <c>Ship +0x34</c>: the name number 0..20; the name key is <c>"!" + tribe name + "ShipName" + number</c>
    /// (<c>Ship::GetNameKey</c> S 005bb8b0).
    /// </summary>
    int ShipNumber { get; }

    /// <summary>
    /// <c>NavyCondition +0x04</c>: 100 at the start, −100 once sinking.
    /// </summary>
    int Condition { get; }

    /// <summary>
    /// <c>Movement +0x80</c> (<c>ReferenceShipRoute</c>): the route the ship is assigned to, none without one. A selected ship
    /// on a route selects the route (<c>MenuSelection_MakeUniqueFromState</c> S 00615a10).
    /// </summary>
    EntityId Route { get; }

    /// <summary>
    /// <c>Construction +0x28</c>: the ship-building site while the ship is on its slipway, none after the launch.
    /// </summary>
    EntityId Shipyard { get; }

    /// <summary>
    /// Lying still: not under way (the interpolator's progress below 0) and the route state 0 or 4 (S 005bb500); the ship-route
    /// box shows the loading state only then (<c>InfoBoxShipRoute::Update</c> S 0063cb70).
    /// </summary>
    bool LyingStill { get; }

    /// <summary>
    /// <c>Expedition +0x08</c>: an expedition drives the ship.
    /// </summary>
    bool ExpeditionActive { get; }

    /// <summary>
    /// <c>Expedition +0x4c</c>: the expedition's state (navy.md §3.10: 0 sail to the start, 2 unload, 3 gather, 4 sail to the
    /// target, 5 wait for orders, 6 found, 7 return, 8 unload and finish).
    /// </summary>
    int ExpeditionState { get; }

    /// <summary>
    /// <c>Military +0x08</c>: a sea attack drives the ship.
    /// </summary>
    bool MilitaryActive { get; }

    /// <summary>
    /// <c>NavyCargo +0x04</c>: the packages aboard, in loading order.
    /// </summary>
    IReadOnlyList<EntityId> Packages { get; }

    /// <summary>
    /// <c>NavyCargo +0x1c</c>: every settler linked to the cargo, aboard or still on the way.
    /// </summary>
    IReadOnlyList<EntityId> CargoSettlers { get; }

    /// <summary>
    /// <c>Military +0x0c</c>: the soldiers of the sea attack.
    /// </summary>
    IReadOnlyList<EntityId> MilitarySoldiers { get; }

    /// <summary>
    /// <c>Expedition +0x38</c>: the soldiers that answered the expedition's order.
    /// </summary>
    IReadOnlyList<EntityId> ExpeditionUnits { get; }

    /// <summary>
    /// <c>Expedition +0x0c</c>: the settler types of the expedition's open orders (<c>SettlerOrder +0x48</c>), in order.
    /// </summary>
    IReadOnlyList<Registry.RegistryEntry> ExpeditionOrders { get; }
}

/// <summary>
/// What the presentation reads of a sea route (<c>ai::navy::NavyShipRoute</c>, navy.md §2.3): its two harbours (whose owners are
/// their entity views' <see cref="IEntityView.Owner"/>), the ships assigned to it in assignment order, and its path. Its cell is
/// the path's first cell.
/// </summary>
[ModApi]
public interface IShipRouteView : IEntityView
{
    /// <summary>
    /// +0x18: the harbour at <c>path[0]</c>, none without one.
    /// </summary>
    EntityId HarbourA { get; }

    /// <summary>
    /// +0x38: the harbour at the last path cell, none without one.
    /// </summary>
    EntityId HarbourB { get; }

    /// <summary>
    /// +0x58: the ships assigned to the route, in assignment order.
    /// </summary>
    IReadOnlyList<EntityId> Ships { get; }

    /// <summary>
    /// +0x88: the cells from A's exit to B's exit.
    /// </summary>
    IReadOnlyList<MapPos> Path { get; }
}

/// <summary>
/// What the drawing reads of a logic ship besides its motion (docs/remake/sim-boundary.md §4.4, §6.2): the original's render
/// ship reads these of the logic ship every tick (<c>S2CG::Ship::Update</c> S 006a54c0: the state for the sinking clip, the
/// two remaining-work values for the slipway's frame and the hull's fade). The simulation hands them over as a value
/// (<see cref="ShipRenderInputsChanged"/>), so the presentation keeps them with its ship and reads nothing of the world.
/// </summary>
/// <param name="State"><see cref="IShipView.State"/> (<c>EShipState</c>)</param>
/// <param name="RemainingMain"><see cref="IShipView.RemainingMain"/>, the planking phase</param>
/// <param name="RemainingFrame"><see cref="IShipView.RemainingFrame"/>, the frame phase</param>
[ModApi(Since = "0.3")]
public readonly record struct ShipRenderInputs(int State, float RemainingMain, float RemainingFrame)
{
    /// <summary>
    /// <see cref="IShipView.Finished"/>: both remaining-work values are at or below 0.
    /// </summary>
    public bool Finished => RemainingMain <= 0f && RemainingFrame <= 0f;
}

/// <summary>
/// A ship's render inputs changed (docs/remake/sim-boundary.md §4.4, §5.1): emitted after the tick's systems (and at the end
/// of the world's build, and after the commands of a gap between two ticks) for every ship whose
/// <see cref="ShipRenderInputs"/> differ from those it last announced; a new ship announces its own. While a ship is built its
/// remaining work changes with the work, so the event comes in every tick its constructor works. It reaches the tick record's
/// consumers, not the in-tick handlers (<see cref="World.On{T}"/>).
/// </summary>
/// <param name="Ship">the ship</param>
/// <param name="Inputs">its inputs at the end of the tick</param>
[ModApi(Since = "0.3")]
public sealed record ShipRenderInputsChanged(EntityId Ship, ShipRenderInputs Inputs) : SimEvent;

/// <summary>
/// Whether a sea route is served changed (docs/remake/sim-boundary.md §4.4, §5.1): one of the ships assigned to it
/// (<see cref="IShipRouteView.Ships"/>) is a live ship, which is what lights the route's buoys (<c>S2CG::RouteBuoy::Tick</c>
/// S 006dbd10). Emitted like <see cref="ShipRenderInputsChanged"/>; a new route is not served until the event says so.
/// </summary>
/// <param name="Route">the route</param>
/// <param name="Served">a live ship is assigned to it</param>
[ModApi(Since = "0.3")]
public sealed record ShipRouteServedChanged(EntityId Route, bool Served) : SimEvent;

/// <summary>
/// The navy's answers for the action buttons and the ship boxes (game-commands.md §5.1, ingame-ui.md §3.6): pure reads of the
/// navy's state, valid between two advances.
/// </summary>
[ModApi]
public interface INavyQueries
{
    /// <summary>
    /// <c>NavyShipRouteBackRef::GetAssignShipBlockReason(player)</c> S 005ba970 (the failure code of action 1): 2 the player owns
    /// both ends, 1 neither, 4 the player has a ship on the route, 3 no idle ship; 0 a ship can be assigned
    /// (<c>CanAssignShip</c> S 005baa90). −1 when the route is unknown.
    /// </summary>
    int AssignShipBlockReason(EntityId route, int player);

    /// <summary>
    /// <c>NavyShipRouteBackRef::HasActivePlayerExpedition</c> S 005ba780: a ship of the player on the route has an active
    /// expedition (action 2; its failure code is the negation, <c>HasNoActivePlayerExpedition</c> S 005baa10).
    /// </summary>
    bool HasActivePlayerExpedition(EntityId route, int player);

    /// <summary>
    /// <c>NavyShipRouteBackRef::GetFoundColonyBlockReason</c> S 005baa50 (the failure code of action 3): 1 no active expedition
    /// of the player, 2 it does not wait for orders; 0 the colony can be founded (<c>CanFoundColony</c> S 005baab0). −1 when the
    /// route is unknown.
    /// </summary>
    int FoundColonyBlockReason(EntityId route, int player);

    /// <summary>
    /// The goods requests of a ship's expedition (<c>Expedition +0x20</c>, <c>NTransport::NeedGoods</c>), one per requested unit in
    /// filing order: the good and the package on its way, none while open.
    /// </summary>
    IReadOnlyList<BuildingRequest> ShipRequests(EntityId ship);

    /// <summary>
    /// <c>NNavy::Ship::GetNameKey</c> S 005bb8b0: <c>"!" + tribe name + "ShipName" + number</c>, a key of the text tables; empty
    /// for an unknown ship.
    /// </summary>
    string ShipNameKey(EntityId ship);
}

/// <summary>
/// A harbour got or lost its flag (sim-boundary.md §5.1, navy group): <c>Harbor::AttachFlag</c> S 005b49f0 when a flag is placed on
/// the harbour cell, <c>Harbor::DetachFlag</c> S 005b5370 when that flag goes. The harbour's owner is the flag's owner, −1 without
/// a flag; the presentation draws that flag as the harbour flag. A world that is loaded announces every harbour that has its
/// flag again, with the build's events, so the record that shows a flag also says whether it serves a harbour.
/// </summary>
/// <param name="Harbour">The harbour.</param>
/// <param name="Flag">The flag on its cell; none after a detach.</param>
/// <param name="Owner">The new owner, −1 for none.</param>
[ModApi]
public sealed record HarbourLinked(EntityId Harbour, EntityId Flag, int Owner) : SimEvent;

/// <summary>
/// A ship's condition changed (docs/remake/mod-api.md M5, api-27, mod-surface.md N7): the ferry's step lowers it by one while the
/// ship lies still without a tile and a route, and raises it by one up to 100 otherwise (<c>ai::navy::NavyCondition::Update</c>
/// S 005bdc30); a ship that begins to sink drops to −100 (<c>Ship::BeginSinking</c> S 005bb010); a mod damages or repairs it
/// (the remake's operations). Made while wanted (<see cref="World.Wants{T}"/>): every still tick of every ship below 100 or
/// decaying changes it.
/// </summary>
/// <param name="Ship">the ship</param>
/// <param name="Owner">its owner</param>
/// <param name="Condition">the condition after the change (100 at the start; below 1 the ship sinks)</param>
/// <param name="Change">the change</param>
/// <param name="Source">who damaged or repaired it (a mod's operation names it); none for the ferry's own change</param>
[ModApi(Since = "0.4")]
public sealed record ShipConditionChanged(EntityId Ship, int Owner, int Condition, int Change, EntityId Source) : SimEvent;
