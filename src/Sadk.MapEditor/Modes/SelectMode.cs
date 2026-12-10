using Core.Game.Map;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Select (M; docs/remake/map-editor.md §4.3): makes the selection that Fill, Swap objects, Mirror map, Resize map and the logical
/// editor work on (<see cref="EditorSession.Selection"/>). Drag a rectangle of cells to select it; with Shift the rectangle is
/// added to the selection, with Ctrl taken from it. Alt + click selects every cell connected to the clicked one that has its
/// texture (a magic wand; Shift and Ctrl add and take as with the rectangle). Esc clears the selection. The selection is drawn as
/// an outline on the ground in every mode (<see cref="SelectionOutline"/>); the rectangle being dragged is drawn as the outline
/// of its cells. The selection is not part of the map or of the history. A remake tool; the original has none.
/// </summary>
public sealed class SelectMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.select";

    static readonly Color White = new(1f, 1f, 1f);
    static readonly Color Dragged = new(0.55f, 0.85f, 1f);

    MapPos? from;
    MapPos to;
    MeshInstance3D? preview;
    Label? count;

    public SelectMode(EditorContext context) : base(context) => context.Session.Selection.Changed += ShowCount;

    public override string Help => "!core.mapeditor.select.help";

    protected override Color CursorColour => White;

    protected override MeshInstance3D? MakeCursor(EditorPoint at) =>
        CellOutline.Make(Context, new GridRect(at.Cell.X, at.Cell.Y, at.Cell.X, at.Cell.Y), c => c == at.Cell, White);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        count = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(count);
        var clear = new Button { Text = "!core.mapeditor.select.clear" };
        clear.Pressed += Clear;
        box.AddChild(clear);
        ShowCount();
        return box;
    }

    void ShowCount()
    {
        if (count is not null && IsInstanceValid(count))
            count.Text = string.Format(Locale.Fetch("!core.mapeditor.select.count"), Context.Session.Selection.Count);
    }

    static bool IsInstanceValid(GodotObject o) => GodotObject.IsInstanceValid(o);

    void Clear()
    {
        Context.Session.Selection.Clear();
        Context.Say("!core.mapeditor.select.cleared");
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            from = null;
            DropPreview();
            Clear();
            return true;
        }
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } b) return false;
        if (b.Pressed)
        {
            if (at is not { } p) return false;
            if (b.AltPressed)
            {
                Apply(Wand(Context.Map, p.Cell), b.ShiftPressed, b.CtrlPressed);
                return true;
            }
            from = to = p.Cell;
            DrawPreview();
            return true;
        }
        if (from is not { } start) return false;
        from = null;
        DropPreview();
        var r = Rect(start, to);
        Apply(Cells(r), b.ShiftPressed, b.CtrlPressed);
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (from is null || at is not { } p || p.Cell == to) return;
        to = p.Cell;
        DrawPreview();
    }

    // Shift adds, Ctrl takes away, neither replaces
    void Apply(IEnumerable<MapPos> cells, bool add, bool take)
    {
        var s = Context.Session.Selection;
        if (take) s.Set(cells, false);
        else
        {
            if (!add) s.Clear();
            s.Set(cells, true);
        }
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.select.count"), s.Count));
    }

    static GridRect Rect(MapPos a, MapPos b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    static IEnumerable<MapPos> Cells(GridRect r)
    {
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++) yield return new MapPos(x, y);
    }

    /// <summary>
    /// The magic wand: every cell connected to the clicked one (through neighbours) that has its texture, breadth first.
    /// </summary>
    public static List<MapPos> Wand(MapSystem map, MapPos start)
    {
        var result = new List<MapPos>();
        if (!map.InMap(start)) return result;
        int pattern = map.PatternAt(start);
        var seen = new bool[map.Width * map.Height];
        var queue = new Queue<MapPos>();
        seen[start.Y * map.Width + start.X] = true;
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            result.Add(cell);
            foreach (var n in HexGrid.Neighbours(cell))
            {
                if (!map.InMap(n) || seen[n.Y * map.Width + n.X] || map.PatternAt(n) != pattern) continue;
                seen[n.Y * map.Width + n.X] = true;
                queue.Enqueue(n);
            }
        }
        return result;
    }

    void DrawPreview()
    {
        DropPreview();
        if (from is not { } start) return;
        var r = Rect(start, to).Clamp(Context.Map.Width, Context.Map.Height);
        preview = CellOutline.Make(Context, r, r.Contains, Dragged);
        if (preview is not null) Context.Marks.AddChild(preview);
    }

    void DropPreview()
    {
        preview?.QueueFree();
        preview = null;
    }

    public override void Dispose()
    {
        Context.Session.Selection.Changed -= ShowCount;
        DropPreview();
        base.Dispose();
    }
}
