using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A deposit became visible (sim-boundary.md §5.1, state group; the original's "deposit shown", callback slot +0x48): raised
/// when its growth is set from its type's start size (sowing, <c>Deposit::ResetAmountFromProperty</c> S 00542da0), when it is
/// made full (<c>SetAmountFull</c> S 00542dc0: a full deposit, the next harvest stage) and at load for a growth ≥ 0
/// (<c>Deposit::PostLoad</c> S 00542f00). It is the deposit's <see cref="EntityAdded"/>: a deposit planted but not yet sown
/// (growth −1) is not announced. The same id may be shown again (a field sown anew): the growth restarts at
/// <see cref="Growth"/>.
/// </summary>
/// <param name="Id">the deposit</param>
/// <param name="Type">its type</param>
/// <param name="Cell">its cell</param>
/// <param name="FinePos">the vertex it is drawn at</param>
/// <param name="Reason">why it appeared</param>
/// <param name="Growth">its growth at the event, 1 for a full deposit (<see cref="IGrowthView.Growth"/>)</param>
public sealed record DepositShown(EntityId Id, RegistryEntry? Type, MapPos Cell, FinePos FinePos, AddReason Reason, float Growth)
    : EntityAdded(Id, EntityKind.Deposit, Type, -1, Cell, FinePos, Reason);

/// <summary>
/// A deposit began to disappear (sim-boundary.md §5.1; the original's "deposit disappearing", callback slot +0x50, raised by
/// <c>Deposit::MarkDepleted</c> S 00542de0 for a growth ≥ 0): its removal counter starts; the deposit goes 19 resource updates
/// later with an <see cref="EntityRemoved"/>. The presentation fades it by <see cref="IGrowthView.DepletedTicks"/>.
/// </summary>
/// <param name="Id">the deposit</param>
/// <param name="DepletedTicks">the removal counter at the event: 1</param>
public sealed record DepositDepleted(EntityId Id, int DepletedTicks) : SimEvent;

/// <summary>
/// A spawn point fired (sim-boundary.md §5.1, one-shot group; the original's callback slot +0xdc,
/// <c>NotifySpawnTriggered</c>): an animal spawn point made an animal, or a resource spawn point added its ground resource.
/// The presentation plays the point's particle effect.
/// </summary>
/// <param name="Id">the spawn point</param>
public sealed record SpawnTriggered(EntityId Id) : SimEvent;

/// <summary>
/// An entity's state number changed where the presentation chooses an animation by it (sim-boundary.md §5.1,
/// <c>EntityStateChanged</c>): an animal dying, dead, disappearing (map-resources.md §3.10). The number is the kind's own.
/// </summary>
/// <param name="Id">the entity</param>
/// <param name="State">its new state</param>
public sealed record EntityStateChanged(EntityId Id, int State) : SimEvent;

/// <summary>
/// The growth of a deposit (sim-boundary.md §6.2: state the scene samples per tick without movement): what a tree's or a
/// field's model scale and a disappearing deposit's fade follow.
/// </summary>
public interface IGrowthView
{
    /// <summary>
    /// The growth, float32: −1 planted but not sown, the type's start size after sowing, 1 or more grown and harvestable.
    /// </summary>
    float Growth { get; }

    /// <summary>
    /// The removal counter: 0 while alive, 1..20 while the deposit disappears.
    /// </summary>
    int DepletedTicks { get; }
}

/// <summary>
/// What a moving entity's motion sample says beyond its positions (sim-boundary.md §6.2).
/// </summary>
[Flags]
public enum MotionFlags : byte
{
    None = 0,

    /// <summary>
    /// A step is in progress (<see cref="MotionSample.Progress"/> ≥ 0).
    /// </summary>
    Moving = 1,

    /// <summary>
    /// The entity is dying or dead (its death animation and sinking, rendering.md §3.12).
    /// </summary>
    Dying = 2,
}

/// <summary>
/// A moving entity's logic position for one tick (sim-boundary.md §6.2): the fine position the current step starts from and
/// the one it goes to (equal when the entity stands), the interpolator's progress (−1 at rest; the presentation interpolates
/// between the two positions by it), the street walked (none for a free walk), the hex direction of the step (the last one
/// at rest) and flags. Only logic values: the presentation turns them into world positions.
/// </summary>
/// <param name="Id">the entity</param>
/// <param name="From">the fine position at the start of the current step</param>
/// <param name="To">the fine position the step goes to; <c>From</c> when not moving</param>
/// <param name="Progress">the step's progress 0..1 (it may exceed 1 by a fraction on the completing tick); −1 = not moving</param>
/// <param name="Street">the street walked, or none</param>
/// <param name="Heading">the hex direction 0..5 of the step</param>
/// <param name="Flags">see <see cref="MotionFlags"/></param>
public readonly record struct MotionSample(EntityId Id, FinePos From, FinePos To, float Progress, EntityId Street, byte Heading, MotionFlags Flags);

/// <summary>
/// An entity that moves on the map: its motion sample of the last tick (sim-boundary.md §6.2).
/// </summary>
public interface IMotionView
{
    MotionSample Motion { get; }
}
