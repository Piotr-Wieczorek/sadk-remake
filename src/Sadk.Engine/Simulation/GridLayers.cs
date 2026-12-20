using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What a declared grid layer's values lie on (<see cref="IGridLayerType.Extent"/>): one per cell of the map
/// (<c>W × H</c>) or one per vertex of its height grid (<c>(4W + 1) × (4H + 1)</c>).
/// <para>[decision: closed — the map's two grids]</para>
/// </summary>
[ModApi(Since = "0.4")]
public enum GridExtent
{
    /// <summary>
    /// One value per cell, <c>y·W + x</c>.
    /// </summary>
    Cells = 0,

    /// <summary>
    /// One value per vertex, <c>y·(4W + 1) + x</c>.
    /// </summary>
    Vertices = 1,
}

/// <summary>
/// The type of a declared grid layer (docs/remake/mod-api.md M7, api-15): a mod's per-cell (or per-vertex) state of the map,
/// one value of <see cref="ElementType"/> per cell, for the map or per player slot. Declared by name as a piece of
/// <see cref="GridLayerTypes.Registry"/> (<c>[SlotImplementation("alchemy.heat")]</c>, usually over
/// <see cref="GridLayerType{T}"/>); the world keeps its values (<see cref="World.GridLayers"/>, <see cref="GridLayer{T}"/>),
/// sized to the map, saves them, writes them into the state hash and the lockstep's check, sends their changes as grid patches
/// in the tick records and mirrors them on the main thread like the map's own grids (<see cref="GridMirror"/>), where they are
/// read by name (<see cref="IMapView.Layer{T}"/>). A remake addition without a counterpart in the original.
/// <para>
/// One object serves every match of the mod set, so the type keeps no state of a match: the values are the world's.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation("alchemy.heat")]           // an int per cell of the map
/// public sealed class Heat : GridLayerType<int>;
///
/// [SlotImplementation("alchemy.scent")]          // a byte per cell and player
/// public sealed class Scent : GridLayerType<byte> { public override bool PerPlayer => true; }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(GridLayerTypes.Registry, Pieces = true)]
public interface IGridLayerType
{
    /// <summary>
    /// The type of one value: an unmanaged type (no reference inside), saved and hashed as its bytes.
    /// </summary>
    Type ElementType { get; }

    /// <summary>
    /// Whether the layer has a plane per player slot (<see cref="MatchSetup.SlotCount"/>) instead of one for the map.
    /// </summary>
    bool PerPlayer => false;

    /// <summary>
    /// What the values lie on: the cells (the default) or the vertices of the height grid.
    /// </summary>
    GridExtent Extent => GridExtent.Cells;
}

/// <summary>
/// The usual base of a grid layer type (<see cref="IGridLayerType"/>): one <typeparamref name="T"/> per cell, for the map unless
/// <see cref="PerPlayer"/>.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class GridLayerType<T> : IGridLayerType where T : unmanaged
{
    public Type ElementType => typeof(T);

    public virtual bool PerPlayer => false;

    public virtual GridExtent Extent => GridExtent.Cells;
}

/// <summary>
/// The declared grid layers of a mod set (<see cref="IGridLayerType"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class GridLayerTypes
{
    /// <summary>
    /// The registry of the grid layer types in <see cref="SimulationCatalog.Named"/> (a match's: <see cref="World.Named"/>).
    /// </summary>
    public const string Registry = "map.gridLayer";

    /// <summary>
    /// The check of a catalog's grid layer types (<see cref="SimulationCatalog.Build"/>): each an <see cref="IGridLayerType"/>
    /// whose element type is unmanaged, no name of a grid the catalog publishes otherwise (<see cref="PublishedGridAttribute"/>:
    /// the map's own) or of <see cref="MapLayer.Reinitialised"/>, and an entity kind's object layer (a name that begins with
    /// <see cref="MapLayer.ObjectsPrefix"/>) of <see cref="EntityId"/>. Each problem is an error of the type's owner.
    /// </summary>
    internal static void Check(NamedImplementations named, IEnumerable<Type> published, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is not { } types) return;
        var taken = new HashSet<string>(StringComparer.Ordinal) { MapLayer.Reinitialised.Name };
        foreach (var t in published)
            if (Activator.CreateInstance(t, nonPublic: true) is PublishedGrid g) taken.Add(g.Layer.Name);
        foreach (var (name, entry) in types.Entries)
        {
            if (entry.Instance is not IGridLayerType type)
                diagnostics.Error(entry.Owner, $"{entry.Type.FullName}: the grid layer {name} is no IGridLayerType");
            else if (GridLayer.ElementSize(type.ElementType) is null)
                diagnostics.Error(entry.Owner, $"{entry.Type.FullName}: the grid layer {name} holds {type.ElementType?.FullName ?? "null"}, which is no unmanaged type");
            else if (taken.Contains(name))
                diagnostics.Error(entry.Owner, $"{entry.Type.FullName}: the grid layer {name} takes the name of a grid of the map");
            else if (name.StartsWith(MapLayer.ObjectsPrefix, StringComparison.Ordinal) && type.ElementType != typeof(EntityId))
                diagnostics.Error(entry.Owner, $"{entry.Type.FullName}: the grid layer {name} is an entity kind's object layer by its name and holds {type.ElementType.Name}, not EntityId");
        }
    }
}

/// <summary>
/// One declared grid layer of a world (<see cref="GridLayerStore"/>): its name, type, size and planes, as bytes. A plane is
/// held once something wrote it (a write, a load); one not held reads as zeros and is neither saved nor hashed beyond its mark,
/// so a layer costs memory only for the planes in use (a per-player layer only for the players it is written for). The typed
/// handle is <see cref="GridLayer{T}"/>.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class GridLayer
{
    private protected readonly GridLayerStore store;
    private protected readonly DirtyTiles?[] dirty;
    private protected int width, height;

    private protected GridLayer(GridLayerStore store, string name, IGridLayerType type, int elementBytes)
    {
        this.store = store;
        Layer = new MapLayer(name);
        Type = type;
        ElementBytes = elementBytes;
        PerPlayer = type.PerPlayer;
        Extent = type.Extent;
        dirty = new DirtyTiles?[PlaneCount];
    }

    /// <summary>
    /// The size of one value of <paramref name="type"/> when it is unmanaged; null otherwise.
    /// </summary>
    internal static int? ElementSize(Type? type)
    {
        if (type is null || !type.IsValueType || type.ContainsGenericParameters) return null;
        try
        {
            var layer = typeof(GridLayer<>).MakeGenericType(type);
            int size = (int)layer.GetMethod(nameof(GridLayer<int>.SizeOfElement), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null)!;
            return size > 0 ? size : null;
        }
        catch (ArgumentException)
        {
            return null;   // not unmanaged: the constraint refuses it
        }
    }

    internal static GridLayer Make(GridLayerStore store, string name, IGridLayerType type)
    {
        var layer = typeof(GridLayer<>).MakeGenericType(type.ElementType);
        return (GridLayer)Activator.CreateInstance(layer, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new object[] { store, name, type }, null)!;
    }

    /// <summary>
    /// The layer's name, as its type is registered and its patches carry it.
    /// </summary>
    public MapLayer Layer { get; }

    /// <summary>
    /// The type that declares it.
    /// </summary>
    public IGridLayerType Type { get; }

    /// <summary>
    /// The size of one value in bytes.
    /// </summary>
    public int ElementBytes { get; }

    /// <summary>
    /// Whether it has a plane per player slot.
    /// </summary>
    public bool PerPlayer { get; }

    /// <summary>
    /// Whether its values lie on the cells or the vertices.
    /// </summary>
    public GridExtent Extent { get; }

    /// <summary>
    /// The number of its planes: <see cref="MatchSetup.SlotCount"/> for a per-player layer, else 1.
    /// </summary>
    public int PlaneCount => PerPlayer ? MatchSetup.SlotCount : 1;

    /// <summary>
    /// Values across (cells, or vertices): the map's, 0 while the world has no map.
    /// </summary>
    public int Width
    {
        get
        {
            store.EnsureSized();
            return width;
        }
    }

    /// <summary>
    /// Values down.
    /// </summary>
    public int Height
    {
        get
        {
            store.EnsureSized();
            return height;
        }
    }

    internal void Size(int width, int height)
    {
        this.width = width;
        this.height = height;
    }

    /// <summary>
    /// The plane of <paramref name="player"/>: 0 for a layer of the map (whatever is given), the player for a per-player one.
    /// </summary>
    private protected int PlaneOf(int player)
    {
        if (!PerPlayer) return 0;
        if ((uint)player >= (uint)PlaneCount)
            throw new ArgumentOutOfRangeException(nameof(player), player, $"the grid layer {Layer} has planes for the players 0..{PlaneCount - 1}");
        return player;
    }

    /// <summary>
    /// Whether the plane of <paramref name="player"/> is held (was written or loaded).
    /// </summary>
    public abstract bool Holds(int player = -1);

    /// <summary>
    /// The plane of <paramref name="player"/> as bytes, row by row; zeros for one not held.
    /// </summary>
    public abstract ReadOnlySpan<byte> Bytes(int player = -1);

    /// <summary>
    /// The plane of <paramref name="player"/> as bytes to write, made (all zero) when it is not held; the caller marks what it
    /// changes. For the load.
    /// </summary>
    internal abstract Span<byte> MakeBytes(int player);

    // the dirty tracking of a plane, made with it
    private protected DirtyTiles Dirty(int plane)
    {
        if (dirty[plane] is { } d) return d;
        d = new DirtyTiles();
        d.Resize(width, height);
        return dirty[plane] = d;
    }

    /// <summary>
    /// The rectangles of every plane changed since the last call (<see cref="PublishedGrid.TakeChanges"/>), each with its
    /// player for a per-player layer; on the thread that holds the world. No state of the game.
    /// </summary>
    internal void TakeChanges(List<GridChange> into)
    {
        for (int p = 0; p < dirty.Length; p++) dirty[p]?.Take(into, PerPlayer ? p : -1);
    }

    public override string ToString() => $"{Layer} ({Type.ElementType.Name}{(PerPlayer ? " per player" : "")}, {Width} × {Height})";
}

/// <summary>
/// A declared grid layer's values (<see cref="GridLayer"/>), as its writers and readers in the simulation hold them: fetched
/// once (<see cref="GridLayerStore.Layer{T}(string)"/>, in a system's <see cref="SimSystem.Start"/> or at first use) and kept for
/// the match. A write goes through <see cref="Set(int, int, T, int)"/>, <see cref="Fill"/> or <see cref="Write"/>, which mark
/// the changed cells for the grid patches; a read of a plane not held gives zeros. Simulation state: on the thread that holds
/// the world; the main thread reads the grid mirror's copy (<see cref="IMapView.Layer{T}"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class GridLayer<T> : GridLayer where T : unmanaged
{
    readonly T[]?[] planes;
    T[]? zeros;

    internal GridLayer(GridLayerStore store, string name, IGridLayerType type) : base(store, name, type, Unsafe.SizeOf<T>()) =>
        planes = new T[]?[PlaneCount];

    // the size of a value, -1 for a type with a reference inside (the runtime does not hold a type argument to the unmanaged
    // constraint, so the reflection that makes a layer asks)
    internal static int SizeOfElement() => RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? -1 : Unsafe.SizeOf<T>();

    int Index(int x, int y)
    {
        store.EnsureSized();
        if ((uint)x >= (uint)width || (uint)y >= (uint)height) return OutsideGrid(x, y);
        return y * width + x;
    }

    int OutsideGrid(int x, int y) => throw new ArgumentOutOfRangeException(nameof(x), (x, y), $"outside the {width} × {height} grid layer {Layer}");

    ReadOnlySpan<T> Zeros
    {
        get
        {
            store.EnsureSized();
            int n = width * height;
            if (zeros is null || zeros.Length != n) zeros = new T[n];
            return zeros;
        }
    }

    T[] PlaneToWrite(int plane)
    {
        if (planes[plane] is { } held) return held;
        store.EnsureSized();
        if (width <= 0 || height <= 0) throw new InvalidOperationException($"the grid layer {Layer} is sized to the map, which the world does not have yet");
        Dirty(plane);
        return planes[plane] = new T[checked(width * height)];
    }

    public override bool Holds(int player = -1) => planes[PlaneOf(player)] is not null;

    /// <summary>
    /// The values of <paramref name="player"/>'s plane (any for a layer of the map), row by row; zeros for a plane not held.
    /// </summary>
    public ReadOnlySpan<T> Values(int player = -1) => planes[PlaneOf(player)] is { } plane ? plane : Zeros;

    /// <summary>
    /// The value at (<paramref name="x"/>, <paramref name="y"/>) of <paramref name="player"/>'s plane.
    /// </summary>
    public T At(int x, int y, int player = -1)
    {
        int i = Index(x, y);
        return planes[PlaneOf(player)] is { } plane ? plane[i] : default;
    }

    /// <summary>
    /// The value at a cell (a layer of <see cref="GridExtent.Cells"/>).
    /// </summary>
    public T At(MapPos c, int player = -1) => At(c.X, c.Y, player);

    /// <summary>
    /// The value at a cell of the layer of the map.
    /// </summary>
    public T this[MapPos c] => At(c.X, c.Y);

    /// <summary>
    /// Writes the value at (<paramref name="x"/>, <paramref name="y"/>) of <paramref name="player"/>'s plane, made when it is not
    /// held, and marks the cell for the grid patches.
    /// </summary>
    public void Set(int x, int y, T value, int player = -1)
    {
        int i = Index(x, y), p = PlaneOf(player);
        PlaneToWrite(p)[i] = value;
        dirty[p]!.Mark(x, y);
    }

    /// <summary>
    /// Writes the value at a cell.
    /// </summary>
    public void Set(MapPos c, T value, int player = -1) => Set(c.X, c.Y, value, player);

    /// <summary>
    /// Writes <paramref name="value"/> into every cell of <paramref name="rect"/> (cut to the layer) of <paramref name="player"/>'s
    /// plane and marks them.
    /// </summary>
    public void Fill(GridRect rect, T value, int player = -1)
    {
        store.EnsureSized();
        rect = rect.Clamp(width, height);
        if (rect.IsEmpty) return;
        int p = PlaneOf(player);
        var plane = PlaneToWrite(p);
        for (int y = rect.Y0; y <= rect.Y1; y++) plane.AsSpan(y * width + rect.X0, rect.Width).Fill(value);
        dirty[p]!.Mark(rect);
    }

    /// <summary>
    /// <paramref name="player"/>'s whole plane to write (row by row, made when it is not held), with <paramref name="changed"/>
    /// marked for the grid patches: the caller writes inside that rectangle only. For a bulk write that
    /// <see cref="Set(int, int, T, int)"/> would mark cell by cell.
    /// </summary>
    public Span<T> Write(GridRect changed, int player = -1)
    {
        int p = PlaneOf(player);
        var plane = PlaneToWrite(p);
        dirty[p]!.Mark(changed);
        return plane;
    }

    public override ReadOnlySpan<byte> Bytes(int player = -1) => MemoryMarshal.AsBytes(Values(player));

    internal override Span<byte> MakeBytes(int player) => MemoryMarshal.AsBytes(PlaneToWrite(PlaneOf(player)).AsSpan());
}

/// <summary>
/// The grid layers of a world (<see cref="World.GridLayers"/>; docs/remake/mod-api.md M7, api-15): one listing of the map's
/// grids by name, whose first entries are the original's (the map's own, each a <see cref="PublishedGrid"/> of the catalog:
/// heights, patterns, territory, grid states, ground resources, continents, exploration and construction flags per player,
/// the five object layers; their values stay the map system's, saved in the map part as the original's are), followed by the
/// layers the mod set declares (<see cref="IGridLayerType"/>, in name order), whose values the store keeps.
/// <para>
/// <b>Declared layers.</b> Each is sized to the map (its cells or vertices), a plane of it made when it is first written
/// (<see cref="GridLayer{T}"/>). The store saves the held planes in a section of its own (<see cref="SectionId"/>), writes every
/// declared layer into the state hash and into parts of the lockstep's check of its own (<see cref="CheckPart"/>, in pieces by
/// the map's area as the map's grids are), and hands the published grids to the tick driver (<see cref="Published"/>), so their
/// changes travel as grid patches and the main thread's grid mirror holds them as it holds the map's. While the match declares
/// no layer none of this exists: a match of the base game has the bytes, parts and patches it had without the store.
/// </para>
/// <para>
/// <b>In the map file.</b> A map of the remake's format keeps each declared layer's held planes in a map section of its own
/// (<see cref="MapSectionOf"/>, <c>world.grids.&lt;name&gt;</c>, owned by the mod that declares the layer; docs/remake/map-editor.md
/// §6): the map editor's save writes them (<see cref="World.ExportSections"/>), a world built from the map starts with them,
/// and the editor's Resize moves them with the map (<see cref="IMapMove.SourceCell"/>). A map of the Original format has no
/// sections: its layers start empty.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class GridLayerStore
{
    /// <summary>
    /// The id of the save's extension section that holds the declared layers' planes.
    /// </summary>
    public const string SectionId = "world.grids";

    /// <summary>
    /// The name of the declared layers' part of the state hashes and of the lockstep's check (<see cref="World.CheckParts"/>:
    /// <c>world.grids</c>, or <c>world.grids/0</c>, <c>world.grids/1</c>, .. in pieces).
    /// </summary>
    public const string CheckPart = "world.grids";

    /// <summary>
    /// The beginning of a declared layer's map section id (<see cref="MapSectionOf"/>).
    /// </summary>
    public const string MapSectionPrefix = "world.grids.";

    /// <summary>
    /// The version of a declared layer's map section: <c>Plane</c> elements with the player (−1 for a layer of the map), the size of
    /// a value, the width and height, and the plane's bytes row by row in base 64.
    /// </summary>
    public const int MapSectionVersion = 1;

    /// <summary>
    /// The id of the map section that keeps a declared layer in a map file (<c>world.grids.&lt;name&gt;</c>); null for a layer whose
    /// name is no section name (letters, digits, '.', '-', '_'), which a map file does not keep.
    /// </summary>
    public static string? MapSectionOf(MapLayer layer) =>
        layer.Name.Length > 0 && layer.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? MapSectionPrefix + layer.Name : null;

    // the lockstep's check hashes the layers in a piece per this many cells, as the map's grids (MapSystem)
    const int CellsPerPiece = 1 << 16;

    readonly World world;
    readonly GridLayer[] declared;
    readonly Dictionary<string, GridLayer> byName = new(StringComparer.Ordinal);
    PublishedGrid[]? published;
    Dictionary<string, PublishedGrid>? publishedByName;
    bool sized;

    internal GridLayerStore(World world)
    {
        this.world = world;
        var list = new List<GridLayer>();
        if (world.Named.Registry(GridLayerTypes.Registry) is { } types)
            foreach (string name in types.Names.Order(StringComparer.Ordinal))
                if (world.Named.TryGet<IGridLayerType>(GridLayerTypes.Registry, name, out var type) && GridLayer.ElementSize(type.ElementType) is not null)
                {
                    var layer = GridLayer.Make(this, name, type);
                    list.Add(layer);
                    byName[name] = layer;
                }
        declared = list.ToArray();
    }

    /// <summary>
    /// Whether the match declares a grid layer; without one the store does nothing.
    /// </summary>
    public bool Active => declared.Length > 0;

    /// <summary>
    /// The match's declared layers, in name order.
    /// </summary>
    public IReadOnlyList<GridLayer> Declared => declared;

    /// <summary>
    /// The declared layer of <paramref name="name"/> with values of <typeparamref name="T"/>; an exception when the match
    /// declares none of that name or its values are of another type.
    /// </summary>
    public GridLayer<T> Layer<T>(string name) where T : unmanaged
    {
        if (TryLayer<T>(name, out var layer)) return layer;
        throw byName.TryGetValue(name, out var other)
            ? new ArgumentException($"the grid layer {name} holds {other.Type.ElementType.Name}, not {typeof(T).Name}", nameof(name))
            : new KeyNotFoundException($"no grid layer {name} is declared in this match");
    }

    /// <summary>
    /// <see cref="Layer{T}(string)"/> by the layer's name.
    /// </summary>
    public GridLayer<T> Layer<T>(MapLayer layer) where T : unmanaged => Layer<T>(layer.Name);

    /// <summary>
    /// The declared layer of <paramref name="name"/> with values of <typeparamref name="T"/>, if the match has it.
    /// </summary>
    public bool TryLayer<T>(string name, out GridLayer<T> layer) where T : unmanaged
    {
        if (byName.TryGetValue(name, out var l) && l is GridLayer<T> typed)
        {
            layer = typed;
            return true;
        }
        layer = null!;
        return false;
    }

    // the declared object layers of the entity kinds asked for (MapLayer.ObjectsOf), by the kind's name; null for a kind without one
    readonly Dictionary<string, GridLayer<EntityId>?> kindObjects = new(StringComparer.Ordinal);

    /// <summary>
    /// The declared object layer of a mod's entity kind (<see cref="MapLayer.ObjectsOf"/>: <c>objects.&lt;kind&gt;</c>, values of
    /// <see cref="EntityId"/>), null when the match declares none; looked up once per kind. The map's own kinds' layers are the
    /// map's (<see cref="IMapView.ObjectAt(MapPos, CellLayer)"/>).
    /// </summary>
    public GridLayer<EntityId>? ObjectsOf(EntityKind kind)
    {
        if (!kindObjects.TryGetValue(kind.Name, out var layer))
            kindObjects[kind.Name] = layer = MapLayer.CellLayerOf(kind) is null && TryLayer<EntityId>(MapLayer.ObjectsPrefix + kind.Name, out var found) ? found : null;
        return layer;
    }

    /// <summary>
    /// The grids the tick driver sends as patches and the grid mirror copies: one of each <see cref="PublishedGridAttribute"/>
    /// class of the catalog (<see cref="SimulationCatalog.Grids"/>, the map's own first), then one per declared layer. Made once
    /// per world.
    /// </summary>
    public IReadOnlyList<PublishedGrid> Published
    {
        get
        {
            if (published is not null) return published;
            var list = world.Catalog.Grids.Select(t => (PublishedGrid)Activator.CreateInstance(t, nonPublic: true)!).ToList();
            foreach (var layer in declared) list.Add(new DeclaredGrid(layer));
            var names = new Dictionary<string, PublishedGrid>(StringComparer.Ordinal);
            foreach (var g in list) names[g.Layer.Name] = g;
            publishedByName = names;
            return published = list.ToArray();
        }
    }

    /// <summary>
    /// The published grid of a layer (the map's own or a declared one), or null.
    /// </summary>
    public PublishedGrid? Find(MapLayer layer)
    {
        _ = Published;
        return publishedByName!.GetValueOrDefault(layer.Name);
    }

    /// <summary>
    /// Any grid of the world by its name, as the live world holds it (the read of <see cref="IMapView.Layer{T}"/> on the live
    /// map): <paramref name="player"/>'s plane of a per-player grid, row by row; empty for a name no grid has, for a grid whose
    /// values are not one span (<see cref="PublishedGrid.Plane"/>) and for a player outside a per-player grid's planes. A
    /// dictionary lookup: fetch a declared layer's handle once where a read is made often (<see cref="Layer{T}(string)"/>).
    /// An exception when the grid's values are not of <typeparamref name="T"/>'s size.
    /// </summary>
    public ReadOnlySpan<T> Read<T>(MapLayer layer, int player = -1) where T : unmanaged
    {
        if (Find(layer) is not { } grid) return ReadOnlySpan<T>.Empty;
        if (grid.ElementBytes != Unsafe.SizeOf<T>())
            throw new ArgumentException($"the grid {layer} holds {grid.ElementBytes}-byte values, not {typeof(T).Name}", nameof(layer));
        return MemoryMarshal.Cast<byte, T>(grid.Plane(world, player));
    }

    /// <summary>
    /// The layers take the map's size when it has one: once, after the map's load (<see cref="World"/>'s build calls it after
    /// <see cref="WorldBuildPhase.LoadMap"/>) or at the first read or write before that.
    /// </summary>
    internal void EnsureSized()
    {
        if (sized || declared.Length == 0 || world.Map is not { Width: > 0, Height: > 0 } map) return;
        sized = true;
        foreach (var layer in declared)
            if (layer.Extent == GridExtent.Vertices) layer.Size(map.VertexWidth, map.VertexHeight);
            else layer.Size(map.Width, map.Height);
    }

    /// <summary>
    /// Whether a declared layer holds a plane: only then the save has the section.
    /// </summary>
    internal bool HasHeld
    {
        get
        {
            foreach (var layer in declared)
                for (int p = 0; p < layer.PlaneCount; p++)
                    if (layer.Holds(layer.PerPlayer ? p : -1)) return true;
            return false;
        }
    }

    /// <summary>
    /// The section <c>Grid Layers</c> v0: the count of held planes, then per plane, by layer name and player, the layer's name,
    /// the player (−1 for a layer of the map), the size of a value, the plane's width and height and its bytes row by row.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Grid Layers", 0);
        int held = 0;
        foreach (var layer in declared)
            for (int p = 0; p < layer.PlaneCount; p++)
                if (layer.Holds(layer.PerPlayer ? p : -1)) held++;
        w.Count(held);
        foreach (var layer in declared)
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                if (!layer.Holds(player)) continue;
                w.String(layer.Layer.Name);
                w.Int32(player);
                w.Int32(layer.ElementBytes);
                w.Int32(layer.Width);
                w.Int32(layer.Height);
                w.Bytes(layer.Bytes(player));
            }
    }

    /// <summary>
    /// Reads <see cref="Save"/>'s section into the layers: a plane of a layer this match does not declare, of another value
    /// size, of another size than the map's or of a player outside the layer's planes is skipped with a warning.
    /// </summary>
    internal void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Grid Layers", 0);
        EnsureSized();
        // the name (4), the player, the value size, the width and height (4 each)
        for (int n = r.Count(20); n > 0; n--)
        {
            string name = r.String();
            int player = r.Int32(), bytes = r.Int32(), width = r.Int32(), height = r.Int32();
            long length = (long)Math.Max(0, bytes) * Math.Max(0, width) * Math.Max(0, height);
            if (length > r.Remaining) throw r.Fail($"the grid layer {name}'s plane needs {length} bytes, {r.Remaining} left");
            string? problem = !byName.TryGetValue(name, out var layer) ? "which no mod of this set declares"
                : layer.ElementBytes != bytes ? $"of {bytes}-byte values, which this set's are {layer.ElementBytes} bytes"
                : layer.Width != width || layer.Height != height ? $"of {width} × {height}, the map's is {layer.Width} × {layer.Height}"
                : layer.PerPlayer ? (uint)player >= (uint)layer.PlaneCount ? $"for player {player}, outside its planes" : null
                : player != -1 ? $"for player {player}, but it is a layer of the map" : null;
            if (problem is not null)
            {
                load.Warn($"the saved grid layer {name} (player {player}) is {problem}: skipped");
                r.Skip((int)length);
                continue;
            }
            r.Peek((int)length).CopyTo(layer!.MakeBytes(player));
            r.Skip((int)length);
        }
    }

    // ── Map sections ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The map sections of the declared layers, one per layer that has a section name (<see cref="MapSectionOf"/>), each owned by
    /// the mod that declares the layer: the world takes them with its systems' (<see cref="IMapSectionSource"/>).
    /// </summary>
    internal IEnumerable<(IMapSectionSource Source, MapSectionType Type, string Owner)> MapSectionSources()
    {
        var types = world.Named.Registry(GridLayerTypes.Registry);
        foreach (var layer in declared)
            if (MapSectionOf(layer.Layer) is { } id)
            {
                string owner = types is not null && types.TryGet(layer.Layer.Name, out var entry) ? entry.Owner : "";
                var type = new MapSectionType(id, MapSectionVersion);
                yield return (new LayerSection(this, layer, type), type, owner);
            }
    }

    /// <summary>
    /// Reads the declared layers' map sections into their planes, once the layers have the map's size (the world's build after
    /// <see cref="WorldBuildPhase.LoadMap"/>): a plane of a layer of another value size, another size than the map's or a player
    /// outside its planes is skipped with a warning (<paramref name="warn"/>). A save's own planes are read later, over these.
    /// </summary>
    internal void ReadMapSections(Func<string, MapSection?> section, Action<string> warn)
    {
        if (!Active) return;
        EnsureSized();
        foreach (var layer in declared)
        {
            if (MapSectionOf(layer.Layer) is not { } id || section(id) is not { } s) continue;
            foreach (var e in s.Root.Elements("Plane"))
            {
                int player = (int?)e.Attribute("player") ?? -1, bytes = (int?)e.Attribute("bytes") ?? 0;
                int width = (int?)e.Attribute("width") ?? 0, height = (int?)e.Attribute("height") ?? 0;
                string? problem = Problem(layer, player, bytes, width, height);
                byte[]? data = null;
                if (problem is null)
                {
                    try { data = Convert.FromBase64String(e.Value.Trim()); }
                    catch (FormatException) { problem = "not base 64"; }
                    if (data is not null && data.Length != (long)bytes * width * height) problem = $"of {data.Length} bytes, not {(long)bytes * width * height}";
                }
                if (problem is not null)
                {
                    warn($"the map's grid layer {layer.Layer} (player {player}) is {problem}: skipped");
                    continue;
                }
                data.CopyTo(layer.MakeBytes(player));
            }
        }
    }

    // why a stored plane does not fit a declared layer, or null
    static string? Problem(GridLayer layer, int player, int bytes, int width, int height) =>
        layer.ElementBytes != bytes ? $"of {bytes}-byte values, which this set's are {layer.ElementBytes} bytes"
        : layer.Width != width || layer.Height != height ? $"of {width} × {height}, the map's is {layer.Width} × {layer.Height}"
        : layer.PerPlayer ? (uint)player >= (uint)layer.PlaneCount ? $"for player {player}, outside its planes" : null
        : player != -1 ? $"for player {player}, but it is a layer of the map" : null;

    // a plane as the map section keeps it
    static XElement PlaneElement(GridLayer layer, int player, int width, int height, ReadOnlySpan<byte> bytes) =>
        new("Plane", new XAttribute("player", player), new XAttribute("bytes", layer.ElementBytes), new XAttribute("width", width),
            new XAttribute("height", height), Convert.ToBase64String(bytes));

    /// <summary>
    /// A declared layer as a map section's source: its held planes as the world stands, and the section's planes moved to a map
    /// of another size, each value of the new map that of the old cell (or vertex) it comes from (<see cref="IMapMove.SourceCell"/>,
    /// <see cref="IMapMove.SourceVertex"/>; a move that names none: each old value to where its cell goes, <see cref="IMapMove.Cell"/>),
    /// zero on the land the map gains.
    /// </summary>
    sealed class LayerSection(GridLayerStore store, GridLayer layer, MapSectionType type) : IMapSectionSource
    {
        public IReadOnlyList<MapSectionType> SectionTypes => [type];

        public IEnumerable<XElement> ExportSection(MapSectionType t)
        {
            store.EnsureSized();
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                if (layer.Holds(player)) yield return PlaneElement(layer, player, layer.Width, layer.Height, layer.Bytes(player));
            }
        }

        public IEnumerable<XElement> MoveSection(MapSection section, IMapMove move)
        {
            bool vertices = layer.Extent == GridExtent.Vertices;
            int nw = vertices ? 4 * move.Width + 1 : move.Width, nh = vertices ? 4 * move.Height + 1 : move.Height, eb = layer.ElementBytes;
            (int X, int Y)? To(int x, int y) => vertices
                ? move.Vertex(new FinePos(x, y)) is { } v ? (v.X, v.Y) : null
                : move.Cell(new MapPos(x, y)) is { } c ? (c.X, c.Y) : null;
            (int X, int Y)? From(int x, int y) => vertices
                ? move.SourceVertex(new FinePos(x, y)) is { } v ? (v.X, v.Y) : null
                : move.SourceCell(new MapPos(x, y)) is { } c ? (c.X, c.Y) : null;
            foreach (var e in section.Root.Elements("Plane"))
            {
                int player = (int?)e.Attribute("player") ?? -1, bytes = (int?)e.Attribute("bytes") ?? 0;
                int ow = (int?)e.Attribute("width") ?? 0, oh = (int?)e.Attribute("height") ?? 0;
                byte[] old;
                try { old = Convert.FromBase64String(e.Value.Trim()); }
                catch (FormatException) { continue; }
                if (bytes != eb || ow <= 0 || oh <= 0 || old.Length != (long)eb * ow * oh) continue;
                var moved = new byte[(long)eb * nw * nh];
                void Copy(int from, int to) => old.AsSpan(from * eb, eb).CopyTo(moved.AsSpan(to * eb, eb));
                // each old value to where its cell goes, then each new value from the cell it comes from where the move names one
                for (int y = 0; y < oh; y++)
                    for (int x = 0; x < ow; x++)
                        if (To(x, y) is { } n && n.X >= 0 && n.Y >= 0 && n.X < nw && n.Y < nh) Copy(y * ow + x, n.Y * nw + n.X);
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                        if (From(x, y) is { } o && o.X >= 0 && o.Y >= 0 && o.X < ow && o.Y < oh) Copy(o.Y * ow + o.X, y * nw + x);
                yield return PlaneElement(layer, player, nw, nh, moved);
            }
        }
    }

    /// <summary>
    /// The number of pieces of the declared layers' part of the lockstep's check: one per 65,536 cells of the map, as the map's
    /// grids, at least one; fixed when the check's parts are made (after the build).
    /// </summary>
    internal int Pieces
    {
        get
        {
            if (world.Map is not { } m) return 1;
            long cells = (long)m.Width * m.Height;
            return (int)Math.Clamp((cells + CellsPerPiece - 1) / CellsPerPiece, 1, int.MaxValue);
        }
    }

    /// <summary>
    /// The declared layers for the state hash: per layer in name order its name, then per plane whether it is held and the held
    /// plane's bytes. Nothing while the match declares none.
    /// </summary>
    internal void Write(ChecksumWriter w) => WritePiece(0, 1, w);

    /// <summary>
    /// A share of every plane (<see cref="SimSystem.PieceRange"/> over its bytes) with every layer's name and held marks: piece
    /// <paramref name="piece"/> of <paramref name="pieces"/>; together what <see cref="Write"/> writes.
    /// </summary>
    internal void WritePiece(int piece, int pieces, ChecksumWriter w)
    {
        foreach (var layer in declared)
        {
            w.String(layer.Layer.Name);
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                bool held = layer.Holds(player);
                w.Bool(held);
                if (!held) continue;
                var bytes = layer.Bytes(player);
                w.Bytes(bytes[SimSystem.PieceRange(bytes.Length, piece, pieces)]);
            }
        }
    }

    /// <summary>
    /// A declared layer as a published grid: its size and planes from the store, its changes from the writes' marks.
    /// </summary>
    sealed class DeclaredGrid(GridLayer layer) : PublishedGrid(layer.Layer, layer.ElementBytes, layer.PerPlayer)
    {
        public override (int Width, int Height) Size(IWorldView live) => (layer.Width, layer.Height);

        public override void Copy(IWorldView live, GridRect rect, int player, Span<byte> into)
        {
            var plane = Plane(live, player);
            int eb = layer.ElementBytes, width = layer.Width, row = (rect.X1 - rect.X0 + 1) * eb;
            for (int y = rect.Y0, at = 0; y <= rect.Y1; y++, at += row)
            {
                if (plane.IsEmpty) into.Slice(at, row).Clear();
                else plane.Slice((y * width + rect.X0) * eb, row).CopyTo(into.Slice(at, row));
            }
        }

        public override void TakeChanges(IWorldView live, List<GridChange> into) => layer.TakeChanges(into);

        public override Type? ElementType => layer.Type.ElementType;

        public override ReadOnlySpan<byte> Plane(IWorldView live, int player) =>
            layer.PerPlayer && (uint)player >= (uint)layer.PlaneCount ? ReadOnlySpan<byte>.Empty : layer.Bytes(player);
    }
}
