using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A free camera for views outside a match (a map view, a map editor, a look at the lobby village): it orbits a ground
/// focus point and moves a world renderer's <see cref="WorldRenderer.Camera"/>, keeping the focus inside the world's
/// <see cref="WorldRenderer.Bounds"/> and the eye above its <see cref="WorldRenderer.GroundHeight"/>. Its controls are the
/// input actions of <see cref="CameraActions"/> (by default: right mouse button turns and tilts, left button or W A S D
/// pan, Q and E turn, the wheel zooms). Its speeds, limits and start pose are the remake's own. The match's camera with
/// the original's zoom steps, tilt and border clamp is separate presentation code (renderer.md §8.1).
/// </summary>
public sealed partial class OrbitCamera : Node
{
    readonly WorldRenderer renderer = null!;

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
    /// The eye's distance from the focus; starts at the renderer's <see cref="WorldRenderer.ReferenceEyeDistance"/>.
    /// </summary>
    public float Distance { get; set; }

    public float MinDistance { get; set; } = 5;
    public float MaxDistance { get; set; } = 3000;

    /// <summary>
    /// How far the eye keeps above the ground.
    /// </summary>
    public float Clearance { get; set; } = 1.5f;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public OrbitCamera() { }

    public OrbitCamera(WorldRenderer renderer)
    {
        this.renderer = renderer;
        Name = "OrbitCamera";
        Distance = renderer.ReferenceEyeDistance;
        renderer.Shown += WorldShown;
    }

    void WorldShown()
    {
        Focus = Vector3.Zero;
        Apply();
    }

    public override void _Ready() => Apply();

    public override void _ExitTree() => renderer.Shown -= WorldShown;

    /// <summary>
    /// Moves the camera to the current focus, yaw, pitch and distance, keeping the focus in the world and the eye above the
    /// ground, and tells the renderer.
    /// </summary>
    public void Apply()
    {
        var f = Focus;
        if (renderer.Bounds is { } b)
        {
            f.X = Math.Clamp(f.X, b.X0, b.X1);
            f.Z = Math.Clamp(f.Z, b.Z0, b.Z1);
        }
        f.Y = renderer.GroundHeight(f.X, f.Z);
        Focus = f;
        var offset = new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch)) * Distance;
        var eye = Focus + offset;
        eye.Y = MathF.Max(eye.Y, renderer.GroundHeight(eye.X, eye.Z) + Clearance);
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
