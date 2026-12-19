using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The planar mirror (docs/remake/renderer.md §8.3; the original's RenderReflectionPass S 00680ab0): the scene seen from
/// the main camera mirrored about the mirror plane (<see cref="EnvironmentRig.MirrorPlaneY"/>; a map's water level), into a picture that any material may read (globals
/// <c>sadk_mirror_tex</c>, <c>sadk_mirror_vp</c>, <c>sadk_mirror_enabled</c>; <c>shaders/sadk/reflection_planar.gdshaderinc</c>). A
/// second render of the scene, so it is drawn only in the planar reflection mode and only while a box that some layer
/// requested (<see cref="WorldRenderer.Mirror"/>) is in the main camera's view, as the original draws its reflection scene
/// only while water or ice is visible.
/// <para>
/// Godot's camera cannot hold a mirror matrix (the original reflects the view by diag(1, −1, 1), S 006d7cc0); with the
/// mirrored eye, view direction and up vector its frustum is the mirrored frustum and the picture comes out flipped
/// left to right only. Materials look it up by projecting each point through this camera; a lookup that shifts along the
/// picture's vertical axis (the ice's bump) therefore moves the way the original's does.
/// </para>
/// <para>
/// A guard band of a quarter of the picture above and below the screen at the same pixel density keeps the lookups'
/// offsets inside the picture (the remake's own; the original's covers the screen exactly and clamps). The camera's cull
/// mask holds <see cref="RenderLayers.MirrorMarker"/>, which shaders test to tell the mirror pass
/// (<c>sadk_is_mirror_pass</c>) and draw only what is above the water there.
/// </para>
/// </summary>
public sealed partial class MirrorView : SubViewport
{
    /// <summary>
    /// The guard band above and below the screen, as a fraction of the screen's height (the remake's own).
    /// </summary>
    public const float GuardBand = 0.25f;

    readonly Camera3D camera = null!;
    readonly FrustumPlanes frustum = new();
    readonly MirrorSchedule schedule = new();

    /// <summary>
    /// Whether the mirror still draws the pictures of its warm-up (<see cref="MirrorSchedule"/>): the first ones after a shown
    /// world asked for it, drawn before any requested box is in view.
    /// </summary>
    public bool Warming => schedule.Warming;

    /// <summary>
    /// No world is shown: the mirror is not drawn, and it warms up again for the next world that asks for it.
    /// </summary>
    public void Rest()
    {
        schedule.Rest();
        BoxesInView = 0;
        if (RenderTargetUpdateMode != UpdateMode.Disabled) RenderTargetUpdateMode = UpdateMode.Disabled;
    }

    /// <summary>
    /// How many requested boxes were in view in the last frame (counted only up to the first while the counting is not
    /// asked for; see <see cref="CountAll"/>).
    /// </summary>
    public int BoxesInView { get; private set; }

    /// <summary>
    /// Counts every requested box in view each frame, for a performance readout; otherwise the count stops at the first.
    /// </summary>
    public bool CountAll { get; set; }

    /// <summary>
    /// How many frames the mirror has looked at the view since it was made.
    /// </summary>
    public int Frames { get; private set; }

    /// <summary>
    /// Layers the mirror leaves out whatever the settings reflect, for measuring (<see cref="RenderLayers.Parse"/>); takes
    /// effect at the next <see cref="Apply"/>.
    /// </summary>
    public uint Hidden { get; set; }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MirrorView() { }

    public MirrorView(Godot.Environment environment)
    {
        Name = "Mirror";
        Size = new Vector2I(16, 16);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        camera = new Camera3D { Name = "MirrorCamera", Environment = environment, Current = true };
        AddChild(camera);
    }

    /// <summary>
    /// The cull mask for the settings: by the reflection detail level (<see cref="RenderSettings.ReflectionDetail"/>, the original's
    /// <c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0: the sky always, from 1 the terrain, from 2 the buildings, from 3 the
    /// characters, at 4 everything; the terrain never finer than the fine grid, <see cref="RenderLayers.MirrorTerrain"/> in place
    /// of <see cref="RenderLayers.TerrainFiner"/>) with the objects only when they are reflected (<see cref="RenderSettings.ReflectObjects"/>),
    /// the shadowless sun copy (or the sun with its shadow map when shadows are reflected), and the marker.
    /// </summary>
    public static uint CullMask(RenderSettings s)
    {
        uint m = (s.ReflectionShadows ? RenderLayers.Sun : RenderLayers.MirrorSun) | RenderLayers.MirrorMarker;
        int d = s.ReflectionDetail;
        if (d > 0) m |= RenderLayers.Terrain | RenderLayers.MirrorTerrain;
        if (s.ReflectObjects)
        {
            if (d > 1) m |= RenderLayers.Buildings;
            if (d > 2) m |= RenderLayers.Characters;
            if (d > 3) m |= RenderLayers.Objects | RenderLayers.Particles;
        }
        return m;
    }

    /// <summary>
    /// The widest mirror picture the original's mirror quality allows: <c>128 &lt;&lt; trunc(q · 4)</c> pixels, the level limited to
    /// 0..4 (<c>WorldRenderer::SetReflectionQuality</c> S 006a64c0).
    /// </summary>
    public static int MaxWidth(float mirrorQuality) => 128 << Math.Clamp((int)(mirrorQuality * 4f), 0, 4);

    /// <summary>
    /// Takes up the settings: what is reflected, and the texture filtering.
    /// </summary>
    public void Apply(RenderSettings s)
    {
        camera.CullMask = CullMask(s) & ~Hidden;
        AnisotropicFilteringLevel = WorldRenderer.Anisotropy(s);
        TextureMipmapBias = s.MipmapBias;
        schedule.RestartRate();
    }

    /// <summary>
    /// The frame's mirror: drawn only in the planar reflection mode (<see cref="RenderSettings.Reflections"/>) and while a
    /// requested box is in the main camera's view, every
    /// <see cref="RenderSettings.ReflectionRate"/>-th frame, and in the first frames after a shown world asked for it
    /// (<see cref="MirrorSchedule"/>: the first picture's cost lies under the loading panel); its range ends at <c>far</c>
    /// (the fog's end) or <see cref="RenderSettings.ReflectionRange"/>, whichever is nearer.
    /// </summary>
    public void Frame(WorldRenderer renderer, float planeY, float far, RenderSettings s)
    {
        var main = renderer.Camera;
        Frames++;
        bool wanted = s.Reflections == ReflectionMode.Planar && renderer.Mirror.Any;
        BoxesInView = wanted ? renderer.Mirror.CountInView(frustum.Read(main), CountAll ? int.MaxValue : 1) : 0;
        switch (schedule.Next(wanted, BoxesInView > 0, s.ReflectionRate))
        {
            case MirrorDraw.Off:
                RenderTargetUpdateMode = UpdateMode.Disabled;
                return;
            // between two pictures of a lower rate: the picture and the camera it was taken with stay until the next one
            case MirrorDraw.Keep:
                return;
            case MirrorDraw.Once:
                RenderTargetUpdateMode = UpdateMode.Once;
                break;
            default:
                RenderTargetUpdateMode = UpdateMode.Always;
                break;
        }
        var screen = main.GetViewport().GetVisibleRect().Size;
        var scaled = screen * Math.Clamp(s.ReflectionScale, 0.1f, 1);
        // no wider than the original's target of its mirror quality (the screen's shape kept)
        int widest = MaxWidth(s.MirrorQuality);
        if (scaled.X > widest) scaled *= widest / scaled.X;
        var size = (Vector2I)(scaled * new Vector2(1, 1 + 2 * GuardBand));
        if (Size != size && size.X > 0 && size.Y > 0) Size = size;
        var t = main.GlobalTransform;
        var pos = new Vector3(t.Origin.X, 2 * planeY - t.Origin.Y, t.Origin.Z);
        var fwd = -t.Basis.Z;
        fwd.Y = -fwd.Y;
        // the main camera's up, mirrored: never parallel to the mirrored view direction, and it keeps the frustum's roll
        var up = t.Basis.Y;
        up.Y = -up.Y;
        // the guard band widens the vertical field at the same pixel density: with a horizontal field of view (the
        // original's, KeepAspect Width) the taller picture does that by itself; with a vertical one the angle grows
        camera.KeepAspect = main.KeepAspect;
        camera.Fov = main.KeepAspect == Camera3D.KeepAspectEnum.Width
            ? main.Fov
            : Mathf.RadToDeg(2 * MathF.Atan(MathF.Tan(Mathf.DegToRad(main.Fov) / 2) * (1 + 2 * GuardBand)));
        camera.Near = main.Near;
        camera.Far = MathF.Min(far, s.ReflectionRange);
        camera.LookAtFromPosition(pos, pos + fwd, up);
        var vp = camera.GetCameraProjection() * new Projection(camera.GlobalTransform.AffineInverse());
        RenderGlobals.Set("sadk_mirror_vp", vp);
        RenderGlobals.Set("sadk_mirror_offset_scale", new Vector2(1, 1 / (1 + 2 * GuardBand)));
    }
}
