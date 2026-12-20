using Sadk.Engine;
using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The ships (navy.md §3.2, §3.6, §3.7, §3.8): creation and deletion, the state machine of Ship::Update S 005bb500 (read
/// 2026-10-16), condition and sinking, idle ships taking up ferry service, the change of owner.
/// </para>
/// </remarks>
public sealed partial class NavySystem
{
    /// <summary>
    /// The ship constructors (<c>ctor_UnderConstruction</c> S 005baba0, <c>ctor</c> S 005bad60; read 2026-10-16) in their order: the
    /// parts (the movement marks its start cell as the anchorage when it is in the map and water at the owner's coast,
    /// <c>Movement::ctor</c> S 005b9580), state 0, then the new unique id (<c>Unique::AssignNew</c>), the build position or the
    /// cleared work, the name number from the owner's counter (<c>nameIndex</c>, which then advances and wraps after 20), the
    /// "ship added" event. The caller appends it to the vector. The ship is of <paramref name="type"/> (null: the base type).
    /// [decision: closed — the constructors' shared body: <see cref="CreateShip(int, MapPos)"/>, <see cref="CreateShipAtPlacement(int, MapPos, MapPos)"/> and their typed forms are its open doors]
    /// </summary>
    Ship NewShip(int player, MapPos cell, MapPos? buildCell, ShipType? type = null)
    {
        var s = new Ship { Owner = player, Navy = this };
        s.SetType(type);
        s.Movement.Cell = cell;
        s.Movement.Target = cell;
        s.SyncCell();
        // the map editor's ships hold no anchorage: a match marks it when it places them
        if (!Map.IsSetUp && Map.InMap(cell) && Coast.IsWaterCellAtPlayerCoast(cell, player, false)) Navigation.MarkTile(s, cell);
        s.Id = World.Ids.NewId();
        // Construction::SetBuildPosition S 005ba640 zeroes the work in batch editing (the debug tool only); ctor: ClearRemainingWork
        if (buildCell is { } b) s.BuildCell = b;
        else s.RemainingMain = s.RemainingFrame = 0f;
        var owner = Players[player];
        s.ShipNumber = owner.ShipNameIndex;
        owner.ShipNameIndex = NextShipName(owner.ShipNameIndex);
        World.Emit(s.Added(AddReason.Placed));
        ships.Add(s);
        shipById[s.Id] = s;
        return s;
    }

    // Counter08_IncrementWrap20 S 005c17f0
    // [decision: closed — algorithm: the name counter's wrap of the original's twenty names]
    static uint NextShipName(uint index) => index + 1 > 20 ? 0u : index + 1;

    /// <summary>
    /// <c>NNavy::System::CreateShip(player, cell)</c> S 005b42f0 (<c>na_createShip</c>, the editor, an ownership transfer): a finished
    /// ship on the cell, appended to the vector; no test that the cell is water.
    /// </summary>
    [ModApi]
    public Ship CreateShip(int player, MapPos cell) => NewShip(player, cell, null);

    /// <summary>
    /// <see cref="CreateShip(int, MapPos)"/> with the ship's type (<see cref="Types"/>; a mod's ship of its own type).
    /// </summary>
    [ModApi(Since = "0.4")]
    public Ship CreateShip(int player, MapPos cell, ShipType type) => NewShip(player, cell, null, CheckedType(type));

    ShipType CheckedType(ShipType type) =>
        type.Number < TypeTable.Length && TypeTable[type.Number] == type ? type
            : throw new ArgumentException($"the ship type '{type.Name}' is not one of this match's", nameof(type));

    /// <summary>
    /// <c>NNavy::System::CreateShipAtPlacement(player, water, shore)</c> S 005b4260: an unfinished ship on the water cell whose
    /// constructor hammers at the shore cell, appended to the vector.
    /// </summary>
    public Ship CreateShipAtPlacement(int player, MapPos water, MapPos shore) => NewShip(player, water, shore);

    /// <summary>
    /// <see cref="CreateShipAtPlacement(int, MapPos, MapPos)"/> with the ship's type (a shipyard's, <see cref="TypeBuiltBy"/>).
    /// </summary>
    public Ship CreateShipAtPlacement(int player, MapPos water, MapPos shore, ShipType type) => NewShip(player, water, shore, CheckedType(type));

    /// <summary>
    /// <c>NNavy::System::EraseShipByUnique</c> S 005b3890 (<c>na_destroyShip</c>, an ownership transfer, a removed ship-building site):
    /// the first ship with the id destroyed at once, the order of the others kept; an unknown id does nothing.
    /// </summary>
    [ModApi]
    public void EraseShip(EntityId id)
    {
        int i = ships.FindIndex(s => s.Id == id);
        if (i < 0) return;
        var s = ships[i];
        ships.RemoveAt(i);
        shipById.Remove(id);
        DestroyShip(s, RemoveReason.Removed);
    }

    /// <summary>
    /// <c>Ship::dtor</c> S 005baf20, in order: "ship destroyed"; an active military mission finished; the construction's links
    /// (constructor, site); the movement's destructor S 005b96c0 (docking position released, the ship taken off its route, the move
    /// stopped, the anchorage cleared); the cargo's <c>ReleaseAll</c> S 005bd0f0 (every package discarded, every settler aboard
    /// removed from the game, the others unlinked); the expedition's orders and units released.
    /// [decision: closed — the ship's destructor under EraseShip and the sinking, which a mod calls]
    /// </summary>
    void DestroyShip(Ship s, RemoveReason reason)
    {
        World.Emit(s.Removed(reason));
        if (s.MilitaryActive) FinishMilitary(s);
        if (Settlers?.ById(s.Constructor) is Constructor c && c.ConstructionShip == s.Id) c.ConstructionShip = EntityId.None;
        s.Constructor = EntityId.None;
        s.Shipyard = EntityId.None;
        var m = s.Movement;
        if (HarbourById(m.TargetHarbour) is { } h) HarbourLinks.UnlinkMovementDocking(s, h);
        if (RouteById(m.Route) is { } r) SeaRoutes.UnlinkMovementRoute(s, r);
        if (!m.LyingStill)
        {
            m.Interpolator.Reset();
            ShipNavigation.ClearPath(m);
        }
        if (!m.MarkedTile.IsNone) Navigation.UnmarkTile(s);
        Cargo.ReleaseAll(s);
        Expeditions.ReleaseAndDeactivate(s);
    }

    /// <summary>
    /// <c>NNavy::Ship::Update</c> S 005bb500 (navy.md §3.7), one ship of the navy's tick: the named piece <c>navy.ferry</c>
    /// (<see cref="ShipFerry"/>).
    /// [decision: closed — a step of the navy's tick, one call per ship per tick; the ship's behaviour is navy.ferry]
    /// </summary>
    void UpdateShip(Ship s) => Ferry.Update(new FerryContext(this, s));

    /// <summary>
    /// The branch of <c>NNavy::Ship::Update</c> S 005bb500 for a ship without a route in a state that needs one: its pending
    /// passengers unassigned, an active expedition released, an active mission finished, state 0 (searching a route). The ship
    /// keeps its route, if it has one (<see cref="TakeOffRoute"/> takes it off first).
    /// </summary>
    [ModApi]
    public void LeaveService(Ship s)
    {
        Cargo.UnassignPendingSettlers(s);
        if (s.ExpeditionActive) Expeditions.ReleaseAndDeactivate(s);
        if (s.MilitaryActive) FinishMilitary(s);
        s.State = ShipStates.SearchShipRoute;
    }

    /// <summary>
    /// A ship taken off its sea route (remake addition, the original's steps): <c>NavyLink_UnlinkMovementRoute</c> S 0053c3f0
    /// (the route and the docking position released, the move stopped, the ship out of the route's list, the route's sea street
    /// updated), then what the ship's update does to a ship that lost its route (S 005bb500: pending passengers unassigned, an
    /// expedition or mission ended, state 0). Cargo aboard stays aboard. A ship in state 0 takes up the nearest own route again
    /// after 100 still ticks (<see cref="ShipFerry"/>), unless a mod's state keeps it off. A ship without a route does nothing.
    /// </summary>
    [ModApi]
    public void TakeOffRoute(Ship s)
    {
        if (RouteById(s.Movement.Route) is not { } r) return;
        SeaRoutes.UnlinkMovementRoute(s, r);
        LeaveService(s);
    }

    /// <summary>
    /// A ship sent to a harbour (<c>Movement::MoveToHarbor</c> S 005b97f0): a docking position there reserved, along its route
    /// when the harbour is an end of it, else straight to the dock. True when it already lies there.
    /// </summary>
    [ModApi]
    public bool SailToHarbour(Ship s, Harbour h) => Navigation.MoveToHarbour(s, h);

    /// <summary>
    /// The ship's condition changed by <paramref name="change"/> (the ferry's step <c>NavyCondition::Update</c> S 005bdc30 changes
    /// it by one; <see cref="Damage"/> and <see cref="Repair"/> are a mod's), announced as <see cref="ShipConditionChanged"/>,
    /// made while wanted. Nothing else: the ferry's step sinks a ship whose condition it leaves below 1.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void ChangeCondition(Ship s, int change, EntityId source)
    {
        if (change != 0) SetCondition(s, s.Condition + change, source);
    }

    /// <summary>
    /// The remake's damage to a ship (mod-surface.md N7; the original's ships lose condition only by lying still without an
    /// anchorage tile and a route, S 005bdc30): its condition lowered by <paramref name="points"/> (<see cref="ChangeCondition"/>),
    /// and a ship below 1 that is not sinking already begins to sink (<see cref="BeginSinking"/>). Nothing for no points.
    /// <paramref name="source"/> names who damaged it (<see cref="EntityId.None"/> for nobody in particular).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Damage(Ship s, int points, EntityId source)
    {
        if (points <= 0) return;
        ChangeCondition(s, -points, source);
        if (s.Condition < 1 && s.State is not (ShipStates.Sinking or ShipStates.Sunk)) BeginSinking(s);
    }

    /// <summary>
    /// The remake's repair of a ship (mod-surface.md N7): its condition raised by <paramref name="points"/>, to 100 at most (where
    /// the ferry's own repair stops, S 005bdc30); nothing for a ship that sinks or is whole. <paramref name="source"/> names who
    /// repaired it (<see cref="EntityId.None"/> for nobody in particular).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Repair(Ship s, int points, EntityId source)
    {
        if (points <= 0 || s.State is ShipStates.Sinking or ShipStates.Sunk || s.Condition >= 100) return;
        ChangeCondition(s, Math.Min(points, 100 - s.Condition), source);
    }

    void SetCondition(Ship s, int condition, EntityId source)
    {
        int change = condition - s.Condition;
        s.Condition = condition;
        if (change != 0 && World.Wants<ShipConditionChanged>()) World.Emit(new ShipConditionChanged(s.Id, s.Owner, condition, change, source));
    }

    /// <summary>
    /// <c>Ship::BeginSinking</c> S 005bb010: condition −100; lying still → state 6 with the sinking timer at <c>sinkingTime</c>
    /// (the ship's type's, <see cref="Ship.Type"/>); otherwise the stop request (retried on the next still tick, since the
    /// condition stays below 1).
    /// </summary>
    public void BeginSinking(Ship s)
    {
        SetCondition(s, -100, EntityId.None);
        if (s.Movement.LyingStill)
        {
            int time = s.Type.Values.SinkingTime;
            s.State = ShipStates.Sinking;
            s.SinkTimerId = 6;
            s.SinkTimerLeft = time;
            s.SinkTimerInitial = time;
        }
        else s.Movement.Interrupted = true;
    }

    /// <summary>
    /// <c>Ship::ScheduleSinking</c> S 005bb210 (the sacrifice "destroy ships"): state 8, countdown 30, the stop request when not lying
    /// still.
    /// </summary>
    [ModApi]
    public void ScheduleSinking(Ship s) => ScheduleSinking(s, 30);

    /// <summary>
    /// <c>Ship::ScheduleSinkingNoDelay</c> S 005bb250 (<c>na_sinkShipOnRoute</c>): the same with countdown 0.
    /// </summary>
    [ModApi]
    public void ScheduleSinkingNoDelay(Ship s) => ScheduleSinking(s, 0);

    void ScheduleSinking(Ship s, int countdown)
    {
        s.State = ShipStates.SinkScheduled;
        s.StateCountdown = countdown;
        if (!s.Movement.LyingStill) s.Movement.Interrupted = true;
    }

    /// <summary>
    /// <c>NNavy::Ship::IsSinkingOrSunk</c> S 005ac8d0: the ship's state is 6 (sinking), 7 (sunk) or 8 (sinking scheduled).
    /// </summary>
    [ModApi]
    public static bool IsSinkingOrSunk(Ship s) => s.State is ShipStates.Sinking or ShipStates.Sunk or ShipStates.SinkScheduled;

    // ── Idle ships take up ferry service (§3.8) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Ship::ReturnToOwnHarbor</c> S 005bab60: the nearest own harbour with an own-to-own route for the ship
    /// (<see cref="ShipFerry.FindHomeRoute"/>); found: the ship linked to that route (<see cref="SeaRoutes.LinkMovementRoute"/>,
    /// which may build the sea street), sent to the harbour, state 3.
    /// </summary>
    [ModApi]
    public void ReturnToOwnHarbour(Ship s)
    {
        if (Ferry.FindHomeRoute(new FerryContext(this, s)) is not { } found) return;
        SeaRoutes.LinkMovementRoute(s, found.Route);
        Navigation.MoveToHarbour(s, found.Harbour);
        s.State = ShipStates.Unloading;
    }

    /// <summary>
    /// <c>NNavy::System::FindNearestIdleShipAtHarborExit(player, exitCell)</c> S 005b3450: the exit's route must pass
    /// <see cref="SeaRoutes.CanPlayerAssignShip"/>; of the player's ships that are finished, have no route, lie still, hold an anchorage and
    /// stand on the exit cell's water body, the nearest by hex distance (limit 100000, the first in vector order on ties).
    /// </summary>
    [ModApi]
    public Ship? FindNearestIdleShipAtHarbourExit(int player, HarbourExit exit)
    {
        if (RouteById(exit.Route) is not { } r || !SeaRoutes.CanPlayerAssignShip(r, player)) return null;
        Ship? best = null;
        int bestDistance = 100000;
        int body = Map.InMap(exit.Cell) ? Map.ContinentAt(exit.Cell) : -1;
        foreach (var s in ships)
        {
            var m = s.Movement;
            if (s.Owner != player || !s.Finished || m.Route.IsValid || !m.LyingStill || m.MarkedTile.IsNone) continue;
            if (!Map.InMap(m.Cell) || Map.ContinentAt(m.Cell) != body) continue;
            int d = HexGrid.Distance(m.Cell, exit.Cell);
            if (d < bestDistance)
            {
                best = s;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// The ship part of the settler base destructor <c>NSettlers::Settler::dtor</c> S 006568b0: a valid ship link (<c>+0xf8</c>) is
    /// released, from the expedition's units when the ship's expedition is active (<c>Settler_UnlinkShip</c>), else from the
    /// mission's soldiers (<c>NavyLink_UnlinkMilitarySoldier</c>).
    /// </summary>
    [ModApi]
    public void ReleaseShipLink(Settler settler)
    {
        if (!settler.Ship.IsValid) return;
        if (ShipById(settler.Ship) is not { } ship)
        {
            settler.Ship = EntityId.None;
            return;
        }
        if (ship.ExpeditionActive || settler is not Soldier soldier) Expeditions.UnlinkShipUnit(settler, ship);
        else UnlinkMilitarySoldier(soldier);
    }

    // ── A change of owner (navy.md §3.2, "Ownership transfer") ──────────────────────────────────────────────────────

    // Read 2026-10-16: TransferShipsOfPlayer S 005b44e0 and its one caller, NLogic::System::TransferPlayerAssets S 00529040 (the
    // script's pl_changePlayer, Lua binding S 005ad4e0), which hands over the buildings, removes the old owner's settlers, re-places
    // flags and streets for the new owner and, last, the ships.

    /// <summary>
    /// <c>NNavy::System::TransferShipsOfPlayer(from, to)</c> S 005b44e0, the last step of <c>TransferPlayerAssets</c> S 00529040: every
    /// ship of <paramref name="from"/> in vector order is erased (<see cref="EraseShip"/>, the loop going on at the erase position); an
    /// unfinished one is simply gone, a finished one is re-created for <paramref name="to"/> on its cell (<see cref="CreateShip"/>: a
    /// new id and name number, no cargo, state 0, appended at the end, where the loop meets it again and skips it; its type kept).
    /// Route, cargo, expedition and mission are not carried over. The temporary <c>NLogic::Stock</c> the original makes and resets has no effect.
    /// <para>
    /// With <paramref name="from"/> equal to <paramref name="to"/> the original never ends (each re-created ship is met again as a
    /// ship of <paramref name="from"/>); the remake does nothing then.
    /// </para>
    /// </summary>
    public void TransferShipsOfPlayer(int from, int to)
    {
        if (from == to) return;
        for (int i = 0; i < ships.Count;)
        {
            var s = ships[i];
            if (s.Owner != from)
            {
                i++;
                continue;
            }
            // unfinished: Construction +0x48 or +0x4c above 0
            bool unfinished = s.RemainingMain > 0f || s.RemainingFrame > 0f;
            var cell = s.Movement.Cell;
            var type = s.ModType;
            EraseShip(s.Id);
            if (!unfinished) NewShip(to, cell, null, type);
        }
    }
}
