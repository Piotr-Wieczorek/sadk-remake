namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation (and the queries) may read of the map (docs/remake/sim-boundary.md §6.1; map-resources.md §2.3):
/// the grids as the simulation holds them, read-only and valid between two advances of the tick driver. Cells are
/// <c>y·W + x</c>, vertices <c>y·(4W+1) + x</c>.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(ReadModel.GridPatch), typeof(MapChanged))]
public interface IMapView
{
    /// <summary>
    /// Cells across.
    /// </summary>
    int Width { get; }

    /// <summary>
    /// Cells down.
    /// </summary>
    int Height { get; }

    /// <summary>
    /// <c>4W + 1</c>.
    /// </summary>
    int VertexWidth { get; }

    /// <summary>
    /// <c>4H + 1</c>.
    /// </summary>
    int VertexHeight { get; }

    /// <summary>
    /// The simulation's water level, the map's <c>minHeight</c> (default −100): a cell is water when its sample vertex
    /// lies below it.
    /// </summary>
    int WaterLevel { get; }

    /// <summary>
    /// The height of every vertex.
    /// </summary>
    ReadOnlySpan<int> Heights { get; }

    /// <summary>
    /// The pattern id of every cell.
    /// </summary>
    ReadOnlySpan<int> Patterns { get; }

    /// <summary>
    /// The grid-state bits of every cell (<see cref="GridBits"/>).
    /// </summary>
    ReadOnlySpan<uint> GridStates { get; }

    /// <summary>
    /// The territory owner of every cell, −1 for none.
    /// </summary>
    ReadOnlySpan<int> Territory { get; }

    bool InMap(MapPos c);

    int HeightAt(FinePos v);

    /// <summary>
    /// A cell's ground resource: <c>{amount, type}</c>, empty <c>{0, −1}</c>; amount 1..7 or 1000 for unlimited.
    /// </summary>
    CellResource ResourceAt(MapPos c);

    /// <summary>
    /// Whether a player (slot 0..7) has explored a cell.
    /// </summary>
    bool IsExplored(MapPos c, int player);

    /// <summary>
    /// The continent id of a cell, −1 for none.
    /// </summary>
    int ContinentAt(MapPos c);

    /// <summary>
    /// A player's construction flags of a cell (<see cref="ConstructionBits"/>).
    /// </summary>
    uint ConstructionFlagsAt(MapPos c, int player);

    /// <summary>
    /// The entity a cell holds in one of its object layers, or <see cref="EntityId.None"/>.
    /// </summary>
    EntityId ObjectAt(MapPos c, CellLayer layer);

    /// <summary>
    /// A grid of the map by its name, row by row (cells, or vertices for a grid of the height grid): one of the map's own
    /// (<see cref="MapLayer.Heights"/>, <see cref="MapLayer.GridStates"/>, <see cref="MapLayer.Exploration"/>, …) or a layer a mod
    /// declares (<see cref="IGridLayerType"/>), <paramref name="player"/>'s plane of a per-player grid. On the live map the
    /// world's values (<see cref="GridLayerStore.Read{T}"/>), on the main thread the grid mirror's copy. Empty for a name no grid
    /// has and for a player outside a per-player grid's planes; an exception when the grid's values are not of
    /// <typeparamref name="T"/>'s size. Empty by default.
    /// </summary>
    [ModApi(Since = "0.4")]
    ReadOnlySpan<T> Layer<T>(MapLayer layer, int player = -1) where T : unmanaged => ReadOnlySpan<T>.Empty;

    /// <summary>
    /// The entity a cell holds in the object layer of an entity kind (<see cref="MapLayer.ObjectsOf"/>): the map's own for its
    /// kinds (<see cref="ObjectAt(MapPos, CellLayer)"/>), a mod's declared layer for its kind; <see cref="EntityId.None"/> for a
    /// kind without one. A cell outside the map is refused as by the read of a <see cref="CellLayer"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    EntityId ObjectAt(MapPos c, EntityKind kind)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) return ObjectAt(c, own);
        if (!InMap(c)) throw new ArgumentOutOfRangeException(nameof(c), c, $"outside the {Width} × {Height} map");
        var objects = Layer<EntityId>(MapLayer.ObjectsOf(kind));
        int i = c.Y * Width + c.X;
        return i < objects.Length ? objects[i] : EntityId.None;
    }
}

/// <summary>
/// A cell's ground resource (map-resources.md §2.3): an amount 1..7, 1000 for unlimited, and a good id; empty is
/// <c>{0, −1}</c>.
/// </summary>
[ModApi]
public readonly record struct CellResource(int Amount, int Type)
{
    public static CellResource None => new(0, -1);
}

/// <summary>
/// The object layers of a cell (<c>ObjectLayers</c> S 00672d10, map-resources.md §2.3): one entity id per cell each; not
/// saved, rebuilt by every object's post-load.
/// </summary>
[ModApi]
public enum CellLayer
{
    /// <summary>
    /// A flag.
    /// </summary>
    Flag = 0,

    /// <summary>
    /// A building, on its anchor cell only.
    /// </summary>
    Building = 1,

    /// <summary>
    /// A street.
    /// </summary>
    Street = 2,

    /// <summary>
    /// A deposit.
    /// </summary>
    Deposit = 3,

    /// <summary>
    /// A geologist's dig reservation.
    /// </summary>
    DigReservation = 4,
}

/// <summary>
/// The grid-state bits of a cell (map-resources.md §2.3, map-format.md §5.4). Maps store them; nothing recomputes them at
/// load.
/// </summary>
[ModApi]
public static class GridBits
{
    /// <summary>
    /// 0x1: blocked (pattern, blocking deposit, a building's anchor).
    /// </summary>
    public static uint Blocked => 0x1;

    /// <summary>
    /// 0x2: a street.
    /// </summary>
    public static uint Street => 0x2;

    /// <summary>
    /// 0x4: water (the sample vertex below the water level).
    /// </summary>
    public static uint Water => 0x4;

    /// <summary>
    /// 0x8: a land cell next to water.
    /// </summary>
    public static uint Shore => 0x8;

    /// <summary>
    /// 0x10: mining ground.
    /// </summary>
    public static uint Mining => 0x10;

    /// <summary>
    /// 0x20: a territory border.
    /// </summary>
    public static uint Border => 0x20;

    /// <summary>
    /// 0x40: a cliff.
    /// </summary>
    public static uint Cliff => 0x40;

    /// <summary>
    /// 0x80: a deposit.
    /// </summary>
    public static uint Deposit => 0x80;

    /// <summary>
    /// 0x100: part of a building's footprint.
    /// </summary>
    public static uint Building => 0x100;

    /// <summary>
    /// 0x200: buildable ground.
    /// </summary>
    public static uint Buildable => 0x200;

    /// <summary>
    /// 0x400: a logic object (spawn point, chest, blocking doodad).
    /// </summary>
    public static uint LogicObject => 0x400;

    /// <summary>
    /// 0x800: a dock.
    /// </summary>
    public static uint Dock => 0x800;

    /// <summary>
    /// 0x2000: a harbour.
    /// </summary>
    public static uint Harbour => 0x2000;

    /// <summary>
    /// 0x4000: a harbour exit.
    /// </summary>
    public static uint HarbourExit => 0x4000;

    /// <summary>
    /// 0x8000: a ship route.
    /// </summary>
    public static uint ShipRoute => 0x8000;

    /// <summary>
    /// 0x10000: a ship tile.
    /// </summary>
    public static uint ShipTile => 0x10000;

    /// <summary>
    /// 0x20000: ship-building ground.
    /// </summary>
    public static uint ShipGround => 0x20000;
}

/// <summary>
/// A player's construction flags of a cell (map-resources.md §2.3, §3.5): the low five bits hold 7, 3, 1, 8, 16 or 0.
/// </summary>
[ModApi]
public static class ConstructionBits
{
    public static uint Small => 0x1;
    public static uint Medium => 0x2;
    public static uint Large => 0x4;
    public static uint Mine => 0x8;
    public static uint Ship => 0x10;
    public static uint Flag => 0x20;
    public static uint Military => 0x40;
}

/// <summary>
/// A system that holds entities: the world's lookups ask each in tick order (<see cref="IWorldView.TryGet{TView}"/>,
/// <see cref="IWorldView.Query"/>).
/// </summary>
[Capability]
public interface IEntityProvider
{
    /// <summary>
    /// The entity with this id, if this system holds one.
    /// </summary>
    bool TryGetEntity(EntityId id, out object entity);

    /// <summary>
    /// Adds the ids of this system's entities of a kind whose cell lies in the rectangle.
    /// </summary>
    void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into);
}

/// <summary>
/// What every entity view offers: its identity, kind, type, owner and place.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(EntityAdded), typeof(EntityRemoved), typeof(MotionSample))]
[ReadModel.Asked]
public interface IEntityView
{
    EntityId Id { get; }
    EntityKind Kind { get; }
    Registry.RegistryEntry? Type { get; }

    /// <summary>
    /// A player index, −1 for none.
    /// </summary>
    int Owner { get; }

    MapPos Cell { get; }
    FinePos FinePos { get; }
}
