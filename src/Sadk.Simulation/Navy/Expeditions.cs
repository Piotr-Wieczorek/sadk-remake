using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>EExpeditionState</c> (<c>Expedition +0x4c</c>; value 1 is not used).
/// </summary>
public static class ExpeditionStates
{
    // the states of NNavy::Expedition::Update S 005b8ac0 (navy.md §3.10)
    public const int SailToStart = 0, WaitStartIdle = 2, GatherCargo = 3, SailToTarget = 4, WaitingForOrders = 5, FoundColony = 6,
        Return = 7, WaitReturnIdle = 8;
}

/// <summary>
/// Expeditions (<c>NNavy::Expedition</c>, navy.md §2.8, §3.10; navy-and-military.md §6) with the route commands that start, abort
/// and order them (<c>NavyShipRouteBackRef</c>): a ship assigned to a route toward a harbour the player does not own collects a
/// soldier and the building materials, sails, waits for the order and founds a colony. Read 2026-10-16: S 005b8ac0, S 005b8470,
/// S 005b7e50, S 005b7b80, S 005b7c30, S 005b7d00, S 005b8370, S 005b8ab0, S 0053c010, S 005ba970, S 005ba720, S 005ba780,
/// S 005ba800, S 005ba870, S 005ba8f0, S 005baa50, S 0055a820, S 0053bfb0, S 0053bfe0, S 00600e90.
/// </summary>
public sealed class Expeditions(NavySystem navy) : NavyPart(navy)
{
    /// <summary>
    /// <c>Expedition::GatherCargo</c>'s supply report period (<c>(tick + id) % 1000</c>).
    /// </summary>
    public const int SupplyReportPeriod = 1000;

    /// <summary>
    /// <c>Expedition::Update</c> state 4: the radius explored around the target harbour on arrival.
    /// </summary>
    public const int ArrivalExploreRadius = 10;

    SeaRoutes SeaRoutes => Navy.SeaRoutes;

    ShipNavigation Navigation => Navy.Navigation;

    HarbourLinks HarbourLinks => Navy.HarbourLinks;

    ShipCargo Cargo => Navy.Cargo;

    /// <summary>
    /// <c>Settler_LinkShip</c> S 0053bfb0 (an order of category 6 handed over, <c>GatherCargo</c>): the settler's ship link
    /// (<c>+0xf8</c>) set and the settler appended to the expedition's units.
    /// </summary>
    public void LinkShipUnit(Settler settler, EntityId ship)
    {
        if (ShipById(ship) is not { } s) return;
        settler.Ship = s.Id;
        s.ExpeditionUnits.Add(settler.Id);
    }

    /// <summary>
    /// <c>Settler_UnlinkShip</c> S 0053bfe0: the ship link cleared and the settler out of the expedition's units.
    /// </summary>
    internal static void UnlinkShipUnit(Settler settler, Ship s)
    {
        settler.Ship = EntityId.None;
        s.ExpeditionUnits.Remove(settler.Id);
    }

    // ── The route commands (navy.md §5.1) ──────────────────────────────────────────────────────────────────────────

    // FindNearestIdleShipAtHarborExit(player, path[0]) S 005b3450: the exit at the route's first cell (HarborList::FindByExitPos,
    // Harbor::FindExitAt), then its finder
    Ship? FindIdleShipForRoute(ShipRoute r, int player)
    {
        if (r.Path.Count == 0) return null;
        var harbours = Navy.Harbours;
        for (int i = 0; i < harbours.Count; i++)
            foreach (var e in harbours[i].Exits)
                if (e.Cell == r.Path[0]) return Navy.FindNearestIdleShipAtHarbourExit(player, e);
        return null;
    }

    /// <summary>
    /// <c>NavyShipRouteBackRef::GetAssignShipBlockReason(player)</c> S 005ba970, first match: 2 the player owns both ends, 1 neither,
    /// 4 the player has a ship on the route, 3 no idle ship at harbour A's exit; 0 allowed.
    /// </summary>
    public int GetAssignShipBlockReason(ShipRoute r, int player)
    {
        int a = HarbourById(r.HarbourA)?.Owner ?? -1, b = HarbourById(r.HarbourB)?.Owner ?? -1;
        if (player == a)
        {
            if (player == b) return 2;
        }
        else if (player != b) return 1;
        if (!SeaRoutes.CanPlayerAssignShip(r, player)) return 4;
        return FindIdleShipForRoute(r, player) is not null ? 0 : 3;
    }

    /// <summary>
    /// <c>NavyShipRouteBackRef::AssignNearestIdleShip(player)</c> S 005ba720 with <c>Navy_AssignShipToRoute</c> S 0053c010, in this
    /// order: the nearest idle ship at harbour A's exit (whichever end the player owns) added to the route's list (which may build
    /// the sea street), its route set, its expedition activated in state 0. False when there is no idle ship.
    /// </summary>
    public bool AssignNearestIdleShip(ShipRoute r, int player)
    {
        if (FindIdleShipForRoute(r, player) is not { } s) return false;
        SeaRoutes.AddRouteShip(r, s);
        Navigation.SetRoute(s, r);
        s.ExpeditionState = ExpeditionStates.SailToStart;
        s.ExpeditionActive = true;
        return true;
    }

    // the player's first ship in the route's list with an active expedition (and, given, in that state)
    Ship? PlayerExpeditionShip(ShipRoute r, int player, int state = -1)
    {
        foreach (var id in r.Ships)
            if (ShipById(id) is { ExpeditionActive: true } s && s.Owner == player && (state < 0 || s.ExpeditionState == state)) return s;
        return null;
    }

    /// <summary>
    /// <c>NavyShipRouteBackRef::HasActivePlayerExpedition</c> S 005ba780.
    /// </summary>
    public bool HasActivePlayerExpedition(ShipRoute r, int player) => PlayerExpeditionShip(r, player) is not null;

    /// <summary>
    /// <c>NavyShipRouteBackRef::IsPlayerExpeditionWaitingForOrders</c> S 005ba870: an active expedition of the player in state 5.
    /// </summary>
    public bool IsPlayerExpeditionWaitingForOrders(ShipRoute r, int player) =>
        PlayerExpeditionShip(r, player, ExpeditionStates.WaitingForOrders) is not null;

    /// <summary>
    /// <c>NavyShipRouteBackRef::AbortPlayerExpedition</c> S 005ba800: the first such ship gets <c>Expedition::Abort</c> S 005b7d00
    /// (state 7; the stop request when it does not lie still).
    /// </summary>
    public void AbortPlayerExpedition(ShipRoute r, int player)
    {
        if (PlayerExpeditionShip(r, player) is not { } s) return;
        s.ExpeditionState = ExpeditionStates.Return;
        if (!s.Movement.LyingStill) s.Movement.Interrupted = true;
    }

    /// <summary>
    /// <c>NavyShipRouteBackRef::OrderPlayerExpeditionFoundColony</c> S 005ba8f0: the first such ship in state 5 goes to state 6
    /// (S 005b7c20).
    /// </summary>
    public void OrderPlayerExpeditionFoundColony(ShipRoute r, int player)
    {
        if (PlayerExpeditionShip(r, player, ExpeditionStates.WaitingForOrders) is { } s) s.ExpeditionState = ExpeditionStates.FoundColony;
    }

    /// <summary>
    /// <c>NavyShipRouteBackRef::GetFoundColonyBlockReason</c> S 005baa50: 1 no active expedition of the player, 2 not waiting for
    /// orders, 0 possible.
    /// </summary>
    public int GetFoundColonyBlockReason(ShipRoute r, int player) =>
        !HasActivePlayerExpedition(r, player) ? 1 : !IsPlayerExpeditionWaitingForOrders(r, player) ? 2 : 0;

    // ── Expedition::Update ─────────────────────────────────────────────────────────────────────────────────────────

    // player messages of the expedition (kind 6, the ship's name key, its cell)
    void ExpeditionMessage(Ship s, string key, bool refresh = false) =>
        World.Emit(new MessagePosted(s.Owner, key, NavySystem.ShipMessageType, s.Cell) { Args = new[] { Navy.ShipNameKey(s) }, Refresh = refresh });

    /// <summary>
    /// <c>NNavy::Expedition::Update</c> S 005b8ac0 (navy.md §3.10), on still ticks in ship state 4; true when the expedition is
    /// over. Nothing while inactive or not lying still. Unless returning (7, 8): both route ends the player's → 7. Then 0 sail to
    /// the start harbour → 2; 2 unload, idle → 3; 3 gather, ready → sail to the other end → 4; 4 explore radius 10 around the
    /// target, unowned → <c>!Ship waiting for Orders</c> → 5, owned → <c>!Harbor is already captured!</c> → 7; 5 wait, captured
    /// → 7; 6 owned → 5 (no message), else found the colony, no position → <c>!No Valid Position for Building found!</c> → 7;
    /// 7 release units and orders, sail to the start harbour → 8; 8 unload, idle → <see cref="Finish"/>.
    /// </summary>
    internal bool Update(Ship s)
    {
        var m = s.Movement;
        if (!s.ExpeditionActive || !m.LyingStill) return false;
        var r = RouteById(m.Route);
        if (s.ExpeditionState is not (ExpeditionStates.Return or ExpeditionStates.WaitReturnIdle) && r is not null && SeaRoutes.OwnsBothEnds(r, s.Owner))
            s.ExpeditionState = ExpeditionStates.Return;
        switch (s.ExpeditionState)
        {
            case ExpeditionStates.SailToStart:
                // [deviation: crash] S 005b8ac0: the original sails to ChooseStartHarbor's result unchecked; with no own end the
                // ship stays
                if (ChooseStartHarbour(s) is { } start) Navigation.MoveToHarbour(s, start);
                s.ExpeditionState = ExpeditionStates.WaitStartIdle;
                return false;
            case ExpeditionStates.WaitStartIdle:
                if (!Cargo.UnloadStep(s)) s.ExpeditionState = ExpeditionStates.GatherCargo;
                return false;
            case ExpeditionStates.GatherCargo:
                if (GatherCargo(s))
                {
                    Navigation.SailToOppositeRouteEnd(s);
                    s.ExpeditionState = ExpeditionStates.SailToTarget;
                }
                return false;
            case ExpeditionStates.SailToTarget:
            {
                if (HarbourById(m.TargetHarbour) is not { } target) return false;
                Map.ExploreArea(target.Cell, ArrivalExploreRadius, s.Owner);
                if (target.Owner == -1)
                {
                    ExpeditionMessage(s, "!Ship waiting for Orders");
                    s.ExpeditionState = ExpeditionStates.WaitingForOrders;
                }
                else
                {
                    ExpeditionMessage(s, "!Harbor is already captured!");
                    s.ExpeditionState = ExpeditionStates.Return;
                }
                return false;
            }
            case ExpeditionStates.WaitingForOrders:
                if (HarbourById(m.TargetHarbour) is { Owner: not -1 })
                {
                    ExpeditionMessage(s, "!Harbor is already captured!");
                    s.ExpeditionState = ExpeditionStates.Return;
                }
                return false;
            case ExpeditionStates.FoundColony:
                if (HarbourById(m.TargetHarbour) is { Owner: not -1 })
                {
                    s.ExpeditionState = ExpeditionStates.WaitingForOrders;
                    return false;
                }
                if (FoundColony(s)) return true;
                ExpeditionMessage(s, "!No Valid Position for Building found!");
                s.ExpeditionState = ExpeditionStates.Return;
                return false;
            case ExpeditionStates.Return:
                ReleaseUnitsAndOrders(s);
                if (ChooseStartHarbour(s) is { } home) Navigation.MoveToHarbour(s, home);
                s.ExpeditionState = ExpeditionStates.WaitReturnIdle;
                return false;
            case ExpeditionStates.WaitReturnIdle:
                if (Cargo.UnloadStep(s)) return false;
                Finish(s);
                return true;
        }
        return false;
    }

    /// <summary>
    /// <c>Expedition::ChooseStartHarbor</c> S 005b7b80: the route end the player owns (A checked first); with both owned, the end
    /// whose exit is nearer to the ship, B on ties. Null when the player owns neither (the original's unchecked null).
    /// </summary>
    Harbour? ChooseStartHarbour(Ship s)
    {
        if (RouteById(s.Movement.Route) is not { } r || HarbourById(r.HarbourA) is not { } a || HarbourById(r.HarbourB) is not { } b) return null;
        if (!SeaRoutes.OwnsBothEnds(r, s.Owner)) return a.Owner == s.Owner ? a : b.Owner == s.Owner ? b : null;
        int dA = a.ExitForRoute(r.Id) is { } ea ? HexGrid.Distance(ea.Cell, s.Movement.Cell) : int.MaxValue;
        int dB = b.ExitForRoute(r.Id) is { } eb ? HexGrid.Distance(eb.Cell, s.Movement.Cell) : int.MaxValue;
        return dB <= dA ? b : a;
    }

    /// <summary>
    /// <c>Expedition::Finish</c> S 005b7c30, in this order: the harbour and the route read; the ship taken off the route
    /// (<see cref="SeaRoutes.UnlinkExpeditionRoute"/>: out of the list, the route cleared, units and orders released, inactive); then, when
    /// both ends are now the player's, straight back on the route (<see cref="SeaRoutes.LinkMovementRoute"/>) with its docking position at
    /// the harbour it was at reserved again.
    /// </summary>
    void Finish(Ship s)
    {
        var h = HarbourById(s.Movement.TargetHarbour);
        if (RouteById(s.Movement.Route) is not { } r)
        {
            ReleaseAndDeactivate(s);
            return;
        }
        SeaRoutes.UnlinkExpeditionRoute(r, s);
        if (!SeaRoutes.OwnsBothEnds(r, s.Owner)) return;
        SeaRoutes.LinkMovementRoute(s, r);
        if (h is not null) HarbourLinks.LinkMovementDocking(s, h);
    }

    /// <summary>
    /// <c>Expedition::ReleaseUnitsAndOrders</c> S 005b8370: every open order removed from the order system (the first until none is
    /// left), every unit unlinked (<c>Settler_UnlinkShip</c>), the goods requests cleared (<c>NeedGoods::ClearAll</c>).
    /// </summary>
    void ReleaseUnitsAndOrders(Ship s)
    {
        while (s.ExpeditionOrders.Count > 0)
        {
            var o = s.ExpeditionOrders[0];
            if (Village is { } village) village.RemoveOrder(o);
            s.ExpeditionOrders.Remove(o);
        }
        foreach (var id in s.ExpeditionUnits.ToArray())
        {
            if (Cargo.SettlerOf(id) is { } unit) UnlinkShipUnit(unit, s);
            else s.ExpeditionUnits.Remove(id);
        }
        Transport?.ClearShipRequests(s.Id);
    }

    /// <summary>
    /// <c>Expedition::ReleaseAndDeactivate</c> S 005b8ab0: <see cref="ReleaseUnitsAndOrders"/>, inactive.
    /// </summary>
    internal void ReleaseAndDeactivate(Ship s)
    {
        ReleaseUnitsAndOrders(s);
        s.ExpeditionActive = false;
    }

    // ── Gathering the cargo ────────────────────────────────────────────────────────────────────────────────────────

    // ShipConfig::GetExpeditionBuilding S 00555510 for the ship owner's tribe (fatal in the original without an entry)
    RegistryEntry? ExpeditionBuildingOf(Ship s) =>
        PlayerTable.IsSlot(s.Owner) && Players[s.Owner].Tribe is { } tribe
        && Config.ExpeditionBuilding.TryGetValue(Ref<TribeDef>.To(tribe), out var b) ? b.Entry : null;

    // frameCost ++ cost (GoodAmountList_AddList S 00552bb0: a good already listed gets the amount added, a new one is appended)
    static List<(RegistryEntry Good, int Count)> BuildingCost(BuildingDef d)
    {
        var list = new List<(RegistryEntry Good, int Count)>();
        foreach (var part in new[] { d.Construction.FrameCost, d.Construction.Cost })
            foreach (var a in part)
            {
                if (a.Good?.Entry is not { } good) continue;
                int i = list.FindIndex(x => ReferenceEquals(x.Good, good));
                if (i >= 0) list[i] = (good, list[i].Count + a.Amount);
                else list.Add((good, a.Amount));
            }
        return list;
    }

    // GoodAmountList::RemoveAmount S 005525b0: the first entry of the good loses the amount; at exactly 0 the last entry is
    // copied over it and the list shrinks; no entry, nothing
    static void RemoveAmount(List<(RegistryEntry Good, int Count)> list, RegistryEntry good, int amount)
    {
        int i = list.FindIndex(x => ReferenceEquals(x.Good, good));
        if (i < 0) return;
        int left = list[i].Count - amount;
        if (left == 0)
        {
            list[i] = list[^1];
            list.RemoveAt(list.Count - 1);
        }
        else list[i] = (good, left);
    }

    /// <summary>
    /// <c>NNavy::Expedition::GatherCargo</c> S 005b8470, once per still tick in expedition state 3; true when ready.
    /// <list type="bullet">
    /// <item>No unit and nobody in the cargo: without an open order one is created for the tribe's basic soldier
    /// (<c>MilitaryConfig::GetSoldierId(tribe, 0, 0)</c>) and linked to the ship; with one open, on <c>(tick + id) % 1000 == 0</c>
    /// the supply status at the harbour flag is reported (1 <c>!Harbor is not Connected</c>, 2 <c>!No Soldier for Expedition
    /// found</c>; the original sends each only when no such message is near the ship, the remake's refreshed message).</item>
    /// <item>No unit, settlers in the cargo: each becomes a unit (<c>Settler_LinkShip</c>).</item>
    /// <item>Units, nobody in the cargo: every settler waiting at the harbour flag whose ship link is this ship is linked to the
    /// cargo and boards (<c>EnterShip</c>, then <c>Abort</c>).</item>
    /// <item>Units and somebody in the cargo: ready.</item>
    /// </list>
    /// Then the materials: <c>frameCost ++ cost</c> of the expedition building less one per package aboard; while anything is
    /// missing the ship is not ready: the open requests are subtracted too; nothing left to request → every package on the
    /// harbour flag that is routed, lies on the flag and targets this ship is loaded and its request cancelled; else requests for
    /// the rest (<c>NeedGoods::AddRequests</c>, in list order).
    /// </summary>
    bool GatherCargo(Ship s)
    {
        bool ready = false;
        var village = Village;
        var flag = Navy.HarbourFlagOf(s.Id);
        if (s.ExpeditionUnits.Count == 0)
        {
            if (s.Settlers.Count == 0)
            {
                var soldier = village is not null && PlayerTable.IsSlot(s.Owner) && Players[s.Owner].Tribe is { } tribe
                    ? SoldierTable.GetSoldier(village.MilitaryConfig, tribe, 0, 0)?.Entry : null;
                if (s.ExpeditionOrders.Count == 0)
                {
                    if (soldier is not null) village!.CreateShipOrder(s, soldier);
                }
                else if (Phase(s, SupplyReportPeriod) && soldier is not null && flag is not null)
                {
                    switch (village!.GetSupplyStatus(s.Owner, soldier, flag.Cell))
                    {
                        case 1:
                            ExpeditionMessage(s, "!Harbor is not Connected", true);
                            break;
                        case 2:
                            ExpeditionMessage(s, "!No Soldier for Expedition found", true);
                            break;
                    }
                }
            }
            else
            {
                foreach (var id in s.Settlers.ToArray())
                    if (Cargo.SettlerOf(id) is { } settler) LinkShipUnit(settler, s.Id);
            }
        }
        else if (s.Settlers.Count == 0)
        {
            if (flag is not null)
                foreach (var id in flag.WaitingSettlers.ToArray())
                {
                    if (Cargo.SettlerOf(id) is not { } settler || settler.Ship != s.Id) continue;
                    ShipCargo.LinkCargoSettler(s, settler);
                    Cargo.EnterShip(settler, true);
                    settler.Movement.Abort();
                }
        }
        else ready = true;
        if (ExpeditionBuildingOf(s)?.Definition is not BuildingDef type || Transport is not { } transport) return ready;
        var missing = BuildingCost(type);
        foreach (var id in s.Packages)
            if (Cargo.PackageOf(id) is { } p) RemoveAmount(missing, p.Good, 1);
        if (missing.Sum(x => x.Count) == 0) return ready;
        ready = false;
        foreach (var n in transport.NeedsOf(s.Id)) RemoveAmount(missing, n.Good, 1);
        if (missing.Sum(x => x.Count) == 0)
        {
            if (flag is null) return false;
            for (int stack = 0; stack < 6; stack++)
            {
                var packages = flag.Stacks[stack].Packages;
                // an index per stack (NNet_FlagPackageStacks_IterNext): taking a package off skips the one moving into its place
                for (int index = 0; index < packages.Count; index++)
                {
                    var p = packages[index];
                    if (!p.HasNextWaypoint || !p.PlacedOnFlag || !p.HasTarget || p.TargetShip != s.Id) continue;
                    transport.LoadPackageIntoCargo(s, p);
                    transport.CancelShipRequestForPackage(s, p);
                }
            }
            return false;
        }
        foreach (var (good, count) in missing)
            for (int i = 0; i < count; i++) transport.AddShipRequest(s, good);
        return false;
    }

    // ── Founding the colony ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Expedition::FindBuildingPosition</c> S 005b7e50 (navy-and-military.md §6): hex rings 1 .. <c>territoryRange − 1</c> around
    /// the target harbour (<c>MapRingIterator_Next</c> S 00600e90: each ring starts one step in direction 4 and walks the directions
    /// 0..5; the harbour cell itself is not tested); the first cell on the harbour's landmass whose entrance (one step in
    /// direction 1) is more than one cell from the harbour and where the expedition building may stand for nobody with the player
    /// as the alternative owner, borders allowed (<c>GameQuery::CanPlaceBuildingAt</c>). None: (−1, −1).
    /// </summary>
    public MapPos FindBuildingPosition(Ship s)
    {
        if (HarbourById(s.Movement.TargetHarbour) is not { } h || ExpeditionBuildingOf(s)?.Definition is not BuildingDef type) return MapPos.None;
        // the original's (uint)(range - 1) loops forever for a range of 0; no ring is walked then
        int max = type.Military.TerritoryRange - 1;
        if (max < 1) return MapPos.None;
        int region = Map.InMap(h.Cell) ? Map.ContinentAt(h.Cell) : -1;
        int ring = 0, dir = 6, step = 0;
        var cur = h.Cell;
        while (Next())
        {
            if (Map.InMap(cur) && Map.ContinentAt(cur) == region && HexGrid.Distance(HexGrid.Step(cur, 1), h.Cell) > 1
                && Map.Query.CanPlaceBuildingTypeAt(type, cur, -1, false, s.Owner, true))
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
    /// Expedition state 6, founding (navy.md §3.10), in this order: the building position (<see cref="FindBuildingPosition"/>;
    /// none → false); the expedition building (<see cref="VillageSystem.PlaceExpeditionBuilding"/>); the harbour's flag for its
    /// cell's owner (<see cref="HarbourLinks.PlaceFlagAndRevealExitsForCellOwner"/>); a street from the harbour cell to the building's entrance
    /// flag (the navy's planner, type 0); <c>Distances::UpdateBuilding</c>; each unit unlinked from the ship and, while the building
    /// wants a garrison, made its soldier, unlinked from the cargo and disembarked; each package aboard whose good the building
    /// still needs (<c>frameCost ++ cost</c>) discarded; <see cref="Finish"/>. True when founded.
    /// </summary>
    bool FoundColony(Ship s)
    {
        var pos = FindBuildingPosition(s);
        if (pos.X == -1) return false;
        if (ExpeditionBuildingOf(s) is not { } typeEntry || Village is not { } village) return false;
        var b = village.PlaceExpeditionBuilding(s.Owner, pos, typeEntry);
        if (b is null) return false;
        if (HarbourById(s.Movement.TargetHarbour) is { } h)
        {
            HarbourLinks.PlaceFlagAndRevealExitsForCellOwner(h);
            if (Net is { } net && net.FlagById(b.EntranceFlag) is { } entrance)
            {
                var planner = SeaRoutes.PlannerFor(net, s.Owner);
                planner.BuildStreet(h.Cell, StreetType.Land);
                planner.ExtendTo(entrance.Cell);
                var path = planner.TakePath();
                net.BuildStreet(s.Owner, path, StreetType.Land);
            }
        }
        var military = World.TryGetSystem<MilitarySystem>(out var ms) ? ms : null;
        military?.EnemyDistances.UpdateBuildingDistances(b);
        foreach (var id in s.ExpeditionUnits.ToArray())
        {
            if (Cargo.SettlerOf(id) is not { } unit)
            {
                s.ExpeditionUnits.Remove(id);
                continue;
            }
            UnlinkShipUnit(unit, s);
            if (military is not null && military.Garrisons.WantedGarrison(b) != 0 && unit is Soldier soldier)
            {
                military.Garrisons.LinkSoldier(b, soldier);
                ShipCargo.UnlinkCargoSettler(s, unit);
                Cargo.DisembarkAt(unit, s);
            }
        }
        var cost = BuildingCost(b.Definition);
        foreach (var id in s.Packages.ToArray())
        {
            if (Cargo.PackageOf(id) is not { } p) continue;
            int i = cost.FindIndex(x => ReferenceEquals(x.Good, p.Good) && x.Count > 0);
            if (i < 0) continue;
            RemoveAmount(cost, p.Good, 1);
            Transport!.DiscardCargoPackage(s, p);
        }
        Finish(s);
        return true;
    }
}
