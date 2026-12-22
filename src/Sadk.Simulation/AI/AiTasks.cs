using System.Runtime.CompilerServices;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// What a computer player's task sees each AI tick: the player, the tick as the original's steps count it
/// (<c>tick + 5 · slot</c>, unsigned: the players' periodic work falls on different ticks) and the use a profile names the
/// task with (its parameters, the profile's preferences; empty for a base task).
/// </summary>
[ModApi]
public readonly record struct AiTaskContext(AiPlayer Player, uint Tick, SlotUse Use)
{
    /// <summary>
    /// Whether the task's period of <paramref name="ticks"/> falls on this tick (the original's <c>t % n == 0</c>).
    /// </summary>
    public bool Every(int ticks) => ticks > 0 && Tick % (uint)ticks == 0;
}

/// <summary>
/// One task of a computer player's AI tick (docs/remake/mods.md §14.4, <see cref="AiTaskNames"/>): core.game's base tasks are
/// the original's steps of <c>Player::Update</c> S 00582af0, which every computer player runs in their order; a mod's task
/// runs for the players whose profile names it (<see cref="AiProfileDef.Tasks"/>), right after the base task its attribute
/// names (<see cref="AiTaskAttribute.After"/>; after the last without one), in the profile's order. It runs inside the
/// simulation's tick, so it reads and changes the world through its systems and draws only the world's random generator; one
/// object serves every match and player, so what it remembers goes into a system of its mod with <c>[Saved]</c> members.
/// <see cref="ISlotUseCheck.CheckParameters"/> checks a profile's use of it when the mods load.
/// </summary>
[ModApi]
[Slot(AiTaskNames.Registry, Pieces = true)]
public interface IAiTask : ISlotUseCheck
{
    /// <summary>
    /// The task's work in this AI tick.
    /// </summary>
    void Run(in AiTaskContext c);
}

/// <summary>
/// Registers a computer player task (<see cref="IAiTask"/>) under its name; a later mod's class under the same name wraps the
/// earlier one when its constructor takes <see cref="IAiTask"/> (<see cref="StackedPiece{TSelf, TContract}"/>), else replaces it.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class AiTaskAttribute(string name) : NamedAttribute(name), IAiTaskOrder
{
    /// <summary>
    /// The base task (<see cref="AiTaskNames.Base"/>) after which an added task runs; null: after the last.
    /// </summary>
    public string? After { get; init; }
}

/// <summary>
/// Where an added computer player task (<see cref="IAiTask"/>) runs: after the base task <paramref name="after"/>
/// (<see cref="AiTaskNames.Base"/>); a task without the attribute runs after the last. The load checks that it names a base
/// task (<see cref="AiTaskNames.Check"/>).
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AiTaskAfterAttribute(string after) : Attribute, IAiTaskOrder
{
    public string? After { get; } = after;
}

/// <summary>
/// The base of the computer player tasks: a task over the one registered before it under its name (its constructor takes
/// <see cref="IAiTask"/>) leaves what it does not override, and <c>base</c>, to that one.
/// <code><![CDATA[
/// [SlotImplementation("towers.upgrade"), AiTaskAfter(AiTaskNames.Military)]
/// public sealed class UpgradeTowers : AiTask
/// {
///     public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
///         use.Int("every", 31) < 1 ? new[] { "every must be 1 or more" } : Array.Empty<string>();
///
///     public override void Run(in AiTaskContext c)
///     {
///         if (!c.Every(c.Use.Int("every", 31))) return;
///         foreach (var b in c.Player.Village.Buildings)
///             if (b.Owner == c.Player.Slot && c.Player.TryUpgrade(b)) return;   // one upgrade at a time
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi]
public abstract class AiTask : StackedPiece<AiTask, IAiTask>, IAiTask
{
    /// <summary>
    /// A task at the bottom of its name.
    /// </summary>
    protected AiTask() { }

    /// <summary>
    /// A task over the one registered before it under its name.
    /// </summary>
    protected AiTask(IAiTask below) : base(below) { }

    /// <inheritdoc/>
    public virtual void Run(in AiTaskContext c) => Below?.Run(c);

    /// <inheritdoc/>
    public virtual IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        Below?.CheckParameters(use, registry) ?? Array.Empty<string>();
}

/// <summary>
/// Row 1 of <c>Player::Update</c> S 00582af0: the needs' arrangement every 13 ticks.
/// </summary>
[SlotImplementation(AiTaskNames.Arrangement)]
public sealed class ArrangementTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t)
    {
        if (AiPlayer.Due(t, p.Periods.Arrangement)) p.NeedsArrangement.Update();
    }
}

/// <summary>
/// Row 2 of S 00582af0: the next construction chosen every 17 ticks.
/// </summary>
[SlotImplementation(AiTaskNames.Selection)]
public sealed class SelectionTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t)
    {
        if (AiPlayer.Due(t, p.Periods.Selection)) p.NeedsConstruction.SelectConstruction();
    }
}

/// <summary>
/// Row 3 of S 00582af0: the cells (<c>CellSystem::Update</c> S 0058aac0), every tick, as its steps
/// (<see cref="AiTaskNames.StepsOf"/>); a player without cells runs nothing after them.
/// </summary>
[SlotImplementation(AiTaskNames.Cells)]
public sealed class CellsTask : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.RunSteps(AiTaskNames.Cells, c);
}

/// <summary>
/// Rows 4 and 5 of S 00582af0: the resource target every 23 ticks and the expansion, as its steps.
/// </summary>
[SlotImplementation(AiTaskNames.Expansion)]
public sealed class ExpansionTask : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.RunSteps(AiTaskNames.Expansion, c);
}

/// <summary>
/// Row 6 of S 00582af0: the military (<c>MilitarySystem::Update</c> S 00585380), as its twelve steps.
/// </summary>
[SlotImplementation(AiTaskNames.Military)]
public sealed class MilitaryTask : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.RunSteps(AiTaskNames.Military, c);
}

/// <summary>
/// Row 7 of S 00582af0: the construction pipeline (<c>ConstructionSystem::Tick</c> S 00592210), as its steps.
/// </summary>
[SlotImplementation(AiTaskNames.Construction)]
public sealed class ConstructionTask : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.RunSteps(AiTaskNames.Construction, c);
}

/// <summary>
/// Row 8 of S 00582af0: the destruction of buildings (<c>DestructionSystem::Update</c> S 0058de80).
/// </summary>
[SlotImplementation(AiTaskNames.Destruction)]
public sealed class DestructionTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t) => p.Destruction.Update(t);
}

/// <summary>
/// Row 9 of S 00582af0: the creation of needs every 47 ticks.
/// </summary>
[SlotImplementation(AiTaskNames.NeedCreation)]
public sealed class NeedCreationTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t)
    {
        if (AiPlayer.Due(t, p.Periods.NeedCreation)) p.NeedCreation.Update();
    }
}

/// <summary>
/// Rows 10 to 12 of S 00582af0: the lock smith, the food and goods arrangement and the production control, as its steps.
/// </summary>
[SlotImplementation(AiTaskNames.Economy)]
public sealed class EconomyTask : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.RunSteps(AiTaskNames.Economy, c);
}

/// <summary>
/// Row 13 of S 00582af0: the conquered continents (<c>ConqueredContinents::Rebuild</c> S 0058b600) every 1323 ticks.
/// </summary>
[SlotImplementation(AiTaskNames.Conquered)]
public sealed class ConqueredTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t)
    {
        if (AiPlayer.Due(t, p.Periods.Conquered)) p.Conquered.Rebuild(p.Cells);
    }
}

/// <summary>
/// Row 14 of S 00582af0: the sacrifice manager (<see cref="AiPlayer.SacrificeManager"/>) every 647 ticks while the player's
/// <c>sacrificesEnabled</c> is set (<c>logic.ai_enableSacrifices</c>).
/// </summary>
[SlotImplementation(AiTaskNames.Sacrifices)]
public sealed class SacrificesTask : AiTask
{
    public override void Run(in AiTaskContext c) => Step(c.Player, c.Tick);

    // Run's work, which the direct path calls too (AiPlayer.RunBaseAlone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Step(AiPlayer p, uint t)
    {
        if (p.SacrificesEnabled && AiPlayer.Due(t, p.Periods.Sacrifices)) p.SacrificeManager.Update();
    }
}
