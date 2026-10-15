using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// An entity on the map: its identity (the stored or a new unique id), kind, type, owner, cell and drawing vertex, and the
/// events that announce it (sim-boundary.md §5.1).
/// </summary>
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
    /// The event that announces the entity.
    /// </summary>
    public virtual EntityAdded Added(AddReason reason) => new(Id, Kind, Type, Owner, Cell, FinePos, reason);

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
public sealed class Deposit : MapEntity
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
    /// The rule of the active list (<c>NResources::System::Load</c> S 00540fd0 and <c>CreateDeposit</c>): a deposit needs a
    /// per-tick update while it is depleting, growing or counting down.
    /// </summary>
    public bool NeedsUpdate => DepletedTicks != 0 || Growth < 1.0f || TtlWithoutOwner >= 0;

    /// <summary>
    /// Whether the scene knows it: the "deposit shown" event fires only for growth ≥ 0 (<c>Deposit::PostLoad</c> S 00542f00).
    /// </summary>
    public bool Shown => Growth >= 0.0f;
}

/// <summary>
/// A wild animal (<c>NResources::Animal</c>, 0xb8 bytes, map-resources.md §2.6, §3.10), with its movement as the map stores
/// it. Its cell is the movement's current cell.
/// </summary>
public sealed class Animal : MapEntity
{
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

    public MapPos Target { get; set; }
    public MapPos Next { get; set; } = MapPos.None;

    /// <summary>
    /// The cell it is registered on in the animals-by-cell index.
    /// </summary>
    public MapPos Registered { get; set; }

    public List<MapPos> Path { get; } = new();
    public bool PathActive { get; set; }
    public bool PathValid { get; set; }
    public uint PathIndex { get; set; }
    public bool PathNew { get; set; }

    /// <summary>
    /// The movement interpolator: the step progress (−1 at rest) and its two other floats.
    /// </summary>
    public float Progress { get; set; } = -1;
    public float InterpolatorA { get; set; }
    public float InterpolatorB { get; set; }

    /// <summary>
    /// +0x88: 0 idle, 1 wants to roam, 2 walking, 4 linked by a hunter, 5 dying, 6 just spawned, 7 dead, 8 disappearing,
    /// 9 destroyed.
    /// </summary>
    public int State { get; set; }

    public int Counter { get; set; }
    public EntityId Hunter { get; set; } = EntityId.None;
    public uint StackIndex { get; set; }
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

/// <summary>
/// A sea route between two harbours (<c>navy ShipRoute</c>, map-format.md §6.2): the harbour ids, the water street and the
/// path. Its cell is the path's first cell.
/// </summary>
public sealed class ShipRoute : MapEntity
{
    public override EntityKind Kind => EntityKind.ShipRoute;
    public EntityId HarbourA { get; set; } = EntityId.None;
    public EntityId HarbourB { get; set; } = EntityId.None;
    public EntityId Street { get; set; } = EntityId.None;
    public List<MapPos> Path { get; } = new();

    /// <summary>
    /// Both ends have a harbour: the route is drawn with a buoy at each end.
    /// </summary>
    public bool Linked => HarbourA.IsValid && HarbourB.IsValid;

    public override EntityAdded Added(AddReason reason) =>
        new ShipRouteAdded(Id, Type, Owner, Cell, FinePos, reason, Path.ToArray(), Linked);
}

/// <summary>
/// A sea route appeared: with its path and whether both ends have a harbour, which its drawing needs.
/// </summary>
public sealed record ShipRouteAdded(EntityId Id, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, AddReason Reason,
    IReadOnlyList<MapPos> Path, bool Linked) : EntityAdded(Id, EntityKind.ShipRoute, Type, Owner, Cell, FinePos, Reason);

/// <summary>
/// One exit of a harbour: its cell, the route leaving there and the docking positions.
/// </summary>
public sealed record HarbourExit(MapPos Cell, EntityId Route, IReadOnlyList<(MapPos Cell, EntityId Ship)> Docks);

/// <summary>
/// A harbour (<c>navy harbor</c>, map-format.md §6.2): its facing type, owner, cell, exits and flag.
/// </summary>
public sealed class Harbour : MapEntity
{
    public override EntityKind Kind => EntityKind.Harbour;
    public List<HarbourExit> Exits { get; } = new();
    public EntityId Flag { get; set; } = EntityId.None;
}
