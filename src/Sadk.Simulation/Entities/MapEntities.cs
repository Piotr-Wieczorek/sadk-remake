using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// An entity on the map: its identity (the stored or a new unique id), kind, type, owner, cell and drawing vertex, and the
/// events that announce it (sim-boundary.md §5.1).
/// </summary>
[ModApi]
public abstract class MapEntity : IEntityView
{
    public EntityId Id { get; internal set; } = EntityId.None;
    public abstract EntityKind Kind { get; }
    public RegistryEntry? Type { get; internal set; }

    /// <summary>
    /// The type's original id, also when the registry has no entry for it.
    /// </summary>
    public int TypeId { get; internal set; } = -1;

    public int Owner { get; internal set; } = -1;
    public MapPos Cell { get; internal set; }
    public FinePos FinePos { get; internal set; }

    /// <summary>
    /// The direction the map gives it (<see cref="Map.MapDirections"/>), in degrees: 0 to 359, clockwise seen from above, 0 towards
    /// the higher rows; null for one without a direction of its own, which the presentation turns as the original does.
    /// </summary>
    [ModApi(Since = "0.3")]
    public virtual int? Direction => direction < 0 ? null : direction;

    // −1: none
    short direction = -1;

    /// <summary>
    /// Sets <see cref="Direction"/> (0 to 359, or null) without announcing it; <see cref="Map.MapDirections.Turn"/> does both.
    /// </summary>
    internal void Face(int? degrees) => direction = (short)(degrees ?? -1);

    /// <summary>
    /// The event that announces the entity.
    /// </summary>
    public virtual EntityAdded Added(AddReason reason) => new(Id, Kind, Type, Owner, Cell, FinePos, reason) { Direction = Direction };

    /// <summary>
    /// The event that takes it away.
    /// </summary>
    public virtual EntityRemoved Removed(RemoveReason reason) => new(Id, Kind, Type, Owner, Cell, FinePos, reason);

    public override string ToString() => $"{Kind} {Id} ({Type?.Key ?? $"{(uint)TypeId:x8}"}) at {Cell}";
}

/// <summary>
/// A deposit (<c>NResources::Deposit</c>, 0x58 bytes, map-resources.md §2.6): a tree, a stone pile, a field. Its cell holds it in
/// object layer 3; it is drawn at its fine position. <see cref="Growth"/> −1 means planted but not sown (not shown), ≥ 1
/// grown; <see cref="DepletedTicks"/> above 0 counts the ticks of its removal; <see cref="TtlWithoutOwner"/> −1 means none.
/// </summary>
public sealed class Deposit : MapEntity, IGrowthView
{
    public override EntityKind Kind => EntityKind.Deposit;
    public DepositDef? Definition => Type?.Definition as DepositDef;

    /// <summary>
    /// +0x18, float32.
    /// </summary>
    public float Growth { get; set; } = -1;

    /// <summary>
    /// +0x50: 0 alive, 1..20 being removed.
    /// </summary>
    public int DepletedTicks { get; set; }

    /// <summary>
    /// +0x54: ticks left without an owner building, −1 none.
    /// </summary>
    public int TtlWithoutOwner { get; set; } = -1;

    /// <summary>
    /// +0x30: the building that linked it.
    /// </summary>
    public EntityId ReservingBuilding { get; set; } = EntityId.None;

    /// <summary>
    /// Where the deposit stood in the creation order when <see cref="ResourceSystem.PlaceOf"/> last looked: the place it looks
    /// from, never the answer. Nothing else reads it, so it is neither saved nor hashed.
    /// </summary>
    internal int PlaceHint { get; set; } = int.MaxValue;

    /// <summary>
    /// The rule of the active list (<c>NResources::System::Load</c> S 00540fd0 and <c>CreateDeposit</c>): a deposit needs a
    /// per-tick update while it is depleting, growing or counting down.
    /// </summary>
    public bool NeedsUpdate => DepletedTicks != 0 || Growth < 1.0f || TtlWithoutOwner >= 0;

    /// <summary>
    /// Whether the scene knows it: the "deposit shown" event fires only for growth ≥ 0 (<c>Deposit::PostLoad</c> S 00542f00).
    /// </summary>
    public bool Shown => Growth >= 0.0f;

    /// <summary>
    /// <c>Deposit::IsAvailable</c> S 00542a10: grown (growth ≥ 1) and not being removed; what the searches and the farmer's
    /// harvest ask.
    /// </summary>
    public bool IsAvailable => Growth >= 1.0f && DepletedTicks == 0;

    /// <summary>
    /// The deposit's "added" event: the "deposit shown" of the original, with its growth.
    /// </summary>
    public override EntityAdded Added(AddReason reason)
    {
        // the presentation takes the deposit as its event shows it: this growth, no removal, nothing added per tick
        Announced = new DepositCourse(Growth, 0f, 0, 0);
        return new DepositShown(Id, Type, Cell, FinePos, reason, Growth) { Direction = Direction };
    }

    /// <summary>
    /// The course last announced (<see cref="DepositShown"/>, <see cref="DepositGrowthChanged"/>), stepped with every tick as
    /// the presentation steps it (<see cref="ResourceSystem.AnnounceRenderInputs"/>), and whether the system watches the
    /// deposit for leaving it: the presentation's bookkeeping, neither saved nor hashed.
    /// </summary>
    internal DepositCourse Announced { get; set; }

    /// <inheritdoc cref="Announced"/>
    internal bool Watched { get; set; }
}

/// <summary>
/// The course of a deposit's growth and removal counter as the presentation follows it between two
/// <see cref="DepositGrowthChanged"/> events: the values and what a tick adds to each.
/// </summary>
internal readonly record struct DepositCourse(float Growth, float GrowthPerTick, int DepletedTicks, int DepletedPerTick)
{
    /// <summary>
    /// The course one tick on, as a consumer of <see cref="DepositGrowthChanged"/> steps it (float32, <c>step + growth</c>).
    /// </summary>
    public DepositCourse Next => this with
    {
        Growth = GrowthPerTick != 0f ? GrowthPerTick + Growth : Growth,
        DepletedTicks = DepletedTicks + DepletedPerTick,
    };

    /// <summary>
    /// Nothing is added per tick.
    /// </summary>
    public bool Stands => GrowthPerTick == 0f && DepletedPerTick == 0;
}

/// <summary>
/// The states of <c>Animal +0x88</c> (<c>Animal::Update</c> S 005420c0, map-resources.md §3.10; the names are the remake's): kept
/// as the original's numbers because saves store them and the checksum compares them. No code read writes 3.
/// </summary>
public static class AnimalStates
{
    public const int Idle = 0, WantsToRoam = 1, Walking = 2, LinkedByHunter = 4, Dying = 5, JustSpawned = 6, Dead = 7,
        Disappearing = 8, Destroyed = 9;
}

/// <summary>
/// A wild animal (<c>NResources::Animal</c>, 0xb8 bytes, map-resources.md §2.6, §3.10), with its movement
/// (<c>NResources::Movement</c> at +0x2c: <c>NMovement::Base</c>, the owner, the path, the registered cell) as the map stores
/// it. Its <see cref="MapEntity.Cell"/> is the movement's current cell (+0x30) and its <see cref="MapEntity.FinePos"/> that
/// cell's sample vertex.
/// </summary>
[ModApi]
public sealed class Animal : MapEntity, IMotionView
{
    /// <summary>
    /// An animal; its movement's start and end mark it for the motion collection (<see cref="ResourceSystem.CollectMotion"/>).
    /// </summary>
    public Animal() => Interpolator.MovingChanged = MarkMotion;

    public override EntityKind Kind => EntityKind.Animal;
    public AnimalDef? Definition => Type?.Definition as AnimalDef;

    /// <summary>
    /// +0x24: the spawn cell; never changes.
    /// </summary>
    public MapPos Home { get; set; }

    /// <summary>
    /// +0x20, float32: tick / 10 of the last walk start.
    /// </summary>
    public float TimeStamp { get; set; }

    /// <summary>
    /// +0x38 (<c>NMovement::Base +0x0c</c>): the target of the last started walk; the spawn cell at first.
    /// </summary>
    public MapPos Target { get; set; }

    /// <summary>
    /// +0x40 (<c>NMovement::Base +0x14</c>): the cell the current step goes to; (−1, −1) before the first step. A change marks the
    /// animal for the motion collection.
    /// </summary>
    public MapPos Next
    {
        get => next;
        set
        {
            if (next == value) return;
            next = value;
            MarkMotion();
        }
    }

    MapPos next = MapPos.None;

    /// <summary>
    /// +0x80 (<c>NResources::Movement +0x54</c>): the cell it is registered on in the animals-by-cell index.
    /// </summary>
    public MapPos Registered { get; set; }

    /// <summary>
    /// The path (<c>NMovement::PathBase</c> at movement +0x30): the cells in the order destination..start, popped from the end.
    /// </summary>
    public List<MapPos> Path { get; } = new();

    /// <summary>
    /// Path +0x04: a path was built and not reset.
    /// </summary>
    public bool PathActive { get; set; }

    /// <summary>
    /// Path +0x1c: the last search found a path.
    /// </summary>
    public bool PathValid { get; set; }

    /// <summary>
    /// Path +0x18: the index of the cell popped last; 0 when the last cell was popped.
    /// </summary>
    public uint PathIndex { get; set; }

    /// <summary>
    /// Path +0x1d: set by a new path, cleared when a cell is reached.
    /// </summary>
    public bool PathNew { get; set; }

    /// <summary>
    /// The movement's interpolator (<c>NMovement::Base +0x1c</c>): progress (−1 at rest), carry and step rate.
    /// </summary>
    public Settlers.Kernels.Interpolator Interpolator { get; } = new();

    /// <summary>
    /// +0x4c: the step progress; −1 at rest.
    /// </summary>
    public float Progress => Interpolator.Progress;

    /// <summary>
    /// The direction of the last step begun, for the presentation's heading (0 until the first step). A change marks the animal
    /// for the motion collection.
    /// </summary>
    public int Heading
    {
        get => heading;
        set
        {
            if (heading == value) return;
            heading = value;
            MarkMotion();
        }
    }

    int heading;

    /// <summary>
    /// The direction the map gives it, while it stands where it stood at the start: its first step turns it the way it goes, and
    /// the direction is gone.
    /// </summary>
    public override int? Direction => Next.IsNone ? base.Direction : null;

    /// <summary>
    /// +0x88: one of <see cref="AnimalStates"/>. A change marks the animal for the motion collection (its dying flag).
    /// </summary>
    public int State
    {
        get => state;
        set
        {
            if (state == value) return;
            state = value;
            MarkMotion();
        }
    }

    int state;

    /// <summary>
    /// +0x8c: the counter of the state (idle ticks, dying or disappearing ticks, the roam turn).
    /// </summary>
    public int Counter { get; set; }

    /// <summary>
    /// +0x90: the hunter building that reserved it.
    /// </summary>
    public EntityId Hunter { get; set; } = EntityId.None;

    /// <summary>
    /// +0xb0: how many of its stack goods were picked up.
    /// </summary>
    public uint StackIndex { get; set; }

    /// <summary>
    /// The states in which it is dead or dying (<c>NResources::Animal::IsDead</c> S 0053bda0: 5, 7, 8, 9).
    /// </summary>
    public bool IsDead => State is AnimalStates.Dying or AnimalStates.Dead or AnimalStates.Disappearing
        or AnimalStates.Destroyed;

    /// <summary>
    /// <c>Animal::IsAliveAndUnreserved</c> S 00541c60: not dead and no hunter reserved it.
    /// </summary>
    public bool IsAliveAndUnreserved => !IsDead && !Hunter.IsValid;

    /// <summary>
    /// The last motion sample handed out (<see cref="ResourceSystem.CollectMotion"/>), null before the first: the
    /// presentation's bookkeeping, neither saved nor hashed.
    /// </summary>
    internal MotionSample? LastSample { get; set; }

    /// <summary>
    /// The system that holds the animal, which its marks go to (<see cref="MarkMotion"/>); null before it is put on the map.
    /// </summary>
    internal ResourceSystem? Resources { get; set; }

    /// <summary>
    /// The animal waits in its system's marked list for the next collection, and it is compared after every tick while its step
    /// runs; the number of the collection that compared it last: bookkeeping as <see cref="LastSample"/>.
    /// </summary>
    internal bool MotionMarked { get; set; }

    /// <inheritdoc cref="MotionMarked"/>
    internal bool MotionWatched { get; set; }

    /// <inheritdoc cref="MotionMarked"/>
    internal int CollectedIn { get; set; }

    // a source of the motion sample changed: compare the animal after the tick (only bookkeeping)
    void MarkMotion() => Resources?.MarkMotion(this);

    public override EntityAdded Added(AddReason reason)
    {
        // the presentation makes the animal again with its added event: its motion sample is handed out anew
        LastSample = null;
        MarkMotion();
        return base.Added(reason);
    }

    /// <summary>
    /// The logic position of the last tick (sim-boundary.md §6.2): from the current cell to the next one while a step runs.
    /// </summary>
    public MotionSample Motion
    {
        get
        {
            bool moving = Interpolator.IsMoving && !Next.IsNone;
            // moving is the sample's progress (≥ 0 while a step runs)
            var flags = IsDead ? MotionFlags.Dying : MotionFlags.None;
            return new MotionSample(Id, Cell.SampleVertex, moving ? Next.SampleVertex : Cell.SampleVertex, moving ? Interpolator.Progress : -1f,
                EntityId.None, (byte)Heading, flags);
        }
    }
}

/// <summary>
/// Which of the doodad system's three containers holds a doodad (map-format.md §4.13): permanent and not blocking, with a
/// lifetime, permanent and blocking.
/// </summary>
public enum DoodadClass
{
    Static = 0,
    Temporary = 1,
    Blocking = 2,
}

/// <summary>
/// A doodad (<c>NDoodads::Object</c>, 0x30 bytes, map-resources.md §2.7, §3.11): decoration, a resource sign, a skeleton or a
/// blocking rock. Its cell is the nearest cell to its vertex (<see cref="HexGrid.NearestCell"/>).
/// </summary>
public sealed class Doodad : MapEntity
{
    public override EntityKind Kind => EntityKind.Doodad;
    public DoodadDef? Definition => Type?.Definition as DoodadDef;
    public DoodadClass Class { get; internal set; }

    /// <summary>
    /// +0x2c: ticks left, −1 for a permanent doodad.
    /// </summary>
    public int Lifetime { get; set; } = -1;
}

/// <summary>
/// A spawn point (<c>NLogic::Spawn</c>, logic-core.md §2.8): an animal or resource respawn point of the map.
/// </summary>
public sealed class SpawnPoint : MapEntity
{
    public override EntityKind Kind => EntityKind.SpawnPoint;
    public SpawnPointTypeDef? Definition => Type?.Definition as SpawnPointTypeDef;
}
