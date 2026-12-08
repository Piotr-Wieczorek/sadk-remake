using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The ship side of sea attacks (navy.md §2.9, §3.11; navy-and-military.md §5): the harbour finders the military asks
/// (IMilitaryNavy), the ship choice of AttackConnector::SendSoldiersBySea and the soldiers' links to a ship; the mission's links and
/// steps are in NavySystem.Mission.cs and the named piece navy.militaryMission (MilitaryMission). Read 2026-10-16: S 005b6090,
/// S 005b48c0, S 005b5f50, S 005b65d0, S 005b4fe0, S 005b5e00, S 005b47d0, S 00575510, S 0053c070, S 0053c0a0.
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
}
