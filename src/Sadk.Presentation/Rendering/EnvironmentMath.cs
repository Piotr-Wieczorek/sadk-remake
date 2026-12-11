using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The arithmetic of a world's environment (docs/remake/renderer.md §11, §11.1), apart from Godot's nodes so it can be
/// tested.
/// </summary>
public static class EnvironmentMath
{
    /// <summary>
    /// The factor of the direct light in shadow: 1 − clamp(clamp((|elevation| − 20°) / 20°, 0, 1) × shadowIntensity, 0, 1)
    /// (MapEnvData::ApplyToDevice S 006ae3a0, SetInverseClampedFloat_15c S 004f5120). <c>darkness</c> scales how much
    /// light the shadow takes away (1 = the world's own strength; <see cref="RenderSettings.ShadowDarkness"/>).
    /// </summary>
    public static float ShadowFactor(int elevationDeg, float shadowIntensity, float darkness = 1)
    {
        float e = Math.Clamp((MathF.Abs(elevationDeg) - 20f) / 20f, 0, 1);
        float taken = Math.Clamp(e * shadowIntensity, 0, 1);
        return 1 - Math.Clamp(taken * darkness, 0, 1);
    }

    /// <summary>
    /// The fog's distances for a camera <c>eyeDistance</c> units from its focus (renderer.md §11.1): the world's own up to
    /// the reference eye distance <c>e0</c> (<see cref="WorldRenderer.ReferenceEyeDistance"/>); beyond it, with
    /// <see cref="FogMode.Dynamic"/>, both scaled by <c>eyeDistance / e0</c>. <see cref="FogMode.Off"/> gives no fog (null),
    /// and so does a fog that ends within 1 unit (the world has none).
    /// </summary>
    public static (float Start, float End)? Fog(float start, float end, float eyeDistance, FogMode mode, float e0)
    {
        if (mode == FogMode.Off || end <= 1) return null;
        float scale = mode == FogMode.Dynamic && e0 > 0 && eyeDistance > e0 ? eyeDistance / e0 : 1;
        return (start * scale, end * scale);
    }

    /// <summary>
    /// The camera's far plane: just beyond the fog's end, where nothing more is seen; without fog 3000, or just beyond
    /// <paramref name="reach"/> (the world's farthest point from the eye, <see cref="Reach"/>) when that is farther, so a free
    /// camera far out over a large map sees all of it (the maintainer's tester, 2026-12-11: the map editor cut a map's far
    /// part off, with the fog off) (the remake's own values).
    /// </summary>
    public static float FarPlane((float Start, float End)? fog, float reach = 0) =>
        fog is { } f ? f.End * 1.02f : MathF.Max(3000f, reach * 1.02f);

    /// <summary>
    /// The distance from the eye to the farthest corner of the world's extent (x0, x1, z0, z1) on the ground plane (y 0);
    /// 0 without an extent.
    /// </summary>
    public static float Reach(Vector3 eye, (float X0, float X1, float Z0, float Z1)? bounds)
    {
        if (bounds is not { } b) return 0;
        float dx = MathF.Max(MathF.Abs(eye.X - b.X0), MathF.Abs(eye.X - b.X1));
        float dz = MathF.Max(MathF.Abs(eye.Z - b.Z0), MathF.Abs(eye.Z - b.Z1));
        return MathF.Sqrt(dx * dx + dz * dz + eye.Y * eye.Y);
    }

    /// <summary>
    /// How far the sun's shadow map reaches: <c>range</c> times the eye distance, at least 30 and at most 1500 units, and
    /// never beyond the far plane (the remake's own values).
    /// </summary>
    public static float ShadowDistance(float eyeDistance, float range, float far) =>
        MathF.Min(Math.Clamp(eyeDistance * range, 30f, 1500f), far);
}
