using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The ship side of sea attacks (navy.md §2.9, §3.11; navy-and-military.md §5): the harbour finders the military asks
/// (IMilitaryNavy), the ship choice of AttackConnector::SendSoldiersBySea, the links of a ship to its route, its fight and its
/// soldiers, and the mission (NNavy::Military). Read 2026-10-16: S 005b6090, S 005b48c0, S 005b5f50, S 005b65d0, S 005b4fe0, S
/// 005b5e00, S 005b47d0, S 00575510, S 005ba250, S 005b9f30, S 005b9eb0, S 005ba190, S 005b9cd0, S 005b6970, S 0053c0d0, S
/// 0053c100, S 0053c130, S 0053c160, S 0053c070, S 0053c0a0, S 00571500.
/// </para>
/// </remarks>
public sealed partial class NavySystem : IMilitaryNavy
{
    MilitarySystem? Military { get; set; }

    Soldier? SoldierOf(EntityId id) => Settlers?.ById(id) as Soldier;

    int ContinentOf(MapPos c) => Map.InMap(c) ? Map.ContinentAt(c) : -1;

    // ── Harbour finders ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Harbor::EvaluateRouteToPlayer(h, player, player, militaryActive)</c> S 005b48c0: over the exits with a route whose far end
    /// belongs to the player: the player has a ship on it → 0 when <paramref name="militaryActive"/> and that ship's mission is
    /// active, else status 3; no ship → 0 when an idle ship of the player is found for the exit
    /// (<see cref="FindNearestIdleShipAtHarbourExit"/>), else status 1. The last status wins; 2 = no route to the player.
    /// </summary>
    public int EvaluateRouteToPlayer(Harbour h, int player, bool militaryActive)
    {
        int status = 2;
        foreach (var e in h.Exits)
        {
            if (RouteById(e.Route) is not { } r || HarbourById(r.Opposite(h.Id)) is not { } other) continue;
            if (other.Owner == -1 || other.Owner != player) continue;
            if (HasPlayerShip(r, player))
            {
                if (militaryActive && PlayerShipOn(r, player) is { MilitaryActive: true }) return 0;
                status = 3;
            }
            else
            {
                if (FindNearestIdleShipAtHarbourExit(player, e) is not null) return 0;
                status = 1;
            }
        }
        return status;
    }

    /// <summary>
    /// <c>HarborList::FindNearestWithPlayerShipRoute</c> S 005b6090: of the harbours of <paramref name="harbourOwner"/> (list order)
    /// on the landmass of <paramref name="pos"/>, the nearest (strict) whose route evaluation for <paramref name="shipPlayer"/> is
    /// 0; <paramref name="status"/> receives every evaluation, so the last one stays.
    /// </summary>
    public Harbour? FindNearestWithPlayerShipRoute(MapPos pos, int shipPlayer, int harbourOwner, bool militaryActive, ref int status)
    {
        int body = ContinentOf(pos);
        Harbour? best = null;
        int bestDistance = int.MaxValue;
        foreach (var h in harbours)
        {
            if (h.Owner != harbourOwner || ContinentOf(h.Cell) != body) continue;
            int st = EvaluateRouteToPlayer(h, shipPlayer, militaryActive);
            status = st;
            if (st != 0) continue;
            int d = HexGrid.Distance(h.Cell, pos);
            if (d < bestDistance)
            {
                best = h;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Harbor::FindExitConnectedTo(h, other)</c> S 005b4fe0: the first exit whose route's far end is <paramref name="other"/>.
    /// </summary>
    public HarbourExit? FindExitConnectedTo(Harbour h, Harbour other)
    {
        foreach (var e in h.Exits)
            if (RouteById(e.Route) is { } r && r.Opposite(h.Id) == other.Id) return e;
        return null;
    }

    /// <summary>
    /// <c>HarborList::FindNearestConnectedTo(pos, player, target, maxDist)</c> S 005b5f50: the player's harbours on the landmass of
    /// <paramref name="pos"/> with an exit route to <paramref name="target"/>, closer than <paramref name="maxDistance"/>; the limit
    /// shrinks with every hit, so the first of equals wins.
    /// </summary>
    public Harbour? FindNearestConnectedTo(MapPos pos, int player, Harbour target, int maxDistance)
    {
        int body = ContinentOf(pos);
        Harbour? best = null;
        foreach (var h in harbours)
        {
            if (h.Owner != player || ContinentOf(h.Cell) != body || FindExitConnectedTo(h, target) is null) continue;
            int d = HexGrid.Distance(pos, h.Cell);
            if (d < maxDistance)
            {
                maxDistance = d;
                best = h;
            }
        }
        return best;
    }

    /// <summary>
    /// The range of the own harbour connected to the landing harbour (<c>FindOwnHarborConnectedToTargetHarbor</c>: <c>PUSH 0x19</c> at
    /// S 005b65f9).
    /// </summary>
    public const int ConnectedHarbourRange = 25;

    /// <summary>
    /// <c>HarborList::FindOwnHarborConnectedToTargetHarbor</c> S 005b65d0: <c>H1</c> = the landing harbour at the target
    /// (<see cref="FindNearestWithPlayerShipRoute"/>), then the player's harbour connected to it nearest to
    /// <paramref name="from"/> within 25 (<see cref="FindNearestConnectedTo"/>).
    /// </summary>
    public Harbour? FindOwnHarbourConnectedToTargetHarbour(MapPos from, MapPos target, int player, int targetOwner, bool militaryActive)
    {
        int status = 0;
        // [deviation: crash] S 005b65d0: the original passes H1 on unchecked; a missing landing harbour connects to nothing
        if (FindNearestWithPlayerShipRoute(target, player, targetOwner, militaryActive, ref status) is not { } h1) return null;
        return FindNearestConnectedTo(from, player, h1, ConnectedHarbourRange);
    }

    MapPos IMilitaryNavy.FindNearestWithPlayerShipRoute(MapPos pos, int shipPlayer, int harbourOwner, bool militaryActive, ref int status) =>
        FindNearestWithPlayerShipRoute(pos, shipPlayer, harbourOwner, militaryActive, ref status)?.Cell ?? MapPos.None;

    MapPos IMilitaryNavy.FindOwnHarbourConnectedToTargetHarbour(MapPos from, MapPos target, int player, int targetOwner, bool militaryActive) =>
        FindOwnHarbourConnectedToTargetHarbour(from, target, player, targetOwner, militaryActive)?.Cell ?? MapPos.None;

    /// <inheritdoc/>
    public int NearestHarbourWithEnemyRoute(MapPos cell, int player, bool filterDiplomacy)
    {
        if (!PlayerTable.IsSlot(player)) return -1;
        int body = ContinentOf(cell);
        int best = -1, bestDistance = int.MaxValue;
        foreach (var h in harbours)
        {
            if (h.Owner != player || ContinentOf(h.Cell) != body || !HasRouteToEnemyHarbour(h, player, filterDiplomacy)) continue;
            int d = HexGrid.Distance(h.Cell, cell);
            if (d < bestDistance)
            {
                best = d;
                bestDistance = d;
            }
        }
        return best;
    }

    // Harbor::HasRouteToEnemyHarbor S 005b47d0
    bool HasRouteToEnemyHarbour(Harbour h, int player, bool filterDiplomacy)
    {
        var me = Players[player];
        foreach (var e in h.Exits)
        {
            if (RouteById(e.Route) is not { } r || HarbourById(r.Opposite(h.Id)) is not { } other) continue;
            if (!PlayerTable.IsSlot(other.Owner)) continue;
            if (me.IsEnemyOf(Players[other.Owner]) && (!filterDiplomacy || !me.Military.IgnoresDistanceTo(other.Owner))) return true;
        }
        return false;
    }

    // ── The ship of a sea attack ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ship choice of <c>AttackConnector::SendSoldiersBySea(building, count)</c> S 00575510: <c>H2</c> = the building owner's
    /// harbour connected to the target's landing harbour, <c>H1</c> = that landing harbour (both with the mission flag); <c>H1</c>
    /// must have an exit to <c>H2</c> and lie closer to the target than its territory range + 1; the route is the one of
    /// <c>H2</c>'s exit toward <c>H1</c>. When the attacker already has a ship on it (else the route's first ship), that ship serves
    /// only while its mission is active and carries this fight; otherwise the attacker's nearest idle ship at the exit is linked to
    /// the route and to the fight (which activates its mission). None = nobody goes by sea from this building.
    /// </summary>
    public EntityId PrepareSeaAttackShip(Fight fight, Building building, Building target)
    {
        if (FindOwnHarbourConnectedToTargetHarbour(building.Cell, target.Cell, building.Owner, target.Owner, true) is not { } h2) return EntityId.None;
        int status = 0;
        // [deviation: crash] S 00575510: the original reads H1 unchecked
        if (FindNearestWithPlayerShipRoute(target.Cell, building.Owner, target.Owner, true, ref status) is not { } h1) return EntityId.None;
        if (FindExitConnectedTo(h1, h2) is null) return EntityId.None;
        if (HexGrid.Distance(h1.Cell, target.Cell) >= target.TerritoryRange + 1) return EntityId.None;
        if (FindExitConnectedTo(h2, h1) is not { } exit || RouteById(exit.Route) is not { } route) return EntityId.None;
        int attacker = fight.AttackerPlayer;
        Ship? ship;
        if (HasPlayerShip(route, attacker))
        {
            // NavyShipRoute::GetPlayerEntryOrFirst S 005b6ca0
            ship = PlayerShipOn(route, attacker) ?? (route.Ships.Count > 0 ? ShipById(route.Ships[0]) : null);
            if (ship is null || !ship.MilitaryActive || ship.MilitaryFight != fight.Id) return EntityId.None;
        }
        else
        {
            ship = FindNearestIdleShipAtHarbourExit(attacker, exit);
            if (ship is null) return EntityId.None;
            LinkMilitaryRoute(route, ship);
            LinkMilitaryFight(fight, ship);
        }
        return ship.Id;
    }

    /// <inheritdoc/>
    public void LinkMilitarySoldier(Soldier soldier, EntityId ship)
    {
        if (ShipById(ship) is not { } s) return;
        soldier.Ship = s.Id;
        s.MilitarySoldiers.Add(soldier.Id);
    }

    /// <inheritdoc/>
    public void UnlinkMilitarySoldier(Soldier soldier)
    {
        if (ShipById(soldier.Ship) is { } s) s.MilitarySoldiers.Remove(soldier.Id);
        soldier.Ship = EntityId.None;
    }

    /// <inheritdoc/>
    public MapPos ShipTargetHarbourCell(EntityId ship) =>
        ShipById(ship) is { } s && HarbourById(s.Movement.TargetHarbour) is { } h ? h.Cell : MapPos.None;

    /// <inheritdoc/>
    public void FightDeleted(Fight fight)
    {
        while (fight.Ships.Count > 0)
        {
            var id = fight.Ships[^1];
            if (ShipById(id) is { } s) UnlinkMilitaryFight(fight, s);
            else fight.RemoveLastShip();
        }
    }

    /// <summary>
    /// The mission states of <c>NNavy::Military</c> (<c>Military +0x40</c>, <c>NNavy::Military::Update</c> S 005ba250,
    /// navy-and-military.md §5.3; the original names none): sail to the end the ship's player owns, unload, board the attackers,
    /// sail to the end the defender owns, land them, board the returning soldiers, sail back, land them.
    /// </summary>
    public static class MilitaryStates
    {
        public const int SailToOwnEnd = 0, Unload = 1, BoardAttackers = 2, SailToDefender = 3, LandAttackers = 4, BoardReturning = 5,
            SailBack = 6, LandReturning = 7;
    }

    // ── Links ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::Military::Activate</c> S 005b9cd0: mission state 0, active.
    /// </summary>
    static void ActivateMilitary(Ship s)
    {
        s.MilitaryState = MilitaryStates.SailToOwnEnd;
        s.MilitaryActive = true;
    }

    /// <summary>
    /// <c>NavyLink_LinkMilitaryRoute</c> S 0053c0d0: the ship into the route's list (which may build the sea street), the route set,
    /// the mission activated when it is not active.
    /// </summary>
    void LinkMilitaryRoute(ShipRoute r, Ship s)
    {
        AddRouteShip(r, s);
        SetRoute(s, r);
        if (!s.MilitaryActive) ActivateMilitary(s);
    }

    /// <summary>
    /// <c>NavyLink_LinkMilitaryFight</c> S 0053c130: the ship's fight set, the ship appended to the fight's ships (S 005706f0), the
    /// mission activated when it is not active.
    /// </summary>
    void LinkMilitaryFight(Fight f, Ship s)
    {
        s.MilitaryFight = f.Id;
        f.AddShip(s.Id);
        if (!s.MilitaryActive) ActivateMilitary(s);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMilitaryFight</c> S 0053c160: the ship's fight cleared; <c>Fight::RemoveShip</c> S 00571500 (the ship out of
    /// the fight's ships, every mission soldier still in this fight taken out of it); a mission still active is finished.
    /// </summary>
    void UnlinkMilitaryFight(Fight? f, Ship s)
    {
        s.MilitaryFight = EntityId.None;
        if (f is not null)
        {
            f.RemoveShip(s.Id);
            foreach (var id in s.MilitarySoldiers.ToArray())
                if (SoldierOf(id) is { } soldier && soldier.FightState.Fight == f) Military?.FightController.UnlinkFromFight(soldier, f);
        }
        if (s.MilitaryActive) FinishMilitary(s);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMilitaryRoute</c> S 0053c100: the ship out of the route's list first, then the route cleared, then a mission
    /// still active finished (the reverse of <see cref="SeaRoutes.UnlinkMovementRoute"/>).
    /// </summary>
    void UnlinkMilitaryRoute(ShipRoute r, Ship s)
    {
        RemoveRouteShip(r, s);
        ClearRoute(s);
        if (s.MilitaryActive) FinishMilitary(s);
    }

    // ── The mission (NNavy::Military, ship +0x40) ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::Military::Finish</c> S 005ba190: inactive; the fight unlinked (<see cref="UnlinkMilitaryFight"/>); every mission
    /// soldier unlinked, last to first; the ship taken off its route (<see cref="UnlinkMilitaryRoute"/>).
    /// </summary>
    internal void FinishMilitary(Ship s)
    {
        s.MilitaryActive = false;
        if (s.MilitaryFight.IsValid) UnlinkMilitaryFight(Military?.FightController.FightById(s.MilitaryFight), s);
        while (s.MilitarySoldiers.Count > 0)
        {
            var id = s.MilitarySoldiers[^1];
            if (SoldierOf(id) is { } soldier && soldier.Ship == s.Id) UnlinkMilitarySoldier(soldier);
            else s.MilitarySoldiers.RemoveAt(s.MilitarySoldiers.Count - 1);
        }
        if (RouteById(s.Movement.Route) is { } r) UnlinkMilitaryRoute(r, s);
    }

    /// <summary>
    /// <c>NavyShipRoute::GetEndHarborOwnedBy(player)</c> S 005b6970: harbour A when the player owns it, else B when owned, else null.
    /// </summary>
    Harbour? EndHarbourOwnedBy(ShipRoute r, int player)
    {
        if (HarbourById(r.HarbourA) is { } a && a.Owner == player) return a;
        if (HarbourById(r.HarbourB) is { } b && b.Owner == player) return b;
        return null;
    }

    /// <summary>
    /// <c>NNavy::Military::AllSoldiersLeftFight</c> S 005b9eb0: every mission soldier has left its fight (true for none).
    /// </summary>
    bool AllSoldiersLeftFight(Ship s)
    {
        foreach (var id in s.MilitarySoldiers)
            if (SoldierOf(id) is { } soldier && !soldier.FightState.LeftFight) return false;
        return true;
    }

    /// <summary>
    /// <c>NNavy::Military::BoardSettlersAtHarbor(returning)</c> S 005b9f30: true when every mission soldier is aboard; otherwise each
    /// soldier that is not aboard, not busy, stands on the cell of the ship's harbour and whose "left the fight" flag equals
    /// <paramref name="returning"/> is linked to the cargo and boards (<c>EnterShip</c> without the flag unlink, then
    /// <c>Abort</c>), all in one call, and the result is false.
    /// </summary>
    bool BoardSettlersAtHarbour(Ship s, bool returning)
    {
        bool all = true;
        foreach (var id in s.MilitarySoldiers)
            if (SoldierOf(id) is { } soldier && !IsAboard(soldier.Movement))
            {
                all = false;
                break;
            }
        if (all) return true;
        // [deviation: crash] S 005b9f30: the original reads the harbour unchecked
        if (HarbourById(s.Movement.TargetHarbour) is not { } h) return false;
        foreach (var id in s.MilitarySoldiers.ToArray())
        {
            if (SoldierOf(id) is not { } soldier) continue;
            var m = soldier.Movement;
            if (IsAboard(m) || m.IsBusy || soldier.Cell != h.Cell || soldier.FightState.LeftFight != returning) continue;
            LinkCargoSettler(s, soldier);
            EnterShip(soldier, false);
            m.Abort();
        }
        return false;
    }

    /// <summary>
    /// <c>NNavy::Military::Update</c> S 005ba250 (navy-and-military.md §5.3), on the ship's still ticks in ship state 5; true when the
    /// mission is over. Nothing while inactive, under way or between route legs. 0 sail to the route end the ship's player owns
    /// → 1; 1 unload until idle → 2; 2 all soldiers left their fight → 7, else board them (not returning) → 3 when all are aboard;
    /// 3 sail to the end the fight's defender owns → 4 (none → 7); 4 one soldier off per <c>% 5</c> tick, → 5 when nobody is left
    /// or all left the fight; 5 board the returning soldiers → 6 when all are aboard; 6 sail to the other end → 7; 7 one off per
    /// <c>% 5</c> tick, a mission soldier among them unlinked; nobody left → <see cref="FinishMilitary"/>, over.
    /// </summary>
    internal bool UpdateMilitary(Ship s)
    {
        if (!s.MilitaryActive || !s.Movement.LyingStill) return false;
        var route = RouteById(s.Movement.Route);
        switch (s.MilitaryState)
        {
            case MilitaryStates.SailToOwnEnd:
                // [known] S 005ba250 case 0 is unchecked: GetEndHarborOwnedBy S 005b6970 returns null when no end is the owner's (and
                // reads a null route), and MoveToHarbor S 005b97f0 dereferences it (harbor+0x18, FindDockingPositionOf), so the original
                // crashes. It can happen: a harbour exit (UnlinkMovementsOfPlayer S 005b70a0 -> NavyLink_UnlinkMovementRoute S 0053c3f0)
                // takes the ship off its route without finishing the mission. [deviation: crash] S 005ba250: the ship stays where it
                // is.
                if (route is not null && EndHarbourOwnedBy(route, s.Owner) is { } own) MoveToHarbour(s, own);
                s.MilitaryState = MilitaryStates.Unload;
                return false;
            case MilitaryStates.Unload:
                if (!UnloadStep(s)) s.MilitaryState = MilitaryStates.BoardAttackers;
                return false;
            case MilitaryStates.BoardAttackers:
                if (AllSoldiersLeftFight(s)) s.MilitaryState = MilitaryStates.LandReturning;
                else if (BoardSettlersAtHarbour(s, false)) s.MilitaryState = MilitaryStates.SailToDefender;
                return false;
            case MilitaryStates.SailToDefender:
            {
                // [known] the fight read (S 005ba250, Generic_GetDword18 of +0x20, then +0x1c) is unchecked but cannot be reached while
                // the mission is active: the Fight dtor unlinks it through NavyLink_UnlinkMilitaryFight S 0053c160 -> Military::Finish
                // S 005ba190 (here: DeleteFight -> FightDeleted -> UnlinkMilitaryFight -> FinishMilitary). A null route here (harbour
                // exit, S 005b70a0 / S 0053c3f0) is a crash in the original; [deviation: crash] S 005ba250: the remake goes to 7. The
                // original goes to 7 only when the defender owns no route end.
                var fight = Military?.FightController.FightById(s.MilitaryFight);
                if (route is not null && fight is not null && EndHarbourOwnedBy(route, fight.DefenderPlayer) is { } enemy)
                {
                    MoveToHarbour(s, enemy);
                    s.MilitaryState = MilitaryStates.LandAttackers;
                }
                else s.MilitaryState = MilitaryStates.LandReturning;
                return false;
            }
            case MilitaryStates.LandAttackers:
                if (AllSoldiersLeftFight(s) || !DisembarkOneSettler(s, out _)) s.MilitaryState = MilitaryStates.BoardReturning;
                return false;
            case MilitaryStates.BoardReturning:
                if (BoardSettlersAtHarbour(s, true)) s.MilitaryState = MilitaryStates.SailBack;
                return false;
            case MilitaryStates.SailBack:
                SailToOppositeRouteEnd(s);
                s.MilitaryState = MilitaryStates.LandReturning;
                return false;
            case MilitaryStates.LandReturning:
                if (!DisembarkOneSettler(s, out var left))
                {
                    if (s.MilitaryActive) FinishMilitary(s);
                    return true;
                }
                if (left is Soldier soldier && s.MilitarySoldiers.Contains(soldier.Id)) UnlinkMilitarySoldier(soldier);
                return false;
        }
        return false;
    }
}
