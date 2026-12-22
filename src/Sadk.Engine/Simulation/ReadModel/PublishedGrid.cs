using System.Buffers;
using System.Runtime.InteropServices;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// A grid the read model sends as patches in the tick records instead of copying it into a frame (docs/remake/sim-boundary.md
/// §4.4): when a tick or a command changes it, the tick driver copies the changed rectangle's values into a rented buffer that
/// travels with the record (<see cref="GridPatch"/>), so the presentation's copy of the map (<see cref="GridMirror"/>) follows in
/// record order without reading the live grid. A change is known from a <see cref="MapChanged"/> of the grid's layer, or, for a
/// grid whose writers announce nothing, from the grid's own dirty tracking (<see cref="TakeChanges"/>); a
/// <see cref="MapLayer.Reinitialised"/> sends every grid whole. An open registry: the catalog finds the grids by
/// <see cref="PublishedGridAttribute"/> in every simulation assembly (<see cref="SimulationCatalog.Grids"/>), a mod's own grid
/// among them; the engine registers the map's heights, patterns and territory, core.game the grid states, the ground resources,
/// the continents, the exploration and construction flags per player and the five object layers.
/// </summary>
[ModApi]
public abstract class PublishedGrid
{
    /// <param name="layer">the layer whose changes the grid's patches carry</param>
    /// <param name="elementBytes">the size of one value in bytes</param>
    /// <param name="perPlayer">one plane per player slot (<see cref="MatchSetup.SlotCount"/>) instead of one for the map</param>
    protected PublishedGrid(MapLayer layer, int elementBytes, bool perPlayer = false)
    {
        Layer = layer;
        ElementBytes = elementBytes;
        PerPlayer = perPlayer;
    }

    /// <summary>
    /// The layer whose <see cref="MapChanged"/> announces a change of this grid, and its patches' layer.
    /// </summary>
    public MapLayer Layer { get; }

    /// <summary>
    /// The size of one value in bytes.
    /// </summary>
    public int ElementBytes { get; }

    /// <summary>
    /// Whether the grid has one plane per player slot (exploration, construction flags): a patch's <c>Player</c> names the
    /// plane, and a change announced for player −1 is sent for every slot.
    /// </summary>
    public bool PerPlayer { get; }

    /// <summary>
    /// The grid's width and height (cells, or vertices for the heights) in the live world; (0, 0) without the grid.
    /// </summary>
    public abstract (int Width, int Height) Size(IWorldView live);

    /// <summary>
    /// Copies the values of <paramref name="rect"/> (inside the grid) row by row into <paramref name="into"/>, which holds
    /// <c>rect width × rect height × ElementBytes</c> bytes. <paramref name="player"/> is the plane of a per-player grid, −1
    /// otherwise.
    /// </summary>
    public abstract void Copy(IWorldView live, GridRect rect, int player, Span<byte> into);

    /// <summary>
    /// The rectangles changed since the last call that no <see cref="MapChanged"/> announces, added to <paramref name="into"/>
    /// and forgotten: the dirty tracking of a grid whose writers announce nothing (the grid states, the object layers). On the
    /// thread that holds the world, after a record's events; the tracking is no state of the game (neither saved nor in a
    /// checksum). None by default (<see cref="DirtyTiles"/> keeps such a tracking).
    /// </summary>
    public virtual void TakeChanges(IWorldView live, List<GridChange> into) { }

    /// <summary>
    /// The type of one value (<see cref="ElementBytes"/> its size), null where the grid does not say: what a read by name
    /// (<see cref="IMapView.Layer{T}"/>) is checked against.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual Type? ElementType => null;

    /// <summary>
    /// The whole plane of <paramref name="player"/> (−1 for a grid of the map) in the live world as bytes, row by row: what the
    /// simulation's read by name gives (<see cref="IMapView.Layer{T}"/> on the live map, <see cref="GridLayerStore.Read{T}"/>).
    /// Empty where the grid's values are not one span (the default) or there is no such plane.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual ReadOnlySpan<byte> Plane(IWorldView live, int player) => ReadOnlySpan<byte>.Empty;
}

/// <summary>
/// A changed rectangle of a grid that tracks its own changes (<see cref="PublishedGrid.TakeChanges"/>); <c>Player</c> the plane
/// of a per-player grid, −1 otherwise.
/// </summary>
[ModApi]
public readonly record struct GridChange(GridRect Rect, int Player = -1);

/// <summary>
/// Marks a <see cref="PublishedGrid"/> for the simulation catalog (<see cref="SimulationCatalog.Grids"/>).
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PublishedGridAttribute : Attribute;

/// <summary>
/// The changed values of one grid in one rectangle (<see cref="PublishedGrid"/>), as a tick record carries them: valid through the
/// frame that receives the record and the next one, when the tick driver returns the buffer to the pool.
/// </summary>
[ModApi]
public readonly record struct GridPatch(MapLayer Layer, GridRect Rect, int Player, ReadOnlyMemory<byte> Data)
{
    /// <summary>
    /// The values row by row (<c>Rect</c>'s width per row).
    /// </summary>
    public ReadOnlySpan<T> Values<T>() where T : unmanaged => MemoryMarshal.Cast<byte, T>(Data.Span);
}

/// <summary>
/// A grid of the map view read as a span (<see cref="IMapView"/>), cells or vertices.
/// </summary>
[ModApi]
public abstract class MapSpanGrid<T> : PublishedGrid where T : unmanaged
{
    protected MapSpanGrid(MapLayer layer) : base(layer, System.Runtime.CompilerServices.Unsafe.SizeOf<T>()) { }

    /// <summary>
    /// The grid's values, row by row.
    /// </summary>
    protected abstract ReadOnlySpan<T> Values(IMapView map);

    /// <summary>
    /// Whether the grid's rows are the map's vertex rows (the heights) instead of its cell rows.
    /// </summary>
    protected virtual bool Vertices => false;

    public override (int Width, int Height) Size(IWorldView live) => live.Map is not { } m ? (0, 0)
        : Vertices ? (m.VertexWidth, m.VertexHeight) : (m.Width, m.Height);

    public override void Copy(IWorldView live, GridRect rect, int player, Span<byte> into)
    {
        var map = live.Map!;
        var values = Values(map);
        int width = Vertices ? map.VertexWidth : map.Width, w = rect.X1 - rect.X0 + 1;
        var target = MemoryMarshal.Cast<byte, T>(into);
        for (int y = rect.Y0, row = 0; y <= rect.Y1; y++, row += w)
            values.Slice(y * width + rect.X0, w).CopyTo(target.Slice(row, w));
    }

    [ModApi(Since = "0.4")]
    public override Type? ElementType => typeof(T);

    [ModApi(Since = "0.4")]
    public override ReadOnlySpan<byte> Plane(IWorldView live, int player) =>
        live.Map is { } map ? MemoryMarshal.AsBytes(Values(map)) : ReadOnlySpan<byte>.Empty;
}

[PublishedGrid]
sealed class HeightsGrid() : MapSpanGrid<int>(MapLayer.Heights)
{
    protected override ReadOnlySpan<int> Values(IMapView map) => map.Heights;
    protected override bool Vertices => true;
}

[PublishedGrid]
sealed class PatternsGrid() : MapSpanGrid<int>(MapLayer.Patterns)
{
    protected override ReadOnlySpan<int> Values(IMapView map) => map.Patterns;
}

[PublishedGrid]
sealed class TerritoryGrid() : MapSpanGrid<int>(MapLayer.Territory)
{
    protected override ReadOnlySpan<int> Values(IMapView map) => map.Territory;
}

/// <summary>
/// Collects a record's grid patches (<see cref="PublishedGrid"/>) from its <see cref="MapChanged"/> events and the grids' own
/// dirty tracking, in rented buffers it returns two collections later (the records' lifetime). On the thread that holds the world.
/// The tick driver's wiring (docs/remake/mod-api.md §5.2): reachable, not on the supported surface; the presentation reads the
/// grids through the mirror (<c>MatchContext.Grids</c>).
/// </summary>
public sealed class GridPatcher
{
    readonly Dictionary<MapLayer, PublishedGrid> grids = new();
    readonly List<PublishedGrid> ordered = new();
    readonly List<GridPatch> patches = new();
    readonly List<GridChange> changes = new();
    List<byte[]> rentedNow = new(), rentedLast = new();

    public GridPatcher(IEnumerable<PublishedGrid> grids)
    {
        foreach (var g in grids)
        {
            if (this.grids.TryGetValue(g.Layer, out var earlier)) ordered.Remove(earlier);
            this.grids[g.Layer] = g;
            ordered.Add(g);
        }
    }

    /// <summary>
    /// The grids by layer.
    /// </summary>
    public IReadOnlyDictionary<MapLayer, PublishedGrid> Grids => grids;

    /// <summary>
    /// The patches of a record: one per <see cref="MapChanged"/> of a published grid (for each slot of a per-player grid when the
    /// change names none), one per rectangle a grid's dirty tracking reports, every grid whole after a
    /// <see cref="MapLayer.Reinitialised"/>; each rectangle clipped to its grid. Empty (no allocation) when there is none.
    /// </summary>
    public ReadOnlyMemory<GridPatch> Collect(IWorldView live, ReadOnlySpan<SimEvent> events)
    {
        patches.Clear();
        bool whole = false;
        foreach (var e in events)
        {
            if (e is not MapChanged change) continue;
            if (change.Layer == MapLayer.Reinitialised) whole = true;
            else if (grids.TryGetValue(change.Layer, out var grid)) Add(live, grid, change.Rect, change.Player);
        }
        foreach (var grid in ordered)
        {
            changes.Clear();
            grid.TakeChanges(live, changes);
            if (whole) continue;
            foreach (var c in changes) Add(live, grid, c.Rect, c.Player);
        }
        if (whole)
            foreach (var grid in ordered) Add(live, grid, new GridRect(0, 0, int.MaxValue, int.MaxValue), -1);
        return patches.Count == 0 ? default : patches.ToArray();
    }

    /// <summary>
    /// Forgets the changes the grids tracked so far: a copy of the grids was just made (<see cref="GridMirror"/>), the patches
    /// begin.
    /// </summary>
    public void Drain(IWorldView live)
    {
        foreach (var grid in ordered)
        {
            changes.Clear();
            grid.TakeChanges(live, changes);
        }
        changes.Clear();
    }

    void Add(IWorldView live, PublishedGrid grid, GridRect r, int player)
    {
        if (!grid.PerPlayer) AddPlane(live, grid, r, -1);
        else if (player >= 0)
        {
            if (player < MatchSetup.SlotCount) AddPlane(live, grid, r, player);
        }
        else
            for (int p = 0; p < MatchSetup.SlotCount; p++) AddPlane(live, grid, r, p);
    }

    void AddPlane(IWorldView live, PublishedGrid grid, GridRect r, int player)
    {
        var (width, height) = grid.Size(live);
        var rect = new GridRect(Math.Max(r.X0, 0), Math.Max(r.Y0, 0), Math.Min(r.X1, width - 1), Math.Min(r.Y1, height - 1));
        if (rect.X1 < rect.X0 || rect.Y1 < rect.Y0) return;
        int bytes = (rect.X1 - rect.X0 + 1) * (rect.Y1 - rect.Y0 + 1) * grid.ElementBytes;
        var buffer = ArrayPool<byte>.Shared.Rent(bytes);
        rentedNow.Add(buffer);
        grid.Copy(live, rect, player, buffer.AsSpan(0, bytes));
        patches.Add(new GridPatch(grid.Layer, rect, player, new ReadOnlyMemory<byte>(buffer, 0, bytes)));
    }

    /// <summary>
    /// The buffers rented since the last call or the last <see cref="Recycle"/>, handed to the caller, who returns them to
    /// <see cref="ArrayPool{T}.Shared"/> when the patches made in them have been read: for a driver whose records travel to
    /// another thread, where "two collections later" is not the readers' time.
    /// </summary>
    public byte[][] TakeRented()
    {
        if (rentedNow.Count == 0) return Array.Empty<byte[]>();
        var taken = rentedNow.ToArray();
        rentedNow.Clear();
        return taken;
    }

    /// <summary>
    /// A new advance begins: the buffers of the records two advances back go back to the pool.
    /// </summary>
    public void Recycle()
    {
        foreach (var b in rentedLast) ArrayPool<byte>.Shared.Return(b);
        rentedLast.Clear();
        (rentedLast, rentedNow) = (rentedNow, rentedLast);
    }
}
