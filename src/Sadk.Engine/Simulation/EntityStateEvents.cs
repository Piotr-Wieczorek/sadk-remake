using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A walker started a walk or a new step on a changed path (docs/remake/sim-boundary.md §5.1, state group; the original's
/// callback slot <c>+0x5c</c>, <c>NotifySettler_Slot5C</c>, raised by <c>SettlerMovement::StartRoughMove</c> S 00657480,
/// <c>MoveToFinePos</c> S 006574d0 and <c>SettlerMovement::Update</c> S 00658140). The presentation rebuilds the street
/// spline or the straight step from the next motion sample (its <see cref="MotionSample.PathStart"/>,
/// <see cref="MotionSample.PathTarget"/>) and, for a walk along no street, from <see cref="Cells"/>.
/// </summary>
[ModApi]
public sealed record SettlerPathChanged(EntityId Id) : SimEvent
{
    /// <summary>
    /// The rough path's cells when the walk follows no street (path mode 1, the free path <c>SettlerMovement +0x58</c>; or a
    /// street path whose street reference is not valid, <c>+0x90</c>) and no fine walk is on: target first as the logic keeps
    /// them, copied when the path changed. Null for a walk along a street (its route is the street's own cells), a fine walk
    /// or a walker without one. The original's render movement builds the route spline of such a walk through them
    /// (<c>CharacterMovement::SetPath</c> S 006c5160).
    /// </summary>
    public IReadOnlyList<MapPos>? Cells { get; init; }
}

/// <summary>
/// An entity's action timer started (sim-boundary.md §5.1; <c>NSettlers::Animation::Start</c> S 0065f080, which the original's
/// scene polls every tick): the kind (settlers-jobs.md §2.5: 2 and 3 the halves of a pick-up or put-down, 4 work, 5 the
/// alternative work, 6 dying) and the duration in ticks as started (float32: 3.3 lasts four ticks). The animation choice
/// is the presentation's (animation-models.md §3.9).
/// </summary>
[ModApi]
public sealed record ActionTimerStarted(EntityId Entity, int Kind, float TotalTicks) : SimEvent;

/// <summary>
/// An entity's state number changed (sim-boundary.md §5.1; the original's scene polls <c>Settler +0x54</c>): the new value
/// in the numbering of its kind (settlers: settlers-jobs.md §2.4, one numbering for all classes; animals: dying, dead,
/// disappearing, map-resources.md §3.10).
/// </summary>
[ModApi]
public sealed record EntityStateChanged(EntityId Entity, int State) : SimEvent;

/// <summary>
/// What a settler carries changed (sim-boundary.md §5.1): the good of the package in its hands (null: empty hands) and the
/// package's id (none: no package entity, as the carried tool of a profession).
/// </summary>
[ModApi]
public sealed record CarriedPackageChanged(EntityId Settler, RegistryEntry? Good, EntityId Package) : SimEvent;

/// <summary>
/// A worker's workplace changed (sim-boundary.md §5.1): the building it works for (<c>Worker +0x120</c>, set by
/// <c>VillageLink_LinkWorker</c> and cleared by its unlink), none when it lost it. The original's render logic reads the
/// reference every logic tick: the workplace's type is the selection key C of the animation choice
/// (<c>CharacterWorker::GetWorkplaceTypeId</c> S 006c8620, animation-models.md §3.9), and the building plays its work
/// animation while the worker works in it (<c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0, §3.10).
/// </summary>
[ModApi]
public sealed record WorkplaceChanged(EntityId Settler, EntityId Workplace) : SimEvent;

/// <summary>
/// A settler changed its profession in place (a remake addition the original has no step for: its order system always makes a
/// new settler): the same id, from the good <paramref name="From"/> to the good <paramref name="To"/>, possibly of another
/// settler class. The settler went away and came back with its new type in the same tick, just before this event
/// (<see cref="EntityRemoved"/> and <see cref="EntityAdded"/> with <see cref="RemoveReason.TypeChanged"/> and
/// <see cref="AddReason.TypeChanged"/>), so a consumer that only knows those two redraws it; this event names the change
/// for those that track professions. Its new links follow it (<see cref="WorkplaceChanged"/>).
/// </summary>
/// <param name="Settler">the settler, the same id before and after</param>
/// <param name="Owner">its owner</param>
/// <param name="From">its old profession (a good of a settler type)</param>
/// <param name="To">its new profession</param>
[ModApi]
public sealed record SettlerProfessionChanged(EntityId Settler, int Owner, RegistryEntry From, RegistryEntry To) : SimEvent;

/// <summary>
/// A settler's look changed: the profession it is drawn as while it keeps its own (a remake addition the original has no
/// field for, <c>Settler.Look</c>): the presentation draws its figure as the settler of <paramref name="Look"/> (its model and
/// colours), with its own profession's animations and tool, or as its own profession again when <paramref name="Look"/> is
/// null. A loaded settler with a look announces it after its <see cref="EntityAdded"/>.
/// </summary>
/// <param name="Settler">the settler</param>
/// <param name="Owner">its owner</param>
/// <param name="Look">the profession it is drawn as (a good of a settler type), null for its own</param>
[ModApi]
public sealed record SettlerLookChanged(EntityId Settler, int Owner, RegistryEntry? Look) : SimEvent;

/// <summary>
/// An entity's action timer (sim-boundary.md §6.1, <c>IActionTimerView</c>; settlers-jobs.md §2.5): the running kind (0 none),
/// the ticks left and the duration it was started with (float32, as the simulation keeps them).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(ActionTimerStarted))]
public interface IActionTimerView
{
    int ActionKind { get; }
    float ActionRemaining { get; }
    float ActionTotal { get; }
}

/// <summary>
/// A settler as the presentation reads it (sim-boundary.md §6.1; settlers-jobs.md §2.3): its profession (the good of type
/// settler, the <see cref="IEntityView.Type"/> as well), its settler type (the list it is in), its state number, the
/// building, street or flag it works for (the workplace of a worker, the site of a builder, the street of a carrier, the
/// target flag of a specialist; none otherwise), the look-at cell (a presentation hint the original saves and hashes;
/// <see cref="MapPos.None"/> when unset), the good in its hands and its last motion sample.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(EntityAdded), typeof(EntityRemoved), typeof(EntityStateChanged), typeof(WorkplaceChanged), typeof(CarriedPackageChanged), typeof(SettlerLookChanged), typeof(SettlerPathChanged), typeof(SettlerRenderInputsChanged), typeof(MotionSample))]
[ReadModel.Asked]
public interface ISettlerView : IEntityView, IActionTimerView
{
    RegistryEntry? Profession { get; }
    SettlerType SettlerType { get; }
    int State { get; }
    EntityId Workplace { get; }
    MapPos LookAt { get; }
    RegistryEntry? CarriedGood { get; }
    MotionSample Motion { get; }

    /// <summary>
    /// <c>SettlerMovement::IsAboardShip</c> S 005b9d00: a ship reference, no flag it waits at, and the wait state 4 (aboard).
    /// </summary>
    bool AboardShip { get; }

    /// <summary>
    /// <c>NSettlers::Settler</c> <c>+0xf8</c> (a <c>ReferenceShip</c>, ctor S 00656c20, set by <c>Settler_LinkShip</c>
    /// S 0053bfb0): the ship the settler rides (its cargo or on its way to board), none when it rides no ship.
    /// </summary>
    EntityId Ship { get; }

    /// <summary>
    /// <c>Settler::HasNotArrived</c> (virtual slot 9): the settler is still on its way to its workplace or home (the info box's
    /// "moving" mark of a worker slot).
    /// </summary>
    bool HasNotArrived => false;

    /// <summary>
    /// <c>Settler::IsInWorkCycle</c> (virtual slot 10; a worker's S 0065c7d0): the settler is inside a work cycle.
    /// </summary>
    bool IsInWorkCycle => false;

    /// <summary>
    /// A worker's progress through its work cycle, 0 to 1 (<c>Production::GetWorkProgress</c> S 00565770); 0 for other settlers.
    /// </summary>
    float WorkProgress => 0f;
}
