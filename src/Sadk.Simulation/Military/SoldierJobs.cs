using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

// The soldier's states (ISoldierJobs; NSettlers::Soldier::Update S 006594a0, read in Ghidra 2026-10-16; military.md §3.5.1).
// The generic part (exploration, death, regeneration, the "no job" rule) runs in Soldier.UpdateClass and calls back here; the
// state switch is Update below. The sea transport of a fight: 0x21 with a ship link walks to the ship's harbour (0x31), rides
// home (0x32); 0x28 → 0x34 → 0x37 → 0x33 in UpdateFightState (navy-and-military.md §5.3).
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The soldier states of <c>Soldier::Update</c> (settlers-jobs.md §2.4 numbering).
    /// </summary>
    public static class States
    {
        public const int Created = 1, Entered = 2, GoingHome = 3, ToBuilding = 4, LeaveToFight = 7, InBuilding = 0x0c, ToTargetFlag = 0x0d,
            WalkingHome = 0x0e, WaitingToLeave = 0x0f, LeavingSupplier = 0x11, GoHome = 0x21, ShipArrived = 0x26, EnteredFight = 0x28,
            Decide = 0x29, WalkToCell = 0x2a, AtCell = 0x2b, StepToSlot = 0x2c, LeavingFight = 0x2d, Fighting = 0x2e, BackToGrid = 0x2f,
            Striking = 0x30, HomeToShip = 0x31, HomeAboard = 0x32, FightAboard = 0x33, FightToShip = 0x34, FightAtShip = 0x37;
    }

    /// <summary>
    /// The links that keep a soldier out of the "no job" rule: its home, its order building, or a fight
    /// (<c>SoldierFightState::IsInFight</c> S 00566110).
    /// </summary>
    public bool HasLinks(Soldier soldier) => soldier.Building.IsValid || soldier.OrderBuilding.IsValid || soldier.FightState.IsInFight;

    /// <summary>
    /// <c>Soldier::TryCompleteOrderAtCurrentPos</c> S 0065a340 (from <c>MoveToHome::Start</c>): a homeless soldier at an own
    /// building or flag takes an open order there (<c>OrderSystem::FindOrderForSoldier</c>). [TODO] S 0065a340: not ported;
    /// it never completes one, so the soldier walks on to a barracks.
    /// </summary>
    public bool TryCompleteOrderAtCurrentPos(Soldier soldier) => false;

    /// <summary>
    /// The exploration of <c>Soldier::Update</c>: while moving, a changed cell with an unexplored cell of the owner within
    /// radius 2 of the cell it left explores that area (<c>Exploration::HasUnexploredInRadius</c> S 00677670,
    /// <c>MapModifier::ExploreArea</c> S 00674800).
    /// </summary>
    public void Explore(Soldier soldier, MapPos previousCell)
    {
        if (!soldier.Movement.IsBusy || soldier.Cell == previousCell || !PlayerTable.IsSlot(soldier.Player)) return;
        var map = Map;
        if (!map.InMap(previousCell)) return;
        bool unexplored = false;
        foreach (var c in HexGrid.Spiral(previousCell, 2))
            if (map.InMap(c) && !map.IsExplored(c, soldier.Player))
            {
                unexplored = true;
                break;
            }
        if (unexplored) map.ExploreArea(previousCell, 2, soldier.Player);
    }

    /// <summary>
    /// <c>Livepoints::UpdateRegeneration</c> S 0065dbc0: present in its building and in no fight, the counter climbs while it is not
    /// above <c>mi_setRegenerationRate</c>; past it one life point is added (up to <c>health</c>, not while the cinematic flag is
    /// set) and the counter restarts; elsewhere the counter is 0. One point every 102 ticks with the shipped rate of 100.
    /// </summary>
    public void UpdateRegeneration(Soldier soldier)
    {
        if (IsPresentInBuilding(soldier, false))
        {
            if (soldier.RegenCounter <= Config.RegenerationRate)
            {
                soldier.RegenCounter++;
                return;
            }
            if (!CinematicActive && soldier.HitPoints < soldier.MaxHealth)
            {
                soldier.HitPoints++;
                LifeChanged(soldier);
            }
        }
        soldier.RegenCounter = 0;
    }

    void LifeChanged(Soldier s) =>
        World.Emit(new SoldierLifeChanged(s.Id, s.HitPoints, s.MaxHealth <= 0 ? 1f : (float)s.HitPoints / s.MaxHealth));

    /// <summary>
    /// <c>Soldier::ReleaseHomeAndProjectiles</c> S 00659400: unlinked from its home; every projectile flying at it becomes a
    /// position at its cell (<c>ProjectileOwner::ClearSettler</c> S 00570530).
    /// </summary>
    public void ReleaseHomeAndProjectiles(Soldier soldier)
    {
        if (BuildingById(soldier.Building) is { } b) UnlinkSoldier(b, soldier);
        while (soldier.IncomingProjectiles.Count > 0)
            ClearProjectileSettler(soldier.IncomingProjectiles[^1], soldier);
    }

    /// <summary>
    /// Slot 14, <c>Soldier::ReleaseLinks</c> S 00658f40: the home, the ship, the order and the pairing.
    /// </summary>
    public void ReleaseLinks(Soldier soldier)
    {
        if (BuildingById(soldier.Building) is { } b) UnlinkSoldier(b, soldier);
        // ReleaseShipLink S 00656630: the expedition's units or the mission's soldiers
        if (World.TryGetSystem<NavySystem>(out var navy)) navy.ReleaseShipLink(soldier);
        else soldier.Ship = EntityId.None;
        UnlinkOrderAndPairing(soldier);
    }

    /// <summary>
    /// <c>Soldier::dtor</c> S 0065a4e0 [known], when the settler system erases or removes the soldier: its home and the
    /// projectiles flying at it (<see cref="ReleaseHomeAndProjectiles"/>), its order and pairing (<c>UnlinkOrderAndPairing</c>
    /// S 006588d0), then the fight state's destructor <c>SoldierFightState::Destruct</c> S 0065c080 (with a fight reference or
    /// <c>inFight</c>: <see cref="LeaveFight"/> and <see cref="ReleaseAll"/>, so the soldier leaves its fight's side list and
    /// a fight whose last soldier it was ends), then the bow's destructor (<c>Bow::dtor</c> S 0065f1f0: its last projectile's
    /// source becomes a position at the soldier's cell, <c>MilitaryLink_UnlinkProjectileFromSourceSoldier</c> S 0053ce90 →
    /// <c>ProjectileOwner::ClearSettler</c> S 00570530). A soldier whose <c>inFight</c> is set without a fight reference makes
    /// the original's <c>ReleaseAll</c> pass a null fight to <c>Fight::RemoveSoldier</c> S 005719b0 and crash (a ship deleted
    /// with soldiers of an active mission aboard); [deviation: crash] S 0065a4e0: the remake skips the side list there.
    /// </summary>
    public void Destroyed(Soldier soldier)
    {
        ReleaseHomeAndProjectiles(soldier);
        UnlinkOrderAndPairing(soldier);
        var fs = soldier.FightState;
        if (fs.Fight is not null || fs.InFight)
        {
            LeaveFight(soldier);
            ReleaseAll(soldier);
        }
        if (soldier.LastProjectile is { } p)
        {
            p.Source.Settler = EntityId.None;
            p.Source.Cell = soldier.Cell;
            p.Source.Kind = 2;
            soldier.LastProjectile = null;
        }
    }

    /// <summary>
    /// <c>Soldier::OnEnterBuilding</c> S 00659300: a fight state still held is released; with an order building (the newcomer of
    /// an exchange) the paired old soldier is unlinked from the entered building and this one linked instead.
    /// </summary>
    internal void OnSoldierEnteredBuilding(Soldier s, EntityId building)
    {
        if (s.FightState.IsInFight) ReleaseAll(s);
        if (!s.OrderBuilding.IsValid || BuildingById(building) is not { } b) return;
        if (SoldierById(s.PairedSoldier) is { } old) UnlinkSoldier(b, old);
        LinkSoldier(b, s);
    }

    /// <summary>
    /// <c>Soldier::TryStartGoToWorkplace</c> S 00658d40: a ship goes first (state 0x26); without a home and an order building it
    /// fails; else <c>GoToWorkingPlace</c> in state 4.
    /// </summary>
    bool TryStartGoToWorkplace(Soldier s)
    {
        if (s.Ship.IsValid) return StartMoveToShip(s, ShipBoarding);
        if (!s.Building.IsValid && !s.OrderBuilding.IsValid) return false;
        return s.SetStateAndStartMovie(s.GoToWorkingPlaceMovie, States.ToBuilding);
    }

    /// <summary>
    /// The state switch of <c>Soldier::Update</c> S 006594a0.
    /// </summary>
    public void Update(Soldier s)
    {
        var fs = s.FightState;
        switch (s.State)
        {
            case States.Created:
                if (BuildingById(s.Building) is { } home && VillageSystem.IsHeadquartersType(home.Definition)) s.State = States.InBuilding;
                else s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeavingSupplier);
                return;
            case States.ToBuilding:
                if (!s.GoToWorkingPlaceMovie.Update()) return;
                if (!IsOnHomeBuildingCell(s))
                {
                    s.StopAndSetState3();
                    return;
                }
                s.State = States.InBuilding;
                if (BuildingById(s.Building) is { } arrived) GarrisonChangedOf(arrived);
                return;
            case States.LeaveToFight:
                if (!s.OwnLeaveBuilding.Update()) return;
                if (fs.Fight is { } leaving && leaving.Target.IsValid)
                {
                    EnterFight(s);
                    s.State = States.EnteredFight;
                    return;
                }
                s.State = States.GoHome;
                return;
            case States.InBuilding:
                UpdateInBuilding(s);
                return;
            case States.ToTargetFlag:
                if (fs.Fight is not { } attackFight)
                {
                    s.State = States.LeavingFight;
                    return;
                }
                if (!s.MoveToAttackBuildingMovie.Update()) return;
                if (BuildingById(attackFight.Target) is { } target && s.Cell == EntranceFlagCell(target.Id) && CanSoldierEnterTargetBuilding(attackFight, s))
                    CaptureTargetBuilding(s);
                s.State = States.LeavingFight;
                return;
            case States.WalkingHome:
                if (!s.ReturnToMilitaryBuildingMovie.Update()) return;
                if (IsPresentInBuilding(s, true))
                {
                    s.State = States.InBuilding;
                    return;
                }
                if (fs.IsInFight) ReleaseAll(s);
                s.StopAndSetState3();
                return;
            case States.WaitingToLeave:
                UpdateWaitingToLeave(s);
                return;
            case States.LeavingSupplier:
                if (s.OwnLeaveBuilding.Update() && !TryStartGoToWorkplace(s)) s.StopAndSetState3();
                return;
            case States.GoHome:
                if (s.Ship.IsValid)
                {
                    // the ship's harbour ([deviation: crash] S 006594a0: read unchecked in the original)
                    var harbour = Navy?.ShipTargetHarbourCell(s.Ship) ?? MapPos.None;
                    if (harbour.X >= 0 && s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(harbour), States.HomeToShip)) return;
                }
                else if (s.Building.IsValid && s.SetStateAndStartMovie(s.ReturnToMilitaryBuildingMovie, States.WalkingHome)) return;
                if (fs.IsInFight) ReleaseAll(s);
                s.StopAndSetState3();
                return;
            case States.HomeToShip:
                if (IsAboardShip(s)) s.State = States.HomeAboard;
                else if (!s.Ship.IsValid) s.State = States.GoHome;
                return;
            case States.HomeAboard:
                if (IsAboardShip(s)) return;
                if (s.Ship.IsValid) Navy?.UnlinkMilitarySoldier(s);
                s.State = States.GoHome;
                return;
            case States.ShipArrived:
                UpdateShipBoarding(s);
                return;
            case ShipBoardingAlt:
                s.State = States.ShipArrived;
                return;
            default:
                UpdateFightState(s);
                return;
        }
    }

    // state 0xc: bound to a started fight → 0xf; else a headquarters home takes it back into stock (2); a home under attack
    // whose fight has started and whose enemy side has an engageable soldier binds it
    void UpdateInBuilding(Soldier s)
    {
        var fs = s.FightState;
        if (fs.IsInFight)
        {
            if (fs.Fight is { StartCountdown: 0 }) s.State = States.WaitingToLeave;
            return;
        }
        if (BuildingById(s.Building) is not { } home) return;
        if (VillageSystem.IsHeadquartersType(home.Definition))
        {
            s.State = States.Entered;
            return;
        }
        if (FightOf(home) is { StartCountdown: 0 } f && OpposingSideHasEngageable(f, s)) LinkToFight(s, f);
    }

    // state 0xf: without a home, or once the home's cooldown is 0 (then 10), leave (7); while waiting, unbind back to 0xc when
    // this soldier or an attacker has left, or the enemy side has no engageable soldier while the defenders ever had one
    void UpdateWaitingToLeave(Soldier s)
    {
        var fs = s.FightState;
        if (BuildingById(s.Building) is not { } home)
        {
            s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeaveToFight);
            return;
        }
        if (home.Military.CooldownTicks == 0)
        {
            home.Military.CooldownTicks = ReleaseCooldown;
            s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeaveToFight);
            return;
        }
        bool release = fs.IsInFight && (fs.LeftFight || fs.Fight is { } f0 && AnyMemberLeftFight(f0.Sides[0]));
        if (!release && fs.Fight is { } f && !OpposingSideHasEngageable(f, s) && !f.Sides[1].NeverHadMembers) release = true;
        if (!release) return;
        if (fs.IsInFight) ReleaseAll(s);
        s.State = States.InBuilding;
    }
}
