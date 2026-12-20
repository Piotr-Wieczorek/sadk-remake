using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>EExpeditionState</c> (<c>Expedition +0x4c</c>; value 1 is not used): the states of <c>NNavy::Expedition::Update</c>
/// S 005b8ac0 (<see cref="ShipExpedition"/>). A mod's states are <see cref="ModState"/>s.
/// </summary>
[ModApi]
public static class ExpeditionStates
{
    // the states of NNavy::Expedition::Update S 005b8ac0 (navy.md §3.10)
    public const int SailToStart = 0, WaitStartIdle = 2, GatherCargo = 3, SailToTarget = 4, WaitingForOrders = 5, FoundColony = 6,
        Return = 7, WaitReturnIdle = 8;
}

/// <summary>
/// Expeditions (<c>NNavy::Expedition</c>, navy.md §2.8, §3.10; navy-and-military.md §6) with the route commands that start, abort
/// and order them (<c>NavyShipRouteBackRef</c>): a ship assigned to a route toward a harbour the player does not own collects a
/// soldier and the building materials, sails, waits for the order and founds a colony. The state machine is the named piece
/// <c>navy.expedition</c> (<see cref="ShipExpedition"/>); this part holds the operations its states call (the loading steps, the
/// return, the finish) and the route commands' operations. Read 2026-10-16: S 005b8ac0, S 005b8470,
/// S 005b7e50, S 005b7b80, S 005b7c30, S 005b7d00, S 005b8370, S 005b8ab0, S 0053c010, S 005ba970, S 005ba720, S 005ba780,
/// S 005ba800, S 005ba870, S 005ba8f0, S 005baa50, S 0055a820, S 0053bfb0, S 0053bfe0, S 00600e90.
/// </summary>
[ModApi]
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
    public static void UnlinkShipUnit(Settler settler, Ship s)
    {
        settler.Ship = EntityId.None;
        s.ExpeditionUnits.Remove(settler.Id);
    }

    // ── The route commands (navy.md §5.1) ──────────────────────────────────────────────────────────────────────────

    // FindNearestIdleShipAtHarborExit(player, path[0]) S 005b3450: the exit at the route's first cell (HarborList::FindByExitPos,
    // Harbor::FindExitAt), then its finder
    public Ship? FindIdleShipForRoute(ShipRoute r, int player)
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

    // ── The steps of the expedition's states (ShipExpedition) ──────────────────────────────────────────────────────

    /// <summary>
    /// A player message of the expedition (<c>Expedition::Update</c> S 005b8ac0, <c>Expedition::GatherCargo</c> S 005b8470): the
    /// navy's kind (<see cref="NavySystem.ShipMessageType"/>), the ship's name key as its argument, at the ship's cell;
    /// <paramref name="refresh"/> refreshes a message of the same key instead of adding one.
    /// </summary>
    public void ExpeditionMessage(Ship s, string key, bool refresh = false) =>
        World.Emit(new MessagePosted(s.Owner, key, NavySystem.ShipMessageType, s.Cell) { Args = new[] { Navy.ShipNameKey(s) }, Refresh = refresh });

    /// <summary>
    /// <c>Expedition::ChooseStartHarbor</c> S 005b7b80: the route end the player owns (A checked first); with both owned, the end
    /// whose exit is nearer to the ship, B on ties. Null when the player owns neither (the original's unchecked null).
    /// </summary>
    public Harbour? ChooseStartHarbour(Ship s)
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
    public void Finish(Ship s)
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
    public void ReleaseUnitsAndOrders(Ship s)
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
    public void ReleaseAndDeactivate(Ship s)
    {
        ReleaseUnitsAndOrders(s);
        s.ExpeditionActive = false;
    }

    // ── Gathering the cargo ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>ShipConfig::GetExpeditionBuilding</c> S 00555510 for the player's tribe: the building an expedition founds its colony
    /// with; null for no slot, no tribe or no entry (fatal in the original). The expedition asks it through its piece
    /// (<see cref="ShipExpedition.BuildingType"/>).
    /// </summary>
    public RegistryEntry? ExpeditionBuilding(int player) => ExpeditionBuilding(player, Navy.BaseType);

    /// <summary>
    /// <see cref="ExpeditionBuilding(int)"/> of the ship's type (<see cref="Ship.Type"/>) for its owner: the building the ship's
    /// expedition founds its colony with.
    /// </summary>
    [ModApi(Since = "0.4")]
    public RegistryEntry? ExpeditionBuilding(Ship ship) => ExpeditionBuilding(ship.Owner, ship.Type);

    RegistryEntry? ExpeditionBuilding(int player, ShipType type) =>
        PlayerTable.IsSlot(player) && Players[player].Tribe is { } tribe
        && type.Values.ExpeditionBuilding.TryGetValue((TribeDef)tribe.Definition, out var b) ? b.Entry : null;

    // frameCost ++ cost (GoodAmountList_AddList S 00552bb0: a good already listed gets the amount added, a new one is appended)
    public static List<(RegistryEntry Good, int Count)> BuildingCost(BuildingDef d)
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
    // [decision: closed — a list helper of the expedition's loading]
    internal static void RemoveAmount(List<(RegistryEntry Good, int Count)> list, RegistryEntry good, int amount)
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
    /// the rest (<c>NeedGoods::AddRequests</c>, in list order). The building is the expedition piece's
    /// (<see cref="ShipExpedition.BuildingType"/>).
    /// </summary>
    public bool GatherCargo(Ship s)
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
        if (Navy.Expedition.BuildingType(new ExpeditionContext(Navy, s))?.Definition is not BuildingDef type || Transport is not { } transport) return ready;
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
    /// <c>Expedition::FindBuildingPosition</c> S 005b7e50 for the ship: the position of its expedition building
    /// (<see cref="ShipExpedition.BuildingType"/>) at the harbour it lies at or sails to, for its player, through the expedition
    /// piece (<see cref="ShipExpedition.FindBuildingPosition"/>); (−1, −1) without a harbour or a building.
    /// </summary>
    public MapPos FindBuildingPosition(Ship s)
    {
        var c = new ExpeditionContext(Navy, s);
        if (c.Target is not { } h || Navy.Expedition.BuildingType(c)?.Definition is not BuildingDef type) return MapPos.None;
        return Navy.Expedition.FindBuildingPosition(Navy, h, type, s.Owner);
    }

    /// <summary>
    /// <c>Expedition::FindBuildingPosition</c> S 005b7e50 without a ship: where <paramref name="player"/>'s building of the type
    /// would stand at the harbour, through the expedition piece (<see cref="ShipExpedition.FindBuildingPosition"/>, so a mod's
    /// search answers here too); (−1, −1) when nowhere. "Is there room for a colony" is this with
    /// <see cref="ExpeditionBuilding"/>.
    /// </summary>
    public MapPos FindBuildingPosition(Harbour harbour, BuildingDef type, int player) =>
        Navy.Expedition.FindBuildingPosition(Navy, harbour, type, player);
}
