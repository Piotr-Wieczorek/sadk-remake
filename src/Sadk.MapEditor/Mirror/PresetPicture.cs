using Godot;

namespace Core.MapEditor.Mirror;

/// <summary>
/// A preset's picture on its button in Mirror's tool panel (docs/remake/map-editor.md §3.4, "What to do"): the map in its
/// proportions, its parts as the map view shows them (the original white, the copies blue, a copy switched off faint), arrows from
/// the original to its copies (straight across a mirror's line, round the centre for a turn) and the centre as a dot. Drawn from
/// a plan of the open map (<see cref="MirrorPlan.Outline"/>), so the pictures follow its size, the original and the centre.
/// </summary>
internal sealed partial class PresetPicture(MirrorPreset preset, Func<MirrorPreset, MirrorPlan> plan) : Control
{
    static readonly double RowStep = Math.Sqrt(3) / 2;
    static readonly Color Ink = new(0.07f, 0.09f, 0.14f);
    static readonly Color Edge = new(0.07f, 0.09f, 0.14f, 0.45f);

    public override void _Draw()
    {
        var p = plan(preset);
        double h = 4.0 * p.Height, pw = 4.0 * p.Width, ph = h * RowStep;
        var size = Size;
        if (size.X < 8 || size.Y < 8 || pw <= 0 || ph <= 0) return;
        float s = (float)Math.Min(size.X / pw, size.Y / ph);
        var o = new Vector2((float)(size.X - pw * s) / 2, (float)(size.Y - ph * s) / 2);
        // half columns to the picture: the map's top (its larger y) up
        Vector2 At(double x, double y) => o + new Vector2((float)(x / 2 * s), (float)((h - y) * RowStep * s));

        var middles = new Vector2[p.Parts];
        for (int k = 0; k < p.Parts; k++)
        {
            var points = p.Outline(k).Select(q => At(q.X, q.Y)).ToArray();
            if (points.Length < 3) continue;
            var fill = k == p.Original ? MirrorMode.Source with { A = 0.92f } : MirrorMode.Target with { A = p.Targets[k] ? 0.85f : 0.28f };
            DrawColoredPolygon(points, fill);
            DrawPolyline([.. points, points[0]], Edge, 1, true);
            middles[k] = points.Aggregate(Vector2.Zero, (a, b) => a + b) / points.Length;
        }

        var centre = At(p.Fit.C / 2.0, p.Fit.D / 2.0);
        if (preset is MirrorPreset.HalfTurn or MirrorPreset.QuartersTurned)
            Turns(p, centre, middles, 0.3f * Math.Min(size.X, size.Y));
        else
            foreach (int k in p.Copies)
            {
                var a = middles[p.Original];
                var b = middles[k];
                Arrow(a + (b - a) * 0.2f, a + (b - a) * 0.8f);
            }
        DrawCircle(centre, 2.2f, Ink);
    }

    // a turn's arrows: arcs round the centre from the original through its copies, a quarter or a half turn each
    void Turns(MirrorPlan p, Vector2 centre, Vector2[] middles, float radius)
    {
        float Angle(int k) => (middles[k] - centre).Angle();
        float from = Angle(p.Original);
        var steps = Enumerable.Range(0, p.Parts).Where(k => k != p.Original)
            .Select(k => Mathf.PosMod(Angle(k) - from, Mathf.Tau)).Order().ToList();
        float last = 0, gap = p.Parts == 2 ? 0.35f : 0.22f;
        foreach (float step in steps)
        {
            float a0 = from + last + gap, a1 = from + step - gap;
            DrawArc(centre, radius, a0, a1, 24, Ink, 2, true);
            var tip = centre + Vector2.FromAngle(a1) * radius;
            var along = Vector2.FromAngle(a1 + Mathf.Pi / 2);
            Head(tip, along);
            last = step;
        }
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
}
