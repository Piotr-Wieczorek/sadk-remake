using System.Diagnostics;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// An overlay drawn cell by cell (docs/remake/map-editor.md §3, View), in blocks of <see cref="BlockSide"/> × <see cref="BlockSide"/>
/// cells, each one mesh: an edit marks the blocks of the cells it changed (grown by <see cref="Margin"/>, for marks that depend on
/// their neighbours), and the marked blocks are drawn again over the next frames, a few milliseconds a frame, so a stroke never
/// waits for the whole map. <see cref="Draw"/> says what a cell gets.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class BlockOverlay : IEditorOverlay
{
    /// <summary>
    /// A block's side in cells.
    /// </summary>
    public const int BlockSide = 16;

    /// <summary>
    /// How long a frame may draw blocks, in milliseconds (one block at least).
    /// </summary>
    public const double FrameBudgetMs = 6;

    readonly OverlayNode node = new();
    readonly Dictionary<(int X, int Y), MeshInstance3D> meshes = new();
    readonly HashSet<(int X, int Y)> dirty = new();
    readonly int columns, rows;

    protected BlockOverlay(EditorContext context, string name, int margin = 0)
    {
        Context = context;
        Margin = margin;
        node.Name = name;
        columns = (context.Map.Width + BlockSide - 1) / BlockSide;
        rows = (context.Map.Height + BlockSide - 1) / BlockSide;
        node.Frame = _ => DrawDirty();
        Mark(GridRect.All(context.Map.Width, context.Map.Height));
    }

    protected EditorContext Context { get; }

    /// <summary>
    /// How many cells around a changed cell may show another mark after the change.
    /// </summary>
    protected int Margin { get; }

    public Node3D Node => node;

    /// <summary>
    /// What a cell of the map gets: drawn into the block's mesh.
    /// </summary>
    protected abstract void Draw(MapPos cell, OverlayMesh mesh);

    /// <summary>
    /// Called before a frame's blocks are drawn (a cheap check the drawing needs, once).
    /// </summary>
    protected virtual void BeforeDrawing() { }

    public virtual void MapChanged(GridRect cells) => Mark(cells);

    void Mark(GridRect cells)
    {
        if (cells.IsEmpty) return;
        int w = Context.Map.Width, h = Context.Map.Height;
        var r = new GridRect(cells.X0 - Margin, cells.Y0 - Margin, cells.X1 + Margin, cells.Y1 + Margin).Clamp(w, h);
        if (r.IsEmpty) return;
        for (int by = r.Y0 / BlockSide; by <= r.Y1 / BlockSide && by < rows; by++)
            for (int bx = r.X0 / BlockSide; bx <= r.X1 / BlockSide && bx < columns; bx++)
                dirty.Add((bx, by));
    }

    /// <summary>
    /// Every block marked to be drawn again.
    /// </summary>
    public void Redraw() => Mark(GridRect.All(Context.Map.Width, Context.Map.Height));

    void DrawDirty()
    {
        if (dirty.Count == 0) return;
        BeforeDrawing();
        var clock = Stopwatch.StartNew();
        // the blocks nearest the camera's focus first, so what the user looks at follows the edit at once
        var focus = Context.Camera.Focus;
        var order = dirty.OrderBy(b =>
        {
            var c = Context.Geometry.CellCenter(new MapPos(Math.Min(b.X * BlockSide + BlockSide / 2, Context.Map.Width - 1),
                Math.Min(b.Y * BlockSide + BlockSide / 2, Context.Map.Height - 1)));
            return (c.X - focus.X) * (c.X - focus.X) + (c.Z - focus.Z) * (c.Z - focus.Z);
        }).ToList();
        foreach (var b in order)
        {
            dirty.Remove(b);
            DrawBlock(b);
            if (clock.Elapsed.TotalMilliseconds > FrameBudgetMs) break;
        }
    }

    void DrawBlock((int X, int Y) b)
    {
        if (meshes.Remove(b, out var old)) old.QueueFree();
        var mesh = new OverlayMesh(Context.Geometry);
        int x1 = Math.Min(b.X * BlockSide + BlockSide, Context.Map.Width), y1 = Math.Min(b.Y * BlockSide + BlockSide, Context.Map.Height);
        for (int y = b.Y * BlockSide; y < y1; y++)
            for (int x = b.X * BlockSide; x < x1; x++)
                Draw(new MapPos(x, y), mesh);
        if (mesh.Build() is { } built)
        {
            meshes[b] = built;
            node.AddChild(built);
        }
    }

    public virtual void Dispose()
    {
        dirty.Clear();
        meshes.Clear();
        node.Frame = null;
    }
}
