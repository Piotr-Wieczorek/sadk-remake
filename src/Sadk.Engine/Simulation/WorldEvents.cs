using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A world's build began (docs/remake/sim-boundary.md §5.1, world group; the original's callback slot +0x00 with argument 0,
/// raised by <c>Game_LoadWorldFromDescriptor</c> S 005ac770 after it opened the map-update batch). Everything up to
/// <see cref="WorldBuildEnd"/> describes the world as built; the presentation builds its mirror from it.
/// </summary>
/// <param name="Map">the map's name (its <c>MapInfo</c> name), null for a world without a map</param>
/// <param name="Width">cells across, 0 without a map</param>
/// <param name="Height">cells down, 0 without a map</param>
[ModApi]
public sealed record WorldBuildBegin(string? Map, int Width, int Height) : SimEvent;

/// <summary>
/// The world's build ended (the original's callback slot +0x00 with argument 1, raised after
/// <c>MapModifier_InitAfterMapLoad</c> and before the map-update batch closes, S 005ac770). The batch's close (doodads
/// removed under the start buildings, the construction flags) and the map script's <c>onStarted</c> and <c>onLoaded</c>
/// follow it, still before tick 0 and in the same published record.
/// </summary>
[ModApi]
public sealed record WorldBuildEnd : SimEvent;

/// <summary>
/// The kind of an entity (sim-boundary.md §5.1): an open name, so a mod's entities have kinds of their own. The engine's
/// kinds are the original's object classes that have add and remove events (logic-core.md §3.7).
/// </summary>
[ModApi]
public readonly record struct EntityKind(string Name)
{
    public static EntityKind Building => new("building");
    public static EntityKind Flag => new("flag");
    public static EntityKind Settler => new("settler");
    public static EntityKind Street => new("street");
    public static EntityKind Deposit => new("deposit");
    public static EntityKind Animal => new("animal");
    public static EntityKind Package => new("package");
    public static EntityKind Remains => new("remains");
    public static EntityKind Doodad => new("doodad");
    public static EntityKind Ship => new("ship");
    public static EntityKind Harbour => new("harbour");
    public static EntityKind ShipRoute => new("shipRoute");
    public static EntityKind Projectile => new("projectile");
    public static EntityKind Fight => new("fight");
    public static EntityKind Sacrifice => new("sacrifice");
    public static EntityKind Chest => new("chest");
    public static EntityKind SpawnPoint => new("spawnPoint");

    public override string ToString() => Name;
}

/// <summary>
/// Why an entity appeared.
/// </summary>
[ModApi]
public enum AddReason : byte
{
    /// <summary>
    /// Made in play (a placement, a command, a script).
    /// </summary>
    Placed = 0,

    /// <summary>
    /// It was in the loaded map or save: the "added" events the original fires again after a load (<c>PostLoad</c>).
    /// </summary>
    Loaded = 1,

    /// <summary>
    /// The same entity with a new type (an upgrade's completion).
    /// </summary>
    TypeChanged = 2,

    /// <summary>
    /// It changed owner.
    /// </summary>
    Transferred = 3,

    /// <summary>
    /// Made by a spawn point or another entity.
    /// </summary>
    Spawned = 4,

    /// <summary>
    /// The same entity put back after a <see cref="RemoveReason.Detached"/> (the map editor's undo): nothing new was made. The
    /// presentation draws it as a placed one; a mod's state of it is still there.
    /// </summary>
    [ModApi(Since = "0.3")]
    Reattached = 5,

    /// <summary>
    /// The same entity announced again after a <see cref="RemoveReason.Reannounced"/>, for a look that changed (the map
    /// editor's player colour or tribe): nothing changed in the simulation.
    /// </summary>
    [ModApi(Since = "0.3")]
    Reannounced = 6,
}

/// <summary>
/// Why an entity went away.
/// </summary>
[ModApi]
public enum RemoveReason : byte
{
    /// <summary>
    /// Taken away (demolished, harvested, picked up).
    /// </summary>
    Removed = 0,

    /// <summary>
    /// Destroyed by force (a fight, a catapult, fire).
    /// </summary>
    Destroyed = 1,

    /// <summary>
    /// It gives way to the same entity with a new type.
    /// </summary>
    TypeChanged = 2,

    /// <summary>
    /// It changes owner.
    /// </summary>
    Transferred = 3,

    /// <summary>
    /// Something was built over it (a doodad under a building, street or flag, map-resources.md §3.11).
    /// </summary>
    Obstructed = 4,

    /// <summary>
    /// Its lifetime ran out.
    /// </summary>
    Expired = 5,

    /// <summary>
    /// It went into a building and is kept there as a value (a settler in state 2, settlers-jobs.md §3.3): the building is
    /// <see cref="EntityRemoved.Into"/>, none when no building took it.
    /// </summary>
    Entered = 6,

    /// <summary>
    /// It died (a settler whose death animation ended, state 6, settlers-jobs.md §3.2).
    /// </summary>
    Died = 7,

    /// <summary>
    /// Taken off the map with its state kept, to come back as <see cref="AddReason.Reattached"/> (the map editor's undo and
    /// redo): the presentation drops it as a removed one; a mod keeps its state of it.
    /// </summary>
    [ModApi(Since = "0.3")]
    Detached = 8,

    /// <summary>
    /// Announced away only to be announced again at once (<see cref="AddReason.Reannounced"/>), for a look that changed: the
    /// presentation drops and redraws it; nothing went away in the simulation.
    /// </summary>
    [ModApi(Since = "0.3")]
    Reannounced = 9,
}

/// <summary>
/// An entity appeared (sim-boundary.md §5.1): its identity, kind and type (the registry entry, null for a kind without
/// types), owner (a player index, −1 for none), its cell and the vertex it is drawn at, and why. Open for a kind that
/// needs more at emission (a sea route's path); consumers that know only this record still get the common part.
/// </summary>
[ModApi]
public record EntityAdded(EntityId Id, EntityKind Kind, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, AddReason Reason) : SimEvent
{
    /// <summary>
    /// The direction the map gives the entity, in degrees (0 to 359, clockwise seen from above; 0 towards the higher rows), null for
    /// one without a direction of its own: the presentation turns it then, as the original does.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int? Direction { get; init; }
}

/// <summary>
/// An entity went away (sim-boundary.md §5.1), with what its consumer needs at emission, since the entity is gone when
/// the event is consumed: kind, type, owner, cell, vertex, the reason and whether it leaves remains.
/// </summary>
[ModApi]
public record EntityRemoved(EntityId Id, EntityKind Kind, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, RemoveReason Reason,
    bool LeavesRemains = false) : SimEvent
{
    /// <summary>
    /// The entity it went into (<see cref="RemoveReason.Entered"/>: the building a settler entered); none otherwise.
    /// </summary>
    public EntityId Into { get; init; } = EntityId.None;

    /// <summary>
    /// The profession a settler was drawn as when it went (<see cref="SettlerLookChanged"/>, <c>Settler.Look</c>); null for
    /// one drawn as itself and for other entities.
    /// </summary>
    public RegistryEntry? Look { get; init; }
}

/// <summary>
/// A layer of the map that the presentation mirrors (sim-boundary.md §5.1): an open name, so a mod's layers have names of
/// their own.
/// </summary>
[ModApi]
public readonly record struct MapLayer(string Name)
{
    /// <summary>
    /// Vertex heights (the original's <c>ElevationRectChanged</c>); the rectangle is in vertices.
    /// </summary>
    public static MapLayer Heights => new("heights");

    /// <summary>
    /// Cell patterns and the grid bits derived from them (<c>CellRectChanged</c>).
    /// </summary>
    public static MapLayer Patterns => new("patterns");

    /// <summary>
    /// Territory owners and border bits (<c>TerritoryChanged</c>, which in the original has no rectangle).
    /// </summary>
    public static MapLayer Territory => new("territory");

    /// <summary>
    /// A player's explored cells (<c>PlayerRectChanged</c>).
    /// </summary>
    public static MapLayer Exploration => new("exploration");

    /// <summary>
    /// A player's construction flags (the build overlay; the original recomputes the grid in batches and draws the
    /// overlay from it every frame).
    /// </summary>
    public static MapLayer ConstructionFlags => new("constructionFlags");

    /// <summary>
    /// Ground resources (amount and type per cell).
    /// </summary>
    public static MapLayer GroundResources => new("groundResources");

    /// <summary>
    /// The cells' grid-state bits (<c>GridBits</c>): announced by no <see cref="MapChanged"/> of their own (the original's
    /// writers change single bits without a notice); the map tracks the changed cells for the read model's grid patches
    /// (sim-boundary.md §4.4).
    /// </summary>
    public static MapLayer GridStates => new("gridStates");

    static readonly MapLayer[] objectLayers = [new("objects.flag"), new("objects.building"), new("objects.street"), new("objects.deposit"), new("objects.digReservation")];

    /// <summary>
    /// One of the five object layers (<see cref="CellLayer"/>): announced by no <see cref="MapChanged"/>; the map tracks the
    /// changed cells for the read model's grid patches (sim-boundary.md §4.4).
    /// </summary>
    public static MapLayer Objects(CellLayer layer) => objectLayers[(int)layer];

    /// <summary>
    /// The prefix of an object layer's name: <c>objects.</c> and the entity kind's name (<see cref="ObjectsOf"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public const string ObjectsPrefix = "objects.";

    /// <summary>
    /// The object layer of an entity kind (<c>objects.&lt;kind&gt;</c>, one entity id per cell): for the map's own kinds (flag,
    /// building, street, deposit) the layer of <see cref="Objects(CellLayer)"/>, for a mod's kind the grid layer the mod declares
    /// under that name with values of <see cref="EntityId"/> (<see cref="IGridLayerType"/>, <c>objects.wagons.wagon</c> for the
    /// kind <c>wagons.wagon</c>). Read with <see cref="IMapView.ObjectAt(MapPos, EntityKind)"/>. A new name for another kind (a
    /// string each call): fetch it once where it is asked often.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static MapLayer ObjectsOf(EntityKind kind) => CellLayerOf(kind) is { } layer ? objectLayers[(int)layer] : new(ObjectsPrefix + kind.Name);

    /// <summary>
    /// The map's own object layer of an entity kind (flag, building, street, deposit), null for any other kind (a geologist's
    /// dig reservation has a layer but no kind).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static CellLayer? CellLayerOf(EntityKind kind) => OwnLayerOf(kind) is var l and >= 0 ? (CellLayer)l : null;

    /// <summary>
    /// <see cref="CellLayerOf"/> as the layer's number, −1 for none: the kinds' own names (<see cref="EntityKind.Flag"/>, …, the
    /// interned literals) by reference first, so a reader that asks by a base kind in a hot path pays a few compares, then by
    /// value.
    /// </summary>
    static int OwnLayerOf(EntityKind kind)
    {
        string? name = kind.Name;
        if (ReferenceEquals(name, "flag")) return (int)CellLayer.Flag;
        if (ReferenceEquals(name, "building")) return (int)CellLayer.Building;
        if (ReferenceEquals(name, "street")) return (int)CellLayer.Street;
        if (ReferenceEquals(name, "deposit")) return (int)CellLayer.Deposit;
        return name switch
        {
            "flag" => (int)CellLayer.Flag,
            "building" => (int)CellLayer.Building,
            "street" => (int)CellLayer.Street,
            "deposit" => (int)CellLayer.Deposit,
            _ => -1,
        };
    }

    /// <summary>
    /// The continent partition was computed anew (<c>NMap::Continents::Rebuild</c> S 00679430; announced over the whole map, a
    /// remake addition: the original notifies nobody).
    /// </summary>
    public static MapLayer Continents => new("continents");

    /// <summary>
    /// The whole map is new (the original's <c>MapInitialized</c>, raised by the map's <c>Init</c> and <c>Load</c>): every
    /// layer is to be read again.
    /// </summary>
    public static MapLayer Reinitialised => new("reinitialised");

    public override string ToString() => Name;
}

/// <summary>
/// A map layer changed inside a rectangle (sim-boundary.md §5.1): cells, or vertices for <see cref="MapLayer.Heights"/>;
/// <c>Player</c> is the player whose layer it is (exploration, construction flags), −1 for a layer of the map or for every
/// player's (the simulation has no local player; the original announces the whole map's exploration for its local one).
/// </summary>
[ModApi]
public sealed record MapChanged(MapLayer Layer, GridRect Rect, int Player = -1) : SimEvent;

/// <summary>
/// A player joined the world (<c>PlayerTable::CreatePlayer</c> S 005be100, which notifies its observers): slot index, name
/// (a text key when <c>NameIsKey</c>: the original's localised computer names), kind as the setup gave it (the local and
/// the remote human differ per machine), tribe, colour index and team (−1 none).
/// </summary>
[ModApi]
public sealed record PlayerAdded(int Index, string Name, bool NameIsKey, SlotKind Kind, RegistryEntry? Tribe, int Colour, int Team) : SimEvent;

/// <summary>
/// A player's name changed (a computer gets its localised name after its creation; <c>NameIsKey</c>: a text key).
/// </summary>
[ModApi]
public sealed record PlayerRenamed(int Index, string Name, bool NameIsKey) : SimEvent;

/// <summary>
/// A player left the world.
/// </summary>
[ModApi]
public sealed record PlayerRemoved(int Index) : SimEvent;
