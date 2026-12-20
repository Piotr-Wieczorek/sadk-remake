using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using States = Core.Game.Military.MilitarySystem.States;

namespace Core.Game.Military;

/// <summary>
/// The military and one of its soldiers, as a state handler of <see cref="ISoldierStateMachine"/> is asked about it.
/// </summary>
/// <param name="Military">The military system.</param>
/// <param name="Soldier">The soldier in the state.</param>
[ModApi(Since = "0.4")]
public readonly record struct SoldierContext(MilitarySystem Military, Soldier Soldier)
{
    /// <summary>
    /// The soldiers' state code: each base state's handler, the links, the walks to the ship.
    /// </summary>
    public SoldierJobs Jobs => Military.SoldierJobs;

    /// <summary>
    /// The soldier enters a state: one of <see cref="MilitarySystem.States"/>, or a mod's own (<see cref="ModState"/>). Only the
    /// state changes, as the original's transitions change only it; a movie the state needs is started by the handler that
    /// enters it (<c>Settler.SetStateAndStartMovie</c>).
    /// </summary>
    public void Enter(int state) => Soldier.State = state;
}

/// <summary>
/// The handler of one soldier state (<see cref="SoldierStateTable"/>).
/// </summary>
[ModApi(Since = "0.4")]
public delegate void SoldierStateHandler(in SoldierContext c);

/// <summary>
/// The match's soldier states and their handlers, built once per world from <c>military.soldierJobs</c>
/// (<see cref="ISoldierStateMachine.Declare"/>) when a mod stacks it: each soldier's tick looks its state up here and calls one
/// handler, without a call through the stack. The base game's states (below 0x40) are an array, a mod's
/// (<see cref="ModState"/>, numbered by their names) a dictionary.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoldierStateTable
{
    // the base game's numbers below this are indexed directly
    const int Direct = 0x40;

    readonly SoldierStateHandler?[] direct = new SoldierStateHandler?[Direct];
    readonly Dictionary<int, SoldierStateHandler> others = new();

    /// <summary>
    /// The handler of <paramref name="state"/> becomes <paramref name="handler"/> (a later one replaces an earlier one).
    /// </summary>
    public void Set(int state, SoldierStateHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if ((uint)state < Direct) direct[state] = handler;
        else others[state] = handler;
    }

    /// <summary>
    /// The state has no handler any more: a soldier in it does nothing in its tick.
    /// </summary>
    public void Remove(int state)
    {
        if ((uint)state < Direct) direct[state] = null;
        else others.Remove(state);
    }

    /// <summary>
    /// The handler of <paramref name="state"/>, false without one.
    /// </summary>
    public bool TryGet(int state, out SoldierStateHandler handler)
    {
        if ((uint)state < Direct)
        {
            handler = direct[state]!;
            return handler is not null;
        }
        return others.TryGetValue(state, out handler!);
    }

    /// <summary>
    /// The states with a handler, the base game's in their order, then a mod's.
    /// </summary>
    public IEnumerable<int> States
    {
        get
        {
            for (int i = 0; i < Direct; i++)
                if (direct[i] is not null) yield return i;
            foreach (var state in others.Keys.Order()) yield return state;
        }
    }
}

/// <summary>
/// <c>military.soldierJobs</c>: what a soldier does each tick in its state (<c>NSettlers::Soldier::Update</c> S 006594a0, after
/// the generic part: exploration, death, regeneration, the "no job" rule; military.md §3.5.1, §3.6.2, §3.7), one handler per
/// state. The military builds the match's <see cref="SoldierStateTable"/> once from the piece (<see cref="Declare"/>) and looks
/// each soldier's state up in it; without a mod's piece it calls the base game's handlers directly
/// (<see cref="SoldierJobs.UpdateState"/>). Registered by name; extend it through <see cref="SoldierStateMachine"/>, the
/// original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match (what a state needs to remember of a soldier
/// lives in a component). The handlers are asked for every soldier every tick and must not allocate.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(MilitaryNames.SoldierJobsRegistry, Pieces = true)]
public interface ISoldierStateMachine
{
    /// <summary>
    /// Sets the handler of every state the piece handles into the match's table, once per world.
    /// </summary>
    void Declare(SoldierStateTable table);
}

/// <summary>
/// The base game's soldier, <see cref="MilitaryNames.SoldierJobs"/> (<see cref="ISoldierStateMachine"/>): the original's switch
/// of <c>Soldier::Update</c> S 006594a0 with one virtual handler per state, each calling the base game's code in
/// <see cref="SoldierJobs"/>.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the soldier before it
/// (a constructor taking <see cref="ISoldierStateMachine"/>) keeps every handler of the mods below it that it does not override,
/// and <c>base.OnState</c> goes one mod down. Its own states are <see cref="ModState"/>s, numbered by their names
/// (<see cref="ModStates"/>): it declares their handlers (<see cref="Declare"/>: the base's first, then its own), enters them
/// (<see cref="SoldierContext.Enter"/>) from a handler it overrides, and leaves them for a base state.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(MilitaryNames.SoldierJobs)]
/// public sealed class Sentries(ISoldierStateMachine below) : SoldierStateMachine(below)
/// {
///     static readonly ModState OnWatch = new("sentries.onWatch");
///
///     public override void Declare(SoldierStateTable table)
///     {
///         base.Declare(table);
///         table.Set(OnWatch, OnOnWatch);
///     }
///
///     // a garrisoned soldier without a fight stands watch at its flag until it is bound to one
///     void OnOnWatch(in SoldierContext c)
///     {
///         if (c.Soldier.FightState.IsInFight) c.Enter(MilitarySystem.States.InBuilding);
///     }
/// }
/// ]]></code>
/// <para>
/// Completeness: S 006594a0's switch complete (each state's handler as <see cref="SoldierJobs"/> names it).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(MilitaryNames.SoldierJobs)]
public class SoldierStateMachine : StackedPiece<SoldierStateMachine, ISoldierStateMachine>, ISoldierStateMachine
{
    /// <summary>
    /// The base game's soldier (or a mod's that replaces it).
    /// </summary>
    public SoldierStateMachine() { }

    /// <summary>
    /// A soldier over the one registered before it.
    /// </summary>
    protected SoldierStateMachine(ISoldierStateMachine below) : base(below) { }

    /// <summary>
    /// The one object a military falls back on when no mod of the set registers <see cref="MilitaryNames.SoldierJobs"/>.
    /// </summary>
    internal static SoldierStateMachine Base { get; } = new();

    /// <summary>
    /// The base game's states with the top's handlers: S 006594a0's cases 1, 4, 7, 0xc..0xf, 0x11, 0x21, 0x26, 0x31, 0x32, 0x36
    /// and the fight's 0x28..0x37.
    /// </summary>
    public virtual void Declare(SoldierStateTable table)
    {
        if (Below is { } below)
        {
            below.Declare(table);
            return;
        }
        var top = Top;
        table.Set(States.Created, top.OnCreated);
        table.Set(States.ToBuilding, top.OnToBuilding);
        table.Set(States.LeaveToFight, top.OnLeaveToFight);
        table.Set(States.InBuilding, top.OnInBuilding);
        table.Set(States.ToTargetFlag, top.OnToTargetFlag);
        table.Set(States.WalkingHome, top.OnWalkingHome);
        table.Set(States.WaitingToLeave, top.OnWaitingToLeave);
        table.Set(States.LeavingSupplier, top.OnLeavingSupplier);
        table.Set(States.GoHome, top.OnGoHome);
        table.Set(States.HomeToShip, top.OnHomeToShip);
        table.Set(States.HomeAboard, top.OnHomeAboard);
        table.Set(States.ShipArrived, top.OnShipBoarding);
        table.Set(SoldierJobs.ShipBoardingAlt, top.OnShipBoardingAlt);
        table.Set(States.EnteredFight, top.OnEnteredFight);
        table.Set(States.FightToShip, top.OnFightToShip);
        table.Set(States.FightAtShip, top.OnFightAtShip);
        table.Set(States.FightAboard, top.OnFightAboard);
        table.Set(States.Decide, top.OnDecide);
        table.Set(States.WalkToCell, top.OnWalkToCell);
        table.Set(States.AtCell, top.OnAtCell);
        table.Set(States.StepToSlot, top.OnStepToSlot);
        table.Set(States.LeavingFight, top.OnLeavingFight);
        table.Set(States.Fighting, top.OnFighting);
        table.Set(States.BackToGrid, top.OnBackToGrid);
        table.Set(States.Striking, top.OnStriking);
    }

    /// <summary>State 1 (<see cref="SoldierJobs.UpdateCreated"/>).</summary>
    protected virtual void OnCreated(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnCreated(c);
        else c.Jobs.UpdateCreated(c.Soldier);
    }

    /// <summary>State 4 (<see cref="SoldierJobs.UpdateToBuilding"/>).</summary>
    protected virtual void OnToBuilding(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnToBuilding(c);
        else c.Jobs.UpdateToBuilding(c.Soldier);
    }

    /// <summary>State 7 (<see cref="SoldierJobs.UpdateLeaveToFight"/>).</summary>
    protected virtual void OnLeaveToFight(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnLeaveToFight(c);
        else c.Jobs.UpdateLeaveToFight(c.Soldier);
    }

    /// <summary>State 0xc (<see cref="SoldierJobs.UpdateInBuilding"/>).</summary>
    protected virtual void OnInBuilding(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnInBuilding(c);
        else c.Jobs.UpdateInBuilding(c.Soldier);
    }

    /// <summary>State 0xd (<see cref="SoldierJobs.UpdateToTargetFlag"/>).</summary>
    protected virtual void OnToTargetFlag(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnToTargetFlag(c);
        else c.Jobs.UpdateToTargetFlag(c.Soldier);
    }

    /// <summary>State 0xe (<see cref="SoldierJobs.UpdateWalkingHome"/>).</summary>
    protected virtual void OnWalkingHome(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnWalkingHome(c);
        else c.Jobs.UpdateWalkingHome(c.Soldier);
    }

    /// <summary>State 0xf (<see cref="SoldierJobs.UpdateWaitingToLeave"/>).</summary>
    protected virtual void OnWaitingToLeave(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnWaitingToLeave(c);
        else c.Jobs.UpdateWaitingToLeave(c.Soldier);
    }

    /// <summary>State 0x11 (<see cref="SoldierJobs.UpdateLeavingSupplier"/>).</summary>
    protected virtual void OnLeavingSupplier(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnLeavingSupplier(c);
        else c.Jobs.UpdateLeavingSupplier(c.Soldier);
    }

    /// <summary>State 0x21 (<see cref="SoldierJobs.UpdateGoHome"/>).</summary>
    protected virtual void OnGoHome(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnGoHome(c);
        else c.Jobs.UpdateGoHome(c.Soldier);
    }

    /// <summary>State 0x31 (<see cref="SoldierJobs.UpdateHomeToShip"/>).</summary>
    protected virtual void OnHomeToShip(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnHomeToShip(c);
        else c.Jobs.UpdateHomeToShip(c.Soldier);
    }

    /// <summary>State 0x32 (<see cref="SoldierJobs.UpdateHomeAboard"/>).</summary>
    protected virtual void OnHomeAboard(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnHomeAboard(c);
        else c.Jobs.UpdateHomeAboard(c.Soldier);
    }

    /// <summary>State 0x26 (<see cref="SoldierJobs.UpdateShipBoarding"/>).</summary>
    protected virtual void OnShipBoarding(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnShipBoarding(c);
        else c.Jobs.UpdateShipBoarding(c.Soldier);
    }

    /// <summary>State 0x36 (<see cref="SoldierJobs.UpdateShipBoardingAlt"/>).</summary>
    protected virtual void OnShipBoardingAlt(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnShipBoardingAlt(c);
        else c.Jobs.UpdateShipBoardingAlt(c.Soldier);
    }

    /// <summary>State 0x28 (<see cref="SoldierJobs.UpdateEnteredFight"/>).</summary>
    protected virtual void OnEnteredFight(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnEnteredFight(c);
        else c.Jobs.UpdateEnteredFight(c.Soldier);
    }

    /// <summary>State 0x34 (<see cref="SoldierJobs.UpdateFightToShip"/>).</summary>
    protected virtual void OnFightToShip(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnFightToShip(c);
        else c.Jobs.UpdateFightToShip(c.Soldier);
    }

    /// <summary>State 0x37 (<see cref="SoldierJobs.UpdateFightAtShip"/>).</summary>
    protected virtual void OnFightAtShip(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnFightAtShip(c);
        else c.Jobs.UpdateFightAtShip(c.Soldier);
    }

    /// <summary>State 0x33 (<see cref="SoldierJobs.UpdateFightAboard"/>).</summary>
    protected virtual void OnFightAboard(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnFightAboard(c);
        else c.Jobs.UpdateFightAboard(c.Soldier);
    }

    /// <summary>State 0x29 (<see cref="SoldierJobs.Decide"/>).</summary>
    protected virtual void OnDecide(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnDecide(c);
        else c.Jobs.Decide(c.Soldier);
    }

    /// <summary>State 0x2a (<see cref="SoldierJobs.UpdateWalkToCell"/>).</summary>
    protected virtual void OnWalkToCell(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnWalkToCell(c);
        else c.Jobs.UpdateWalkToCell(c.Soldier);
    }

    /// <summary>State 0x2b (<see cref="SoldierJobs.UpdateAtCell"/>).</summary>
    protected virtual void OnAtCell(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnAtCell(c);
        else c.Jobs.UpdateAtCell(c.Soldier);
    }

    /// <summary>State 0x2c (<see cref="SoldierJobs.UpdateStepToSlot"/>).</summary>
    protected virtual void OnStepToSlot(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnStepToSlot(c);
        else c.Jobs.UpdateStepToSlot(c.Soldier);
    }

    /// <summary>State 0x2d (<see cref="SoldierJobs.UpdateLeavingFight"/>).</summary>
    protected virtual void OnLeavingFight(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnLeavingFight(c);
        else c.Jobs.UpdateLeavingFight(c.Soldier);
    }

    /// <summary>State 0x2e (<see cref="SoldierJobs.UpdateFighting"/>).</summary>
    protected virtual void OnFighting(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnFighting(c);
        else c.Jobs.UpdateFighting(c.Soldier);
    }

    /// <summary>State 0x2f (<see cref="SoldierJobs.UpdateBackToGrid"/>).</summary>
    protected virtual void OnBackToGrid(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnBackToGrid(c);
        else c.Jobs.UpdateBackToGrid(c.Soldier);
    }

    /// <summary>State 0x30 (<see cref="SoldierJobs.UpdateStriking"/>).</summary>
    protected virtual void OnStriking(in SoldierContext c)
    {
        if (Lower is { } lower) lower.OnStriking(c);
        else c.Jobs.UpdateStriking(c.Soldier);
    }
}
