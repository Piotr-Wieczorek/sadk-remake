using System.Runtime.CompilerServices;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// The names of the animals' behaviours (<see cref="IAnimalBehaviour"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class AnimalBehaviourNames
{
    /// <summary>
    /// The piece registry of the animals' behaviours (<see cref="AnimalDef.Behaviour"/> names one).
    /// </summary>
    public const string Registry = "animalBehaviour";

    /// <summary>
    /// The original's animal (<see cref="WildAnimal"/>): what an animal type runs whose definition names no behaviour.
    /// </summary>
    public const string Wild = "animal.wild";
}

/// <summary>
/// One animal's update (<see cref="IAnimalBehaviour.Update"/>): the resource system that holds it, the animal and its type's
/// definition.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct AnimalContext(ResourceSystem Resources, Animal Animal, AnimalDef Definition);

/// <summary>
/// What an animal does each tick, registered by name (<see cref="AnimalBehaviourNames.Registry"/>) and named by its type
/// (<see cref="AnimalDef.Behaviour"/>; empty, as every type of the original's data: <see cref="AnimalBehaviourNames.Wild"/>).
/// Extend it through <see cref="WildAnimal"/>, whose states are virtual handlers and whose state numbers leave room for a
/// mod's own states (<see cref="ModState"/>).
/// </summary>
[ModApi(Since = "0.4")]
[Slot(AnimalBehaviourNames.Registry, Pieces = true)]
public interface IAnimalBehaviour
{
    /// <summary>
    /// One tick of the animal (<c>NResources::Animal::Update</c> S 005420c0): true when it is to be erased now.
    /// </summary>
    bool Update(in AnimalContext animal);
}

/// <summary>
/// The base game's animal, <see cref="AnimalBehaviourNames.Wild"/>: <c>NResources::Animal::Update</c> S 005420c0 (read
/// 2026-10-16, disassembly for the float order; map-resources.md §3.10), the movement first
/// (<see cref="ResourceSystem.UpdateMovement"/>, in every state), then one virtual handler per state of the original's switch
/// (<see cref="UpdateState"/>): 0 idle, 1 wants to roam, 2 walking, 5 dying, 6 just spawned, 8 disappearing; 4 (hunted), 7
/// (dead) and 9 do nothing.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name (every animal of the original's data),
/// or under a name of its own that an animal type names (<see cref="AnimalDef.Behaviour"/>). A class that wraps the one before
/// it (a constructor taking <see cref="IAnimalBehaviour"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every step of
/// the mods below it that it does not override (<c>base.Step</c> goes one mod down). Its own states are
/// <see cref="ModState"/>s, numbered by their names (<see cref="ModStates"/>): it enters one from an overridden handler and
/// handles it in an override of <see cref="UpdateState"/>, passing every other state to the base. A state the base does not
/// know does nothing, as in the original's switch; the presentation sees it as a state change (<see cref="EntityStateChanged"/>,
/// when set with <see cref="ResourceSystem.SetAnimalState"/>) it has no animation for. What a state needs to remember beyond
/// the animal's counter and time stamp lives in a component of the animal (<c>World.Components</c>).
/// </para>
/// <para>
/// While the stack is this class alone (no mod layers or replaces the name), the resource system runs the same base steps
/// directly, without the virtual chain (<see cref="UpdateAlone"/>); a mod's piece is asked through <see cref="Update"/> and
/// gets every call.
/// </para>
/// <para>
/// Completeness: S 005420c0 complete; the roam search of state 1 (<see cref="ResourceSystem.Roam"/>, map-resources.md
/// §3.10) complete.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(AnimalBehaviourNames.Wild)]
public class WildAnimal : StackedPiece<WildAnimal, IAnimalBehaviour>, IAnimalBehaviour
{
    /// <summary>
    /// The base game's animal (or a mod's that replaces it).
    /// </summary>
    public WildAnimal() { }

    /// <summary>
    /// An animal over the one registered before it.
    /// </summary>
    protected WildAnimal(IAnimalBehaviour below) : base(below) { }

    /// <inheritdoc/>
    public virtual bool Update(in AnimalContext c)
    {
        if (Below is { } below) return below.Update(c);
        c.Resources.UpdateMovement(c.Animal);
        return Top.UpdateState(c, c.Animal.State);
    }

    /// <summary>
    /// <see cref="Update"/> of this class alone, without the virtual chain: the movement, then each state's base step called
    /// directly, the steps the handlers run at the bottom of the stack, so the results are the same. The resource system calls
    /// it while no mod layers or replaces <see cref="AnimalBehaviourNames.Wild"/> (the stack's top is this class itself,
    /// <see cref="ResourceSystem.UpdateAnimal"/>); a mod's piece is asked through <see cref="Update"/>.
    /// [decision: closed — hot path, one call per animal per tick; a mod's layer goes through Update]
    /// </summary>
    internal static bool UpdateAlone(ResourceSystem r, Animal a, AnimalDef def)
    {
        r.UpdateMovement(a);
        switch (a.State)
        {
            case AnimalStates.Idle: Idle(a); return false;
            case AnimalStates.WantsToRoam:
                if (TakesRoamTurn(r, a)) r.Roam(a, def);
                return false;
            case AnimalStates.Walking: Walking(r, a, def); return false;
            case AnimalStates.Dying: Dying(r, a, def); return false;
            case AnimalStates.JustSpawned: JustSpawned(r, a, def); return false;
            case AnimalStates.Disappearing: return Disappeared(a, def);
        }
        return false;
    }

    /// <summary>
    /// The switch of S 005420c0 over the animal's state, after the movement: true when the animal is to be erased.
    /// </summary>
    protected virtual bool UpdateState(in AnimalContext c, int state)
    {
        if (Lower is { } lower) return lower.UpdateState(c, state);
        var top = Top;
        switch (state)
        {
            case AnimalStates.Idle: top.OnIdle(c); return false;
            case AnimalStates.WantsToRoam: top.OnWantsToRoam(c); return false;
            case AnimalStates.Walking: top.OnWalking(c); return false;
            case AnimalStates.Dying: top.OnDying(c); return false;
            case AnimalStates.JustSpawned: top.OnJustSpawned(c); return false;
            case AnimalStates.Disappearing: return top.OnDisappearing(c);
        }
        return false;
    }

    /// <summary>
    /// State 0, idle: the counter goes down; below 0 it is −1 and the state 1.
    /// </summary>
    protected virtual void OnIdle(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnIdle(c);
            return;
        }
        Idle(c.Animal);
    }

    // OnIdle's base step (UpdateAlone calls it directly; inlined there)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Idle(Animal a)
    {
        if (--a.Counter < 0)
        {
            a.Counter = -1;
            a.State = AnimalStates.WantsToRoam;
        }
    }

    /// <summary>
    /// State 1, wants to roam: the scheduler (at most <see cref="AnimalScheduleSection.RoamSearchesPerTick"/> searches per tick,
    /// the animal that waited longest first), then the roam search (<see cref="Roam"/>).
    /// </summary>
    protected virtual void OnWantsToRoam(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnWantsToRoam(c);
            return;
        }
        if (TakesRoamTurn(c.Resources, c.Animal)) Top.Roam(c);
    }

    // OnWantsToRoam's scheduler (UpdateAlone calls it directly; inlined there, most animals wait in state 1): true when the
    // animal's roam search runs now
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool TakesRoamTurn(ResourceSystem r, Animal a)
    {
        if (r.RoamSearchesThisTick >= r.Config.Animals.RoamSearchesPerTick)
        {
            a.Counter++;
            return false;
        }
        if (r.RoamTurn < a.Counter)
        {
            r.RoamTurn = a.Counter;
            return false;
        }
        if (r.RoamTurn != a.Counter)
        {
            a.Counter++;
            return false;
        }
        r.RoamTurn = 0;
        r.RoamSearchesThisTick++;
        return true;
    }

    /// <summary>
    /// The roam search of state 1 (<see cref="ResourceSystem.Roam"/>): where the animal walks next, one draw.
    /// </summary>
    protected virtual void Roam(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.Roam(c);
            return;
        }
        c.Resources.Roam(c.Animal, c.Definition);
    }

    /// <summary>
    /// State 2, walking: once the step progress is below 0 (at rest): alone on its cell the counter is
    /// <c>(int)((float)(tick / 10 − timeStamp) · idleTimeFactor · 10)</c>, else 0; state 0.
    /// </summary>
    protected virtual void OnWalking(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnWalking(c);
            return;
        }
        Walking(c.Resources, c.Animal, c.Definition);
    }

    // OnWalking's base step (UpdateAlone calls it directly; inlined there)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Walking(ResourceSystem r, Animal a, AnimalDef def)
    {
        // FLDZ; FCOMP progress; TEST AH,0x41; JNP: at rest when the progress is below 0 (or NaN)
        if (!(a.Interpolator.Progress >= 0f))
        {
            if (r.AnimalsAt(a.Cell).Count == 1)
            {
                float diff = r.AnimalTime / 10.0f - a.TimeStamp;
                a.Counter = (int)(diff * def.IdleTimeFactor * 10.0f);
            }
            else a.Counter = 0;
            a.State = AnimalStates.Idle;
        }
    }

    /// <summary>
    /// State 5, dying: the counter goes up; at <c>dyingTime</c> state 7 (dead).
    /// </summary>
    protected virtual void OnDying(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnDying(c);
            return;
        }
        Dying(c.Resources, c.Animal, c.Definition);
    }

    // OnDying's base step (UpdateAlone calls it directly; inlined there)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Dying(ResourceSystem r, Animal a, AnimalDef def)
    {
        if (++a.Counter >= def.DyingTime) r.SetAnimalState(a, AnimalStates.Dead);
    }

    /// <summary>
    /// State 6, just spawned: a walk to the neighbour in direction 1 and <c>timeStamp += 0.1 / movementSpeed</c>.
    /// </summary>
    protected virtual void OnJustSpawned(in AnimalContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnJustSpawned(c);
            return;
        }
        JustSpawned(c.Resources, c.Animal, c.Definition);
    }

    /// <summary>
    /// <see cref="OnJustSpawned"/>'s base step (<see cref="UpdateAlone"/> calls it directly).
    /// [decision: closed — a step of OnJustSpawned, which a mod overrides]
    /// </summary>
    static void JustSpawned(ResourceSystem r, Animal a, AnimalDef def)
    {
        r.StartWalk(a, HexGrid.Step(a.Cell, 1));
        // the constant at S 007db630 is the double of 0.1f, so this is float arithmetic
        a.TimeStamp = 0.1f / def.MovementSpeed + a.TimeStamp;
    }

    /// <summary>
    /// State 8, disappearing: the counter goes up; at <c>disappearingTime</c> true (the system erases the animal).
    /// </summary>
    protected virtual bool OnDisappearing(in AnimalContext c)
    {
        if (Lower is { } lower) return lower.OnDisappearing(c);
        return Disappeared(c.Animal, c.Definition);
    }

    // OnDisappearing's base step (UpdateAlone calls it directly; inlined there)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Disappeared(Animal a, AnimalDef def) => ++a.Counter >= def.DisappearingTime;
}
