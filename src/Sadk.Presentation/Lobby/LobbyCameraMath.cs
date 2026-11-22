using System.Numerics;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// One of the main menu camera's fly-by presets (<c>CLobbyCamera</c> mode 5, S 004ff420): where it looks, how far up or down
/// and the yaw it sways around. <c>Target</c> is in the original's engine axes, as the exe stores it.
/// </summary>
public readonly record struct LobbyCameraPreset(Vector3 Target, float Pitch, float BaseYaw);

/// <summary>
/// The camera's pose in Godot's axes: the eye, the point it looks at, the direction it looks in (unit length) and its up.
/// </summary>
public readonly record struct LobbyCameraPose(Vector3 Eye, Vector3 Target, Vector3 Forward, Vector3 Up);

/// <summary>
/// The menu camera of the lobby village (<c>CLobbyCamera::UpdatePresetModeKeys</c> S 004ff420, evaluated by S 004ff940;
/// lobby-world-client.md §2.6, §3.7), apart from Godot's nodes so it can be tested. The constants are the exe's own, the only
/// game data in the remake's code.
/// <para>
/// Mode 5 feeds a target key (the preset's target) and an orbit key: the orientation
/// <c>FromAxisAngle(Y, yaw) · FromAxisAngle(X, pitch)</c> with yaw = <c>sin(t / 28) / 6 + baseYaw</c> (t in seconds of the
/// application clock) and the distance 0.1. The eye is <c>target + orientation · (0, 0, −1) · distance</c>, and the camera
/// looks along <c>orientation · (0, 0, 1)</c>. [known] S 004ff420, S 004ff940
/// </para>
/// </summary>
public static class LobbyCameraMath
{
    /// <summary>
    /// The fly-by's distance from the target. [known] S 004ff420
    /// </summary>
    public const float Distance = 0.1f;

    /// <summary>
    /// The horizontal field of view in degrees (<c>72</c> times the exe's degree factor, S 004ff420; mode 4 uses 64): the
    /// engine's perspective matrix takes the angle across (x scale <c>1 / tan(fov / 2)</c>, y scale that times width / height,
    /// S 006e97e0), so the vertical angle follows the window's shape (<c>Camera3D.KeepAspect</c> Width). [known]
    /// </summary>
    public const float FovDegrees = 72f;

    /// <summary>
    /// The near and far clip planes. [known] S 004fef10
    /// </summary>
    public const float Near = 0.1f, Far = 500f;

    /// <summary>
    /// The view depth at which the depth buffer's z of the original's projection reaches <paramref name="z"/>, or null when it
    /// never does (z at or beyond the far plane's value, just over 1). The device's table fog runs on that z, not on the
    /// distance (lobby-rendering.md §3.2), so a fog range in world-sized numbers, as every zone's is, fogs nothing.
    /// [inferred] from the original's look; the states [known] S 004d3ae0
    /// </summary>
    public static float? FogDepth(float z)
    {
        float a = Far / (Far - Near);
        if (z >= a) return null;
        return Near / (1 - Math.Max(z, 0) / a);
    }

    /// <summary>
    /// The sway's time scale (28 seconds per radian of the sine's argument) and divisor (its amplitude in radians is 1 / 6).
    /// [known] S 004ff420
    /// </summary>
    public const float SwaySeconds = 28f, SwayDivisor = 6f;

    /// <summary>
    /// The presets 0 to 2 by <c>CLobbyCamera.presetIndex</c> (+0x448). The decompile's float constants: target
    /// 0xc1c5851f 0x40168c15 0xc25f676d, pitch 0.004340168, yaw −6.0763054 for preset 0, and so on. [known] S 004ff420
    /// </summary>
    public static readonly IReadOnlyList<LobbyCameraPreset> Presets =
    [
        new(new Vector3(-24.690000534f, 2.352299929f, -55.851001740f), 0.004340168f, -6.0763054f),
        new(new Vector3(-7.258500099f, 4.637599945f, -45.756698608f), -0.03906264f, -6.701304f),
        new(new Vector3(-41.242500305f, 4.737999916f, 8.837800026f), -0.14322917f, -5.4882812f),
    ];

    /// <summary>
    /// The yaw at <paramref name="seconds"/> of the application clock: the preset's base yaw plus the sway.
    /// </summary>
    public static float Yaw(LobbyCameraPreset preset, double seconds) =>
        preset.BaseYaw + (float)Math.Sin(seconds / SwaySeconds) / SwayDivisor;

    /// <summary>
    /// The direction the camera looks in the engine's axes: <c>orientation · (0, 0, 1)</c> for yaw about y after pitch about
    /// x, both turning vectors as the Hamilton product does: (sin yaw · cos pitch, −sin pitch, cos yaw · cos pitch).
    /// </summary>
    public static Vector3 EngineForward(float yaw, float pitch) =>
        new(MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>
    /// The pose of preset <paramref name="index"/> (0..2; others as 0) at <paramref name="seconds"/>, in Godot's axes.
    /// </summary>
    public static LobbyCameraPose Pose(int index, double seconds, float distance = Distance)
    {
        var preset = Presets[index is >= 0 and < 3 ? index : 0];
        return Pose(preset.Target, preset.Pitch, Yaw(preset, seconds), distance);
    }

    /// <summary>
    /// The pose of a camera aimed at <paramref name="engineTarget"/> (engine axes) with the given pitch and yaw.
    /// </summary>
    public static LobbyCameraPose Pose(Vector3 engineTarget, float pitch, float yaw, float distance = Distance)
    {
        var forward = EngineForward(yaw, pitch);
        var eye = engineTarget - forward * distance;
        return new LobbyCameraPose(LobbyAxes.ToWorld(eye), LobbyAxes.ToWorld(engineTarget), LobbyAxes.ToWorld(forward), Vector3.UnitY);
    }
}
