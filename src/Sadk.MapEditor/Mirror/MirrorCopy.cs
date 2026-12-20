using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// One copy of a part of the map onto another (docs/remake/map-editor.md §3.4: a copy of "Make the map fair", or a part turned
/// over): the places it writes, each with the place it takes its values from, and how the objects of its source part move.
/// Made by <see cref="MirrorPlan.Make"/> and <see cref="PartTurn.Make"/>, put down by <see cref="MirrorApply.Run"/>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MirrorCopy
{
    /// <summary>The part the copy writes (a <see cref="MirrorPlan"/>'s part index; 0 for a part turned over).</summary>
    public int Part { get; init; }

    /// <summary>The vertices the copy writes, each with the vertex whose height and doodad it takes.</summary>
    public List<(FinePos Target, FinePos Source)> Vertices { get; } = new();

    /// <summary>The cells the copy writes, each with the cell whose values it takes.</summary>
    public List<(MapPos Target, MapPos Source)> Cells { get; } = new();

    /// <summary>Whether a cell lies in the part the copy's objects (start positions, harbours, routes) come from.</summary>
    public required Func<MapPos, bool> InSource { get; init; }

    /// <summary>Whether a cell lies in the part the copy replaces: its start positions and harbours give way to the copy's.</summary>
    public required Func<MapPos, bool> InTarget { get; init; }

    /// <summary>Where a cell of the source part lands (it may lie outside the map).</summary>
    public required Func<MapPos, MapPos> Forward { get; init; }

    /// <summary>
    /// The player numbers (1 and up) of the copied start positions, one per start position of the source part in their order; a
    /// number sorts the start positions after the Apply (<see cref="MirrorApply"/>). Null: the copy makes no start positions.
    /// </summary>
    public IReadOnlyList<int>? Numbers { get; set; }
}

/// <summary>
/// What a mirror applies to besides Copy's layers (docs/remake/map-editor.md §3.4, "What it applies to"): the rows of the table
/// that are not layers of <c>PasteOptions</c>: the start positions and the harbours, whose work is inside the Apply's steps
/// (<see cref="MirrorApply.Run"/>), the seam, and the rows that are entries (<see cref="MirrorRowKinds.Registry"/>), each on or off.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MirrorRows
{
    /// <summary>Start positions: one per copy, numbered by the players table.</summary>
    public bool Starts { get; set; } = true;

    /// <summary>Harbours and ship routes: the harbours at the mirrored place and facing, the routes between the copied harbours.</summary>
    public bool Harbours { get; set; } = true;

    /// <summary>
    /// Whether a row of <see cref="MirrorRowKinds.Registry"/> is on (the environment zones, a mod's): as the map maker set it, else
    /// as the row is at first (<see cref="MirrorRow.OnAtFirst"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsOn(MirrorRow row) => on.TryGetValue(row.Id, out bool v) ? v : row.OnAtFirst;

    /// <summary>
    /// Sets a row of <see cref="MirrorRowKinds.Registry"/> on or off by its id.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Set(string row, bool value) => on[row] = value;

    readonly Dictionary<string, bool> on = new(StringComparer.Ordinal);

    /// <summary>
    /// How many cells from a copy's border the heights are smoothed (<see cref="MirrorSeam"/>), where a turned copy meets its
    /// original with a step; 0 (at first) smooths nothing.
    /// </summary>
    public int Seam { get; set => field = Math.Max(0, value); }

    /// <summary>
    /// The numbers of the start positions that stay (their index in the list before → their number), which sort them among the
    /// copies' (<see cref="MirrorCopy.Numbers"/>); a start position not named sorts after every numbered one, in its old order.
    /// </summary>
    public Dictionary<int, int> Kept { get; } = new();
}

/// <summary>
/// What an Apply did (<see cref="MirrorApply.Run"/>): how many things were put down and what was left out, each with a text key
/// and the cell it is about.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MirrorReport
{
    /// <summary>How many heights, cells and objects were changed.</summary>
    public int Done { get; set; }

    /// <summary>What was left out: a text key (taking the cell's x and y) and the cell.</summary>
    public List<(string Text, MapPos Cell)> LeftOut { get; } = new();
}
