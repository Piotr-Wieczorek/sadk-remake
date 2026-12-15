using Godot;

namespace Core.MapEditor.Mirror;

/// <summary>
/// A picture of a symmetry on the open map in Mirror's tool panel (docs/remake/map-editor.md §3.4, "Symmetry"): the map in its
/// proportions, its parts as the map view shows them (the original white, the copies blue, a copy switched off faint) and the
/// centre as a dot, drawn from a plan of the open map (<see cref="MirrorPlan.Outline"/>), so it follows the map's size, the
/// original and the centre. The large one under the symmetry's rows also writes an F in every part (upright in the original,
/// moved as the part's copy is, so a mirror reads mirrored and a turn turned), with arcs round the centre for a turn and arrows
/// across the lines for a mirror; a click on a part makes it the original. The small ones are the shortcuts' buttons, a turn
/// marked with a round arrow in the corner.
/// </summary>
internal sealed partial class SymmetryPicture(Func<MirrorPlan> plan, bool large) : Control
{
    static readonly double RowStep = Math.Sqrt(3) / 2;
    static readonly Color Ink = new(0.07f, 0.09f, 0.14f);
    static readonly Color Edge = new(0.07f, 0.09f, 0.14f, 0.45f);

    /// <summary>
    /// A part was clicked (the large picture).
    /// </summary>
    public Action<int>? Picked { get; set; }

    // the picture's scale and offset for the plan: half columns to the picture, the map's top (its larger y) up
    (float Scale, Vector2 Offset, double Height)? Frame(MirrorPlan p)
    {
        double h = 4.0 * p.Height, pw = 4.0 * p.Width, ph = h * RowStep;
        var size = Size;
        if (size.X < 8 || size.Y < 8 || pw <= 0 || ph <= 0) return null;
        float s = (float)Math.Min(size.X / pw, size.Y / ph);
        return (s, new Vector2((float)(size.X - pw * s) / 2, (float)(size.Y - ph * s) / 2), h);
    }

    static Vector2 At((float Scale, Vector2 Offset, double Height) f, double x, double y) =>
        f.Offset + new Vector2((float)(x / 2 * f.Scale), (float)((f.Height - y) * RowStep * f.Scale));

    public override void _Draw()
    {
        var p = plan();
        if (Frame(p) is not { } f) return;
        for (int k = 0; k < p.Parts; k++)
        {
            var points = p.Outline(k).Select(q => At(f, q.X, q.Y)).ToArray();
            if (points.Length < 3) continue;
            var fill = k == p.Original ? MirrorMode.Source with { A = 0.92f } : MirrorMode.Target with { A = p.Targets[k] ? 0.85f : 0.28f };
            DrawColoredPolygon(points, fill);
            DrawPolyline([.. points, points[0]], Edge, 1, true);
        }
        var centre = At(f, p.Fit.C / 2.0, p.Fit.D / 2.0);
        if (large) Letters(p, f, centre);
        else if (p.Symmetry.Turned) TurnMark();
        DrawCircle(centre, large ? 3.5f : 2.2f, Ink);
    }

    // the F of every part, and the arcs of a turn or the arrows of a mirror between them
    void Letters(MirrorPlan p, (float Scale, Vector2 Offset, double Height) f, Vector2 centre)
    {
        var outline = p.Outline(p.Original);
        if (outline.Count < 3) return;
        double mx = outline.Average(q => q.X), my = outline.Average(q => q.Y);
        // the letter's strokes in the plane, a tenth of the map's smaller side high
        double s = 0.09 * Math.Min(4.0 * p.Width, 4.0 * p.Height * RowStep);
        (double U, double V)[][] strokes =
        [
            [(-0.3 * s, -s), (-0.3 * s, s)],
            [(-0.3 * s, s), (0.5 * s, s)],
            [(-0.3 * s, 0.1 * s), (0.3 * s, 0.1 * s)],
        ];
        // a point of the letter in half columns, moved onto part k (the original's own place for the original)
        Vector2 Point(int k, (double U, double V) o)
        {
            double x = mx + 2 * o.U, y = my + o.V / RowStep;
            if (k == p.Original) return At(f, x, y);
            var (vx, vy) = p.TargetOf(k, x / 2, y);
            return At(f, 2 * vx, vy);
        }
        var middles = new Vector2[p.Parts];
        for (int k = 0; k < p.Parts; k++)
        {
            middles[k] = Point(k, (0, 0));
            var colour = k == p.Original || p.Targets[k] ? Ink : Ink with { A = 0.35f };
            foreach (var stroke in strokes) DrawLine(Point(k, stroke[0]), Point(k, stroke[1]), colour, 2.5f, true);
        }
        if (p.Symmetry.Turned) Turns(p, centre, middles, 0.22f * Math.Min(Size.X, Size.Y));
        else
            foreach (int k in p.Copies)
            {
                var a = middles[p.Original];
                var b = middles[k];
                Arrow(a + (b - a) * 0.3f, a + (b - a) * 0.7f);
            }
    }

    // a turn's arrows: arcs round the centre from the original through its copies
    void Turns(MirrorPlan p, Vector2 centre, Vector2[] middles, float radius)
    {
        float Angle(int k) => (middles[k] - centre).Angle();
        float from = Angle(p.Original);
        var steps = Enumerable.Range(0, p.Parts).Where(k => k != p.Original)
            .Select(k => Mathf.PosMod(Angle(k) - from, Mathf.Tau)).Order().ToList();
        float last = 0, gap = p.Parts == 2 ? 0.35f : 0.18f;
        foreach (float step in steps)
        {
            float a0 = from + last + gap, a1 = from + step - gap;
            DrawArc(centre, radius, a0, a1, 24, Ink, 2, true);
            Head(centre + Vector2.FromAngle(a1) * radius, Vector2.FromAngle(a1 + Mathf.Pi / 2));
            last = step;
        }
    }

    // a small round arrow in the top right corner: the copies are turned
    void TurnMark()
    {
        float r = Math.Min(Size.X, Size.Y) * 0.13f;
        var c = new Vector2(Size.X - r - 3, r + 3);
        DrawArc(c, r, -Mathf.Pi * 0.9f, Mathf.Pi * 0.45f, 16, Ink, 1.6f, true);
        var tip = c + Vector2.FromAngle(Mathf.Pi * 0.45f) * r;
        var along = Vector2.FromAngle(Mathf.Pi * 0.95f);
        var side = new Vector2(-along.Y, along.X) * 2.5f;
        DrawColoredPolygon([tip, tip - along * 4.5f + side, tip - along * 4.5f - side], Ink);
    }

    void Arrow(Vector2 from, Vector2 to)
    {
        if (from.DistanceTo(to) < 4) return;
        var along = (to - from).Normalized();
        DrawLine(from, to - along * 4, Ink, 2, true);
        Head(to, along);
    }

    void Head(Vector2 tip, Vector2 along)
    {
        var side = new Vector2(-along.Y, along.X) * 4;
        DrawColoredPolygon([tip, tip - along * 7 + side, tip - along * 7 - side], Ink);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (!large || Picked is null || e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b) return;
        var p = plan();
        if (Frame(p) is not { } f) return;
        // the picture's point back to half columns
        var o = (b.Position - f.Offset) / f.Scale;
        int x = (int)Math.Round(o.X * 2), y = (int)Math.Round(f.Height - o.Y / RowStep);
        if ((x - y & 1) != 0) x++;
        int k = p.PartOf(x, y);
        if (k >= 0) Picked(k);
        AcceptEvent();
    }
}

/// <summary>
/// The lines of a symmetry on its button in the Lines row (docs/remake/map-editor.md §3.4): the mirrors' lines, a half turn's cut,
/// or the rays between the parts of a turn by 120° or 60°, at the symmetry's angle from upright (counter-clockwise).
/// </summary>
internal sealed partial class LinesIcon(MirrorSymmetry symmetry) : Control
{
    public override void _Draw()
    {
        var c = Size / 2;
        float r = Math.Min(Size.X, Size.Y) / 2 - 2;
        var colour = GetThemeColor("font_color", "Button");
        // a direction on the screen at an angle from upright, counter-clockwise
        Vector2 Ray(int degrees)
        {
            float a = Mathf.DegToRad(degrees);
            return new Vector2(-MathF.Sin(a), -MathF.Cos(a)) * r;
        }
        int n = symmetry.Parts;
        // an odd number of parts turned: the cuts are rays from the centre, else lines through it
        bool rays = symmetry.Turned && n % 2 == 1;
        int count = rays ? n : symmetry.Turned ? n switch { 2 => 1, 4 => 2, _ => 3 } : n / 2;
        int step = rays ? 360 / n : 180 / count;
        for (int i = 0; i < count; i++)
        {
            var d = Ray(symmetry.Angle + i * step);
            DrawLine(rays ? c : c - d, c + d, colour, 2, true);
        }
    }
}
