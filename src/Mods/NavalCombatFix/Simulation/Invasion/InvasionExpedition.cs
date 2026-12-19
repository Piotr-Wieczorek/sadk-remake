using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Invasion;

/// <summary>
/// navalcombatfix's layer over <c>navy.expedition</c> (<c>invasion.cpp</c> <c>expedition_update</c> and <c>takeover.cpp</c>'s
/// hooks on <c>Expedition::FindBuildingPosition</c> S 005b7e50 and <c>NVillage::System::PlaceExpeditionBuilding</c>
/// S 0055a820), every expedition's:
/// <list type="bullet">
/// <item><b>Scouting</b> (<c>scout</c>, state 4): at a free harbour without room for the colony the expedition says
/// <c>!No Valid Position for Building found!</c> and turns back (<see cref="ArrivalAt"/>). No setting switches it, as in the
/// original.</item>
/// <item><b>The naval invasion</b> (<c>invasion_update</c>): the states of <see cref="InvasionStates"/>, entered by
/// <see cref="PrepareInvasion"/>; the game's steps load the ship, a fight linked to its mission (the combat half's
/// <c>route_ship</c>) boards and lands the attackers, the fight's end decides (<see cref="UpdateState"/>).</item>
/// <item><b>The harbour takeover</b> (<c>harborMustHaveGarrison</c>): an unguarded enemy harbour is open to the expedition
/// (<see cref="ArrivalAt"/>, <see cref="OnWaitingForOrders"/>), and the founding (<see cref="OnFoundColony"/>) takes the land
/// the colony needs (<see cref="HarbourTakeover"/>).</item>
/// </list>
/// <para>
/// Order: the base's turn-back when both route ends are the player's (<see cref="ShipExpedition.Update"/>) runs before a
/// state's step, so it comes before the takeover in state 6, where the original mod plans and claims first and then runs the
/// game's step, which turns back; the invasion's own states are exempt from it, as the original's hook never runs the game's
/// update in them (<see cref="ReturnsOnOwnRoute"/>).
/// </para>
/// </summary>
[SlotImplementation(NavyNames.Expedition)]
public sealed class InvasionExpedition(IShipExpedition below) : ShipExpedition(below)
{
    /// <summary>
    /// <c>harborMustHaveGarrison</c>: an enemy harbour without a land street to one of its owner's finished military
    /// buildings can be taken by an expedition, and a naval invasion's colony takes its land against a third player.
    /// </summary>
    [MatchSetting(NavalSettings.HarborMustHaveGarrison)] public bool HarborMustHaveGarrison { get; set; } = true;

    /// <summary>
    /// <c>shipLostOnDefeat</c>: a lost invasion sinks its ship (with everything aboard) away from the player's harbours.
    /// </summary>
    [MatchSetting(NavalSettings.ShipLostOnDefeat)] public bool ShipLostOnDefeat { get; set; }

    /// <summary>
    /// <c>pickupTimeout</c>: the ticks the ship waits for its soldiers to board, before and after the battle.
    /// </summary>
    [MatchSetting(NavalSettings.PickupTimeout)] public int PickupTimeout { get; set; } = 1200;

    static InvasionSystem SystemOf(in ExpeditionContext c) => c.Navy.World.System<InvasionSystem>();

    /// <summary>
    /// The invasion's states do not turn back when both route ends are the player's; every other state as below.
    /// </summary>
    protected override bool ReturnsOnOwnRoute(in ExpeditionContext c, int state) =>
        !InvasionStates.IsInvasion(state) && base.ReturnsOnOwnRoute(c, state);

    /// <summary>
    /// The invasion's states (<see cref="Invasion"/>); every other state as below.
    /// </summary>
    protected override bool UpdateState(in ExpeditionContext c, int state) =>
        InvasionStates.IsInvasion(state) ? Invasion(c, state) : base.UpdateState(c, state);

    // ── Scouting and the arrival ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>invasion.cpp</c> <c>scout</c>: an enemy harbour open to the colonist (<see cref="HarbourTakeover.OpenTo"/>) waits for
    /// orders as a free harbour does (where the game says <c>!Harbor is already captured!</c>); a free harbour without room for
    /// the expedition building (<see cref="InvasionSystem.ColonyFits(NavySystem, Harbour, BuildingDef, int)"/>) says
    /// <c>!No Valid Position for Building found!</c> and turns back; else as below. The base explores the harbour's area
    /// before it asks here, the original after its test; the placement test does not read the exploration.
    /// </summary>
    protected override ExpeditionArrival ArrivalAt(in ExpeditionContext c, Harbour harbour)
    {
        int player = c.Ship.Owner;
        if (new HarbourTakeover(c.Navy.World).OpenTo(harbour, player, HarborMustHaveGarrison)) return ExpeditionArrival.WaitForOrders;
        if (harbour.Owner != -1 || Top.BuildingType(c)?.Definition is not BuildingDef type
            || InvasionSystem.ColonyFits(c.Navy, harbour, type, player))
            return base.ArrivalAt(c, harbour);
        return ExpeditionArrival.NoPosition;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>expedition_update</c> state 5: the game turns back from an owned harbour ("captured"); an enemy's
    /// that is still open to the colonist keeps the expedition waiting.
    /// </summary>
    protected override bool OnWaitingForOrders(in ExpeditionContext c)
    {
        if (new HarbourTakeover(c.Navy.World).OpenTo(c.Target, c.Ship.Owner, HarborMustHaveGarrison)) return false;
        return base.OnWaitingForOrders(c);
    }

    // ── The founding ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>invasion.cpp</c> <c>expedition_update</c> state 6: the founding with the harbour takeover (<see cref="Found"/>). An
    /// invasion's (the ship's mission active) that founded says <see cref="InvasionMessages.Won"/>, and the ship takes the
    /// surviving attackers home in its military mission (ship state 5, mission state <see cref="MissionStates.SailBack"/>:
    /// sail to the other end, unload); the expedition is over (<see cref="Expeditions.Finish"/> deactivated it).
    /// </summary>
    protected override bool OnFoundColony(in ExpeditionContext c)
    {
        var s = c.Ship;
        bool invasion = s.MilitaryActive;
        if (!Found(c, invasion)) return false;
        if (!invasion) return true;
        c.Navy.Expeditions.ExpeditionMessage(s, InvasionMessages.Won);
        new FerryContext(c.Navy, s).Enter(ShipStates.MilitaryMission);
        new MissionContext(c.Navy, s).Enter(MissionStates.SailBack);
        // the ship stays in its military state
        return false;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>expedition_update</c> state 8: an invasion that returned (lost, cancelled, or no room after
    /// all) ends its mission once the game's unloading is done (<c>NNavy::Military::Finish</c> S 005ba190); the attackers were
    /// unloaded with everything else.
    /// </summary>
    protected override bool OnWaitReturnIdle(in ExpeditionContext c)
    {
        if (!base.OnWaitReturnIdle(c)) return false;
        if (c.Ship.MilitaryActive) c.Ship.FinishMission();
        return true;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>found</c> with <c>takeover.cpp</c> <c>found_colony</c>: the takeover runs at a harbour open to
    /// the colonist, and for an invasion (with <c>harborMustHaveGarrison</c>) at any harbour another player does not hold;
    /// else the game's founding (below). The plan without destruction first, then with it; no plan → the game's founding
    /// when nobody else holds the harbour, else <c>!No Valid Position for Building found!</c> and back (state 7). With a plan:
    /// the blockers destroyed, the land claimed, a held harbour freed, then the game's founding with the plan's position
    /// (<see cref="FindBuildingPosition"/>) and the land claimed again after the building (<see cref="PlaceColonyBuilding"/>).
    /// True when founded.
    /// </summary>
    bool Found(in ExpeditionContext c, bool invasion)
    {
        var h = c.Target;
        int player = c.Ship.Owner;
        var takeover = new HarbourTakeover(c.Navy.World);
        bool held = h is not null && h.Owner != -1 && h.Owner != player;
        bool take = takeover.OpenTo(h, player, HarborMustHaveGarrison) || (invasion && HarborMustHaveGarrison && h is not null && !held);
        if (!take) return base.OnFoundColony(c);
        var plan = h is not null && Top.BuildingType(c)?.Definition is BuildingDef type
            ? takeover.Plan(takeover.ColonyOf(h, player, type), false) ?? takeover.Plan(takeover.ColonyOf(h, player, type), true)
            : null;
        if (plan is null)
        {
            // the game decides
            if (!held) return base.OnFoundColony(c);
            c.Navy.Expeditions.ExpeditionMessage(c.Ship, "!No Valid Position for Building found!");
            c.Enter(ExpeditionStates.Return);
            return false;
        }
        foreach (var b in plan.Blockers) takeover.Destroy(b);
        takeover.Claim(plan.Land, player);
        if (held) takeover.FreeHarbour(h!);
        var system = SystemOf(c);
        system.Plan = plan;
        try
        {
            return base.OnFoundColony(c);
        }
        finally
        {
            system.Plan = null;
        }
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>find_building_position</c>: while a takeover's founding runs, its position for its harbour and
    /// colonist; else as below.
    /// </summary>
    public override MapPos FindBuildingPosition(NavySystem navy, Harbour harbour, BuildingDef type, int player)
    {
        if (navy.World.TryGetSystem<InvasionSystem>(out var system) && system.Plan is { } p && p.Harbour == harbour.Id && p.Player == player)
            return p.Position;
        return base.FindBuildingPosition(navy, harbour, type, player);
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>place_expedition_building</c>: after the building is placed (its new territory source recomputed
    /// the land around it), a takeover's land is claimed again, so the harbour and the street can follow.
    /// </summary>
    protected override Building? PlaceColonyBuilding(in ExpeditionContext c, MapPos pos, RegistryEntry type)
    {
        var b = base.PlaceColonyBuilding(c, pos, type);
        if (SystemOf(c).Plan is { } p) new HarbourTakeover(c.Navy.World).Claim(p.Land, c.Ship.Owner);
        return b;
    }

    // ── The invasion ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>invasion.cpp</c> <c>invasion_update</c>, on the ship's still ticks; never over by itself (false):
    /// <list type="bullet">
    /// <item><see cref="InvasionStates.SailHome"/>: to the route's own end (<see cref="Expeditions.ChooseStartHarbour"/>,
    /// S 005b7b80; none: the ship stays [deviation: crash], as the base's state 0) → Unload.</item>
    /// <item><see cref="InvasionStates.Unload"/>: one unload step; idle → Load.</item>
    /// <item><see cref="InvasionStates.Load"/>: one gathering step (<see cref="Expeditions.GatherCargo"/>, S 005b8470: the
    /// soldier and the building's goods); ready → Ready, <see cref="InvasionMessages.Ready"/>.</item>
    /// <item><see cref="InvasionStates.Ready"/>: the mission active with a fight (linked by the combat half) → Board.</item>
    /// <item><see cref="InvasionStates.Board"/>: the attackers board (<c>BoardSettlersAtHarbor</c> S 005b9f30, not returning)
    /// until all are aboard or <c>pickupTimeout</c> ticks passed; nobody came → the mission ends, back to Ready; else to the
    /// other end → Land.</item>
    /// <item><see cref="InvasionStates.Land"/>: arrived, every attacker aboard lands (<see cref="LandAttackers"/>) → Battle.</item>
    /// <item><see cref="InvasionStates.Battle"/>: once every attacker left the fight (<c>AllSoldiersLeftFight</c>
    /// S 005b9eb0), the outcome (<see cref="BattleOutcome"/>): not won → <see cref="Lose"/>; won → Reboard.</item>
    /// <item><see cref="InvasionStates.Reboard"/>: the survivors board (returning) until all are aboard or the timeout → the
    /// game's founding (state 6) on the next update.</item>
    /// </list>
    /// </summary>
    bool Invasion(in ExpeditionContext c, int state)
    {
        var s = c.Ship;
        var navy = c.Navy;
        var system = SystemOf(c);
        switch (state)
        {
            case InvasionStates.SailHome:
                if (navy.Expeditions.ChooseStartHarbour(s) is { } start) s.SailTo(start);
                c.Enter(InvasionStates.Unload);
                break;
            case InvasionStates.Unload:
                if (!s.UnloadStep()) c.Enter(InvasionStates.Load);
                break;
            case InvasionStates.Load:
                if (navy.Expeditions.GatherCargo(s))
                {
                    c.Enter(InvasionStates.Ready);
                    navy.Expeditions.ExpeditionMessage(s, InvasionMessages.Ready);
                }
                break;
            case InvasionStates.Ready:
                // combat.cpp linked an attack
                if (s.MilitaryActive && s.MilitaryFight.IsValid) c.Enter(InvasionStates.Board);
                break;
            case InvasionStates.Board:
                if (s.BoardMissionSoldiers(false) || system.WaitedTooLong(s, PickupTimeout))
                {
                    system.StopWaiting(s);
                    if (s.MilitarySoldiers.Count == 0)
                    {
                        // nobody came: wait for the next attack, at home
                        EndMission(c);
                        if (navy.Expeditions.ChooseStartHarbour(s) is { } home) s.SailTo(home);
                        c.Enter(InvasionStates.Ready);
                        break;
                    }
                    s.SailToOppositeRouteEnd();
                    c.Enter(InvasionStates.Land);
                }
                break;
            case InvasionStates.Land:
                LandAttackers(c);
                c.Enter(InvasionStates.Battle);
                break;
            case InvasionStates.Battle:
                if (!s.AllMissionSoldiersLeftFight()) break;
                // a target that is gone counts as taken
                var outcome = BattleOutcome(c);
                if (outcome != FightOutcome.Won)
                {
                    Lose(c, outcome == FightOutcome.Cancelled);
                    break;
                }
                c.Enter(InvasionStates.Reboard);
                break;
            case InvasionStates.Reboard:
                if (s.BoardMissionSoldiers(true) || system.WaitedTooLong(s, PickupTimeout))
                {
                    system.StopWaiting(s);
                    c.Enter(ExpeditionStates.FoundColony);
                }
                break;
        }
        return false;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>land_attackers</c>: every mission soldier still aboard gets off at the landing
    /// (<c>NavyLink_UnlinkCargoSettler</c>, <c>SettlerMovement::DisembarkAt</c>, as the game's state 6 does for one soldier);
    /// the expedition's own soldier and the goods stay aboard.
    /// </summary>
    static void LandAttackers(in ExpeditionContext c)
    {
        var s = c.Ship;
        var settlers = c.Navy.World.System<SettlerSystem>();
        foreach (var id in s.MilitarySoldiers.ToArray())
        {
            if (settlers.ById(id) is not { } soldier || !ShipCargo.IsAboard(soldier.Movement)) continue;
            s.UnlinkPassenger(soldier);
            s.Disembark(soldier);
        }
    }

    /// <summary>
    /// <c>navy.hpp</c> <c>battle_outcome</c>: how the mission's fight ended in the game's terms (<c>NMilitary::Fight::GetPhase</c>
    /// S 005708a0): no fight → won; phase Fighting (the target stands and is not the attacker's) → lost; any phase but Ending,
    /// or no target → won; Ending → won when the target is the attacker's, else cancelled (calling an attack off sets the
    /// ending flag, <c>Military_RequestCancel</c> S 00570900, as holding the target does). The ship keeps its fight alive.
    /// </summary>
    static FightOutcome BattleOutcome(in ExpeditionContext c)
    {
        if (c.Navy.MissionFight(c.Ship) is not { } fight) return FightOutcome.Won;
        var world = c.Navy.World;
        var phase = world.System<MilitarySystem>().FightController.PhaseOf(fight);
        if (phase == FightPhase.Fighting) return FightOutcome.Lost;
        if (phase != FightPhase.Ending || !fight.Target.IsValid || world.System<VillageSystem>().ById(fight.Target) is not { } target)
            return FightOutcome.Won;
        return target.Owner == fight.AttackerPlayer ? FightOutcome.Won : FightOutcome.Cancelled;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>lose</c>: a lost or cancelled invasion. Its wait ends; the ship sinks when the invasion was lost
    /// with <c>shipLostOnDefeat</c> away from the player's harbours (<c>at_own_harbor</c>: the harbour it lies at is the
    /// player's), keeping its mission until it is deleted: the expedition released and inactive
    /// (<see cref="Expeditions.ReleaseAndDeactivate"/>), <c>Ship::ScheduleSinkingNoDelay</c> S 005bb250,
    /// <see cref="InvasionMessages.LostSunk"/>. Otherwise the mission ends (<see cref="EndMission"/>) and the game's return
    /// (state 7) sails home and unloads, with <see cref="InvasionMessages.Cancelled"/> or <see cref="InvasionMessages.Lost"/>.
    /// </summary>
    void Lose(in ExpeditionContext c, bool cancelled)
    {
        var s = c.Ship;
        var navy = c.Navy;
        SystemOf(c).StopWaiting(s);
        bool sinks = !cancelled && ShipLostOnDefeat && !(c.Target is { } h && h.Owner == s.Owner);
        if (!sinks) EndMission(c);
        if (cancelled)
        {
            c.Enter(ExpeditionStates.Return);
            navy.Expeditions.ExpeditionMessage(s, InvasionMessages.Cancelled);
        }
        else if (sinks)
        {
            navy.Expeditions.ReleaseAndDeactivate(s);
            navy.ScheduleSinkingNoDelay(s);
            navy.Expeditions.ExpeditionMessage(s, InvasionMessages.LostSunk);
        }
        else
        {
            c.Enter(ExpeditionStates.Return);
            navy.Expeditions.ExpeditionMessage(s, InvasionMessages.Lost);
        }
    }

    /// <summary>
    /// The invasion's mission ends (<c>NNavy::Military::Finish</c> S 005ba190, <see cref="Ship.FinishMission"/>) and the ship
    /// stays on its route. [deviation: mod bug] <c>Finish</c> also takes the ship off its route
    /// (<c>NavyLink_UnlinkMilitaryRoute</c> S 0053c100), so in the original mod the ship next leaves its service
    /// (<c>Ship::Update</c> S 005bb500: an expedition without a route is released) instead of waiting at home or sailing home
    /// and unloading, as <c>invasion.cpp</c> says it does; the route is linked again here
    /// (<see cref="Ship.LinkRoute"/>, <c>NavyLink_LinkMovementRoute</c> S 0053c3d0).
    /// </summary>
    static void EndMission(in ExpeditionContext c)
    {
        var s = c.Ship;
        var route = c.Route;
        s.FinishMission();
        if (route is not null && !s.Movement.Route.IsValid) s.LinkRoute(route);
    }
}
