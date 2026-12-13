using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <remarks>
/// The drawn cliffs a copy carries (docs/remake/map-editor.md §4.3, Cliff mode: Copy, Rotate and Mirror carry them, as Resize map
/// does): each edge between two copied cells that a cliff is drawn on, kept as the two cells' places, so it lands between the
/// cells those places land on, turned over, turned or mirrored with them.
/// </remarks>
public sealed partial class MapCopy
{
    /// <summary>
    /// The drawn cliffs between the copied cells (<see cref="CliffMarks"/>): each edge as its two cells' sample vertices' offsets, in
    /// the copy's places (<see cref="Cells"/>).
    /// </summary>
    public List<CopyEdge> Edges { get; } = new();

    // the marked edges between the copied cells, each cell with its place in the copy
    void CaptureCliffs(CliffMarks? marks, IEnumerable<(MapPos Cell, (int X, int Y) At)> cells)
    {
        if (marks is null || marks.Count == 0) return;
        var list = cells.ToList();
        var at = new Dictionary<MapPos, (int X, int Y)>();
        foreach (var (cell, place) in list) at.TryAdd(cell, place);
        foreach (var (cell, a) in list)
            for (int dir = 0; dir < 3; dir++)
                if (at.TryGetValue(HexGrid.Step(cell, dir), out var b) && marks.IsMarked(cell, dir)) Edges.Add(new CopyEdge(a.X, a.Y, b.X, b.Y));
    }

    // the marked edges a mirror's targets take: two neighbouring targets whose sources are neighbours with a drawn cliff between
    void CapturePairCliffs(CliffMarks? marks, IEnumerable<(MapPos Target, MapPos Source)> pairs)
    {
        if (marks is null || marks.Count == 0) return;
        var list = pairs.ToList();
        var source = new Dictionary<MapPos, MapPos>();
        foreach (var (t, s) in list) source.TryAdd(t, s);
        foreach (var (t, s) in list)
            for (int dir = 0; dir < 3; dir++)
            {
                var t2 = HexGrid.Step(t, dir);
                if (!source.TryGetValue(t2, out var s2) || !marks.IsMarked(s, s2)) continue;
                var (a, b) = (t.SampleVertex, t2.SampleVertex);
                Edges.Add(new CopyEdge(a.X, a.Y, b.X, b.Y));
            }
    }

    /// <summary>
    /// The direction from a cell to a neighbour (0..5), or −1 when they are no neighbours.
    /// </summary>
    public static int DirectionTo(MapPos from, MapPos to)
    {
        for (int dir = 0; dir < 6; dir++)
            if (HexGrid.Step(from, dir) == to) return dir;
        return -1;
    }

    // the copy's cliffs put down between the cells it brings (Target: a place's target vertex), as one change of the open edit; with
    // replace the cliffs among those cells go first, so the target holds the copy's alone
    int PutCliffs(MapEditing edit, CliffMarks marks, bool replace, Func<int, int, FinePos> target, HashSet<MapPos> cells)
    {
        var change = new CliffChange(marks);
        int done = 0;
        if (replace)
            foreach (var c in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
                for (int dir = 0; dir < 3; dir++)
                    if (cells.Contains(HexGrid.Step(c, dir)) && marks.Set(c, dir, false, change)) done++;
        foreach (var e in Edges)
        {
            var a = HexGrid.CellOfVertex(target(e.AX, e.AY));
            var b = HexGrid.CellOfVertex(target(e.BX, e.BY));
            if (!cells.Contains(a) || !cells.Contains(b) || DirectionTo(a, b) is not (>= 0 and var dir)) continue;
            if (marks.Set(a, dir, true, change)) done++;
        }
        if (!change.IsEmpty) edit.Note(change);
        return done;
    }

    /// <summary>
    /// Takes the drawn cliffs between the given cells away inside the open edit (Mirror's copies replace what their parts hold); returns
    /// how many went.
    /// </summary>
    public static int ClearCliffs(MapEditing edit, CliffMarks marks, IReadOnlySet<MapPos> cells)
    {
        if (marks.Count == 0) return 0;
        var change = new CliffChange(marks);
        int done = 0;
        foreach (var c in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
            for (int dir = 0; dir < 3; dir++)
                if (cells.Contains(HexGrid.Step(c, dir)) && marks.Set(c, dir, false, change)) done++;
        if (!change.IsEmpty) edit.Note(change);
        return done;
    }

    XElement[] EdgesXml() => Edges.Select(e => new XElement("E", new XAttribute("ax", e.AX), new XAttribute("ay", e.AY),
        new XAttribute("bx", e.BX), new XAttribute("by", e.BY))).ToArray();

    void ReadEdges(XElement root)
    {
        static int I(XElement e, string name) => int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        foreach (var e in root.Elements("E")) Edges.Add(new CopyEdge(I(e, "ax"), I(e, "ay"), I(e, "bx"), I(e, "by")));
    }
}

/// <summary>
/// A drawn cliff a copy carries (<see cref="MapCopy.Edges"/>): the edge between two neighbouring copied cells, each cell by its sample
/// vertex's offset in the copy.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyEdge(int AX, int AY, int BX, int BY);
