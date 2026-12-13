using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Rotate (O; docs/remake/map-editor.md §4.3): copies a triangle of the map, turned, onto the triangles around a centre, for maps
/// of six or three players (<see cref="MapTurn"/>). The remake's own tool: the original editor has no turn.
/// <list type="number">
/// <item>A left click sets the centre (the clicked cell's centre, so the turns are exact on the lattice).</item>
/// <item>The white triangle has its tip there and turns with the mouse, the middle of its far side under the mouse (a side
/// near a row of the grid snaps onto it); a left click holds it there. The targets (the triangle turned by 60° … 300°, or by 120°
/// and 240° for three players) are drawn blue, a target switched off faint.</item>
/// <item>While it is held, a left click on a target switches it on or off, a left click on the white triangle (or Enter, also
/// while it still turns) copies it onto the targets switched on, one undo step; a left click elsewhere lets the triangle turn
/// again. Right click lets go of the centre.</item>
/// </list>
/// The tool panel chooses six or three players, the targets, and what is copied (Copy's categories and height,
/// <see cref="PasteOptionsPanel"/>; the flips are Copy's alone). The cliffs do not cut the triangles: the turn is a tool for
/// the whole map. The triangles are drawn as surfaces that follow the ground and the water (the maintainer, 2026-12-11: good
/// enough for now; as the hexagons of the cells they cover they would be some ten thousand cells, redrawn at every mouse
/// move).
/// </summary>
public sealed class RotateMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.rotate";

    static readonly Color Source = new(1, 1, 1);
    static readonly Color Target = new(0.35f, 0.6f, 1f);
    const float SnapDegrees = 3;

    readonly PasteOptionsPanel panel;
    MapTurn? turn;
    bool held;
    MapCopy? source;
    // six or three players, kept between sessions and runs (Keep)
    static int sectorCount = 6;
    OptionButton? sectors;
    readonly List<CheckBox> targetBoxes = new();
    VBoxContainer? targetsBox;

    /// <summary>
    /// Rotate's choice kept between sessions and runs (<see cref="ToolMemory"/>): six or three players. What is copied is kept with
    /// the options Copy, Rotate and Mirror share (<see cref="EditorSettings.KeepPaste"/>).
    /// </summary>
    internal static void Keep(EditorContext c) =>
        c.Memory.Keep("rotate.players", () => sectorCount, v => sectorCount = v is 3 ? 3 : 6);

    public RotateMode(EditorContext context) : base(context)
    {
        panel = new PasteOptionsPanel(() => Context.Shaping.Paste, RedrawCursor) { Context = context };
    }

    public override string Help => "!core.mapeditor.rotate.help";

    protected override Color CursorColour => Source;

    // the triangle aimed at the mouse: the middle of its far side under it, a side near one of the grid's six directions on it
    void Aim(MapTurn t, EditorPoint at)
    {
        var g = Context.Geometry;
        var c = g.Vertex(t.Centre.X, t.Centre.Y);
        double px = (at.Position.X - c.X) / g.StepX;
        double py = -(at.Position.Z - c.Z) / g.StepZ * MapTurn.RowStep;
        double angle = Math.Atan2(py, px);
        double step = Math.PI / 6;
        double snapped = Math.Round(angle / step) * step;
        if (Math.Abs(angle - snapped) < SnapDegrees * Math.PI / 180) angle = snapped;
        t.Angle = angle;
        t.Size = Math.Round(Math.Sqrt(px * px + py * py));
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        if (turn is null)
            return GroundMarks.CellHexagons(Context, [(at.Cell, Source with { A = GroundMarks.InsideAlpha })], onTop: true);
        if (!held) Aim(turn, at);
        return Draw(turn);
    }

    // the source and its targets as triangles that follow the ground and the water, through the hills; the source with its border
    MeshInstance3D Draw(MapTurn t)
    {
        var g = Context.Geometry;
        var c = g.Vertex(t.Centre.X, t.Centre.Y);
        Vector3 At(double px, double py)
        {
            float x = c.X + (float)(px * g.StepX), z = c.Z - (float)(py / MapTurn.RowStep * g.StepZ);
            return new Vector3(x, MathF.Max(g.HeightAt(x, z), g.WaterY) + GroundMarks.Lift, z);
        }
        double side = t.Size / Math.Cos(Math.PI / 6);
        int n = Math.Clamp((int)Math.Ceiling(side / 4), 1, 48);
        int m = t.Step;
        var mesh = new ImmediateMesh();
        var outline = new List<(Vector3, Vector3)>();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, GroundMarks.Material(onTop: true));
        bool any = false;
        for (int k = 0; k < t.Sectors; k++)
        {
            var colour = k == 0 ? Source with { A = GroundMarks.InsideAlpha }
                : t.Targets[k] ? Target with { A = GroundMarks.InsideAlpha } : Target with { A = 0.07f };
            for (int j = 0; j < m; j++)
            {
                double bisector = t.Angle + ((j - (m - 1) / 2.0) + k * m) * Math.PI / 3;
                // the corners: the tip, then the far side's ends
                double ax = side * Math.Cos(bisector - Math.PI / 6), ay = side * Math.Sin(bisector - Math.PI / 6);
                double bx = side * Math.Cos(bisector + Math.PI / 6), by = side * Math.Sin(bisector + Math.PI / 6);
                Vector3 P(int i, int l) => At((ax * (i - l) + bx * l) / n, (ay * (i - l) + by * l) / n);
                for (int i = 0; i < n; i++)
                    for (int l = 0; l <= i; l++)
                    {
                        foreach (var p in new[] { P(i, l), P(i + 1, l), P(i + 1, l + 1) })
                        {
                            mesh.SurfaceSetColor(colour);
                            mesh.SurfaceAddVertex(p);
                        }
                        if (l < i)
                            foreach (var p in new[] { P(i, l), P(i + 1, l + 1), P(i, l + 1) })
                            {
                                mesh.SurfaceSetColor(colour);
                                mesh.SurfaceAddVertex(p);
                            }
                        any = true;
                    }
                if (k != 0) continue;
                for (int i = 0; i < n; i++)
                {
                    outline.Add((P(i, 0), P(i + 1, 0)));
                    outline.Add((P(i, i), P(i + 1, i + 1)));
                    outline.Add((P(n, i), P(n, i + 1)));
                }
            }
        }
        if (!any)
            for (int i = 0; i < 3; i++) mesh.SurfaceAddVertex(c);
        mesh.SurfaceEnd();
        if (outline.Count > 0)
        {
            mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, GroundMarks.Material(onTop: true));
            foreach (var (a, b) in outline)
            {
                mesh.SurfaceSetColor(Source);
                mesh.SurfaceAddVertex(a);
                mesh.SurfaceSetColor(Source);
                mesh.SurfaceAddVertex(b);
            }
            mesh.SurfaceEnd();
        }
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    public override Control? Options()
    {
        var box = new VBoxContainer();
        var sectorsRow = new HBoxContainer();
        sectorsRow.AddChild(new Label { Text = "!core.mapeditor.rotate.sectors", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        sectors = new OptionButton();
        sectors.AddItem(Locale.Fetch("!core.mapeditor.rotate.six"), 6);
        sectors.AddItem(Locale.Fetch("!core.mapeditor.rotate.three"), 3);
        sectors.Select(sectors.GetItemIndex(sectorCount));
        sectors.ItemSelected += i =>
        {
            int count = sectors.GetItemId((int)i);
            if (turn is not null) turn.Sectors = count;
            sectorCount = count;
            source = null;
            ShowSource();
            FillTargets();
            RedrawCursor();
        };
        sectorsRow.AddChild(sectors);
        box.AddChild(sectorsRow);
        box.AddChild(new Label { Text = "!core.mapeditor.rotate.targets", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        targetsBox = new VBoxContainer();
        box.AddChild(targetsBox);
        box.AddChild(new HSeparator());
        box.AddChild(panel.Build(flips: false));
        FillTargets();
        ShowSource();
        return box;
    }

    // what the held triangle holds, listed under the panel's layers (taken once per hold); nothing while it turns
    void ShowSource()
    {
        if (turn is null || !held) source = null;
        else source ??= turn.Capture(Context.Session.World);
        panel.Show(source);
    }

    // a check box per target, by its turn
    void FillTargets()
    {
        if (targetsBox is null) return;
        foreach (var b in targetBoxes) b.QueueFree();
        targetBoxes.Clear();
        int step = 6 / sectorCount;
        for (int k = 1; k < sectorCount; k++)
        {
            int index = k;
            var b = OptionRows.Check(string.Format(Locale.Fetch("!core.mapeditor.rotate.target"), k * step * 60),
                turn?.Targets[k] ?? true, on =>
                {
                    if (turn is null) return;
                    turn.Targets[index] = on;
                    RedrawCursor();
                });
            b.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            targetBoxes.Add(b);
            targetsBox.AddChild(b);
        }
    }

    void Apply()
    {
        if (turn is null || turn.Size < 1) return;
        BeginStroke("!core.mapeditor.rotate.apply");
        var placed = PlacedPastes.For(Context);
        turn.Apply(Context.Edit, Context.Shaping.Paste, placed, Context.Cliffs);
        EndStroke();
        PlacedPastes.Say(Context, placed);
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            if (turn is null) return false;
            Apply();
            return true;
        }
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (b.ButtonIndex == MouseButton.Right)
        {
            if (turn is null) return false;
            turn = null;
            held = false;
            source = null;
            ShowSource();
            RedrawCursor();
            return true;
        }
        if (at is not { } p) return false;
        bool wasHeld = held;
        if (turn is null)
        {
            turn = new MapTurn { Centre = p.Cell.SampleVertex, Sectors = sectorCount };
            for (int k = 1; k < targetBoxes.Count + 1; k++) turn.Targets[k] = targetBoxes[k - 1].ButtonPressed;
            held = false;
            Context.Say("!core.mapeditor.rotate.centre");
        }
        else if (!held)
        {
            Aim(turn, p);
            held = turn.Size >= 1;
        }
        else
        {
            int k = turn.SectorOf(p.Vertex.X - turn.Centre.X, p.Vertex.Y - turn.Centre.Y);
            if (k == 0) Apply();
            else if (k > 0)
            {
                turn.Targets[k] = !turn.Targets[k];
                if (k - 1 < targetBoxes.Count) targetBoxes[k - 1].SetPressedNoSignal(turn.Targets[k]);
            }
            else held = false;
        }
        if (!(wasHeld && held)) source = null;
        ShowSource();
        RedrawCursor();
        return true;
    }
}
