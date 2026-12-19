using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// <c>navy.militaryMission</c> for navalcombatfix's crossings (<c>combat.cpp</c> <c>update_mission</c> over
/// <c>NNavy::Military::Update</c> S 005ba250, <c>retreat.cpp</c> <c>retreat_update</c>). Past the game's guard (the mission
/// active, the ship lying still; core.game's <see cref="MilitaryMission.Update"/>):
/// <list type="bullet">
/// <item>a mission without a fight is a pickup (<see cref="RetreatByShip"/>): it waits at the harbour in its own state
/// <see cref="Pickup"/> for its soldiers, at most <see cref="PickupTimeout"/> ticks, then sails to the route's other end and
/// lands them (the game's state 7); a mission without a fight in state 3 sails to the other end too, for the game's state 3
/// would look for the fight's defender there;</item>
/// <item>a defenders' ship waits at its landing until the defence is decided (<see cref="ShipLostOnDefeat"/>,
/// <see cref="HoldForDefence"/>);</item>
/// <item>an attacker's ship at the landing sinks once the attack is lost (<see cref="ShipLostOnDefeat"/>,
/// <see cref="SinkAfterDefeat"/>);</item>
/// <item>on a route whose landing end is the player's or nobody's (an own or a neutral landing), the loading end is the
/// player's harbour on the other side and the landing end the one on the target's landmass (<see cref="LoadingEnd"/>,
/// <see cref="LandingEnd"/>): the game's ends are the ship owner's and the fight defender's, which for a defence by sea are the
/// same player, the A end first.</item>
/// </list>
/// What it remembers (the waits) is <see cref="CombatBook"/>'s, saved with the match.
/// </summary>
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class NavalMission(IMilitaryMission below) : MilitaryMission(below)
{
    /// <summary>
    /// The pickup's wait at its harbour for the soldiers it fetches (<c>retreat.cpp</c>, which used the game's state 2): boards
    /// the soldiers standing on the harbour until all are aboard or <see cref="PickupTimeout"/> ticks have passed.
    /// </summary>
    public static readonly ModState Pickup = new("navalcombatfix.pickup");

    /// <summary>
    /// The longest a defenders' ship waits after the attacked building is taken, for its harbour to change hands
    /// (<c>combat.cpp</c> <c>kHarbourWait</c>, 300 ticks [inferred: the territory changes with the occupation]).
    /// </summary>
    public const int HarbourWait = 300;

    /// <summary><c>ShipLostOnDefeat</c>: a lost attack by sea sinks its ship; a defence by sea waits to be decided.</summary>
    [MatchSetting(NavalSettings.ShipLostOnDefeat)] public bool ShipLostOnDefeat { get; set; }

    /// <summary><c>PickupTimeout</c>: the ticks a pickup waits for its soldiers.</summary>
    [MatchSetting(NavalSettings.PickupTimeout)] public int PickupTimeout { get; set; } = 1200;

    /// <inheritdoc/>
    protected override bool UpdateState(in MissionContext c, int state)
    {
        var book = c.Navy.World.System<CombatBook>();
        // carries_fight: the fight reference holds an id (a deleted fight finishes the mission, so an active mission with no id is
        // a pickup)
        if (!c.Ship.MilitaryFight.IsValid) return UpdatePickup(c, state, book);
        if (HoldForDefence(c, state, book)) return false;
        // not "finished": a finished mission makes the ship's update set state 0 and send it home, over the scheduled sinking
        if (SinkAfterDefeat(c, state, book)) return false;
        return base.UpdateState(c, state);
    }

    // ── Own and neutral landings (combat.cpp own_route_ends) ───────────────────────────────────────────────────────────

    /// <summary>
    /// The ends of the ship's route the game's own end-picking cannot handle (<c>combat.cpp</c> <c>own_route_ends</c>): exactly one
    /// end on the fight target's landmass, that end the ship owner's or nobody's (an own or a neutral landing), the other end the
    /// owner's. Null otherwise (the game's own case, a landing of the defender's), and without a route or a target.
    /// </summary>
    public static (Harbour Home, Harbour Landing)? OwnRouteEnds(in MissionContext c)
    {
        var navy = c.Navy;
        if (c.Route is not { } route || c.Fight is not { } fight) return null;
        if (navy.World.System<VillageSystem>().ById(fight.Target) is not { } target) return null;
        if (navy.HarbourById(route.HarbourA) is not { } a || navy.HarbourById(route.HarbourB) is not { } b) return null;
        var map = navy.World.System<Core.Game.Map.MapSystem>();
        int targetRegion = NavalTerms.Region(map, target.Cell);
        bool aLands = NavalTerms.Region(map, a.Cell) == targetRegion, bLands = NavalTerms.Region(map, b.Cell) == targetRegion;
        if (aLands == bLands) return null;
        var (home, landing) = aLands ? (b, a) : (a, b);
        int player = c.Ship.Owner;
        return home.Owner == player && (landing.Owner == player || landing.Owner == -1) ? (home, landing) : null;
    }

    /// <summary>
    /// State 0 sails to the player's end on the soldiers' side when the route's ends are its own (<see cref="OwnRouteEnds"/>);
    /// else the layer below's (the end owned by the ship's player, <c>GetEndHarborOwnedBy</c> S 005b6970).
    /// </summary>
    protected override Harbour? LoadingEnd(in MissionContext c) => OwnRouteEnds(c) is { } ends ? ends.Home : base.LoadingEnd(c);

    /// <summary>
    /// State 3 sails to the end on the target's landmass when the route's ends are its own (<see cref="OwnRouteEnds"/>); else the
    /// layer below's (the end owned by the fight's defender).
    /// </summary>
    protected override Harbour? LandingEnd(in MissionContext c) => OwnRouteEnds(c) is { } ends ? ends.Landing : base.LandingEnd(c);

    // ── ShipLostOnDefeat (combat.cpp sink_after_defeat, hold_for_defence) ──────────────────────────────────────────────

    /// <summary>
    /// An attacker's ship at the landing (state 5, boarding the soldiers coming back) sinks once the attack is lost
    /// (<c>combat.cpp</c> <c>sink_after_defeat</c>), with whoever is aboard; soldiers still ashore are left to the game (or a
    /// pickup). For every attack by sea, the game's own included; not a ship carrying defenders, not one whose harbour is still
    /// its player's (an attack on a coastal position), not a cancelled or won attack. Lost is the original's test: the fight's
    /// phase is Fighting (<c>Fight::GetPhase</c> S 005708a0: no countdown, not ending, the target standing and not the
    /// attacker's) once every soldier of the mission has left it. The mission is not finished here: the game ends it when the
    /// sunk ship is deleted (here <see cref="NavySystem"/>'s removal of the ship). Message
    /// <c>!navalcombatfix_attack_lost_sunk</c>.
    /// </summary>
    public bool SinkAfterDefeat(in MissionContext c, int state, CombatBook book)
    {
        if (!ShipLostOnDefeat || state != MissionStates.BoardReturning) return false;
        var s = c.Ship;
        var navy = c.Navy;
        if (c.Fight is not { } fight || fight.AttackerPlayer != s.Owner || !s.AllMissionSoldiersLeftFight()) return false;
        if (navy.World.System<MilitarySystem>().FightController.PhaseOf(fight) != FightPhase.Fighting || NavalTerms.AtOwnHarbour(navy, s))
            return false;
        book.ForgetLent(s.Id);   // it sinks once it lies still: not back on its route
        navy.ScheduleSinkingNoDelay(s);
        navy.Expeditions.ExpeditionMessage(s, "!navalcombatfix_attack_lost_sunk");
        return true;
    }

    /// <summary>
    /// A ship that brought defenders waits at the landing until the fight is decided (<c>combat.cpp</c> <c>hold_for_defence</c>),
    /// so that a defence lost with its harbour can sink it (<see cref="NavalFerry.SinkAfterLostDefence"/>); the game's state 5
    /// would board whoever comes back and sail home as soon as its own soldiers are out of the fight. In state 5, with
    /// <see cref="ShipLostOnDefeat"/>, for the fight's defender: while the attacked building is still the player's, the ship
    /// waits while attackers remain in the fight (its attacker side's soldier list); after the building is taken, until the
    /// harbour changes hands, at most <see cref="HarbourWait"/> ticks from when it was first seen taken. A target that is gone, or
    /// the attackers gone, ends the wait, and the game's state 5 boards the survivors. Any other state, or no such fight, ends the
    /// wait. The landing is remembered when the wait begins (losing the harbour clears the ship's target harbour).
    /// </summary>
    public bool HoldForDefence(in MissionContext c, int state, CombatBook book)
    {
        var s = c.Ship;
        var fight = c.Fight;
        var target = fight is not null ? c.Navy.World.System<VillageSystem>().ById(fight.Target) : null;
        if (!ShipLostOnDefeat || state != MissionStates.BoardReturning || fight is null || fight.DefenderPlayer != s.Owner || target is null)
        {
            book.EndHold(s.Id);
            return false;
        }
        var hold = book.HoldOf(s.Id, s.Movement.TargetHarbour, fight.Id);
        int now = c.Navy.World.Tick;
        bool wait;
        if (target.Owner == s.Owner) wait = fight.Sides[0].Soldiers.Count > 0;
        else
        {
            if (hold.TakenSince < 0) hold.TakenSince = now;
            wait = now - hold.TakenSince < HarbourWait;
        }
        if (!wait) book.EndHold(s.Id);
        return wait;
    }

    // ── Pickups (retreat.cpp retreat_update) ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A mission without a fight, a pickup (<c>retreat.cpp</c> <c>retreat_update</c>): in <see cref="Pickup"/> it boards the
    /// soldiers standing on the harbour (<see cref="NavySystem.BoardMilitarySoldiers"/>, those with and those without the
    /// left-fight mark); all aboard → state 3; no soldier left to fetch → state 7 (lands nobody, ends); after
    /// <see cref="PickupTimeout"/> ticks from its first still tick there it leaves with whoever is aboard. State 3 sails to the
    /// route's other end, then the game's state 7 lands the soldiers, who find a home again. Any other state is the layer
    /// below's.
    /// <para>
    /// [deviation from the original mod] It waited in the game's state 2, which ends the mission as soon as every soldier of it
    /// has left a fight (<c>NavyMilitary_AllSoldiersLeftFight</c>) and boards only soldiers without the mark
    /// (<c>BoardSettlersAtHarbor</c> S 005b9f30 with <c>returning</c> 0); a soldier stranded after a fight keeps the mark
    /// (<c>SoldierFightState::LeaveFight</c> S 0065be90 sets it, only a new fight clears it), so its pickup ended before it
    /// boarded. Its own state boards both. Its wait is saved (<see cref="CombatBook.WaitSince"/>): the original's started again
    /// after a load.
    /// </para>
    /// </summary>
    bool UpdatePickup(in MissionContext c, int state, CombatBook book)
    {
        var s = c.Ship;
        if (state == Pickup)
        {
            int since = book.WaitStart(s.Id);
            if (s.MilitarySoldiers.Count == 0)
            {
                c.Enter(MissionStates.LandReturning);
                return false;
            }
            if (s.BoardMissionSoldiers(false) || s.BoardMissionSoldiers(true))
            {
                c.Enter(MissionStates.SailToDefender);
                return false;
            }
            if (c.Navy.World.Tick - since < PickupTimeout) return false;
            state = MissionStates.SailToDefender;   // leave with whoever is aboard
        }
        book.EndWait(s.Id);
        if (state != MissionStates.SailToDefender) return base.UpdateState(c, state);
        s.SailToOppositeRouteEnd();
        c.Enter(MissionStates.LandReturning);
        return false;
    }
}
