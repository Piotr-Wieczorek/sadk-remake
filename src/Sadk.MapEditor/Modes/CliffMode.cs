using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Modes;

/// <summary>
/// Cliff mode (K; docs/remake/map-editor.md §4.3): draws cliffs on the edges between cells (<see cref="CliffMarks"/>), shown in
/// red, which the other tools do not reach across (<see cref="CliffReach"/>, set as the editor's
/// <see cref="EditorContext.Reach"/>): the height tools change only the side of a cliff where the cursor's centre is. Drawing
/// changes no height and nothing else in the world. Left drag uses the chosen tool, right drag does the other: <b>add cliff</b>
/// marks the edge nearest to the cursor along the way the mouse goes, so a drag draws a wall; <b>remove cliff</b> takes away
/// the marks within the eraser's own radius (the nearest edge at 0, as it starts). <b>Cliffs stop the tools</b> switches the stop off and on;
/// <b>Coast as a cliff</b> lets the coast stop the tools too, without marks. A stroke is one undo step. The remake's own mode:
/// the original's editor has none; the game's cliff cells (bit 0x40) stay derived from the slopes.
/// </summary>
public sealed class CliffMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.cliffs";

    // the tool of the left button (Add cliff or Remove cliff), kept between sessions and runs (Keep)
    static bool removing;

    // the eraser's own radius, not the tools' shared one: at 0 it takes the one edge nearest to the cursor (the maintainer's tester,
    // 2026-12-13: with the shared radius of the height tools, removing one cliff removed its neighbours too); kept as the tool is
    static int eraseRadius;
    Godot.Range? radiusSlider;
    Label? radiusValue;

    /// <summary>
    /// Cliff mode's choice kept between sessions and runs (<see cref="ToolMemory"/>): which tool the left button uses. Whether the
    /// cliffs stop the tools and the coast counts as one belong to the map (its editor's file, <see cref="CliffMarks"/>).
    /// </summary>
    internal static void Keep(EditorContext c)
    {
        c.Memory.Keep("cliffs.remove", () => removing, v => removing = v);
        c.Memory.Keep("cliffs.radius", () => eraseRadius, v => eraseRadius = Math.Clamp(v, 0, ToolOptions.MaxRadius));
    }
    int button;   // 0 none, 1 left, 2 right
    CliffChange? change;
    Vector3 last;

    public CliffMode(EditorContext context) : base(context) { }

    public override bool HasRadius => true;

    /// <summary>
    /// The eraser's radius (its own; 0 at first: one edge).
    /// </summary>
    public override int Radius
    {
        get => eraseRadius;
        set
        {
            eraseRadius = Math.Clamp(value, 0, ToolOptions.MaxRadius);
            radiusSlider?.SetValueNoSignal(eraseRadius);
            if (radiusValue is not null) radiusValue.Text = eraseRadius.ToString(System.Globalization.CultureInfo.InvariantCulture);
            RedrawCursor();
        }
    }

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
        var radiusRow = OptionRows.Slider("!core.mapeditor.cliffs.radius", 0, ToolOptions.MaxRadius, () => Radius, v => Radius = v);
        radiusSlider = radiusRow.GetChildren().OfType<Godot.Range>().FirstOrDefault();
        radiusValue = radiusRow.GetChildren().OfType<Label>().LastOrDefault();
        box.AddChild(radiusRow);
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
            BeginStroke(Adding ? "!core.mapeditor.cliffs.add" : "!core.mapeditor.cliffs.remove");
            change = new CliffChange(Context.Cliffs);
            last = p.Position;
            Apply(p.Position);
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
        float step = Context.Geometry.StepX;
        var to = p.Position;
        float length = new Vector2(to.X - last.X, to.Z - last.Z).Length();
        int n = Math.Max(1, (int)MathF.Ceiling(length / step));
        for (int i = 1; i <= n && button != 0; i++) Apply(last.Lerp(to, i / (float)n));
        last = to;
    }

    // one application inside the held stroke: a failure takes the stroke back and lets go of the button
    void Apply(Vector3 at)
    {
        if (!Guarded("!core.mapeditor.mode.cliffs", () => ApplyAt(at)))
        {
            button = 0;
            change = null;
        }
    }

    void ApplyAt(Vector3 at)
    {
        var marks = Context.Cliffs;
        int radius = Radius;
        if (Adding || radius == 0)
        {
            if (NearestEdge(Context, at) is { } e) marks.Set(e.Cell, e.Dir, Adding, change);
            return;
        }
        if (Context.PointAt(at) is not { } p) return;
        float reach = radius * Context.Geometry.StepX;
        foreach (var c in HexGrid.Spiral(p.Cell, radius / 4 + 2))
            for (int dir = 0; dir < 3; dir++)
            {
                if (marks.Edge(c, dir) is null) continue;
                var (a, b) = CliffOverlay.EdgeEnds(Context, c, HexGrid.Step(c, dir));
                var mid = (a + b) / 2;
                if (new Vector2(mid.X - at.X, mid.Z - at.Z).Length() <= reach) marks.Set(c, dir, false, change);
            }
    }

    void Finish()
    {
        button = 0;
        if (change is { IsEmpty: false } c && InStroke) Context.Edit.Note(c);
        change = null;
        EndStroke();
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
            var n = HexGrid.Step(p.Cell, dir);
            if (c.Cliffs.Edge(p.Cell, dir) is null) continue;
            var (a, b) = CliffOverlay.EdgeEnds(c, p.Cell, n);
            var mid = (a + b) / 2;
            float d = new Vector2(mid.X - at.X, mid.Z - at.Z).LengthSquared();
            if (d < bestD)
            {
                bestD = d;
                best = (p.Cell, dir);
            }
        }
        return best;
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        if (!removing || Radius == 0)
            return NearestEdge(Context, at.Position) is { } e
                ? CliffOverlay.Draw(Context, new[] { Context.Cliffs.Edge(e.Cell, e.Dir)!.Value }, new Color(1f, 0.75f, 0.2f))
                : null;
        // the eraser is not stopped by the marks it takes away
        return GroundMarks.VertexHexagon(Context, at.Vertex, Radius, CursorColour);
    }

    public override void Dispose()
    {
        if (button != 0) Finish();
        base.Dispose();
    }
}
