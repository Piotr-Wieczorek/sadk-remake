using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// A ship's military mission (<c>NNavy::Military</c>, ship <c>+0x40</c>; navy.md §2.9, §3.11; navy-and-military.md §5.3): the
/// links of a ship to its route, its fight and its soldiers, the mission's start and finish, the boarding and the "all left the
/// fight" test, as operations the named piece <c>navy.militaryMission</c> (<see cref="MilitaryMission"/>) and the sea dispatch
/// call, and mods too. Read 2026-10-16: S 005b9f30, S 005b9eb0, S 005ba190, S 005b9cd0, S 005b6970, S 0053c0d0, S 0053c100,
/// S 0053c130, S 0053c160, S 0053c070, S 0053c0a0, S 00571500.
/// </para>
/// </remarks>
public sealed partial class NavySystem
{
    /// <summary>
    /// The ships' military missions, the named piece <c>navy.militaryMission</c> (<see cref="MilitaryMission"/>, a mod's class
    /// under the name).
    /// </summary>
    [ModApi]
    public IMilitaryMission Mission => mission ??= World.Named.TryGet<IMilitaryMission>(NavyNames.MilitaryMissionRegistry, NavyNames.MilitaryMission, out var m)
        ? m : throw new InvalidOperationException($"no mod of the set registers the {NavyNames.MilitaryMission}");
    IMilitaryMission? mission;

    /// <summary>
    /// The fight the ship's mission serves (<c>Military +0x20</c>), or null: none, or no military in the world.
    /// </summary>
    [ModApi]
    public Fight? MissionFight(Ship s) => Military?.FightController.FightById(s.MilitaryFight);

    // ── Links ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::Military::Activate</c> S 005b9cd0: mission state 0 (<see cref="MissionStates.SailToOwnEnd"/>), active. A ship in
    /// state 0 (<see cref="ShipStates.SearchShipRoute"/>) takes an active mission up on its next still tick.
    /// </summary>
    [ModApi]
    public void ActivateMilitary(Ship s)
    {
        s.MilitaryState = MissionStates.SailToOwnEnd;
        s.MilitaryActive = true;
    }

    /// <summary>
    /// <c>NavyLink_LinkMilitaryRoute</c> S 0053c0d0: the ship into the route's list (which may build the sea street), the route set,
    /// the mission activated when it is not active (<see cref="ActivateMilitary"/>).
    /// </summary>
    [ModApi]
    public void LinkMilitaryRoute(ShipRoute r, Ship s)
    {
        AddRouteShip(r, s);
        SetRoute(s, r);
        if (!s.MilitaryActive) ActivateMilitary(s);
    }

    /// <summary>
    /// <c>NavyLink_LinkMilitaryFight</c> S 0053c130: the ship's fight set, the ship appended to the fight's ships (S 005706f0), the
    /// mission activated when it is not active (<see cref="ActivateMilitary"/>).
    /// </summary>
    [ModApi]
    public void LinkMilitaryFight(Fight f, Ship s)
    {
        s.MilitaryFight = f.Id;
        f.AddShip(s.Id);
        if (!s.MilitaryActive) ActivateMilitary(s);
    }

    /// <summary>
    /// A mission started on a route (remake addition, the original's links in the order <c>AttackConnector::SendSoldiersBySea</c>
    /// S 00575510 makes them for an idle ship): <see cref="LinkMilitaryRoute"/>, then with a fight <see cref="LinkMilitaryFight"/>.
    /// Without a fight the mission carries soldiers a mod links to it (<see cref="BoardMission"/>); the base mission's state 3
    /// (<see cref="MilitaryMission"/>) lands nobody without one, so such a mission's mod handles its states.
    /// </summary>
    [ModApi]
    public void StartMission(Ship s, ShipRoute r, Fight? fight)
    {
        LinkMilitaryRoute(r, s);
        if (fight is not null) LinkMilitaryFight(fight, s);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMilitaryFight</c> S 0053c160: the ship's fight cleared; <c>Fight::RemoveShip</c> S 00571500 (the ship out of
    /// the fight's ships, every mission soldier still in this fight taken out of it); a mission still active is finished.
    /// </summary>
    public void UnlinkMilitaryFight(Fight? f, Ship s)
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
    public void UnlinkMilitaryRoute(ShipRoute r, Ship s)
    {
        RemoveRouteShip(r, s);
        ClearRoute(s);
        if (s.MilitaryActive) FinishMilitary(s);
    }

    /// <summary>
    /// A soldier sent to a ship's mission as a returning fighter (remake addition, the original's steps): linked to the mission
    /// (<c>NavyLink_LinkMilitarySoldier</c> S 0053c070, <see cref="LinkMilitarySoldier"/>), then state 0x21
    /// (<c>Soldier::Update</c> S 006594a0: with a ship link it walks to the ship's harbour, 0x31, and waits there until it is
    /// aboard, 0x32; set ashore again it goes home). The mission boards it in a state that boards (<see cref="BoardMilitarySoldiers"/>).
    /// The ship needs its harbour (<see cref="ShipMovement.TargetHarbour"/>, set when the mission's state 0 sails it to its
    /// loading end): a soldier sent to a ship without one stops (state 3), as in the original.
    /// </summary>
    [ModApi]
    public void BoardMission(Soldier soldier, Ship ship)
    {
        LinkMilitarySoldier(soldier, ship.Id);
        soldier.State = MilitarySystem.States.GoHome;
    }

    /// <summary>
    /// <c>Movement::SailToOppositeRouteEnd</c> S 005b9990: the ship to route end B when its harbour is A, else to A (the mission's
    /// state 6, the expedition's state 3); nothing without a route.
    /// </summary>
    [ModApi]
    public void SailToOppositeRouteEnd(Ship s) => Navigation.SailToOppositeRouteEnd(s);

    // ── The mission (NNavy::Military, ship +0x40) ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::Military::Finish</c> S 005ba190: inactive; the fight unlinked (<c>NavyLink_UnlinkMilitaryFight</c> S 0053c160);
    /// every mission soldier unlinked, last to first; the ship taken off its route (<c>NavyLink_UnlinkMilitaryRoute</c> S 0053c100).
    /// The ship's own state is left as it is: the ferry (<see cref="ShipFerry"/>) sends a ship whose mission is over home.
    /// </summary>
    [ModApi]
    public void FinishMilitary(Ship s)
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
    [ModApi]
    public Harbour? EndHarbourOwnedBy(ShipRoute r, int player)
    {
        if (HarbourById(r.HarbourA) is { } a && a.Owner == player) return a;
        if (HarbourById(r.HarbourB) is { } b && b.Owner == player) return b;
        return null;
    }

    /// <summary>
    /// <c>NNavy::Military::AllSoldiersLeftFight</c> S 005b9eb0: every mission soldier has left its fight (true for none).
    /// </summary>
    [ModApi]
    public bool AllMilitarySoldiersLeftFight(Ship s)
    {
        foreach (var id in s.MilitarySoldiers)
            if (SoldierOf(id) is { } soldier && !soldier.FightState.LeftFight) return false;
        return true;
    }

    /// <summary>
    /// <c>NNavy::Military::BoardSettlersAtHarbor(returning)</c> S 005b9f30: true when every mission soldier is aboard; otherwise each
    /// soldier that is not aboard, not busy, stands on the cell of the ship's harbour and whose "left the fight" flag equals
    /// <paramref name="returning"/> is linked to the cargo and boards (<c>EnterShip</c> without the flag unlink, then
    /// <c>Abort</c>), all in one call, while the ship has room for soldiers (<c>navy.shipCapacity</c>, <see cref="CapacityOf"/>:
    /// the original's has no limit), and the result is false.
    /// </summary>
    [ModApi]
    public bool BoardMilitarySoldiers(Ship s, bool returning)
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
        long room = CapacityOf(s, true);
        if (room != int.MaxValue)
            foreach (var id in s.MilitarySoldiers)
                if (SoldierOf(id) is { } aboard && IsAboard(aboard.Movement)) room--;
        foreach (var id in s.MilitarySoldiers.ToArray())
        {
            if (room <= 0) break;
            if (SoldierOf(id) is not { } soldier) continue;
            var m = soldier.Movement;
            if (IsAboard(m) || m.IsBusy || soldier.Cell != h.Cell || soldier.FightState.LeftFight != returning) continue;
            room--;
            LinkCargoSettler(s, soldier);
            EnterShip(soldier, false);
            m.Abort();
        }
        return false;
    }
}
