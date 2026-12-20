using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using States = Core.Game.Military.MilitarySystem.States;

namespace Core.Game.Military;

/// <summary>
/// The soldier's states (<c>NSettlers::Soldier::Update</c> S 006594a0; military.md §3.5.1, §3.6.2, §3.7), owned by
/// <see cref="MilitarySystem"/>, which hands them to the settler step as its <see cref="ISoldierJobs"/>. The generic part
/// (exploration, death, regeneration, the "no job" rule) runs in <c>Soldier.UpdateClass</c> and calls back here; the state switch is
/// <see cref="Update"/>, the fight's states 0x28..0x37 <see cref="UpdateFightState"/>. The sea transport of a fight: 0x21 with a
/// ship link walks to the ship's harbour (0x31), rides home (0x32); 0x28 → 0x34 → 0x37 → 0x33 (navy-and-military.md §5.3). An
/// expedition's unit walks to its ship in 0x26 and 0x36 (the <c>MoveToShip</c> movie, Start S 00776980, Update S 007768e0).
/// </summary>
public sealed class SoldierJobs : MilitaryPart
{
    internal SoldierJobs(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    Garrisons Garrisons => Military.Garrisons;

    ProjectileList ProjectileList => Military.ProjectileList;

    StrikeRules StrikeRules => Military.StrikeRules;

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
    /// radius 2 of the cell it left explores that area (<see cref="MapSystem.HasUnexploredInRadius"/>,
    /// <c>MapModifier::ExploreArea</c> S 00674800).
    /// </summary>
    public void Explore(Soldier soldier, MapPos previousCell)
    {
        if (!soldier.Movement.IsBusy || soldier.Cell == previousCell || !PlayerTable.IsSlot(soldier.Player)) return;
        var map = Map;
        if (!map.InMap(previousCell)) return;
        if (map.HasUnexploredInRadius(previousCell, soldier.Player, 2)) map.ExploreArea(previousCell, 2, soldier.Player);
    }

    /// <summary>
    /// <c>Livepoints::UpdateRegeneration</c> S 0065dbc0: present in its building and in no fight, the counter climbs while it is not
    /// above <c>mi_setRegenerationRate</c>; past it one life point is added (up to <c>health</c>, not while the cinematic flag is
    /// set) and the counter restarts; elsewhere the counter is 0. One point every 102 ticks with the shipped rate of 100. With a
    /// mod's <c>military.regeneration</c> (<see cref="IRegenerationRule"/>) the period and the points are its answer; without
    /// one this runs directly and asks nothing (U7).
    /// </summary>
    public void UpdateRegeneration(Soldier soldier)
    {
        if (regeneration is not null)
        {
            UpdateRegenerationByRule(soldier);
            return;
        }
        if (Garrisons.IsPresentInBuilding(soldier, false))
        {
            if (soldier.RegenCounter <= Config.RegenerationRate)
            {
                soldier.RegenCounter++;
                return;
            }
            if (!CinematicActive && soldier.HitPoints < soldier.MaxHealth)
            {
                soldier.HitPoints++;
                StrikeRules.LifeChanged(soldier);
            }
        }
        soldier.RegenCounter = 0;
    }

    // the match's regeneration rule: null for core.game's alone (the direct code), resolved at the first soldier's tick
    IRegenerationRule? regeneration = UnresolvedRegeneration;
    static readonly IRegenerationRule UnresolvedRegeneration = new CoreGameRegeneration();

    // UpdateRegeneration with a mod's rule, and the resolve at the first soldier's tick; out of line, so the direct code
    // stays small enough to be inlined
    [MethodImpl(MethodImplOptions.NoInlining)]
    void UpdateRegenerationByRule(Soldier soldier)
    {
        var rule = regeneration!;
        if (ReferenceEquals(rule, UnresolvedRegeneration))
        {
            var resolved = Military.Regeneration;
            regeneration = resolved is CoreGameRegeneration ? null : resolved;
            UpdateRegeneration(soldier);
            return;
        }
        bool present = Garrisons.IsPresentInBuilding(soldier, false);
        var r = rule.Regenerate(new RegenerationQuery(soldier.Player, soldier.Building, present, soldier.HitPoints, soldier.MaxHealth,
            Config.RegenerationRate));
        Regenerate(soldier, r.Period, r.Points);
    }

    /// <summary>
    /// A regeneration answer (<see cref="Regeneration"/>; <c>Livepoints::UpdateRegeneration</c> S 0065dbc0 with the rule's period
    /// and points): the counter, then the points up to the health (a negative number down to 0), not while the cinematic flag is
    /// set.
    /// </summary>
    public void Regenerate(Soldier soldier, int period, int points)
    {
        if (points == 0)
        {
            soldier.RegenCounter = 0;
            return;
        }
        if (soldier.RegenCounter <= period)
        {
            soldier.RegenCounter++;
            return;
        }
        if (!CinematicActive)
        {
            int life = soldier.HitPoints;
            int next = points > 0 ? (life < soldier.MaxHealth ? Math.Min(life + points, soldier.MaxHealth) : life) : Math.Max(0, life + points);
            if (next != life)
            {
                soldier.HitPoints = next;
                StrikeRules.LifeChanged(soldier);
            }
        }
        soldier.RegenCounter = 0;
    }

    /// <summary>
    /// <c>Soldier::ReleaseHomeAndProjectiles</c> S 00659400: unlinked from its home; every projectile flying at it becomes a
    /// position at its cell (<c>ProjectileOwner::ClearSettler</c> S 00570530).
    /// </summary>
    public void ReleaseHomeAndProjectiles(Soldier soldier)
    {
        if (BuildingById(soldier.Building) is { } b) Garrisons.UnlinkSoldier(b, soldier);
        while (soldier.IncomingProjectiles.Count > 0)
            ProjectileList.ClearProjectileSettler(soldier.IncomingProjectiles[^1], soldier);
    }

    /// <summary>
    /// Slot 14, <c>Soldier::ReleaseLinks</c> S 00658f40: the home, the ship, the order and the pairing.
    /// </summary>
    public void ReleaseLinks(Soldier soldier)
    {
        if (BuildingById(soldier.Building) is { } b) Garrisons.UnlinkSoldier(b, soldier);
        // ReleaseShipLink S 00656630: the expedition's units or the mission's soldiers
        if (World.TryGetSystem<NavySystem>(out var navy)) navy.ReleaseShipLink(soldier);
        else soldier.Ship = EntityId.None;
        Garrisons.UnlinkOrderAndPairing(soldier);
    }

    /// <summary>
    /// <c>Soldier::dtor</c> S 0065a4e0 [known], when the settler system erases or removes the soldier: its home and the
    /// projectiles flying at it (<see cref="ReleaseHomeAndProjectiles"/>), its order and pairing (<c>UnlinkOrderAndPairing</c>
    /// S 006588d0), then the fight state's destructor <c>SoldierFightState::Destruct</c> S 0065c080 (with a fight reference or
    /// <c>inFight</c>: <see cref="FightController.LeaveFight"/> and <see cref="FightController.ReleaseAll"/>, so the soldier leaves its fight's side list and
    /// a fight whose last soldier it was ends), then the bow's destructor (<c>Bow::dtor</c> S 0065f1f0: its last projectile's
    /// source becomes a position at the soldier's cell, <c>MilitaryLink_UnlinkProjectileFromSourceSoldier</c> S 0053ce90 →
    /// <c>ProjectileOwner::ClearSettler</c> S 00570530). A soldier whose <c>inFight</c> is set without a fight reference makes
    /// the original's <c>ReleaseAll</c> pass a null fight to <c>Fight::RemoveSoldier</c> S 005719b0 and crash (a ship deleted
    /// with soldiers of an active mission aboard); [deviation: crash] S 0065a4e0: the remake skips the side list there.
    /// </summary>
    public void Destroyed(Soldier soldier)
    {
        ReleaseHomeAndProjectiles(soldier);
        Garrisons.UnlinkOrderAndPairing(soldier);
        var fs = soldier.FightState;
        if (fs.Fight is not null || fs.InFight)
        {
            FightController.LeaveFight(soldier);
            FightController.ReleaseAll(soldier);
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
    /// [decision: closed — the soldier's side of entering a building, a step of its movie; the states are military.soldierJobs']
    /// </summary>
    internal void OnSoldierEnteredBuilding(Soldier s, EntityId building)
    {
        if (s.FightState.IsInFight) FightController.ReleaseAll(s);
        if (!s.OrderBuilding.IsValid || BuildingById(building) is not { } b) return;
        if (SoldierById(s.PairedSoldier) is { } old) Garrisons.UnlinkSoldier(b, old);
        Garrisons.LinkSoldier(b, s);
    }

    /// <summary>
    /// <c>Soldier::TryStartGoToWorkplace</c> S 00658d40: a ship goes first (state 0x26); without a home and an order building it
    /// fails; else <c>GoToWorkingPlace</c> in state 4.
    /// </summary>
    public bool TryStartGoToWorkplace(Soldier s)
    {
        if (s.Ship.IsValid) return StartMoveToShip(s, ShipBoarding);
        if (!s.Building.IsValid && !s.OrderBuilding.IsValid) return false;
        return s.SetStateAndStartMovie(s.GoToWorkingPlaceMovie, States.ToBuilding);
    }

    /// <summary>
    /// The state switch of <c>Soldier::Update</c> S 006594a0: <c>military.soldierJobs</c>'s handler of the soldier's state
    /// (<see cref="ISoldierStateMachine"/>, through the match's state table) when a mod stacks the piece, else the base game's
    /// handler called directly (U7). A state without a handler does nothing.
    /// </summary>
    public void Update(Soldier s)
    {
        if (table is { } t)
        {
            if (ReferenceEquals(t, Unresolved))
            {
                ResolveTable();
                Update(s);
                return;
            }
            if (t.TryGet(s.State, out var handler)) handler(new SoldierContext(Military, s));
            return;
        }
        UpdateState(s);
    }

    // the match's state table: null for the base game's alone (the direct switch), built from the piece at the first update
    SoldierStateTable? table = Unresolved;
    static readonly SoldierStateTable Unresolved = new();

    /// <summary>
    /// The match's state table (<see cref="SoldierStateTable"/>) as <c>military.soldierJobs</c> declared it, <c>null</c> when the
    /// base game's handlers are called directly (no mod stacks the piece).
    /// </summary>
    public SoldierStateTable? StateTable
    {
        get
        {
            if (ReferenceEquals(table, Unresolved)) ResolveTable();
            return table;
        }
    }

    void ResolveTable()
    {
        var piece = Military.SoldierStates;
        // the base game's alone: its own class at the top (a mod's layer derives from it)
        if (piece.GetType() == typeof(SoldierStateMachine))
        {
            table = null;
            return;
        }
        var t = new SoldierStateTable();
        piece.Declare(t);
        table = t;
    }

    /// <summary>
    /// The base game's switch of <c>Soldier::Update</c> S 006594a0 over the soldier's state, each state's handler called directly.
    /// </summary>
    public void UpdateState(Soldier s)
    {
        switch (s.State)
        {
            case States.Created: UpdateCreated(s); return;
            case States.ToBuilding: UpdateToBuilding(s); return;
            case States.LeaveToFight: UpdateLeaveToFight(s); return;
            case States.InBuilding: UpdateInBuilding(s); return;
            case States.ToTargetFlag: UpdateToTargetFlag(s); return;
            case States.WalkingHome: UpdateWalkingHome(s); return;
            case States.WaitingToLeave: UpdateWaitingToLeave(s); return;
            case States.LeavingSupplier: UpdateLeavingSupplier(s); return;
            case States.GoHome: UpdateGoHome(s); return;
            case States.HomeToShip: UpdateHomeToShip(s); return;
            case States.HomeAboard: UpdateHomeAboard(s); return;
            case States.ShipArrived: UpdateShipBoarding(s); return;
            case ShipBoardingAlt: UpdateShipBoardingAlt(s); return;
            default: UpdateFightState(s); return;
        }
    }

    /// <summary>
    /// State 1 (S 006594a0): a headquarters home takes the soldier in (0xc); else it leaves its supplier (0x11).
    /// </summary>
    public void UpdateCreated(Soldier s)
    {
        if (BuildingById(s.Building) is { } home && VillageSystem.IsHeadquartersType(home.Definition)) s.State = States.InBuilding;
        else s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeavingSupplier);
    }

    /// <summary>
    /// State 4 (S 006594a0): at the end of <c>GoToWorkingPlace</c>, on its home's cell it is in (0xc, the garrison changed); else
    /// it stops (3).
    /// </summary>
    public void UpdateToBuilding(Soldier s)
    {
        if (!s.GoToWorkingPlaceMovie.Update()) return;
        if (!Garrisons.IsOnHomeBuildingCell(s))
        {
            s.StopAndSetState3();
            return;
        }
        s.State = States.InBuilding;
        if (BuildingById(s.Building) is { } arrived) Garrisons.GarrisonChangedOf(arrived);
    }

    /// <summary>
    /// State 7 (S 006594a0): out of its building, into the fight when it still has a target (0x28); else home (0x21).
    /// </summary>
    public void UpdateLeaveToFight(Soldier s)
    {
        if (!s.OwnLeaveBuilding.Update()) return;
        if (s.FightState.Fight is { } leaving && leaving.Target.IsValid)
        {
            FightController.EnterFight(s);
            s.State = States.EnteredFight;
            return;
        }
        s.State = States.GoHome;
    }

    /// <summary>
    /// State 0xd (S 006594a0): an attacker walks to the target's flag; there, let in by the target's garrison policy, it takes
    /// the target (<see cref="FightController.CaptureTargetBuilding"/>); then it leaves the fight (0x2d).
    /// </summary>
    public void UpdateToTargetFlag(Soldier s)
    {
        if (s.FightState.Fight is not { } attackFight)
        {
            s.State = States.LeavingFight;
            return;
        }
        if (!s.MoveToAttackBuildingMovie.Update()) return;
        if (BuildingById(attackFight.Target) is { } target && s.Cell == Garrisons.EntranceFlagCell(target.Id) && FightController.CanSoldierEnterTargetBuilding(attackFight, s))
            FightController.CaptureTargetBuilding(s);
        s.State = States.LeavingFight;
    }

    /// <summary>
    /// State 0xe (S 006594a0): at the end of the walk home, present in its building it is in (0xc); else its fight state is
    /// released and it stops (3).
    /// </summary>
    public void UpdateWalkingHome(Soldier s)
    {
        if (!s.ReturnToMilitaryBuildingMovie.Update()) return;
        if (Garrisons.IsPresentInBuilding(s, true))
        {
            s.State = States.InBuilding;
            return;
        }
        if (s.FightState.IsInFight) FightController.ReleaseAll(s);
        s.StopAndSetState3();
    }

    /// <summary>
    /// State 0x11 (S 006594a0): out of its supplier, to its workplace (<see cref="TryStartGoToWorkplace"/>), else it stops (3).
    /// </summary>
    public void UpdateLeavingSupplier(Soldier s)
    {
        if (s.OwnLeaveBuilding.Update() && !TryStartGoToWorkplace(s)) s.StopAndSetState3();
    }

    /// <summary>
    /// State 0x21 (S 006594a0): with a ship link to the ship's harbour (0x31); else with a home back to it (0xe); else its fight
    /// state released and it stops (3).
    /// </summary>
    public void UpdateGoHome(Soldier s)
    {
        if (s.Ship.IsValid)
        {
            // the ship's harbour ([deviation: crash] S 006594a0: read unchecked in the original)
            var harbour = Navy?.ShipTargetHarbourCell(s.Ship) ?? MapPos.None;
            if (harbour.X >= 0 && s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(harbour), States.HomeToShip)) return;
        }
        else if (s.Building.IsValid && s.SetStateAndStartMovie(s.ReturnToMilitaryBuildingMovie, States.WalkingHome)) return;
        if (s.FightState.IsInFight) FightController.ReleaseAll(s);
        s.StopAndSetState3();
    }

    /// <summary>
    /// State 0x31 (S 006594a0): aboard its ship it rides (0x32); without a ship link home (0x21).
    /// </summary>
    public void UpdateHomeToShip(Soldier s)
    {
        if (IsAboardShip(s)) s.State = States.HomeAboard;
        else if (!s.Ship.IsValid) s.State = States.GoHome;
    }

    /// <summary>
    /// State 0x32 (S 006594a0): off the ship, unlinked from its mission and home (0x21).
    /// </summary>
    public void UpdateHomeAboard(Soldier s)
    {
        if (IsAboardShip(s)) return;
        if (s.Ship.IsValid) Navy?.UnlinkMilitarySoldier(s);
        s.State = States.GoHome;
    }

    /// <summary>
    /// State 0x36 (S 006594a0): it becomes 0x26.
    /// </summary>
    public void UpdateShipBoardingAlt(Soldier s) => s.State = States.ShipArrived;

    /// <summary>
    /// State 0xc (S 006594a0): bound to a started fight → 0xf; else a headquarters home takes it back into stock (2); a home
    /// under attack whose fight has started and whose enemy side has an engageable soldier binds it.
    /// </summary>
    public void UpdateInBuilding(Soldier s)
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
        if (FightController.FightOf(home) is { StartCountdown: 0 } f && FightController.OpposingSideHasEngageable(f, s)) FightController.LinkToFight(s, f);
    }

    /// <summary>
    /// State 0xf (S 006594a0): without a home, or once the home's cooldown is 0 (then 10), leave (7); while waiting, unbind back
    /// to 0xc when this soldier or an attacker has left, or the enemy side has no engageable soldier while the defenders ever had
    /// one.
    /// </summary>
    public void UpdateWaitingToLeave(Soldier s)
    {
        var fs = s.FightState;
        if (BuildingById(s.Building) is not { } home)
        {
            s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeaveToFight);
            return;
        }
        if (home.Military.CooldownTicks == 0)
        {
            home.Military.CooldownTicks = Config.Limits.ReleaseCooldown;
            s.SetStateAndStartMovie(s.OwnLeaveBuilding, States.LeaveToFight);
            return;
        }
        bool release = fs.IsInFight && (fs.LeftFight || fs.Fight is { } f0 && FightController.AnyMemberLeftFight(f0.Sides[0]));
        if (!release && fs.Fight is { } f && !FightController.OpposingSideHasEngageable(f, s) && !f.Sides[1].NeverHadMembers) release = true;
        if (!release) return;
        if (fs.IsInFight) FightController.ReleaseAll(s);
        s.State = States.InBuilding;
    }

    /// <summary>
    /// State 0x26: walking to the ship's harbour flag, waiting there, aboard (<see cref="States.ShipArrived"/>).
    /// </summary>
    public const int ShipBoarding = 0x26;

    /// <summary>
    /// State 0x36: the same, started from <c>TryCompleteOrderAtCurrentPos</c>; it becomes 0x26 on the next update.
    /// </summary>
    public const int ShipBoardingAlt = 0x36;

    /// <summary>
    /// <c>NMovie::MoveToShip</c>'s step while it street-walks (<c>MoveToStreetPosition</c>).
    /// </summary>
    public const int MoveToShipWalkStep = 0x16;

    /// <summary>
    /// <c>Soldier::TryStartGoToWorkplace</c>'s ship branch: the state written (0x26, or 0x36 from an order taken on the way), then
    /// <c>MoveToShip::Start</c> S 00776980: the soldier's ship link → the ship's harbour → its flag → the flag's cell, a street walk
    /// there (step 0x16). [deviation: crash] S 00776980: the original resolves each link unchecked; a missing one fails the
    /// start here.
    /// </summary>
    public bool StartMoveToShip(Soldier s, int state)
    {
        s.State = state;
        if (!World.TryGetSystem<NavySystem>(out var navy) || navy.HarbourFlagOf(s.Ship) is not { } flag) return false;
        s.MoveToShipStep = MoveToShipWalkStep;
        return s.Movement.StartStreetMoveTo(MapGrid.Of(flag.Cell));
    }

    /// <summary>
    /// State 0x26 (S 006594a0): when <c>MoveToShip</c> finishes (S 007768e0: in step 0x16 and the movement no longer busy, so after
    /// the queue at the harbour flag, the voyage and the landing) the soldier goes to its home building (<c>GoToWorkingPlace</c>,
    /// state 4), or home without one.
    /// </summary>
    public void UpdateShipBoarding(Soldier s)
    {
        if (s.MoveToShipStep != MoveToShipWalkStep || s.Movement.IsBusy) return;
        if (s.Building.IsValid) s.SetStateAndStartMovie(s.GoToWorkingPlaceMovie, States.ToBuilding);
        else s.StopAndSetState3();
    }

    /// <summary>
    /// <c>SettlerMovement::IsAboardShip</c> S 005b9d00: a cargo link, no flag it waits at, wait state 4.
    /// </summary>
    public static bool IsAboardShip(Soldier s) => s.Movement.IsAboard && !s.Movement.IsQueued;

    /// <summary>
    /// States 0x28..0x37 of <c>Soldier::Update</c> S 006594a0 (0x28 with its ship branch, 0x33, 0x34 and 0x37 the sea transport
    /// into the fight: navy-and-military.md §5.3), one method per state in the switch's order; another state does nothing.
    /// </summary>
    public void UpdateFightState(Soldier s)
    {
        switch (s.State)
        {
            case States.EnteredFight:
                UpdateEnteredFight(s);
                return;
            case States.FightToShip:
                UpdateFightToShip(s);
                return;
            case States.FightAtShip:
                UpdateFightAtShip(s);
                return;
            case States.FightAboard:
                UpdateFightAboard(s);
                return;
            case States.Decide:
                Decide(s);
                return;
            case States.WalkToCell:
                UpdateWalkToCell(s);
                return;
            case States.AtCell:
                UpdateAtCell(s);
                return;
            case States.StepToSlot:
                UpdateStepToSlot(s);
                return;
            case States.LeavingFight:
                UpdateLeavingFight(s);
                return;
            case States.Fighting:
                UpdateFighting(s);
                return;
            case States.BackToGrid:
                UpdateBackToGrid(s);
                return;
            case States.Striking:
                UpdateStriking(s);
                return;
        }
    }

    /// <summary>
    /// State 0x28 (S 006594a0): bound to the fight outside: the gathering cell; without a ship link decide, with one walk to the
    /// ship's harbour.
    /// </summary>
    public void UpdateEnteredFight(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } entered)
        {
            s.State = States.LeavingFight;
            return;
        }
        fs.CellA = FightController.GatheringCellFor(entered, s);
        if (!s.Ship.IsValid)
        {
            s.State = States.Decide;
            return;
        }
        // a ship link: walk to the ship's harbour (stay while the ship has none)
        if (Navy?.ShipTargetHarbourCell(s.Ship) is { X: >= 0 } boarding
            && !s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(boarding), States.FightToShip))
            s.State = States.LeavingFight;
    }

    /// <summary>
    /// State 0x34 (S 006594a0): walking to the ship's harbour.
    /// </summary>
    public void UpdateFightToShip(Soldier s)
    {
        var fs = s.FightState;
        if (s.MoveToPositionMovie.Update() || IsAboardShip(s) || fs.LeftFight || fs.Fight is null) s.State = States.FightAtShip;
    }

    /// <summary>
    /// State 0x37 (S 006594a0): at the harbour, waiting to board.
    /// </summary>
    public void UpdateFightAtShip(Soldier s)
    {
        var fs = s.FightState;
        if ((fs.LeftFight || fs.Fight is null) && !IsAboardShip(s))
        {
            if (s.Ship.IsValid) Navy?.UnlinkMilitarySoldier(s);
            s.State = States.LeavingFight;
            return;
        }
        if (IsAboardShip(s)) s.State = States.FightAboard;
    }

    /// <summary>
    /// State 0x33 (S 006594a0): aboard, until landed.
    /// </summary>
    public void UpdateFightAboard(Soldier s)
    {
        if (!IsAboardShip(s)) s.State = States.Decide;
    }

    /// <summary>
    /// State 0x2a (S 006594a0): walking to its fight cell.
    /// </summary>
    public void UpdateWalkToCell(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } walking)
        {
            s.State = States.LeavingFight;
            return;
        }
        if (s.MoveToPositionMovie.Update())
        {
            if (s.Movement.HasStopDistance)
            {
                s.Movement.ClearStopDistance();
                s.State = States.AtCell;
                return;
            }
            FightController.RequestReassign(walking, s);
            s.State = States.Fighting;
            return;
        }
        if (!FightController.OpposingSideHasEngageable(walking, s) || !fs.Opponent.IsValid && FightController.GroupTargetOf(walking, s) is not null)
            s.Movement.HoldStep = true;
    }

    /// <summary>
    /// State 0x2b (S 006594a0): at its fight cell.
    /// </summary>
    public void UpdateAtCell(Soldier s)
    {
        var fs = s.FightState;
        if (s.Movement.HasStopDistance) s.Movement.ClearStopDistance();
        if (fs.Fight is not { } standing)
        {
            s.State = States.LeavingFight;
            return;
        }
        if (!fs.Opponent.IsValid)
        {
            s.State = States.Decide;
            return;
        }
        if (FightController.IsMeleeGroupNotOutnumbered(standing, s))
        {
            var slot = Military.Tactics.FightSlot(new FightContext(Military, standing), s);
            fs.CellC = slot;
            s.SetStateAndStartMovie(s.MoveToFinePositionMovie, MapGrid.Of(slot), States.StepToSlot);
            return;
        }
        if (!s.Movement.StopAndIsCellCentered())
        {
            s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            return;
        }
        if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell))
        {
            s.Movement.Rough.Path.Free.AstarMode = true;
            s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell);
        }
    }

    /// <summary>
    /// State 0x2c (S 006594a0): stepping to its fight slot.
    /// </summary>
    public void UpdateStepToSlot(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } stepping)
        {
            s.State = States.LeavingFight;
            return;
        }
        if (s.MoveToFinePositionMovie.Update())
        {
            FightController.RequestReassign(stepping, s);
            s.State = States.Fighting;
        }
    }

    /// <summary>
    /// State 0x2d (S 006594a0): leaving the fight, then home.
    /// </summary>
    public void UpdateLeavingFight(Soldier s)
    {
        if (s.Movement.IsBusy)
        {
            s.Movement.HoldStep = true;
            return;
        }
        FightController.LeaveFight(s);
        if (!s.Movement.StopAndIsCellCentered())
        {
            s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            return;
        }
        s.State = States.GoHome;
    }

    /// <summary>
    /// State 0x2f (S 006594a0): back onto the logic grid.
    /// </summary>
    public void UpdateBackToGrid(Soldier s)
    {
        var fs = s.FightState;
        if (!s.ReturnToLogicGridMovie.Update()) return;
        if (FightController.ShouldLeaveFight(s))
        {
            s.State = States.LeavingFight;
            return;
        }
        if (fs.Opponent.IsValid && fs.Fight is { } back && FightController.IsMeleeGroupNotOutnumbered(back, s)) s.Movement.SetStopDistance(1);
        if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell)) s.State = States.LeavingFight;
    }

    /// <summary>
    /// State 0x30 (S 006594a0): the strike movie, then the pause.
    /// </summary>
    public void UpdateStriking(Soldier s)
    {
        if (!s.StrikeMovie.Update()) return;
        s.State = States.Fighting;
        int pause = (s.SoldierGood?.AttackWaitTime ?? 0) + (int)(World.Random.Next() % (uint)Config.Limits.StrikePauseRandom);
        s.Timer.Start(ActionKinds.AlternativeWork, pause);
    }

    /// <summary>
    /// State 0x29 (S 006594a0, military.md §3.6.2 "Soldier decisions").
    /// </summary>
    public void Decide(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } f || FightController.ShouldLeaveFight(s))
        {
            s.State = States.LeavingFight;
            return;
        }
        if (!FightController.OpposingSideHasEngageable(f, s))
        {
            if (fs.AttackedBuilding.IsValid && FightController.CanSoldierEnterTargetBuilding(f, s))
                s.SetStateAndStartMovie(s.MoveToAttackBuildingMovie, States.ToTargetFlag);
            else s.State = States.LeavingFight;
            return;
        }
        var old = fs.CellB;
        var tactics = Military.Tactics;
        var fc = new FightContext(Military, f);
        if (FightController.GroupTargetOf(f, s) is not { } target)
        {
            fs.CellB = MapPos.None;
            fs.CellB = tactics.GatheringCell(fc, FightController.SideOf(f, s), s, MapPos.None);
        }
        else
        {
            FightController.LinkOpponent(s, target);
            fs.CellB = tactics.FightCell(fc, s);
            if (FightController.IsMeleeGroupNotOutnumbered(f, s)) s.Movement.SetStopDistance(1);
        }
        if (fs.CellB == old)
        {
            if (IsMeleeOutnumberedAndNotCentered(s)) s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            else s.State = States.AtCell;
            return;
        }
        if (!s.Movement.StopAndIsCellCentered())
        {
            s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            return;
        }
        if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell)) s.State = States.LeavingFight;
    }

    /// <summary>
    /// State 0x2e (S 006594a0, military.md §3.7).
    /// </summary>
    public void UpdateFighting(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } f)
        {
            if (s.Timer.Remaining > 0f) s.Timer.Reset();
            s.State = States.LeavingFight;
            return;
        }
        if (fs.Retarget)
        {
            if (fs.Opponent.IsValid) FightController.UnlinkOpponent(s, fs.Opponent);
            fs.Retarget = false;
        }
        if (SoldierById(fs.Opponent) is not { } o)
        {
            if (fs.Opponent.IsValid) fs.Opponent = EntityId.None;
            if (s.Timer.Remaining > 0f) s.Timer.Reset();
            s.State = States.Decide;
            return;
        }
        if (s.Timer.Remaining > 0f) return;
        if (!s.IsRanged)
        {
            if (!o.Movement.IsBusy && HexGrid.Distance(o.FinePos, s.FinePos) < 2)
            {
                s.SetStateAndStartMovie(s.StrikeMovie, States.Striking);
                return;
            }
            if (o.FightState.CellB.X != -1 && o.FightState.CellB != fs.CellB || o.FightState.LeftFight || IsMeleeOutnumberedAndNotCentered(s))
                FightController.UnlinkOpponent(s, o.Id);
            return;
        }
        if (!o.FightState.LeftFight && !(f.Contact[0] && f.Contact[1])) return;
        if (HexGrid.Distance(o.Cell, s.Cell) <= (s.SoldierGood?.BowRange ?? 0) && !o.Movement.IsAboard && !Garrisons.IsPresentInBuilding(o, true))
        {
            s.SetStateAndStartMovie(s.StrikeMovie, States.Striking);
            return;
        }
        if (o.FightState.LeftFight || !o.Movement.IsBusy) FightController.UnlinkOpponent(s, o.Id);
    }

    /// <summary>
    /// <c>Soldier::IsMeleeOutnumberedAndNotCentered</c> S 00658db0: the melee group is outnumbered and the movement is not on a
    /// cell centre (the test stops the movement).
    /// </summary>
    public bool IsMeleeOutnumberedAndNotCentered(Soldier s) =>
        s.FightState.Fight is { } f && !FightController.IsMeleeGroupNotOutnumbered(f, s) && !s.Movement.StopAndIsCellCentered();
}
