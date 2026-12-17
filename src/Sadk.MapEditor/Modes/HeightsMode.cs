using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Modes;

/// <summary>
/// Heights (H; docs/remake/map-editor.md §4.3): left raises, right lowers, for as long as the button is held; Space smooths under
/// the cursor for as long as it is held, without a button (the maintainer's tester, 2026-12-11); each hold is one undo step. Shift
/// and Ctrl speed it up, each by two, both by four. Options:
/// radius and strength. A drawn cliff (Cliff mode, <see cref="EditorContext.Reach"/>) keeps every brush on its cursor's side. The ground recomputes
/// what a height change recomputes (water, shore, cliffs, building places: <see cref="Core.Game.Editing.MapEditing.SetHeight"/>).
/// <para>
/// The brushes are the original editor's (map-editor-devtools.md §3.5): raising and lowering is <c>ApplyElevationBrush</c>
/// S 00601a40 with the radius and the amount from the options instead of the modifier keys' fixed pairs (the remake's tool
/// options, map-editor.md §4.3): the centre's height read once; every vertex of the disc (the hex walk, ring by ring) that lies
/// not above the centre (raising) or not below it (lowering) moves by <c>(radius − ring) · (amount / radius)</c> in integer
/// division, so the outermost ring stays and repeated strokes grow a cone or a pit. Smoothing is <c>SmoothElevationBrush</c>
/// S 00601c00 (unreachable in the original): per pass, every vertex of the disc in walk order and in place moves towards the
/// mean of its in-grid neighbours by the strength, truncated; with drawn cliffs only the neighbours on its side of them
/// (<see cref="IEditorReach.Joins"/>), so smoothing beside a cliff keeps its step (the maintainer's tester, 2026-12-13).
/// </para>
/// </summary>
public sealed class HeightsMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.heights";

    /// <summary>
    /// How often a held button works, in seconds.
    /// </summary>
    const double Interval = 0.05;

    /// <summary>
    /// The height one application of strength 1 moves the centre by: the original's plain step (<c>direction · 150</c>,
    /// S 00601a40).
    /// </summary>
    const int StepPerStrength = 150;

    int direction;
    bool smoothing;
    double since;

    public HeightsMode(EditorContext context) : base(context) { }

    public override bool HasRadius => true;

    public override string Help => "!core.mapeditor.heights.help";

    protected override Color CursorColour => new(0.35f, 0.95f, 0.35f);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, Core.MapEditor.ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.strength", 1, 10,
            () => Context.Tools.Strength, v => Context.Tools.Strength = v, Context.Tools));
        return box;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        // Space smooths while it is held, a stroke of its own; a button stroke going on keeps it out, and it keeps the buttons out
        if (e is InputEventKey { Keycode: Key.Space } k)
        {
            if (k.Echo) return true;
            if (k.Pressed && direction == 0 && !smoothing)
            {
                smoothing = true;
                BeginStroke("!core.mapeditor.heights.smooth");
                if (at is { } p)
                {
                    Apply(p);
                    Context.Edit.Show();
                }
                since = 0;
            }
            else if (!k.Pressed) StopSmoothing();
            return true;
        }
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (b.Pressed)
        {
            if (at is null || direction != 0 || smoothing) return at is not null;
            direction = b.ButtonIndex == MouseButton.Left ? 1 : -1;
            BeginStroke("!core.mapeditor.mode.heights");
            Apply(at.Value);
            Context.Edit.Show();
            since = 0;
        }
        else if ((b.ButtonIndex == MouseButton.Left ? 1 : -1) == direction)
        {
            direction = 0;
            EndStroke();
        }
        return true;
    }

    void StopSmoothing()
    {
        if (!smoothing) return;
        smoothing = false;
        EndStroke();
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        // a release the editor did not get (the focus moved meanwhile) ends the smoothing too
        if (smoothing && !Godot.Input.IsKeyPressed(Key.Space)) StopSmoothing();
        if ((direction == 0 && !smoothing) || at is not { } p) return;
        since += delta;
        if (since < Interval) return;
        while (since >= Interval && (direction != 0 || smoothing))
        {
            since -= Interval;
            Apply(p);
        }
        // shown once a frame, as the original flushes after each application (S 00601a40)
        Context.Edit.Show();
    }

    // the speed of the modifiers: Shift and Ctrl each by two, both by four
    static int Speed() => (Godot.Input.IsKeyPressed(Key.Shift) ? 2 : 1) * (Godot.Input.IsKeyPressed(Key.Ctrl) ? 2 : 1);

    // one application inside the held stroke: a failure takes the stroke back and lets go of the button and the key
    void Apply(EditorPoint at)
    {
        if (Guarded("!core.mapeditor.mode.heights", () => ApplyAt(at))) return;
        direction = 0;
        smoothing = false;
    }

    void ApplyAt(EditorPoint at)
    {
        int speed = Speed();
        if (smoothing)
            for (int pass = 0; pass < speed; pass++) Smooth(at.Vertex, Context.Tools.Radius, Context.Tools.Strength / 10f);
        else Raise(at.Vertex, Context.Tools.Radius, direction * Context.Tools.Strength * StepPerStrength * speed);
    }

    /// <summary>
    /// <c>ApplyElevationBrush</c> S 00601a40 with the given radius and amount (radius 0: the centre alone, by the amount).
    /// </summary>
    void Raise(FinePos centre, int radius, int amount)
    {
        var map = Context.Map;
        if (!map.InVertexGrid(centre)) return;
        if (radius == 0)
        {
            Context.Edit.SetHeight(centre, map.HeightAt(centre) + amount);
            return;
        }
        // the disc the tools reach (the whole disc unless cliffs stop it, EditorContext.Reach)
        int h0 = map.HeightAt(centre);
        foreach (var v in Context.Reach.Vertices(centre, radius))
        {
            if (!map.InVertexGrid(v)) continue;
            int h = map.HeightAt(v);
            if ((amount >= 1 && h <= h0) || (amount < 1 && h >= h0))
                Context.Edit.SetHeight(v, h + (radius - HexGrid.Distance(v, centre)) * (amount / radius));
        }
    }

    /// <summary>
    /// One pass of <c>SmoothElevationBrush</c> S 00601c00 with the given radius and strength.
    /// </summary>
    void Smooth(FinePos centre, int radius, float strength)
    {
        var map = Context.Map;
        var reach = Context.Reach;
        foreach (var v in reach.Vertices(centre, radius))
        {
            if (!map.InVertexGrid(v)) continue;
            int sum = 0, n = 0;
            for (int dir = 0; dir < 6; dir++)
            {
                var w = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(w) || !reach.Joins(v, w)) continue;
                sum += map.HeightAt(w);
                n++;
            }
            if (n == 0) continue;
            int h = map.HeightAt(v);
            float avg = (float)sum / n;
            Context.Edit.SetHeight(v, (int)(h + (avg - h) * strength));
        }
    }
}
