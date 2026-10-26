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
[ModApi]
public sealed record DepositShown(EntityId Id, RegistryEntry? Type, MapPos Cell, FinePos FinePos, AddReason Reason, float Growth)
    : EntityAdded(Id, EntityKind.Deposit, Type, -1, Cell, FinePos, Reason);

/// <summary>
/// A deposit began to disappear (sim-boundary.md §5.1; the original's "deposit disappearing", callback slot +0x50, raised by
/// <c>Deposit::MarkDepleted</c> S 00542de0 for a growth ≥ 0): its removal counter starts; the deposit goes 19 resource updates
/// later with an <see cref="EntityRemoved"/>. The presentation fades it by <see cref="IGrowthView.DepletedTicks"/>.
/// </summary>
/// <param name="Id">the deposit</param>
/// <param name="DepletedTicks">the removal counter at the event: 1</param>
[ModApi]
public sealed record DepositDepleted(EntityId Id, int DepletedTicks) : SimEvent;

/// <summary>
/// A spawn point fired (sim-boundary.md §5.1, one-shot group; the original's callback slot +0xdc,
/// <c>NotifySpawnTriggered</c>): an animal spawn point made an animal, or a resource spawn point added its ground resource.
/// The presentation plays the point's particle effect.
/// </summary>
/// <param name="Id">the spawn point</param>
[ModApi]
public sealed record SpawnTriggered(EntityId Id) : SimEvent;

/// <summary>
/// The growth of a deposit (sim-boundary.md §6.2: state the scene samples per tick without movement): what a tree's or a
/// field's model scale and a disappearing deposit's fade follow.
/// </summary>
[ModApi]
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
/// An entity that moves on the map: its motion sample of the last tick (sim-boundary.md §6.2).
/// </summary>
[ModApi]
public interface IMotionView
{
    MotionSample Motion { get; }
}
