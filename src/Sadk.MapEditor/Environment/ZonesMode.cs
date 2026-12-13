using Godot;
using Sadk.Formats.Settings;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Zones (docs/remake/map-editor.md §3.3): the environment on the map, the mode the Environment dialog chooses while it is open.
/// The zones (the original's environment spheres, <c>MapEnvData::Update</c> S 006ae700) are drawn as two circles each (inside the
/// inner one the zone's environment is whole, the blend runs out to the outer one; the chosen zone yellow), and the sun's arrow
/// lies on the ground at the view's centre, pointing the way the light falls.
/// <list type="bullet">
/// <item>Left click on a free place: a new zone there, with the map's values and the radii of the zone chosen last (or of a
/// twentieth of the map's width and twice that).</item>
/// <item>Left press on a zone chooses it; dragged from inside it moves it, dragged from one of its circles sizes that radius
/// (the outer never under the inner).</item>
/// <item>Left drag of the sun's end (the small circle): the light's heading and elevation; the nearer the end to the view's
/// centre, the higher the sun.</item>
/// <item>Right click on a zone removes it.</item>
/// </list>
/// Each press to release is one step of the history (<see cref="EnvironmentState"/>). The original's editor has no page for the
/// environment; this mode is the remake's own.
/// </summary>
public sealed class ZonesMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.environment.zones";

    enum Grip { None, Move, Inner, Outer, Sun }

    readonly EnvironmentView view;
    MeshInstance3D? drawn;
    bool dirty = true;
    (Vector3 Focus, float Distance) drawnFor;
    Grip grip;
    Vector2 offset;
    int gesture;
    int lastSize = -1;

    public ZonesMode(EditorContext context) : base(context)
    {
        view = EnvironmentView.Of(context);
        view.State.Changed += Redraw;
        view.SelectedChanged += Redraw;
    }

    public override string Help => "!core.mapeditor.environment.zones.help";

    protected override MeshInstance3D? MakeCursor(EditorPoint at) => null;

    void Redraw() => dirty = true;

    // the length of the sun's arrow on the ground, and how near a press must be to grip a circle or the sun's end
    float ArrowLength => MathF.Max(Context.Camera.Distance * 0.3f, 8 * Context.Geometry.StepX);
    float Tolerance => MathF.Max(Context.Camera.Distance * 0.02f, 1.5f * Context.Geometry.StepX);

    (float X, float Z) Anchor => ZoneSpace.FromGodot(Context.Camera.Focus);

    /// <summary>
    /// Where the sun's arrow starts (its end the light falls from), in the original's axes: the light's direction
    /// (<c>MapEnvData::ApplyToDevice</c> S 006ae3a0: x = cos e · sin h, z = cos e · cos h) laid back from the view's centre.
    /// </summary>
    (float X, float Z) SunEnd()
    {
        var env = view.State.Env;
        float h = Mathf.DegToRad(env.Heading), e = MathF.Abs(Mathf.DegToRad(env.Elevation));
        var (ax, az) = Anchor;
        float l = ArrowLength * MathF.Cos(e);
        return (ax - MathF.Sin(h) * l, az - MathF.Cos(h) * l);
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed && at is { } p) return Press(ZoneSpace.FromGodot(p.Position));
            if (!b.Pressed && grip != Grip.None)
            {
                grip = Grip.None;
                return true;
            }
            return false;
        }
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } && at is { } r)
        {
            int k = ZoneAt(ZoneSpace.FromGodot(r.Position)).Index;
            if (k < 0) return false;
            view.State.Change("!core.mapeditor.environment.step.removezone", env => env.Spheres.RemoveAt(k));
            view.Selected = -1;
            Context.Say("!core.mapeditor.environment.zoneremoved");
            return true;
        }
        if (e is InputEventMouseMotion && grip != Grip.None && at is { } m)
        {
            Drag(ZoneSpace.FromGodot(m.Position));
            return true;
        }
        return false;
    }

    bool Press((float X, float Z) at)
    {
        gesture++;
        var (sx, sz) = SunEnd();
        if (Distance(at, (sx, sz)) <= Tolerance)
        {
            grip = Grip.Sun;
            return true;
        }
        var (k, g) = ZoneAt(at);
        if (k >= 0)
        {
            view.Selected = k;
            var z = view.State.Env.Spheres[k];
            grip = g;
            offset = new Vector2(z.CentreX - at.X, z.CentreZ - at.Z);
            lastSize = k;
            return true;
        }
        // a new zone: the map's values, the radii of the zone chosen last
        float inner, outer;
        var zones = view.State.Env.Spheres;
        if (lastSize >= 0 && lastSize < zones.Count) (inner, outer) = (zones[lastSize].Inner, zones[lastSize].Outer);
        else
        {
            var (x0, x1, _, _) = Context.Geometry.Extent;
            inner = MathF.Round((x1 - x0) / 20);
            outer = 2 * inner;
        }
        int index = zones.Count;
        view.State.Change("!core.mapeditor.environment.step.addzone", env =>
        {
            var values = env.Clone();
            values.Spheres.Clear();
            values.Skydome = values.Heading = values.Elevation = 0;
            values.Extras = new EnvExtras(); // a zone sets none of the remake's additions until the map maker gives it one
            env.Spheres.Add(new EnvSphere(at.X, at.Z, inner, outer, values));
        }, $"drag {gesture}");
        view.Selected = index;
        lastSize = index;
        grip = Grip.Move;
        offset = Vector2.Zero;
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.environment.zoneadded"), index + 1));
        return true;
    }

    void Drag((float X, float Z) at)
    {
        var key = $"drag {gesture}";
        if (grip == Grip.Sun)
        {
            var (ax, az) = Anchor;
            float vx = ax - at.X, vz = az - at.Z;
            float d = MathF.Sqrt(vx * vx + vz * vz);
            int heading = (int)MathF.Round(Mathf.RadToDeg(MathF.Atan2(vx, vz)));
            int elevation = (int)MathF.Round(Mathf.RadToDeg(MathF.Acos(Math.Clamp(d / ArrowLength, 0f, 1f))));
            view.State.Change("!core.mapeditor.environment.step.sun", env =>
            {
                env.Heading = heading;
                env.Elevation = elevation;
            }, key);
            return;
        }
        int k = view.Selected;
        if (k < 0 || k >= view.State.Env.Spheres.Count) return;
        view.State.Change("!core.mapeditor.environment.step.zone", env =>
        {
            var z = env.Spheres[k];
            float r = Distance(at, (z.CentreX, z.CentreZ));
            switch (grip)
            {
                case Grip.Move:
                    z.CentreX = at.X + offset.X;
                    z.CentreZ = at.Z + offset.Y;
                    break;
                case Grip.Inner:
                    z.Inner = MathF.Round(Math.Min(r, z.Outer));
                    break;
                case Grip.Outer:
                    z.Outer = MathF.Round(Math.Max(r, z.Inner));
                    break;
            }
        }, key);
    }

    static float Distance((float X, float Z) a, (float X, float Z) b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    // the zone a press grips: the chosen one first, then the others from the last; a circle within the tolerance, else the inside
    (int Index, Grip Grip) ZoneAt((float X, float Z) at)
    {
        var zones = view.State.Env.Spheres;
        var order = Enumerable.Range(0, zones.Count).Reverse().ToList();
        if (view.Selected >= 0 && order.Remove(view.Selected)) order.Insert(0, view.Selected);
        float tol = Tolerance;
        foreach (int k in order)
        {
            var z = zones[k];
            float d = Distance(at, (z.CentreX, z.CentreZ));
            if (MathF.Abs(d - z.Outer) <= tol) return (k, Grip.Outer);
            if (MathF.Abs(d - z.Inner) <= tol && d > tol) return (k, Grip.Inner);
        }
        foreach (int k in order)
        {
            var z = zones[k];
            if (Distance(at, (z.CentreX, z.CentreZ)) < MathF.Max(z.Inner, tol)) return (k, Grip.Move);
        }
        return (-1, Grip.None);
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        var now = (Context.Camera.Focus, Context.Camera.Distance);
        if (!dirty && now == drawnFor) return;
        dirty = false;
        drawnFor = now;
        drawn?.QueueFree();
        drawn = Draw();
        Context.Marks.AddChild(drawn);
    }

    MeshInstance3D Draw()
    {
        var g = Context.Geometry;
        Vector3 Ground(float x, float z)
        {
            float gz = -z;
            return new Vector3(x, MathF.Max(g.HeightAt(x, gz), g.WaterY) + 2 * GroundMarks.Lift, gz);
        }
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, GroundMarks.Material(onTop: true));
        void Line(Vector3 a, Vector3 b, Color colour)
        {
            mesh.SurfaceSetColor(colour);
            mesh.SurfaceAddVertex(a);
            mesh.SurfaceSetColor(colour);
            mesh.SurfaceAddVertex(b);
        }
        void Circle(float cx, float cz, float r, Color colour)
        {
            if (r <= 0) return;
            int n = Math.Clamp((int)(r / g.StepX), 24, 128);
            var last = Ground(cx + r, cz);
            for (int i = 1; i <= n; i++)
            {
                float a = MathF.Tau * i / n;
                var p = Ground(cx + r * MathF.Cos(a), cz + r * MathF.Sin(a));
                Line(last, p, colour);
                last = p;
            }
        }
        var zones = view.State.Env.Spheres;
        for (int k = 0; k < zones.Count; k++)
        {
            var z = zones[k];
            var colour = k == view.Selected ? new Color(1, 0.9f, 0.2f) : new Color(0.85f, 0.95f, 1f);
            Circle(z.CentreX, z.CentreZ, z.Inner, colour);
            Circle(z.CentreX, z.CentreZ, z.Outer, colour with { A = 0.55f });
            float t = Tolerance;
            Line(Ground(z.CentreX - t, z.CentreZ), Ground(z.CentreX + t, z.CentreZ), colour);
            Line(Ground(z.CentreX, z.CentreZ - t), Ground(z.CentreX, z.CentreZ + t), colour);
        }
        // the sun's arrow: from its end to the view's centre, the head at the centre
        var sun = new Color(1, 0.75f, 0.1f);
        var (sx, sz) = SunEnd();
        var (ax, az) = Anchor;
        Line(Ground(sx, sz), Ground(ax, az), sun);
        float dx = ax - sx, dz = az - sz, len = MathF.Max(MathF.Sqrt(dx * dx + dz * dz), 1e-3f);
        float ux = dx / len, uz = dz / len, head = Tolerance * 1.5f;
        Line(Ground(ax, az), Ground(ax - head * (ux + 0.5f * uz), az - head * (uz - 0.5f * ux)), sun);
        Line(Ground(ax, az), Ground(ax - head * (ux - 0.5f * uz), az - head * (uz + 0.5f * ux)), sun);
        Circle(sx, sz, Tolerance, sun);
        mesh.SurfaceEnd();
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    public override void Dispose()
    {
        view.State.Changed -= Redraw;
        view.SelectedChanged -= Redraw;
        drawn?.QueueFree();
        drawn = null;
        base.Dispose();
    }
}
