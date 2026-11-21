using Godot;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The render layers the faithful lobby materials use besides the objects' own (layer 1): a marker only the mirror camera
/// sees, by which the shaders tell the mirror view (<c>shaders/lobby/lobby_common.gdshaderinc</c>), and the layers of the
/// zone's sun and of its shadowless copy, so that each camera sees one light. The remake's own.
/// </summary>
public static class LobbyLayers
{
    /// <summary>The mirror view's marker (bit 19, as the match renderer's <c>RenderLayers.MirrorMarker</c>).</summary>
    public const uint MirrorMarker = 1u << 19;

    /// <summary>The zone's sun, with its shadow map.</summary>
    public const uint Sun = 1u << 17;

    /// <summary>The sun's copy without a shadow map, for a mirror view without shadows.</summary>
    public const uint MirrorSun = 1u << 18;

    /// <summary>Every layer a camera can see.</summary>
    public const uint All = (1u << 20) - 1;
}

/// <summary>
/// The water's reflection (the original's reflection view: <c>CGfxView</c> with owner 2 and a 256 × 256 target, S 00508e70;
/// <c>SetWaterClipPlane</c> S 004feeb0 and <c>ApplyWaterReflection</c> S 004ff880; lobby-rendering.md §3.6): the zone seen
/// from the main camera mirrored about y = +0.1 (<c>waterHeight</c> −0.1, the reflection's translation −2 · waterHeight).
/// <para>
/// Godot's camera cannot hold the original's mirror matrix (view × diag(1, −1, 1)); with the mirrored eye, view direction
/// and up vector its frustum is the mirrored one and the picture comes out flipped left to right, which the water's lookup
/// takes into account (it projects through this camera; <c>shaders/lobby/lobby_water.gdshaderinc</c>). The picture keeps the
/// main view's shape at a fraction of its size, as the match's planar mirror (<see cref="Sadk.Presentation.Rendering.MirrorView"/>),
/// where the original squeezes the screen into 256 × 256; the mirror
/// view's clip plane is the shaders' (<c>lobby_mirror_clip</c>), and it draws with the main view's fog, as the original's
/// does.
/// </para>
/// </summary>
public sealed partial class LobbyMirror : SubViewport
{
    /// <summary>The original's reflection target (S 00508e70: 256 × 256); the remake sizes its picture by the settings.</summary>
    public const int OriginalSize = 256;

    /// <summary>The tweakable <c>Lobby/WaterHeight</c> (−0.1): the mirror lies at −waterHeight. [known] S 004feeb0</summary>
    public const float WaterHeight = -0.1f;

    /// <summary>The mirror plane's height: y' = 2 · <see cref="MirrorY"/> − y.</summary>
    public const float MirrorY = -WaterHeight;

    readonly Camera3D camera = null!;

    public LobbyMirror()
    {
        Name = "LobbyMirror";
        Size = new Vector2I(OriginalSize, OriginalSize);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        camera = new Camera3D { Name = "MirrorCamera", Current = true };
        AddChild(camera);
    }

    /// <summary>
    /// Follows the main camera for this frame and returns the mirror camera's view-projection (what the water projects its
    /// points through). The picture is <paramref name="scale"/> of the screen (0.1..1), no wider than <paramref name="widest"/>
    /// pixels, in the screen's shape.
    /// </summary>
    public Projection Follow(Camera3D main, uint cullMask, float scale, int widest)
    {
        var scaled = main.GetViewport().GetVisibleRect().Size * Math.Clamp(scale, 0.1f, 1);
        if (scaled.X > widest) scaled *= widest / scaled.X;
        var size = new Vector2I(Math.Max(1, (int)scaled.X), Math.Max(1, (int)scaled.Y));
        if (Size != size) Size = size;
        var t = main.GlobalTransform;
        var pos = new Vector3(t.Origin.X, 2 * MirrorY - t.Origin.Y, t.Origin.Z);
        var fwd = -t.Basis.Z;
        fwd.Y = -fwd.Y;
        var up = t.Basis.Y;
        up.Y = -up.Y;
        camera.CullMask = cullMask;
        camera.KeepAspect = main.KeepAspect;
        camera.Fov = main.Fov;
        camera.Near = main.Near;
        camera.Far = main.Far;
        camera.LookAtFromPosition(pos, pos + fwd, up);
        return camera.GetCameraProjection() * new Projection(camera.GlobalTransform.AffineInverse());
    }
}
