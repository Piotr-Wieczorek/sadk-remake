using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Modes;

/// <summary>
/// Cliff mode (K; docs/remake/map-editor.md §4.3; the maintainer, 2026-12-11): shapes the ground so that the game's own cliff
/// pass sees a cliff or no longer sees one (<see cref="CliffShaper"/>), so a cliff is part of the heights and every format keeps
/// it. Left drag uses the chosen tool, right drag the other; the change is made when the button is let go, one undo step.
/// <list type="bullet">
/// <item><b>Add cliff</b>: the drag draws the cliff's line along the edges between cells (the edge nearest to the cursor along
/// the way the mouse goes), shown in orange; let go, the side that is higher rises and the other sinks until every edge of the
/// line is a step of <see cref="Height"/> (on level ground the side left of the drag rises).</item>
/// <item><b>Remove cliff</b>: the drag gathers the cliffs within the radius of its way, shown in orange; let go, each becomes a
/// slope of at most <see cref="Slope"/>.</item>
/// </list>
/// The radius is how far behind the line the ground follows. The game's cliffs are drawn in red (<see cref="CliffOverlay"/>);
/// <b>Cliffs stop the tools</b> and <b>Coast as a cliff</b> set what the other tools do not reach across (<see cref="CliffReach"/>).
/// The remake's own mode: the original's editor has none.
/// </summary>
public sealed class CliffMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.cliffs";

    /// <summary>
    /// The step Add cliff makes (at least <see cref="CliffShaper.CliffStep"/>): 3000 at first.
    /// </summary>
    public static int Height { get; set; } = 3000;

    /// <summary>
    /// The step Remove cliff leaves (at most 2400): 1200 at first, a slope settlers walk.
    /// </summary>
    public static int Slope { get; set; } = 1200;

    static readonly Color Pending = new(1f, 0.6f, 0.15f);

    bool removing;
    int button;   // 0 none, 1 left, 2 right
    Vector3 last;
    Vector3 first;
    readonly List<(MapPos A, MapPos B, Vector2 Way, Vector2 Mid)> line = new();
    readonly HashSet<(MapPos, int)> taken = new();

    public CliffMode(EditorContext context) : base(context) { }

    public override bool HasRadius => true;

    public override string Help => "!core.mapeditor.cliffs.help";

    protected override Color CursorColour => CliffOverlay.Colour;

    public override Control? Options()
    {
        var box = new VBoxContainer();
        var group = new ButtonGroup();
        var add = new CheckBox { Text = "!core.mapeditor.cliffs.add", ButtonGroup = group, ButtonPressed = !removing };
        var remove = new CheckBox { Text = "!core.mapeditor.cliffs.remove", ButtonGroup = group, ButtonPressed = removing };
        add.Toggled += on => { if (on) { removing = false; RedrawCursor(); } };
        remove.Toggled += on => { if (on) { removing = true; RedrawCursor(); } };
        box.AddChild(add);
        box.AddChild(remove);
        box.AddChild(OptionRows.Slider("!core.mapeditor.cliffs.height", CliffShaper.CliffStep, 12000, () => Height, v => Height = v));
        box.AddChild(OptionRows.Slider("!core.mapeditor.cliffs.slope", 0, CliffShaper.CliffStep - 1, () => Slope, v => Slope = v));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        box.AddChild(OptionRows.Check("!core.mapeditor.cliffs.stop", Context.Cliffs.CliffsStop, on => Context.Cliffs.CliffsStop = on));
        box.AddChild(OptionRows.Check("!core.mapeditor.cliffs.coast", Context.Cliffs.CoastIsCliff, on => Context.Cliffs.CoastIsCliff = on));
        return box;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        int which = b.ButtonIndex == MouseButton.Left ? 1 : 2;
        if (b.Pressed)
        {
            if (at is not { } p || button != 0) return at is not null;
            button = which;
            line.Clear();
            taken.Clear();
            first = last = p.Position;
            Gather(p.Position, Vector2.Zero);
        }
        else if (which == button) Finish();
        return true;
    }

    // the tool the held button uses: the chosen one with the left button, the other with the right
    bool Adding => button == 2 ? removing : !removing;

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (button == 0 || at is not { } p) return;
        // along the way the mouse went since the last frame, a quarter of a cell at a time, so a fast drag leaves no gap
        float step = Context.Geometry.StepX / 4;
        var to = p.Position;
        var way = new Vector2(to.X - last.X, to.Z - last.Z);
        int n = (int)MathF.Ceiling(way.Length() / step);
        for (int i = 1; i <= n; i++) Gather(last.Lerp(to, i / (float)n), way);
        if (n > 0) RedrawCursor();
        last = to;
    }

    // the edges at a point of the way: the nearest edge while adding, the cliffs within the radius while removing
    void Gather(Vector3 at, Vector2 way)
    {
        if (Adding || Context.Tools.Radius == 0)
        {
            if (NearestEdge(Context, at) is { } e && (Adding || Context.Cliffs.IsCliff(e.Cell, HexGrid.Step(e.Cell, e.Dir)))) Take(e, way);
            return;
        }
        if (Context.PointAt(at) is not { } p) return;
        float reach = Context.Tools.Radius * Context.Geometry.StepX;
        foreach (var c in HexGrid.Spiral(p.Cell, Context.Tools.Radius / 4 + 2))
            for (int dir = 0; dir < 3; dir++)
            {
                var n = HexGrid.Step(c, dir);
                if (Context.Cliffs.Edge(c, dir) is not { } e || !Context.Cliffs.IsCliff(c, n)) continue;
                var (a, b) = CliffOverlay.EdgeEnds(Context, c, n);
                var mid = (a + b) / 2;
                if (new Vector2(mid.X - at.X, mid.Z - at.Z).Length() <= reach) Take(e, way);
            }
    }

    void Take((MapPos Cell, int Dir) e, Vector2 way)
    {
        if (!taken.Add(e)) return;
        var n = HexGrid.Step(e.Cell, e.Dir);
        var (a, b) = CliffOverlay.EdgeEnds(Context, e.Cell, n);
        var mid = (a + b) / 2;
        line.Add((e.Cell, n, way, new Vector2(mid.X, mid.Z)));
    }

    void Finish()
    {
        bool adding = Adding;
        button = 0;
        if (line.Count > 0)
        {
            BeginStroke(adding ? "!core.mapeditor.cliffs.add" : "!core.mapeditor.cliffs.remove");
            int radius = Math.Max(Context.Tools.Radius, 1);
            if (adding) CliffShaper.Raise(Context.Edit, Sides(), Height, radius);
            else CliffShaper.Flatten(Context.Edit, line.Select(l => CliffShaper.ByHeight(Context.Map, l.A, l.B)).ToList(), Slope, radius);
            Context.Edit.Show();
            EndStroke();
        }
        line.Clear();
        taken.Clear();
        RedrawCursor();
    }

    // the line's two sides: left and right of the way the mouse went at each edge (the whole drag's way where it stood still);
    // the side whose cells stand higher on average is the high side, the left one on a tie
    List<CliffEdge> Sides()
    {
        var whole = new Vector2(last.X - first.X, last.Z - first.Z);
        var map = Context.Map;
        var sided = new List<(MapPos Left, MapPos Right)>();
        foreach (var (a, b, way, mid) in line)
        {
            var w = way.LengthSquared() > 0 ? way : whole.LengthSquared() > 0 ? whole : Vector2.Right;
            var ca = Context.Geometry.CellCenter(a);
            bool aLeft = w.X * (ca.Z - mid.Y) - w.Y * (ca.X - mid.X) < 0;
            sided.Add(aLeft ? (a, b) : (b, a));
        }
        double left = sided.Select(s => s.Left).Distinct().Average(c => (double)map.SampleHeight(c));
        double right = sided.Select(s => s.Right).Distinct().Average(c => (double)map.SampleHeight(c));
        return sided.Select(s => left >= right ? new CliffEdge(s.Left, s.Right) : new CliffEdge(s.Right, s.Left)).ToList();
    }

    /// <summary>
    /// The edge nearest to a point on the map: of the edges of the cell under it, the one whose middle is nearest.
    /// </summary>
    public static (MapPos Cell, int Dir)? NearestEdge(EditorContext c, Vector3 at)
    {
        if (c.PointAt(at) is not { } p) return null;
        (MapPos, int)? best = null;
        float bestD = float.MaxValue;
        for (int dir = 0; dir < 6; dir++)
        {
            if (c.Cliffs.Edge(p.Cell, dir) is not { } e) continue;
            var (a, b) = CliffOverlay.EdgeEnds(c, p.Cell, HexGrid.Step(p.Cell, dir));
            var mid = (a + b) / 2;
            float d = new Vector2(mid.X - at.X, mid.Z - at.Z).LengthSquared();
            if (d < bestD)
            {
                bestD = d;
                best = e;
            }
        }
        return best;
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        // while a button is held: the line gathered so far
        if (button != 0)
            return CliffOverlay.Draw(Context, line.Select(l => Context.Cliffs.Edge(l.A, Dir(l.A, l.B))!.Value), Pending);
        if (!removing || Context.Tools.Radius == 0)
            return NearestEdge(Context, at.Position) is { } e ? CliffOverlay.Draw(Context, new[] { e }, Pending) : null;
        // the remover is not stopped by the cliffs it takes away
        return GroundMarks.VertexHexagon(Context, at.Vertex, Context.Tools.Radius, CursorColour);
    }

    static int Dir(MapPos a, MapPos b)
    {
        for (int d = 0; d < 6; d++)
            if (HexGrid.Step(a, d) == b) return d;
        return 0;
    }

    public override void Dispose()
    {
        if (button != 0) Finish();
        base.Dispose();
    }
}
