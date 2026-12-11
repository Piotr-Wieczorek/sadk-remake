using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// "Turn a part over" (docs/remake/map-editor.md §3.4; DnG's "Flipping": a range of cells from X and Y to X and Y, flip x, flip y,
/// an offset): the cells of a rectangle turned over from left to right, from top to bottom or both, and put back where they were or
/// with their centre on another cell. The remake's own tool (the original editor's copy flips a copy it puts down elsewhere,
/// <c>MapEditor_PasteCell</c> S 00601300, ported as Copy's flips, <c>MapCopy.Turned</c>). Godot-free.
/// <para>
/// <b>On the lattice</b> the turn is about the centre cell's sample vertex (the rectangle's middle cell), which keeps it exact
/// (<see cref="LatticeMap.OnCells"/>): from left to right <c>X → 2·Xc − X</c>, from top to bottom <c>Y → 2·Yc − Y</c>. A
/// rectangle of cells is no rectangle in the plane (its odd rows lie half a cell to the right), so turned over from left to right
/// and put back, the rows of the centre row's kind land on the rectangle (exactly when its width is odd) and the rows of the other
/// kind one cell aside (to the left when the centre row is even, to the right when it is odd). From top to bottom it lands on the
/// rectangle when it has an odd number of rows, else one row towards the smaller y [PROVEN by <c>MirrorTests</c>].
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PartTurn
{
    /// <summary>The rectangle's first cell (the smaller x and y).</summary>
    public MapPos From { get; set; }

    /// <summary>The rectangle's last cell (the larger x and y), inclusive.</summary>
    public MapPos To { get; set; }

    /// <summary>Turned over from left to right.</summary>
    public bool FlipX { get; set; } = true;

    /// <summary>Turned over from top to bottom.</summary>
    public bool FlipY { get; set; }

    /// <summary>The cell the rectangle's centre cell lands on; null: back where it was.</summary>
    public MapPos? At { get; set; }

    /// <summary>The rectangle's middle cell, the turn's centre.</summary>
    public MapPos Centre => new((From.X + To.X) / 2, (From.Y + To.Y) / 2);

    /// <summary>Whether a cell lies in the rectangle.</summary>
    public bool Contains(MapPos c) => c.X >= From.X && c.X <= To.X && c.Y >= From.Y && c.Y <= To.Y;

    /// <summary>
    /// The map of the turn: about the centre cell, turned over as set, then moved so the centre lands on <see cref="At"/>.
    /// </summary>
    public LatticeMap Map
    {
        get
        {
            var (cx, cy) = LatticeMap.Half(Centre);
            var (ax, ay) = LatticeMap.Half(At ?? Centre);
            return new LatticeMap(FlipX ? -1 : 1, FlipX ? 2 * cx : 0, FlipY ? -1 : 1, FlipY ? 2 * cy : 0)
                .Then(new LatticeMap(1, ax - cx, 1, ay - cy));
        }
    }

    /// <summary>
    /// The cells the part lands on, in the map of <paramref name="width"/> × <paramref name="height"/> cells (the frame drawn on the
    /// map).
    /// </summary>
    public IEnumerable<MapPos> Landing(int width, int height)
    {
        var m = Map;
        for (int y = From.Y; y <= To.Y; y++)
            for (int x = From.X; x <= To.X; x++)
            {
                var t = m.Apply(new MapPos(x, y));
                if (t.X >= 0 && t.Y >= 0 && t.X < width && t.Y < height) yield return t;
            }
    }

    /// <summary>
    /// The copy the turn puts down (<see cref="MirrorApply.Run"/>): the rectangle's cells and their vertices
    /// (<see cref="HexGrid.CellOfVertex"/>) at their turned places in the map. Put back in place, the start positions in the
    /// rectangle move with it; put elsewhere, the start positions are copied as new players after the last.
    /// </summary>
    /// <param name="width">the map's width in cells</param>
    /// <param name="height">the map's height in cells</param>
    /// <param name="vertexWidth">the vertex grid's width</param>
    /// <param name="vertexHeight">the vertex grid's height</param>
    /// <param name="starts">the start positions before the turn</param>
    public MirrorCopy Make(int width, int height, int vertexWidth, int vertexHeight, IReadOnlyList<MapPos> starts)
    {
        var m = Map;
        var landing = Landing(width, height).ToHashSet();
        var copy = new MirrorCopy
        {
            InSource = Contains,
            InTarget = landing.Contains,
            Forward = m.Apply,
        };
        for (int y = From.Y; y <= To.Y; y++)
            for (int x = From.X; x <= To.X; x++)
            {
                var c = new MapPos(x, y);
                if (c.X < 0 || c.Y < 0 || c.X >= width || c.Y >= height) continue;
                var t = m.Apply(c);
                if (t.X >= 0 && t.Y >= 0 && t.X < width && t.Y < height) copy.Cells.Add((t, c));
                var s = c.SampleVertex;
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        var v = new FinePos(s.X + i, s.Y + j);
                        var tv = m.Apply(v);
                        if (v.X < vertexWidth && v.Y < vertexHeight && tv.X >= 0 && tv.Y >= 0 && tv.X < vertexWidth && tv.Y < vertexHeight)
                            copy.Vertices.Add((tv, v));
                    }
            }
        bool inPlace = At is null || At == Centre;
        var moved = starts.Select((s, i) => (s, i)).Where(p => Contains(p.s)).ToList();
        copy.Numbers = inPlace ? moved.Select(p => p.i).ToList() : moved.Select((_, j) => starts.Count + j).ToList();
        return copy;
    }

    /// <summary>
    /// The rows of the start positions that stay for <see cref="MirrorRows.Kept"/>: every one keeps its place in the order.
    /// </summary>
    public static void KeepOrder(MirrorRows rows, int starts)
    {
        rows.Kept.Clear();
        for (int i = 0; i < starts; i++) rows.Kept[i] = i;
    }
}
