using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The cliffs drawn on an open map (docs/remake/map-editor.md §4.3, Cliff mode): lines on the edges between cells that the
/// editor's tools do not reach across (<see cref="CliffReach"/>): raising the ground on one side leaves the other side alone.
/// They are the editor's alone: they change no height and nothing else in the world, the game never reads them, and they are
/// kept in the editor's file beside the map (<see cref="MapEditorParts.Sidecar"/>). The game's own cliff cells (bit 0x40) stay
/// derived from the slopes (<see cref="GridBitPasses"/>). The remake's own tool: the original's editor has none.
/// <para>
/// An edge is stored once, at the cell it leaves in direction 0, 1 or 2 (east, the two upper ones; map-format.md §5.1): the
/// edge of a cell in direction 3, 4 or 5 is its neighbour's in direction 0, 1 or 2. An edge on the map's border has no cell
/// on its other side and cannot be marked. The marks belong to the session (<see cref="EditorSession.Cliffs"/>), so an edit's
/// undo finds them after the view was built again.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CliffMarks
{
    readonly byte[] edges;
    bool coast;
    bool stop = true;

    public CliffMarks(int width, int height)
    {
        Width = width;
        Height = height;
        edges = new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// How many edges are marked.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Whether the drawn cliffs stop the tools (on at first). Off, every tool reaches its whole disc and the lines stay drawn.
    /// </summary>
    public bool CliffsStop
    {
        get => stop;
        set
        {
            if (value == stop) return;
            stop = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Whether the coast (an edge between a water cell and a land cell, bit 0x4) stops the tools as a drawn cliff does, without
    /// being drawn (off at first).
    /// </summary>
    public bool CoastIsCliff
    {
        get => coast;
        set
        {
            if (value == coast) return;
            coast = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The marks or a switch changed.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Whether nothing stops the tools: no switch on, or nothing to stop at.
    /// </summary>
    public bool Free => !coast && (!stop || Count == 0);

    /// <summary>
    /// The stored form of the edge of <paramref name="cell"/> in direction <paramref name="dir"/> (0..5): the cell it is kept
    /// at and its direction there (0..2); none when the edge lies on the map's border.
    /// </summary>
    public (MapPos Cell, int Dir)? Edge(MapPos cell, int dir)
    {
        var n = HexGrid.Step(cell, dir);
        if (!In(cell) || !In(n)) return null;
        return dir < 3 ? (cell, dir) : (n, dir - 3);
    }

    /// <summary>
    /// Whether the edge of <paramref name="cell"/> in direction <paramref name="dir"/> (0..5) is marked.
    /// </summary>
    public bool IsMarked(MapPos cell, int dir) =>
        Edge(cell, dir) is { } e && (edges[Index(e.Cell)] & (1 << e.Dir)) != 0;

    /// <summary>
    /// Whether the edge between two neighbouring cells is marked (false for cells that are not neighbours).
    /// </summary>
    public bool IsMarked(MapPos a, MapPos b)
    {
        for (int dir = 0; dir < 6; dir++)
            if (HexGrid.Step(a, dir) == b) return IsMarked(a, dir);
        return false;
    }

    /// <summary>
    /// Whether a tool is stopped between two neighbouring cells: their edge is marked and <see cref="CliffsStop"/> is on, or the
    /// coast counts as a cliff and one of them is water and the other is not. Cells that are not neighbours are never stopped.
    /// </summary>
    public bool Stops(MapPos a, MapPos b, Func<MapPos, bool> isWater)
    {
        if (a == b) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            if (HexGrid.Step(a, dir) != b) continue;
            if (stop && IsMarked(a, dir)) return true;
            return coast && In(a) && In(b) && isWater(a) != isWater(b);
        }
        return false;
    }

    /// <summary>
    /// Every marked edge, as its stored form (row by row, then direction).
    /// </summary>
    public IEnumerable<(MapPos Cell, int Dir)> Marked()
    {
        for (int i = 0; i < edges.Length; i++)
        {
            if (edges[i] == 0) continue;
            for (int d = 0; d < 3; d++)
                if ((edges[i] & (1 << d)) != 0) yield return (new MapPos(i % Width, i / Width), d);
        }
    }

    /// <summary>
    /// Marks or clears an edge (<paramref name="cell"/>, <paramref name="dir"/> 0..5); the change goes into
    /// <paramref name="change"/> when given, so the edit undoes it. False when nothing changed.
    /// </summary>
    public bool Set(MapPos cell, int dir, bool on, CliffChange? change = null)
    {
        if (Edge(cell, dir) is not { } e) return false;
        int i = Index(e.Cell);
        byte before = edges[i];
        byte after = (byte)(on ? before | (1 << e.Dir) : before & ~(1 << e.Dir));
        if (after == before) return false;
        Write(i, after);
        change?.Keep(i, before, after);
        Changed?.Invoke();
        return true;
    }

    internal void Write(int index, byte value)
    {
        Count += System.Numerics.BitOperations.PopCount(value) - System.Numerics.BitOperations.PopCount(edges[index]);
        edges[index] = value;
    }

    internal void RaiseChanged() => Changed?.Invoke();

    bool In(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;

    int Index(MapPos c) => c.Y * Width + c.X;

    // ── The editor's file beside the map ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The sidecar part's id (<see cref="MapEditorParts.Sidecar"/>).
    /// </summary>
    public const string SidecarId = "core.mapeditor.cliffs";

    /// <summary>
    /// The marks as the editor's file keeps them: <c>&lt;Cliffs coast="true|false"&gt;</c> with one <c>&lt;Edges&gt;</c> text of
    /// <c>x,y,bits</c> triples separated by spaces (bits: 1 east, 2 and 4 the two upper edges); null when there is nothing to
    /// keep.
    /// </summary>
    public XElement? ToXml()
    {
        if (Count == 0 && !coast) return null;
        var text = new StringBuilder();
        for (int i = 0; i < edges.Length; i++)
        {
            if (edges[i] == 0) continue;
            if (text.Length > 0) text.Append(' ');
            text.Append(CultureInfo.InvariantCulture, $"{i % Width},{i / Width},{edges[i]}");
        }
        return new XElement("Cliffs", new XAttribute("coast", coast ? "true" : "false"), new XElement("Edges", text.ToString()));
    }

    /// <summary>
    /// Reads the marks of <see cref="ToXml"/> back (replacing these); triples outside the map or malformed are skipped.
    /// </summary>
    public void FromXml(XElement part)
    {
        Array.Clear(edges);
        Count = 0;
        coast = string.Equals((string?)part.Attribute("coast"), "true", StringComparison.OrdinalIgnoreCase);
        foreach (var triple in ((string?)part.Element("Edges") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = triple.Split(',');
            if (f.Length != 3 || !int.TryParse(f[0], CultureInfo.InvariantCulture, out int x)
                || !int.TryParse(f[1], CultureInfo.InvariantCulture, out int y)
                || !byte.TryParse(f[2], CultureInfo.InvariantCulture, out byte bits)) continue;
            var c = new MapPos(x, y);
            if (!In(c)) continue;
            for (int d = 0; d < 3; d++)
                if ((bits & (1 << d)) != 0 && Edge(c, d) is not null) Write(Index(c), (byte)(edges[Index(c)] | (1 << d)));
        }
        Changed?.Invoke();
    }
}

/// <summary>
/// The marks an edit changed (<see cref="CliffMarks.Set"/>), as an undoable change of the edit (<see cref="MapEditing.Note"/>):
/// each changed cell's edge bits before its first change and after its last.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CliffChange(CliffMarks marks) : IEditChange
{
    readonly List<(int Index, byte Before, byte After)> cells = new();

    /// <summary>
    /// Whether the change holds anything.
    /// </summary>
    public bool IsEmpty => cells.Count == 0;

    internal void Keep(int index, byte before, byte after)
    {
        int at = cells.FindIndex(c => c.Index == index);
        if (at >= 0) cells[at] = (index, cells[at].Before, after);
        else cells.Add((index, before, after));
    }

    public void Undo(World world)
    {
        for (int i = cells.Count - 1; i >= 0; i--) marks.Write(cells[i].Index, cells[i].Before);
        marks.RaiseChanged();
    }

    public void Redo(World world)
    {
        foreach (var c in cells) marks.Write(c.Index, c.After);
        marks.RaiseChanged();
    }

    public long Bytes => 64 + cells.Count * 12L;
}
