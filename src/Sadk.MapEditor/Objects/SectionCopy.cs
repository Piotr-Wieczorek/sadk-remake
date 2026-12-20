using System.Globalization;
using Core.Game.Editing;
using Core.MapEditor.Shaping;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

/// <summary>
/// An object of a section in a copy (<see cref="MapCopy"/>; docs/remake/map-editor.md §4.3, Copy): its place as the offset from the
/// copy's centre (a cell's sample vertex for an object on a cell, the vertex for one on a vertex), the key of its type in the
/// section's registry kind (<see cref="CopyKeys"/>: <c>#</c> and a number for a type known only by its id), the direction the map
/// gives it, the player slot it belongs to (−1: none), an amount (a ground resource's, a chest's; 0: none), and values of the
/// section's own, kept in a kept copy's file as attributes.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record CopyObject(int X, int Y, string Key)
{
    /// <summary>The direction the map gives the object, or null.</summary>
    public int? Direction { get; init; }

    /// <summary>The player slot the object belongs to, −1 for none.</summary>
    public int Slot { get; init; } = -1;

    /// <summary>An amount: a ground resource's, a chest's; 0 for none.</summary>
    public int Amount { get; init; }

    /// <summary>
    /// Values of the section's own (names and values as XML attributes allow them), or null; a kept copy keeps them.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Values { get; init; }
}

/// <summary>
/// When a paste puts a section's objects down (<see cref="ObjectSection.PasteOrder"/>): the passes one after the other, the lower
/// first; the objects of the sections that share a pass place by place, in the copy's order of its cells (or, with
/// <paramref name="ByVertex"/>, of its vertices), and at one place by <paramref name="Within"/>. A section alone in its pass puts
/// its objects in the order <see cref="ObjectSection.PutOrder"/> gives.
/// </summary>
/// <param name="Pass">the pass, lower first</param>
/// <param name="Within">the order at one place among the sections of the pass</param>
/// <param name="ByVertex">the pass goes vertex by vertex, not cell by cell</param>
[ModApi(Since = "0.4")]
public readonly record struct PasteOrder(int Pass, int Within = 0, bool ByVertex = false);

/// <summary>
/// The keys of copied objects (<see cref="CopyObject.Key"/>): a registry key, or <c>#</c> and the entry's id for a type the copy
/// knows only by its id (a ground pattern or resource the registry lacks, the original's copy buffer read without its registry).
/// </summary>
[ModApi(Since = "0.4")]
public static class CopyKeys
{
    /// <summary>
    /// The key of the entry of an id: its registry key, or <c>#id</c> when the registry has no such entry.
    /// </summary>
    public static string OfId(Registry? registry, string kind, int id) =>
        registry is not null && registry.TryGetById(kind, id, out var e) ? e.Key : "#" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The entry a key names in a kind, or null.
    /// </summary>
    public static RegistryEntry? Entry(Registry? registry, string kind, string key)
    {
        if (registry is null) return null;
        if (IdIn(key) is { } id) return registry.TryGetById(kind, id, out var byId) ? byId : null;
        return registry.TryGet(kind, key, out var e) ? e : null;
    }

    /// <summary>
    /// The id a key names: the number of a <c>#id</c> key, else the entry's id; null when neither.
    /// </summary>
    public static int? Id(Registry? registry, string kind, string key) => IdIn(key) ?? Entry(registry, kind, key)?.Id;

    static int? IdIn(string key) =>
        key.Length > 1 && key[0] == '#' && int.TryParse(key.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : null;
}

/// <summary>
/// What a capture asks of each section (<see cref="ObjectSection.Capture"/>): the world, the copied cells and vertices, each with the
/// offset it is kept at (a place read for several targets, as Mirror's resampling reads one, comes once per target), and where the
/// section's objects go.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CopyCapture
{
    readonly List<CopyObject> into = new();

    internal CopyCapture(World world, IReadOnlyList<(MapPos Cell, int X, int Y)> cells, IReadOnlyList<(FinePos Vertex, int X, int Y)> vertices)
    {
        World = world;
        Cells = cells;
        Vertices = vertices;
    }

    /// <summary>The world the copy is read from.</summary>
    public World World { get; }

    /// <summary>The world in set-up mode, for its queries.</summary>
    public MapEditing Edit => field ??= new MapEditing(World);

    /// <summary>The registry the world's types are entries of.</summary>
    public Registry? Registry => World.Registry;

    /// <summary>The copied cells in the copy's order, each with the offset of its sample vertex in the copy.</summary>
    public IReadOnlyList<(MapPos Cell, int X, int Y)> Cells { get; }

    /// <summary>The copied vertices in the copy's order, each with its offset in the copy.</summary>
    public IReadOnlyList<(FinePos Vertex, int X, int Y)> Vertices { get; }

    /// <summary>
    /// Keeps an object of the section in the copy.
    /// </summary>
    public void Add(CopyObject o) => into.Add(o);

    internal List<CopyObject> Take()
    {
        var all = into.ToList();
        into.Clear();
        return all;
    }
}

/// <summary>
/// A paste as each section sees it (<see cref="ObjectSection.Put"/>): the world in set-up mode with an edit open, the copy, the
/// options, where an offset of the copy lands, the cell or vertex an object lands on when the paste reaches it, how directions turn,
/// and whose the buildings and ships become.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CopyPaste
{
    readonly Func<int, int, FinePos> target;
    readonly HashSet<MapPos> reached;
    readonly Func<FinePos, bool> isReached;

    internal CopyPaste(MapEditing edit, MapCopy copy, PasteOptions options, PlacedPaste placed, DirectionTurn turn,
        Func<int, int, FinePos> target, HashSet<MapPos> reached, Func<FinePos, bool> isReached)
    {
        Edit = edit;
        Copy = copy;
        Options = options;
        Placed = placed;
        Turn = turn;
        this.target = target;
        this.reached = reached;
        this.isReached = isReached;
    }

    /// <summary>The world in set-up mode, an edit open.</summary>
    public MapEditing Edit { get; }

    /// <summary>The registry the copy's keys name entries of.</summary>
    public Registry? Registry => Edit.World.Registry;

    /// <summary>The copy put down.</summary>
    public MapCopy Copy { get; }

    /// <summary>What is put down.</summary>
    public PasteOptions Options { get; }

    /// <summary>Whose the buildings and ships become, whether the format holds them, and what found no place.</summary>
    public PlacedPaste Placed { get; }

    /// <summary>How the objects' directions turn.</summary>
    public DirectionTurn Turn { get; }

    /// <summary>
    /// The vertex an offset of the copy lands on (it may lie outside the map).
    /// </summary>
    public FinePos Target(int x, int y) => target(x, y);

    /// <summary>
    /// The cell an object on a cell lands on, when the paste brings it there: the cell of its target in the map, holding a vertex
    /// the paste reaches; else null.
    /// </summary>
    public MapPos? CellOf(CopyObject o)
    {
        var cell = HexGrid.CellOfVertex(target(o.X, o.Y));
        return Edit.Map.InMap(cell) && reached.Contains(cell) ? cell : null;
    }

    /// <summary>
    /// The vertex an object on a vertex lands on, when it lies in the vertex grid and the paste reaches it; else null.
    /// </summary>
    public FinePos? VertexOf(CopyObject o)
    {
        var v = target(o.X, o.Y);
        return Edit.Map.InVertexGrid(v) && isReached(v) ? v : null;
    }

    /// <summary>
    /// Whether the paste reaches a cell (one of its vertices that the copy brings lands in it).
    /// </summary>
    public bool Reaches(MapPos cell) => reached.Contains(cell);

    /// <summary>
    /// The player slot an object of <paramref name="slot"/> goes to when it lands on a cell (<see cref="PlacedPaste.Owner"/>, else
    /// <see cref="PasteOptions.OwnerOf"/>).
    /// </summary>
    public int OwnerAt(int slot, MapPos cell) => Placed.Owner?.Invoke(slot, cell) ?? Options.OwnerOf(Edit, slot, cell);
}

/// <summary>
/// What a section takes away before a paste puts its objects down (<see cref="ObjectSection.Clear"/>): with
/// <see cref="PasteOptions.Replace"/> what is on the places a copy brings, never on the ground beside them; for Mirror
/// (<see cref="Whole"/>) everything of the types taken on the part a copy writes.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CopyClear
{
    readonly Dictionary<string, object> shared = new(StringComparer.Ordinal);

    internal CopyClear(MapEditing edit, PasteOptions options, IReadOnlyCollection<MapPos> cells, IReadOnlyCollection<FinePos> vertices,
        Func<MapPos, bool> holds, bool whole)
    {
        Edit = edit;
        Options = options;
        Cells = cells;
        Vertices = vertices;
        Holds = holds;
        Whole = whole;
    }

    /// <summary>The world in set-up mode, an edit open.</summary>
    public MapEditing Edit { get; }

    /// <summary>The registry of the world's types.</summary>
    public Registry? Registry => Edit.World.Registry;

    /// <summary>What the paste puts down: its sections switched on and the types it takes.</summary>
    public PasteOptions Options { get; }

    /// <summary>The cells cleared, in the copy's order.</summary>
    public IReadOnlyCollection<MapPos> Cells { get; }

    /// <summary>The vertices cleared, in the copy's order.</summary>
    public IReadOnlyCollection<FinePos> Vertices { get; }

    /// <summary>
    /// Whether a cell lies in what is cleared: for an object on several cells (a building), Replace asks any of its cells, Mirror
    /// its anchor.
    /// </summary>
    public Func<MapPos, bool> Holds { get; }

    /// <summary>
    /// Whether the clear takes everything of the taken types on its places (Mirror's part), not only what Replace takes.
    /// </summary>
    public bool Whole { get; }

    /// <summary>
    /// A value the sections of one clear share, made by the first that asks (the doodads of both classes, decided together).
    /// </summary>
    public T Shared<T>(string key, Func<T> make) where T : class
    {
        if (shared.TryGetValue(key, out var v)) return (T)v;
        var made = make();
        shared[key] = made;
        return made;
    }
}
