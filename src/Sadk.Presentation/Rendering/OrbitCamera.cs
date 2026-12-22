using Godot;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A free camera for views outside a match (a map view, a map editor, a look at the lobby village): it orbits a ground
/// focus point and moves a world renderer's <see cref="WorldRenderer.Camera"/>, keeping the focus inside the world's
/// <see cref="WorldRenderer.Bounds"/> and the eye above its <see cref="WorldRenderer.GroundHeight"/>. Its controls are the
/// input actions of <see cref="CameraActions"/> (by default: right mouse button turns and tilts, left button or W A S D
/// pan, Q and E turn, the wheel zooms, R turns it back to the start orientation). Its speeds, limits and start pose are the remake's own. The match's camera with
/// the original's zoom steps, tilt and border clamp is separate presentation code (renderer.md §8.1).
/// <para>
/// It only reacts to input nothing else took: a key or button counts as held once its press has reached
/// <c>_UnhandledInput</c>, so typing into a field, a key a focused control uses, a click on the interface or anything
/// under a modal overlay never moves it. It moves in real time (<see cref="PresentationClock.RealDelta"/>) and keeps
/// working while the game is paused or sped up.
/// </para>
/// </summary>
public sealed partial class OrbitCamera : Node
{
    readonly WorldRenderer renderer = null!;

    // the actions whose press reached the camera and that are still down
    readonly HashSet<string> held = new();

    static readonly string[] HoldActions =
    {
        CameraActions.Forward, CameraActions.Back, CameraActions.Left, CameraActions.Right,
        CameraActions.TurnLeft, CameraActions.TurnRight, CameraActions.Drag, CameraActions.Orbit,
    };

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
    public float Pitch { get; set; } = DefaultPitch;

    /// <summary>
    /// The steepest tilt at an eye distance (null: none, the tilt is <see cref="Pitch"/> at every distance): a view that flattens
    /// as it comes near the ground, as a match's camera does with its zoom (the map editor's, map-editor.md §3). The tilt shown is
    /// the smaller of the two (<see cref="ShownPitch"/>); <see cref="Pitch"/> is kept, so zoomed out again the view is as steep as
    /// before.
    /// </summary>
    public Func<float, float>? PitchLimit { get; set; }

    /// <summary>
    /// The tilt the view has now: <see cref="Pitch"/>, held to <see cref="PitchLimit"/> at the current distance.
    /// </summary>
    public float ShownPitch => PitchLimit is { } limit ? MathF.Min(Pitch, limit(Distance)) : Pitch;

    /// <summary>
    /// Tilts the view by an angle from the tilt it shows (a turn with the mouse), within 2° to 89°.
    /// </summary>
    public void Tilt(float by)
    {
        Pitch = Math.Clamp(ShownPitch + by, Mathf.DegToRad(2), Mathf.DegToRad(89));
        Apply();
    }

    /// <summary>
    /// The tilt the camera starts with and <see cref="ResetOrientation"/> returns to: 50° (the remake's own).
    /// </summary>
    public static readonly float DefaultPitch = Mathf.DegToRad(50);

    /// <summary>
    /// The eye's distance from the focus; starts at the renderer's <see cref="WorldRenderer.ReferenceEyeDistance"/>.
    /// </summary>
    public float Distance { get; set; }

    public float MinDistance { get; set; } = 5;
    public float MaxDistance { get; set; } = DefaultMaxDistance;

    /// <summary>
    /// The farthest eye distance by default (the remake's own); the original match camera's unlocked zoom reaches as far.
    /// </summary>
    public const float DefaultMaxDistance = 3000;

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
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = WorldRenderer.CameraProcessPriority;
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
        float pitch = ShownPitch;
        var offset = new Vector3(MathF.Sin(Yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(Yaw) * MathF.Cos(pitch)) * Distance;
        var eye = Focus + offset;
        eye.Y = MathF.Max(eye.Y, renderer.GroundHeight(eye.X, eye.Z) + Clearance);
        renderer.Camera.LookAtFromPosition(eye, Focus, Vector3.Up);
        renderer.SetView(Focus, eye.DistanceTo(Focus));
    }

    /// <summary>
    /// Puts the camera over another ground point at once (a minimap click, a message): a jump of the view
    /// (<see cref="WorldRenderer.JumpView"/>).
    /// </summary>
    public void JumpTo(Vector3 focus)
    {
        Focus = focus;
        renderer.JumpView();
        Apply();
    }

    /// <summary>
    /// Turns the camera back to its start orientation, no turn and the start tilt (<see cref="DefaultPitch"/>), keeping the focus
    /// and the distance (the action <see cref="CameraActions.ResetOrientation"/>).
    /// </summary>
    public void ResetOrientation()
    {
        Yaw = 0;
        Pitch = DefaultPitch;
        Apply();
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
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // a release the interface took (the focus moved on meanwhile) ends the hold as well
        held.RemoveWhere(static a => !Input.IsActionPressed(InputActions.Name(a)));
        var move = new Vector3(Axis(CameraActions.Left, CameraActions.Right), 0, Axis(CameraActions.Forward, CameraActions.Back));
        // turning right takes the eye round to the +x side, as the match camera's Delete does (CameraRules.TurnDelete: the yaw
        // to +1.5); turning left the other way, as its Insert
        float turn = Axis(CameraActions.TurnLeft, CameraActions.TurnRight);
        if (move == Vector3.Zero && turn == 0) return;
        float dt = (float)renderer.Clock.RealDelta;
        Yaw += turn * dt * 1.5f;
        Pan(move * dt * Distance * 0.8f);
    }

    float Strength(string action) => held.Contains(action) ? Input.GetActionStrength(action) : 0;

    float Axis(string negative, string positive) => Strength(positive) - Strength(negative);

    /// <summary>
    /// Which input events the camera takes (all when null): a screen whose own keys and mouse buttons overlap the camera's
    /// actions (the map editor's mode keys and tool clicks) keeps them to itself.
    /// </summary>
    public Func<InputEvent, bool>? Takes { get; set; }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Takes is { } takes && !takes(e)) return;
        foreach (var a in HoldActions)
        {
            if (e.IsActionPressed(InputActions.Name(a))) held.Add(a);
            else if (e.IsActionReleased(InputActions.Name(a))) held.Remove(a);
        }
        if (e is InputEventMouseMotion mm)
        {
            if (held.Contains(CameraActions.Drag)) Pan(new Vector3(-mm.Relative.X, 0, -mm.Relative.Y) * Distance * 0.0015f);
            else if (held.Contains(CameraActions.Orbit))
            {
                Yaw -= mm.Relative.X * 0.006f;
                Tilt(mm.Relative.Y * 0.006f);
            }
        }
        else if (e.IsActionPressed(InputActions.Name(CameraActions.ZoomIn))) { Distance = MathF.Max(Distance * 0.88f, MinDistance); Apply(); }
        else if (e.IsActionPressed(InputActions.Name(CameraActions.ZoomOut))) { Distance = MathF.Min(Distance * 1.12f, MaxDistance); Apply(); }
        else if (e.IsActionPressed(InputActions.Name(CameraActions.ResetOrientation))) ResetOrientation();
    }
}
