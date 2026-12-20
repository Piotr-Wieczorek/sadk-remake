using Godot;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The camera behind the main menu (<c>CLobbyCamera</c> mode 5, S 004ff420): one of three fly-by presets, from 0.1 in front of
/// its target, the yaw swaying by <c>sin(t / 28 s) / 6</c> radians around the preset's base yaw. The arithmetic is
/// <see cref="LobbyCameraMath"/>. Field of view 72°, near 0.1, far 500.
/// <para>
/// <see cref="Preset"/> changes cut at once: the original adds one key per slot at the frame's time each frame and evaluates
/// at that time, so the newest key is returned exactly and nothing is tweened. [known] S 004ff220, S 004ff280, S 004ff940;
/// lobby-rendering.md §3.8. The main menu's panel 0 shows preset 0, panel 1 preset 1; preset 2 is the online lobby entry.
/// </para>
/// <para>
/// A pose can be given by hand (<see cref="Override"/>) for looking at the village from elsewhere; the time of the sway is
/// the application clock unless <see cref="FixedTime"/> is set (so a screenshot repeats).
/// </para>
/// </summary>
public sealed partial class LobbyMenuCamera : Camera3D
{
    int preset;
    LobbyCameraPreset resolved = LobbyCameraPresets.Of(0);

    /// <summary>
    /// The preset (0..2) the camera looks from.
    /// </summary>
    public int Preset
    {
        get => preset;
        set
        {
            preset = LobbyCameraPresets.Has(value) ? value : 0;
            // resolved once: the frames read no registry
            resolved = LobbyCameraPresets.Of(preset);
            Override = null;
            Apply();
        }
    }

    /// <summary>
    /// A fixed time in seconds for the sway instead of the application clock, or null.
    /// </summary>
    public double? FixedTime { get; set; }

    /// <summary>
    /// A pose instead of the preset's: the target (engine axes), pitch, yaw (without the sway) and distance.
    /// </summary>
    public (System.Numerics.Vector3 Target, float Pitch, float Yaw, float Distance)? Override { get; set; }

    /// <summary>
    /// The pose the camera has now, in Godot's axes.
    /// </summary>
    public LobbyCameraPose Pose { get; private set; }

    public LobbyMenuCamera()
    {
        Name = "MenuCamera";
        Fov = LobbyCameraMath.FovDegrees;
        Near = LobbyCameraMath.Near;
        Far = LobbyCameraMath.Far;
        KeepAspect = KeepAspectEnum.Width;
    }

    public override void _Ready() => Apply();

    public override void _Process(double delta) => Apply();

    double Seconds => FixedTime ?? Time.GetTicksMsec() / 1000.0;

    void Apply()
    {
        Pose = Override is { } o
            ? LobbyCameraMath.Pose(o.Target, o.Pitch, o.Yaw, o.Distance)
            : LobbyCameraMath.Pose(resolved, Seconds);
        var forward = new Vector3(Pose.Forward.X, Pose.Forward.Y, Pose.Forward.Z);
        var eye = new Vector3(Pose.Eye.X, Pose.Eye.Y, Pose.Eye.Z);
        var up = MathF.Abs(forward.Y) > 0.999f ? Vector3.Forward : Vector3.Up;
        Transform = Transform3D.Identity.LookingAt(forward, up) with { Origin = eye };
    }
}
