using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// A free map camera for views outside a match (the map view, a map editor): it orbits a ground focus point and moves
/// the renderer's <see cref="MapRenderer.Camera"/>. Its controls are the input actions of <see cref="CameraActions"/>
/// (by default: right mouse button turns and tilts, left button or W A S D pan, Q and E turn, the wheel zooms). Its
/// speeds, limits and start pose are the remake's own. The match's camera with the original's zoom steps, tilt and
/// border clamp is separate presentation code (renderer.md §8.1).
/// </summary>
public sealed partial class MapCamera : Node
{
    readonly MapRenderer renderer = null!;

    /// <summary>
    /// The ground point the camera orbits.
    /// </summary>
    public Vector3 Focus { get; set; }

    /// <summary>
    /// The turn around the focus, in radians.
    /// </summary>
    public float Yaw { get; set; }

    /// <summary>
    /// The tilt above the ground plane, in radians (2° to 89°).
    /// </summary>
    public float Pitch { get; set; } = Mathf.DegToRad(50);

    /// <summary>
    /// The eye's distance from the focus.
    /// </summary>
    public float Distance { get; set; } = MapRenderer.OriginalEyeDistance;

    public float MinDistance { get; set; } = 5;
    public float MaxDistance { get; set; } = 3000;

    /// <summary>
    /// For Redot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapCamera() { }

    public MapCamera(MapRenderer renderer)
    {
        this.renderer = renderer;
        Name = "MapCamera";
        renderer.MapShown += _ =>
        {
            Focus = Vector3.Zero;
            Apply();
        };
    }

    public override void _Ready() => Apply();

    /// <summary>
    /// Moves the camera to the current focus, yaw, pitch and distance, keeping the eye above the ground and the water,
    /// and tells the renderer.
    /// </summary>
    public void Apply()
    {
        if (renderer.Map is { } map)
        {
            var g = map.Geometry;
            var (x0, x1, z0, z1) = g.Extent;
            var f = Focus;
            f.X = Math.Clamp(f.X, x0, x1);
            f.Z = Math.Clamp(f.Z, z0, z1);
            f.Y = MathF.Max(g.HeightAt(f.X, f.Z), g.WaterY);
            Focus = f;
        }
        var offset = new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch)) * Distance;
        var eye = Focus + offset;
        if (renderer.Map is { } m) eye.Y = MathF.Max(eye.Y, MathF.Max(m.Geometry.HeightAt(eye.X, eye.Z), m.Geometry.WaterY) + 1.5f);
        renderer.Camera.LookAtFromPosition(eye, Focus, Vector3.Up);
        renderer.SetView(Focus, eye.DistanceTo(Focus));
    }

    /// <summary>
    /// Moves the focus by a ground offset seen from the camera (x right, z toward the viewer).
    /// </summary>
    public void Pan(Vector3 by)
    {
        Focus += by.Rotated(Vector3.Up, Yaw) with { Y = 0 };
        Apply();
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        var move = new Vector3(Input.GetAxis(CameraActions.Left, CameraActions.Right), 0, Input.GetAxis(CameraActions.Forward, CameraActions.Back));
        float turn = Input.GetAxis(CameraActions.TurnRight, CameraActions.TurnLeft);
        if (move == Vector3.Zero && turn == 0) return;
        Yaw += turn * (float)delta * 1.5f;
        Pan(move * (float)delta * Distance * 0.8f);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm)
        {
            if (Input.IsActionPressed(CameraActions.Drag)) Pan(new Vector3(-mm.Relative.X, 0, -mm.Relative.Y) * Distance * 0.0015f);
            else if (Input.IsActionPressed(CameraActions.Orbit))
            {
                Yaw -= mm.Relative.X * 0.006f;
                Pitch = Math.Clamp(Pitch + mm.Relative.Y * 0.006f, Mathf.DegToRad(2), Mathf.DegToRad(89));
                Apply();
            }
        }
        else if (e.IsActionPressed(CameraActions.ZoomIn)) { Distance = MathF.Max(Distance * 0.88f, MinDistance); Apply(); }
        else if (e.IsActionPressed(CameraActions.ZoomOut)) { Distance = MathF.Min(Distance * 1.12f, MaxDistance); Apply(); }
    }
}
