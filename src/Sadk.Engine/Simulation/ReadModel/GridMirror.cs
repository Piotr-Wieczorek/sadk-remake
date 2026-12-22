using System.Runtime.InteropServices;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The presentation's copy of the published grids (docs/remake/sim-boundary.md §4.4): made whole from the live world once, by the
/// thread that holds it, before the patches begin, then kept current by the records' grid patches in record order
/// (<see cref="Apply"/>, <see cref="GridPatch"/>). Once the host mirrors the grids it is the map <see cref="ShownWorld.Map"/>
/// returns, so the presentation's grid reads (picks, tooltips, the cursor's construction flags, the fog, the minimap) never reach
/// the live map; it is as new as the last record the main thread took. A declared grid layer
/// (<see cref="IGridLayerType"/>) and a mod's own published grid are read by name (<see cref="Layer{T}"/>,
/// <see cref="Values{T}"/>).
/// <para>
/// As an <see cref="IMapView"/> it answers from the grids of the well-known layers (<see cref="MapLayer.Heights"/>,
/// <see cref="MapLayer.Patterns"/>, <see cref="MapLayer.GridStates"/>, <see cref="MapLayer.Territory"/>,
/// <see cref="MapLayer.GroundResources"/>, <see cref="MapLayer.Exploration"/>, <see cref="MapLayer.Continents"/>,
/// <see cref="MapLayer.ConstructionFlags"/>, <see cref="MapLayer.Objects"/>); a layer no grid publishes reads as empty.
/// </para>
/// <para>
/// A plane of a per-player grid that is all zero when the copy is made (a slot no one plays, a player who has not explored)
/// is not held: it reads as zeros, from one buffer the mirror shares, until the first patch for it makes it.
/// </para>
/// <para>
/// The copy is made and patched by the tick driver alone, through the <see cref="GridMirrorControl"/> it holds (docs/remake/mod-api.md
/// §5.2): a reader given the mirror reads it and cannot write it.
/// </para>
/// </summary>
[ModApi]
public sealed class GridMirror : IMapView
{
    sealed class Mirrored(PublishedGrid grid, int width, int height)
    {
        public readonly PublishedGrid Grid = grid;
        public readonly int Width = width, Height = height;
        // a per-player grid's planes, null for one still all zero
        public readonly byte[]?[] Planes = new byte[grid.PerPlayer ? MatchSetup.SlotCount : 1][];

        public int PlaneBytes => Width * Height * Grid.ElementBytes;
    }

    // the zeros an unheld plane reads as, as long as the largest plane that reads them
    byte[] zeros = Array.Empty<byte>();

    // a plane to read: an unheld one reads as zeros; empty for a player the grid has no plane of
    ReadOnlySpan<byte> PlaneOf(Mirrored m, int player)
    {
        if (!m.Grid.PerPlayer) return m.Planes[0];
        if (player < 0 || player >= m.Planes.Length) return ReadOnlySpan<byte>.Empty;
        if (m.Planes[player] is { } plane) return plane;
        if (zeros.Length < m.PlaneBytes) zeros = new byte[m.PlaneBytes];
        return zeros.AsSpan(0, m.PlaneBytes);
    }

    // a plane to patch: an unheld one is made (all zero) first
    Span<byte> PlaneToPatch(Mirrored m, int player)
    {
        if (!m.Grid.PerPlayer) return m.Planes[0];
        if (player < 0 || player >= m.Planes.Length) return Span<byte>.Empty;
        return m.Planes[player] ??= new byte[m.PlaneBytes];
    }

    readonly Dictionary<MapLayer, Mirrored> grids = new();
    readonly Mirrored? heights, patterns, gridStates, territory, resources, exploration, continents, construction;
    readonly Mirrored?[] objects = new Mirrored?[5];

    /// <summary>
    /// A copy of every grid of <paramref name="grids"/> as the live world holds it: on the thread that holds the world.
    /// </summary>
    internal GridMirror(IWorldView live, IEnumerable<PublishedGrid> grids)
    {
        if (live.Map is { } map)
        {
            Width = map.Width;
            Height = map.Height;
            VertexWidth = map.VertexWidth;
            VertexHeight = map.VertexHeight;
            WaterLevel = map.WaterLevel;
        }
        foreach (var grid in grids)
        {
            var (w, h) = grid.Size(live);
            if (w <= 0 || h <= 0) continue;
            var m = new Mirrored(grid, w, h);
            for (int p = 0; p < m.Planes.Length; p++)
            {
                var plane = new byte[checked(w * h * grid.ElementBytes)];
                grid.Copy(live, GridRect.All(w, h), grid.PerPlayer ? p : -1, plane);
                m.Planes[p] = grid.PerPlayer && !plane.AsSpan().ContainsAnyExcept((byte)0) ? null : plane;
            }
            this.grids[grid.Layer] = m;
        }
        heights = Find(MapLayer.Heights);
        patterns = Find(MapLayer.Patterns);
        gridStates = Find(MapLayer.GridStates);
        territory = Find(MapLayer.Territory);
        resources = Find(MapLayer.GroundResources);
        exploration = Find(MapLayer.Exploration);
        continents = Find(MapLayer.Continents);
        construction = Find(MapLayer.ConstructionFlags);
        for (int l = 0; l < objects.Length; l++) objects[l] = Find(MapLayer.Objects((CellLayer)l));
    }

    Mirrored? Find(MapLayer layer) => grids.TryGetValue(layer, out var m) ? m : null;

    /// <summary>
    /// The patches applied so far.
    /// </summary>
    public long Applied { get; private set; }

    /// <summary>
    /// Takes a record's patches, in their order: each rectangle's values into the copy. On the main thread, as it takes the
    /// records.
    /// </summary>
    internal void Apply(ReadOnlySpan<GridPatch> patches)
    {
        foreach (var patch in patches)
        {
            if (!grids.TryGetValue(patch.Layer, out var m)) continue;
            var target = PlaneToPatch(m, patch.Player);
            var r = patch.Rect;
            if (target.IsEmpty || r.X0 < 0 || r.Y0 < 0 || r.X1 >= m.Width || r.Y1 >= m.Height) continue;
            int eb = m.Grid.ElementBytes, row = r.Width * eb;
            var source = patch.Data.Span;
            if (source.Length < row * r.Height) continue;
            for (int y = r.Y0, at = 0; y <= r.Y1; y++, at += row)
                source.Slice(at, row).CopyTo(target.Slice((y * m.Width + r.X0) * eb, row));
            Applied++;
        }
    }

    /// <summary>
    /// The bytes of the planes the mirror holds, and of every plane of its grids (a plane still all zero is not held).
    /// </summary>
    public (long Held, long All) PlaneBytes
    {
        get
        {
            long held = 0, all = 0;
            foreach (var m in grids.Values)
                foreach (var plane in m.Planes)
                {
                    all += m.PlaneBytes;
                    if (plane is not null) held += plane.Length;
                }
            return (held, all);
        }
    }

    /// <summary>
    /// Whether a grid of <paramref name="layer"/> is mirrored.
    /// </summary>
    public bool Mirrors(MapLayer layer) => grids.ContainsKey(layer);

    /// <summary>
    /// A mirrored grid's width and height; (0, 0) when none is mirrored.
    /// </summary>
    public (int Width, int Height) SizeOf(MapLayer layer) => grids.TryGetValue(layer, out var m) ? (m.Width, m.Height) : (0, 0);

    /// <summary>
    /// A mirrored grid's values row by row (one player's plane of a per-player grid); empty when the layer is not mirrored.
    /// </summary>
    public ReadOnlySpan<T> Values<T>(MapLayer layer, int player = -1) where T : unmanaged =>
        grids.TryGetValue(layer, out var m) ? MemoryMarshal.Cast<byte, T>(PlaneOf(m, player)) : ReadOnlySpan<T>.Empty;

    /// <summary>
    /// <see cref="Values{T}"/> with the size of <typeparamref name="T"/> checked against the grid's values (an exception when it
    /// differs): the map view's read by name, of the map's own grids and the declared grid layers alike.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ReadOnlySpan<T> Layer<T>(MapLayer layer, int player = -1) where T : unmanaged
    {
        if (!grids.TryGetValue(layer, out var m)) return ReadOnlySpan<T>.Empty;
        if (m.Grid.ElementBytes != System.Runtime.CompilerServices.Unsafe.SizeOf<T>())
            throw new ArgumentException($"the grid {layer} holds {m.Grid.ElementBytes}-byte values, not {typeof(T).Name}", nameof(layer));
        return MemoryMarshal.Cast<byte, T>(PlaneOf(m, player));
    }

    ReadOnlySpan<T> Of<T>(Mirrored? m, int player = -1) where T : unmanaged =>
        m is null ? ReadOnlySpan<T>.Empty : MemoryMarshal.Cast<byte, T>(PlaneOf(m, player));

    public int Width { get; }

    public int Height { get; }

    public int VertexWidth { get; }

    public int VertexHeight { get; }

    public int WaterLevel { get; }

    public ReadOnlySpan<int> Heights => Of<int>(heights);

    public ReadOnlySpan<int> Patterns => Of<int>(patterns);

    public ReadOnlySpan<uint> GridStates => Of<uint>(gridStates);

    public ReadOnlySpan<int> Territory => Of<int>(territory);

    public bool InMap(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;

    int Index(MapPos c) => InMap(c) ? c.Y * Width + c.X : throw new ArgumentOutOfRangeException(nameof(c), c, $"outside the {Width} × {Height} map");

    public int HeightAt(FinePos v) => v.X >= 0 && v.Y >= 0 && v.X < VertexWidth && v.Y < VertexHeight
        ? Heights[v.Y * VertexWidth + v.X]
        : throw new ArgumentOutOfRangeException(nameof(v), v, $"outside the {VertexWidth} × {VertexHeight} vertex grid");

    public CellResource ResourceAt(MapPos c) => resources is null ? CellResource.None : Of<CellResource>(resources)[Index(c)];

    public bool IsExplored(MapPos c, int player)
    {
        var plane = Of<byte>(exploration, player);
        int i = Index(c);
        return i < plane.Length && plane[i] != 0;
    }

    public int ContinentAt(MapPos c) => continents is null ? -1 : Of<int>(continents)[Index(c)];

    public uint ConstructionFlagsAt(MapPos c, int player)
    {
        var plane = Of<uint>(construction, player);
        int i = Index(c);
        return i < plane.Length ? plane[i] : 0;
    }

    public EntityId ObjectAt(MapPos c, CellLayer layer) =>
        (int)layer < objects.Length && objects[(int)layer] is { } m ? Of<EntityId>(m)[Index(c)] : EntityId.None;

    // the object layers of the entity kinds asked for that are not the map's own (MapLayer.ObjectsOf), by the kind's name: null
    // for a kind whose layer is not mirrored
    readonly Dictionary<string, Mirrored?> kindObjects = new(StringComparer.Ordinal);

    /// <summary>
    /// The entity a cell holds in an entity kind's object layer (<see cref="MapLayer.ObjectsOf"/>): the map's own kinds' from
    /// their layers, another kind's from its declared layer; <see cref="EntityId.None"/> for a kind without one. A kind's layer
    /// is looked up once.
    /// </summary>
    [ModApi(Since = "0.4")]
    public EntityId ObjectAt(MapPos c, EntityKind kind)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) return ObjectAt(c, own);
        int i = Index(c);
        if (!kindObjects.TryGetValue(kind.Name, out var m))
            kindObjects[kind.Name] = m = Find(MapLayer.ObjectsOf(kind)) is { Grid.ElementBytes: 8 } found ? found : null;
        return m is null ? EntityId.None : Of<EntityId>(m)[i];
    }
}

/// <summary>
/// The writing side of a <see cref="GridMirror"/> (docs/remake/mod-api.md §5.2): the tick driver makes the copy through it and
/// applies the records' grid patches to it; what it hands the presentation is <see cref="Mirror"/>, read only. The driver's
/// wiring, as <see cref="ShownWorldControl"/>: reachable, not on the supported surface.
/// </summary>
public sealed class GridMirrorControl
{
    /// <summary>
    /// A copy of every grid of <paramref name="grids"/> as the live world holds it (<see cref="GridMirror"/>): on the thread that
    /// holds the world.
    /// </summary>
    public GridMirrorControl(IWorldView live, IEnumerable<PublishedGrid> grids) => Mirror = new GridMirror(live, grids);

    /// <summary>
    /// The copy, for its readers.
    /// </summary>
    public GridMirror Mirror { get; }

    /// <summary>
    /// Takes a record's patches into the copy, in their order: on the main thread, as it takes the records.
    /// </summary>
    public void Apply(ReadOnlySpan<GridPatch> patches) => Mirror.Apply(patches);
}
