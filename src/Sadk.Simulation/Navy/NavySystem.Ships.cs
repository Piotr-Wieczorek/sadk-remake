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
    /// "ship added" event. The caller appends it to the vector.
    /// </summary>
    Ship NewShip(int player, MapPos cell, MapPos? buildCell)
    {
        var s = new Ship { Owner = player };
        s.Movement.Cell = cell;
        s.Movement.Target = cell;
        s.SyncCell();
        if (Map.InMap(cell) && Coast.IsWaterCellAtPlayerCoast(cell, player, false)) Navigation.MarkTile(s, cell);
        s.Id = World.Ids.NewId();
        // Construction::SetBuildPosition S 005ba640 zeroes the work in batch editing (the debug tool only); ctor: ClearRemainingWork
        if (buildCell is { } b) s.BuildCell = b;
        else s.RemainingMain = s.RemainingFrame = 0f;
        var owner = Players[player];
        s.ShipNumber = owner.ShipNameIndex;
        // Counter08_IncrementWrap20 S 005c17f0
        owner.ShipNameIndex = owner.ShipNameIndex + 1 > 20 ? 0u : owner.ShipNameIndex + 1;
        World.Emit(s.Added(AddReason.Placed));
        ships.Add(s);
        shipById[s.Id] = s;
        return s;
    }

    /// <summary>
    /// <c>NNavy::System::CreateShip(player, cell)</c> S 005b42f0 (<c>na_createShip</c>, the editor, an ownership transfer): a finished
    /// ship on the cell, appended to the vector; no test that the cell is water.
    /// </summary>
    public Ship CreateShip(int player, MapPos cell) => NewShip(player, cell, null);

    /// <summary>
    /// <c>NNavy::System::CreateShipAtPlacement(player, water, shore)</c> S 005b4260: an unfinished ship on the water cell whose
    /// constructor hammers at the shore cell, appended to the vector.
    /// </summary>
    public Ship CreateShipAtPlacement(int player, MapPos water, MapPos shore) => NewShip(player, water, shore);

    /// <summary>
    /// <c>NNavy::System::EraseShipByUnique</c> S 005b3890 (<c>na_destroyShip</c>, an ownership transfer, a removed ship-building site):
    /// the first ship with the id destroyed at once, the order of the others kept; an unknown id does nothing.
    /// </summary>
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
    /// <c>NNavy::Ship::Update</c> S 005bb500 (navy.md §3.7), one ship of the navy's tick.
    /// </summary>
    void UpdateShip(Ship s)
    {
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
        if (!m.Route.IsValid && s.State != ShipStates.SearchShipRoute && s.State != ShipStates.SinkScheduled)
        {
            Cargo.UnassignPendingSettlers(s);
            if (s.ExpeditionActive) Expeditions.ReleaseAndDeactivate(s);
            if (s.MilitaryActive) FinishMilitary(s);
            s.State = ShipStates.SearchShipRoute;
        }
        var previous = m.Cell;
        Navigation.UpdateMovement(s);
        if (!m.LyingStill)
        {
            if (m.Cell != previous && Map.HasUnexploredInRadius(m.Cell, s.Owner, 3)) Map.ExploreArea(m.Cell, 3, s.Owner);
            if (s.State == ShipStates.Unloading && Phase(s, 11)) Cargo.AssignWaitingSettlers(s);
            return;
        }
        if (s.State == ShipStates.SinkScheduled)
        {
            s.StateCountdown--;
            if (s.StateCountdown < 1) BeginSinking(s);
            return;
        }
        // ai::navy::NavyCondition::Update S 005bdc30
        if (m.MarkedTile.IsNone && !m.Route.IsValid) s.Condition--;
        else if (s.Condition < 100) s.Condition++;
        if (s.Condition < 1)
        {
            BeginSinking(s);
            return;
        }
        switch (s.State)
        {
            case ShipStates.SearchShipRoute:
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
                if (m.MarkedTile.IsNone) return;
                Cargo.DisembarkOneSettler(s);
                if (s.StateCountdown > 100)
                {
                    s.StateCountdown = 0;
                    ReturnToOwnHarbour(s);
                    return;
                }
                s.StateCountdown++;
                return;
            case ShipStates.WaitForPassengers:
            {
                if (s.StateCountdown < 101)
                {
                    s.StateCountdown++;
                    return;
                }
                s.StateCountdown = 0;
                if (HarbourById(m.TargetHarbour) is not { } here || RouteById(m.Route) is not { } r) return;
                if (HarbourById(r.Opposite(here.Id)) is not { } there) return;
                var hereFlag = Net?.FlagById(here.Flag);
                var thereFlag = Net?.FlagById(there.Flag);
                if ((hereFlag is not null && thereFlag is not null && Cargo.HasPendingCargoFor(hereFlag, thereFlag)) || !Cargo.IsEmpty(s))
                {
                    s.State = ShipStates.Loading;
                    return;
                }
                if (hereFlag is not null && thereFlag is not null && Cargo.HasPendingCargoFor(thereFlag, hereFlag))
                {
                    Navigation.MoveToHarbour(s, there);
                    s.State = ShipStates.Unloading;
                }
                return;
            }
            case ShipStates.Loading:
                if (Cargo.LoadAtHarbour(s) || Cargo.UnloadOnePackage(s, true)) return;
                if (s.StateCountdown <= Config.WaitTime)
                {
                    s.StateCountdown += Cargo.IsFull(s) ? Config.WaitTime + 1 : 1;
                    return;
                }
                if (!Cargo.IsEmpty(s))
                {
                    Navigation.SailToOppositeRouteEnd(s);
                    s.State = ShipStates.Unloading;
                    return;
                }
                s.State = ShipStates.WaitForPassengers;
                return;
            case ShipStates.Unloading:
                if (!Cargo.UnloadStep(s))
                {
                    s.State = ShipStates.WaitForPassengers;
                    s.StateCountdown = 100;
                }
                return;
            case ShipStates.Expedition:
                if (Expeditions.Update(s)) s.State = m.Route.IsValid ? ShipStates.WaitForPassengers : ShipStates.SearchShipRoute;
                return;
            case ShipStates.MilitaryMission:
                if (UpdateMilitary(s))
                {
                    s.State = ShipStates.SearchShipRoute;
                    ReturnToOwnHarbour(s);
                }
                return;
        }
    }

    /// <summary>
    /// <c>Ship::BeginSinking</c> S 005bb010: condition −100; lying still → state 6 with the sinking timer at <c>sinkingTime</c>;
    /// otherwise the stop request (retried on the next still tick, since the condition stays below 1).
    /// </summary>
    void BeginSinking(Ship s)
    {
        s.Condition = -100;
        if (s.Movement.LyingStill)
        {
            s.State = ShipStates.Sinking;
            s.SinkTimerId = 6;
            s.SinkTimerLeft = Config.SinkingTime;
            s.SinkTimerInitial = Config.SinkingTime;
        }
        else s.Movement.Interrupted = true;
    }

    /// <summary>
    /// <c>Ship::ScheduleSinking</c> S 005bb210 (the sacrifice "destroy ships"): state 8, countdown 30, the stop request when not lying
    /// still.
    /// </summary>
    public void ScheduleSinking(Ship s) => ScheduleSinking(s, 30);

    /// <summary>
    /// <c>Ship::ScheduleSinkingNoDelay</c> S 005bb250 (<c>na_sinkShipOnRoute</c>): the same with countdown 0.
    /// </summary>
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
    public static bool IsSinkingOrSunk(Ship s) => s.State is ShipStates.Sinking or ShipStates.Sunk or ShipStates.SinkScheduled;

    // ── Idle ships take up ferry service (§3.8) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Ship::ReturnToOwnHarbor</c> S 005bab60: the nearest own harbour with an own-to-own route for the ship
    /// (<see cref="FindNearestHomeHarbour"/>); found: the ship linked to that route (<see cref="SeaRoutes.LinkMovementRoute"/>,
    /// which may build the sea street), sent to the harbour, state 3.
    /// </summary>
    void ReturnToOwnHarbour(Ship s)
    {
        if (FindNearestHomeHarbour(s) is not { } found) return;
        SeaRoutes.LinkMovementRoute(s, found.Route);
        Navigation.MoveToHarbour(s, found.Harbour);
        s.State = ShipStates.Unloading;
    }

    /// <summary>
    /// <c>HarborList::FindNearestHomeHarborForShip</c> S 005b6370: of the harbours of the ship's player with an own route for it
    /// (<see cref="FindOwnRouteForShip"/>), the one whose exit for that route is nearest to the ship, the first in list order on ties.
    /// </summary>
    (Harbour Harbour, ShipRoute Route)? FindNearestHomeHarbour(Ship s)
    {
        (Harbour, ShipRoute)? best = null;
        int bestDistance = int.MaxValue;
        foreach (var h in harbours)
        {
            if (h.Owner != s.Owner || FindOwnRouteForShip(h, s) is not { } exit) continue;
            int d = HexGrid.Distance(exit.Cell, s.Movement.Cell);
            if (d < bestDistance && RouteById(exit.Route) is { } r)
            {
                best = (h, r);
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Harbor::FindOwnRouteForShip</c> S 005b4c50: the first exit whose route has both ends owned by the ship's player and passes
    /// <see cref="SeaRoutes.CanPlayerAssignShip"/> (the original's water-body test compares the ship's cell with itself: always true).
    /// </summary>
    HarbourExit? FindOwnRouteForShip(Harbour h, Ship s)
    {
        foreach (var e in h.Exits)
        {
            if (RouteById(e.Route) is not { } r) continue;
            if (HarbourById(r.HarbourA)?.Owner != s.Owner || HarbourById(r.HarbourB)?.Owner != s.Owner) continue;
            if (SeaRoutes.CanPlayerAssignShip(r, s.Owner)) return e;
        }
        return null;
    }

    /// <summary>
    /// <c>NNavy::System::FindNearestIdleShipAtHarborExit(player, exitCell)</c> S 005b3450: the exit's route must pass
    /// <see cref="SeaRoutes.CanPlayerAssignShip"/>; of the player's ships that are finished, have no route, lie still, hold an anchorage and
    /// stand on the exit cell's water body, the nearest by hex distance (limit 100000, the first in vector order on ties).
    /// </summary>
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
    internal void ReleaseShipLink(Settler settler)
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
    /// new id and name number, no cargo, state 0, appended at the end, where the loop meets it again and skips it). Route, cargo,
    /// expedition and mission are not carried over. The temporary <c>NLogic::Stock</c> the original makes and resets has no effect.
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
            EraseShip(s.Id);
            if (!unfinished) CreateShip(to, cell);
        }
    }
}
