using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The mission states of <c>NNavy::Military</c> (<c>Military +0x40</c>, <c>NNavy::Military::Update</c> S 005ba250,
/// navy-and-military.md §5.3; the original names none): sail to the end the ship's player owns, unload, board the attackers,
/// sail to the end the defender owns, land them, board the returning soldiers, sail back, land them. A mod's states start at
/// <see cref="MilitaryMission.FirstModState"/>.
/// </summary>
[ModApi]
public static class MissionStates
{
    /// <summary>0: sail to the route end the ship's player owns (<see cref="MilitaryMission.LoadingEnd"/>).</summary>
    public const int SailToOwnEnd = 0;

    /// <summary>1: unload until the cargo is empty.</summary>
    public const int Unload = 1;

    /// <summary>2: board the attackers (not returning) at the harbour.</summary>
    public const int BoardAttackers = 2;

    /// <summary>3: sail to the route end the fight's defender owns (<see cref="MilitaryMission.LandingEnd"/>).</summary>
    public const int SailToDefender = 3;

    /// <summary>4: land the attackers, one per <c>% 5</c> tick.</summary>
    public const int LandAttackers = 4;

    /// <summary>5: board the soldiers that left the fight.</summary>
    public const int BoardReturning = 5;

    /// <summary>6: sail to the other route end.</summary>
    public const int SailBack = 6;

    /// <summary>7: land everybody, one per <c>% 5</c> tick; nobody left ends the mission.</summary>
    public const int LandReturning = 7;
}

/// <summary>
/// What a ship's military mission does on its still ticks (<c>NNavy::Military::Update</c> S 005ba250), called by the ferry in
/// ship state 5 (<see cref="ShipFerry"/>); registered by name (<see cref="MilitaryMissionAttribute"/>). Extend it through
/// <see cref="MilitaryMission"/>.
/// </summary>
[ModApi]
[Slot(NavyNames.MilitaryMissionRegistry, Pieces = true)]
public interface IMilitaryMission
{
    /// <summary>
    /// One still tick of a ship's mission; true when the mission is over (the ferry then sends the ship home).
    /// </summary>
    bool Update(in MissionContext c);
}

/// <summary>
/// The navy and a ship with its military mission.
/// </summary>
[ModApi]
public readonly record struct MissionContext(NavySystem Navy, Ship Ship)
{
    /// <summary>
    /// The ship's route (<c>Movement +0x80</c>), or null.
    /// </summary>
    public ShipRoute? Route => Navy.RouteById(Ship.Movement.Route);

    /// <summary>
    /// The fight the mission serves (<c>Military +0x20</c>), or null.
    /// </summary>
    public Fight? Fight => Navy.MissionFight(Ship);

    /// <summary>
    /// The mission enters a state: one of <see cref="MissionStates"/>, or a mod's own from
    /// <see cref="MilitaryMission.FirstModState"/>. Only the state changes, as the original's transitions change only it; the
    /// mission's activity is <see cref="NavySystem.ActivateMilitary"/>'s and <see cref="NavySystem.FinishMilitary"/>'s.
    /// </summary>
    public void Enter(int state) => Ship.MilitaryState = state;
}

/// <summary>
/// Registers a ship's military mission (<see cref="IMilitaryMission"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class MilitaryMissionAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The base game's mission, <see cref="NavyNames.MilitaryMission"/>: <c>NNavy::Military::Update</c> S 005ba250
/// (navy-and-military.md §5.3) with one virtual handler per state of the original's switch (<see cref="UpdateState"/>) and the
/// two route ends it sails to (<c>NavyShipRoute::GetEndHarborOwnedBy</c> S 005b6970: <see cref="LoadingEnd"/>,
/// <see cref="LandingEnd"/>).
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the mission before
/// it (a constructor taking <see cref="IMilitaryMission"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every step of
/// the mods below it that it does not override (<c>base.Step</c> goes one mod down). Its own states are numbered from
/// <see cref="FirstModState"/>: it enters one (<see cref="MissionContext.Enter"/>) and handles it in an override of
/// <see cref="UpdateState"/>, passing every other state to the base. A handler answers true when the mission is over; the base
/// answers true only after <see cref="NavySystem.FinishMilitary"/> (state 7 with nobody left), and the ferry then sends the
/// ship home (state 0, <see cref="NavySystem.ReturnToOwnHarbour"/>). A handler that ends the mission otherwise (a ship that
/// sinks, <see cref="NavySystem.ScheduleSinkingNoDelay"/>) finishes it and answers false, so the ship keeps the state it was
/// given. What a state needs to remember (a wait's start) lives in the mod's own system; the state number is the ship's and
/// saved with it.
/// </para>
/// <para>
/// Completeness: S 005ba250 complete (two crash guards marked [deviation: crash]); S 005b6970 complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(NavyNames.MilitaryMission)]
public class MilitaryMission : StackedPiece<MilitaryMission, IMilitaryMission>, IMilitaryMission
{
    /// <summary>
    /// The base game's mission (or a mod's that replaces it).
    /// </summary>
    public MilitaryMission() { }

    /// <summary>
    /// A mission over the one registered before it.
    /// </summary>
    protected MilitaryMission(IMilitaryMission below) : base(below) { }

    /// <summary>
    /// The first state number a mod's mission may use; the original's are 0..7 (<see cref="MissionStates"/>).
    /// </summary>
    public const int FirstModState = 0x100;

    /// <summary>
    /// <c>NNavy::Military::Update</c> S 005ba250 (navy-and-military.md §5.3), on the ship's still ticks in ship state 5; true when
    /// the mission is over. Nothing while inactive, under way or between route legs; else the state's handler
    /// (<see cref="UpdateState"/>).
    /// </summary>
    public virtual bool Update(in MissionContext c)
    {
        if (Below is { } below) return below.Update(c);
        var s = c.Ship;
        if (!s.MilitaryActive || !s.Movement.LyingStill) return false;
        return Top.UpdateState(c, s.MilitaryState);
    }

    /// <summary>
    /// The switch of S 005ba250 over the mission's state: 0 sail to the route end the ship's player owns → 1; 1 unload until
    /// idle → 2; 2 all soldiers left their fight → 7, else board them (not returning) → 3 when all are aboard; 3 sail to the end
    /// the fight's defender owns → 4 (none → 7); 4 one soldier off per <c>% 5</c> tick, → 5 when nobody is left or all left the
    /// fight; 5 board the returning soldiers → 6 when all are aboard; 6 sail to the other end → 7; 7 one off per <c>% 5</c> tick,
    /// a mission soldier among them unlinked; nobody left → <see cref="NavySystem.FinishMilitary"/>, over. Any other state:
    /// nothing.
    /// </summary>
    protected virtual bool UpdateState(in MissionContext c, int state)
    {
        if (Lower is { } lower) return lower.UpdateState(c, state);
        var top = Top;
        switch (state)
        {
            case MissionStates.SailToOwnEnd: return top.OnSailToOwnEnd(c);
            case MissionStates.Unload: return top.OnUnload(c);
            case MissionStates.BoardAttackers: return top.OnBoardAttackers(c);
            case MissionStates.SailToDefender: return top.OnSailToDefender(c);
            case MissionStates.LandAttackers: return top.OnLandAttackers(c);
            case MissionStates.BoardReturning: return top.OnBoardReturning(c);
            case MissionStates.SailBack: return top.OnSailBack(c);
            case MissionStates.LandReturning: return top.OnLandReturning(c);
        }
        return false;
    }

    /// <summary>
    /// State 0: to the loading end (<see cref="LoadingEnd"/>) → 1.
    /// </summary>
    protected virtual bool OnSailToOwnEnd(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnSailToOwnEnd(c);
        // [known] S 005ba250 case 0 is unchecked: GetEndHarborOwnedBy S 005b6970 returns null when no end is the owner's (and
        // reads a null route), and MoveToHarbor S 005b97f0 dereferences it (harbor+0x18, FindDockingPositionOf), so the original
        // crashes. It can happen: a harbour exit (UnlinkMovementsOfPlayer S 005b70a0 -> NavyLink_UnlinkMovementRoute S 0053c3f0)
        // takes the ship off its route without finishing the mission. [deviation: crash] S 005ba250: the ship stays where it
        // is.
        if (Top.LoadingEnd(c) is { } own) c.Navy.Navigation.MoveToHarbour(c.Ship, own);
        c.Enter(MissionStates.Unload);
        return false;
    }

    /// <summary>
    /// State 1: one unload step; idle → 2.
    /// </summary>
    protected virtual bool OnUnload(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnUnload(c);
        if (!c.Navy.Cargo.UnloadStep(c.Ship)) c.Enter(MissionStates.BoardAttackers);
        return false;
    }

    /// <summary>
    /// State 2: every soldier left its fight → 7; else the attackers at the harbour board
    /// (<see cref="NavySystem.BoardMilitarySoldiers"/>, not returning), all aboard → 3.
    /// </summary>
    protected virtual bool OnBoardAttackers(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnBoardAttackers(c);
        var s = c.Ship;
        if (c.Navy.AllMilitarySoldiersLeftFight(s)) c.Enter(MissionStates.LandReturning);
        else if (c.Navy.BoardMilitarySoldiers(s, false)) c.Enter(MissionStates.SailToDefender);
        return false;
    }

    /// <summary>
    /// State 3: to the landing end (<see cref="LandingEnd"/>) → 4; none → 7.
    /// </summary>
    protected virtual bool OnSailToDefender(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnSailToDefender(c);
        // [known] the fight read (S 005ba250, Generic_GetDword18 of +0x20, then +0x1c) is unchecked but cannot be reached while
        // the mission is active: the Fight dtor unlinks it through NavyLink_UnlinkMilitaryFight S 0053c160 -> Military::Finish
        // S 005ba190 (here: DeleteFight -> FightDeleted -> UnlinkMilitaryFight -> FinishMilitary). A null route here (harbour
        // exit, S 005b70a0 / S 0053c3f0) is a crash in the original; [deviation: crash] S 005ba250: the remake goes to 7. The
        // original goes to 7 only when the defender owns no route end.
        if (Top.LandingEnd(c) is { } enemy)
        {
            c.Navy.Navigation.MoveToHarbour(c.Ship, enemy);
            c.Enter(MissionStates.LandAttackers);
        }
        else c.Enter(MissionStates.LandReturning);
        return false;
    }

    /// <summary>
    /// State 4: every soldier left its fight, or nobody left to set ashore (one per <c>% 5</c> tick) → 5.
    /// </summary>
    protected virtual bool OnLandAttackers(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnLandAttackers(c);
        var s = c.Ship;
        if (c.Navy.AllMilitarySoldiersLeftFight(s) || !c.Navy.Cargo.DisembarkOneSettler(s, out _)) c.Enter(MissionStates.BoardReturning);
        return false;
    }

    /// <summary>
    /// State 5: the soldiers that left the fight board at the harbour (<see cref="NavySystem.BoardMilitarySoldiers"/>,
    /// returning); all aboard → 6.
    /// </summary>
    protected virtual bool OnBoardReturning(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnBoardReturning(c);
        if (c.Navy.BoardMilitarySoldiers(c.Ship, true)) c.Enter(MissionStates.SailBack);
        return false;
    }

    /// <summary>
    /// State 6: to the other route end (<see cref="NavySystem.SailToOppositeRouteEnd"/>) → 7.
    /// </summary>
    protected virtual bool OnSailBack(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnSailBack(c);
        c.Navy.Navigation.SailToOppositeRouteEnd(c.Ship);
        c.Enter(MissionStates.LandReturning);
        return false;
    }

    /// <summary>
    /// State 7: one settler ashore per <c>% 5</c> tick, a mission soldier among them unlinked from the mission; nobody left →
    /// <see cref="NavySystem.FinishMilitary"/> (while still active), over.
    /// </summary>
    protected virtual bool OnLandReturning(in MissionContext c)
    {
        if (Lower is { } lower) return lower.OnLandReturning(c);
        var s = c.Ship;
        if (!c.Navy.Cargo.DisembarkOneSettler(s, out var left))
        {
            if (s.MilitaryActive) c.Navy.FinishMilitary(s);
            return true;
        }
        if (left is Soldier soldier && s.MilitarySoldiers.Contains(soldier.Id)) c.Navy.UnlinkMilitarySoldier(soldier);
        return false;
    }

    /// <summary>
    /// The harbour state 0 sails to, where the attackers board: the route end the ship's player owns
    /// (<see cref="NavySystem.EndHarbourOwnedBy"/>, A first); null without a route or an own end (the ship stays).
    /// </summary>
    protected virtual Harbour? LoadingEnd(in MissionContext c)
    {
        if (Lower is { } lower) return lower.LoadingEnd(c);
        return c.Route is { } route ? c.Navy.EndHarbourOwnedBy(route, c.Ship.Owner) : null;
    }

    /// <summary>
    /// The harbour state 3 sails to, where the attackers land: the route end the fight's defender owns
    /// (<see cref="NavySystem.EndHarbourOwnedBy"/>, A first); null without a route, a fight or such an end (state 7 follows).
    /// </summary>
    protected virtual Harbour? LandingEnd(in MissionContext c)
    {
        if (Lower is { } lower) return lower.LandingEnd(c);
        return c.Route is { } route && c.Fight is { } fight ? c.Navy.EndHarbourOwnedBy(route, fight.DefenderPlayer) : null;
    }
}
