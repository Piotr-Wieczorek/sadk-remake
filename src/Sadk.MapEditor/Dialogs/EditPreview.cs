using System.Diagnostics;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Dialogs;

/// <summary>
/// What an Edit dialog's Collect found (docs/remake/map-editor.md §3.6, §3.7: "Collect counts and shows them"): the places it would
/// change, each in a colour (a rule's, a swap's), cells of the logical grid and vertices of the detailed grid, and a line that says
/// what was found. The dialog draws them on the map (<see cref="PreviewMarks"/>) until Apply, Close or an edit of the map.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditPreview
{
    /// <summary>
    /// Above this many vertices the preview shows the cells they lie in instead (one mark per cell, in the colour of its first
    /// vertex): a whole map's detailed grid has sixteen vertices per cell, too many to draw one by one.
    /// </summary>
    public const int VertexLimit = 100_000;

    /// <summary>
    /// The cells found, each with its colour (alpha as drawn).
    /// </summary>
    public List<(MapPos Cell, Color Colour)> Cells { get; } = new();

    /// <summary>
    /// The vertices found, each with its colour.
    /// </summary>
    public List<(FinePos Vertex, Color Colour)> Vertices { get; } = new();

    /// <summary>
    /// What was found, in words (a text, already fetched); empty: the dialog says how many places.
    /// </summary>
    public string Text { get; set; } = "";

    /// <summary>
    /// How many places were found.
    /// </summary>
    public int Count => Cells.Count + Vertices.Count;

    public void Add(MapPos cell, Color colour) => Cells.Add((cell, colour));

    public void Add(FinePos vertex, Color colour) => Vertices.Add((vertex, colour));
}

/// <summary>
/// An <see cref="EditPreview"/> drawn on the map: a hexagon per cell (<see cref="OverlayMesh.Hex"/>) and a small one per vertex
/// (<see cref="OverlayMesh.VertexHex"/>), in blocks of <see cref="BlockSide"/> cells drawn a few milliseconds a frame (the blocks
/// nearest the camera's focus first), so collecting over a large map never stalls the editor. Under <see cref="EditorContext.Marks"/>;
/// never part of the map.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PreviewMarks : IDisposable
{
    /// <summary>
    /// A block's side in cells.
    /// </summary>
    public const int BlockSide = 32;

    readonly EditorContext context;
    readonly OverlayNode node = new() { Name = "EditPreview" };
    readonly Dictionary<(int X, int Y), (List<(MapPos, Color)> Cells, List<(FinePos, Color)> Vertices)> blocks = new();
    readonly List<(int X, int Y)> waiting;

    public PreviewMarks(EditorContext context, EditPreview preview)
    {
        this.context = context;
        int w = context.Map.Width, h = context.Map.Height;
        (List<(MapPos, Color)>, List<(FinePos, Color)>) Block(MapPos cell)
        {
            var key = (cell.X / BlockSide, cell.Y / BlockSide);
            if (!blocks.TryGetValue(key, out var b)) blocks[key] = b = (new(), new());
            return b;
        }
        foreach (var (cell, colour) in preview.Cells)
            if (cell.X >= 0 && cell.Y >= 0 && cell.X < w && cell.Y < h) Block(cell).Item1.Add((cell, colour));
        bool fold = preview.Vertices.Count > EditPreview.VertexLimit;
        var folded = fold ? new HashSet<MapPos>() : null;
        foreach (var (v, colour) in preview.Vertices)
        {
            var cell = HexGrid.NearestCell(v, w, h);
            if (folded is null) Block(cell).Item2.Add((v, colour));
            else if (folded.Add(cell)) Block(cell).Item1.Add((cell, colour));
        }
        var focus = context.Camera.Focus;
        waiting = blocks.Keys.OrderBy(b =>
        {
            var c = context.Geometry.CellCenter(new MapPos(Math.Min(b.X * BlockSide + BlockSide / 2, w - 1), Math.Min(b.Y * BlockSide + BlockSide / 2, h - 1)));
            return (c.X - focus.X) * (c.X - focus.X) + (c.Z - focus.Z) * (c.Z - focus.Z);
        }).ToList();
        node.Frame = _ => DrawSome();
        context.Marks.AddChild(node);
    }

    /// <summary>
    /// Whether every block is drawn.
    /// </summary>
    public bool Complete => waiting.Count == 0;

    void DrawSome()
    {
        if (waiting.Count == 0) return;
        var clock = Stopwatch.StartNew();
        while (waiting.Count > 0)
        {
            var key = waiting[0];
            waiting.RemoveAt(0);
            var (cells, vertices) = blocks[key];
            var mesh = new OverlayMesh(context.Geometry);
            foreach (var (cell, colour) in cells) mesh.Hex(cell, colour);
            foreach (var (v, colour) in vertices) mesh.VertexHex(v, colour);
            if (mesh.Build() is { } built)
            {
                built.SortingOffset = 1;
                node.AddChild(built);
            }
            if (clock.Elapsed.TotalMilliseconds > BlockOverlay.FrameBudgetMs) break;
        }
    }

    public void Dispose()
    {
        node.Frame = null;
        waiting.Clear();
        if (GodotObject.IsInstanceValid(node)) node.QueueFree();
    }
}
