namespace Sadk.Presentation.Rendering;

/// <summary>
/// How every reflective material reflects (docs/remake/renderer.md §8.3): the water, the mirroring terrain patterns,
/// and any material a mod adds. Which shader a material draws with in each mode is data
/// (<see cref="ReflectionVariants"/>).
/// </summary>
public enum ReflectionMode
{
    /// <summary>
    /// No reflections: no mirror view; every reflective material takes its no-mirror path (the original's branch for
    /// hardware without a reflection target).
    /// </summary>
    Off,

    /// <summary>
    /// The remake's screen-space reflection: no mirror view; reflective materials march the reflected ray through the
    /// picture and depth drawn so far.
    /// </summary>
    ScreenSpace,

    /// <summary>
    /// The original's planar mirror: a second camera mirrored about the water plane, drawn while a material that reads it
    /// is in view (the default).
    /// </summary>
    Planar,
}

/// <summary>
/// How the fog relates to the camera's distance (renderer.md §11.1).
/// </summary>
public enum FogMode
{
    /// <summary>
    /// The world's distances up to the renderer's reference eye distance (a match map: the original's farthest, 84 units),
    /// scaled with the eye distance beyond.
    /// </summary>
    Dynamic,

    /// <summary>
    /// The world's distances at every zoom (the original's behaviour; a far view sees only fog).
    /// </summary>
    Fixed,

    /// <summary>
    /// No fog.
    /// </summary>
    Off,
}

/// <summary>
/// Which sky is drawn (renderer.md §11).
/// </summary>
public enum SkyStyle
{
    /// <summary>
    /// The remake's cloud layer reaching the horizon (the default).
    /// </summary>
    Clouds,

    /// <summary>
    /// The original's 633-unit dome over the camera.
    /// </summary>
    Original,
}

/// <summary>
/// The world renderers' switches and their defaults (renderer.md §19): the choices are the faithful look's where the
/// original has one; the numbers (reflection size, range and rate, shadow range, region size, anisotropy) are the remake's own
/// settings, not values of the original. Changing a value and calling <see cref="NotifyChanged"/> applies it at once where
/// it is a global or a node property; values that shape meshes or batches (<see cref="RegionBlocks"/>) apply when the
/// next world is shown. Saved as XML later.
/// </summary>
public sealed class RenderSettings
{
    /// <summary>
    /// How every reflective material reflects; planar by default.
    /// </summary>
    public ReflectionMode Reflections { get; set; } = ReflectionMode.Planar;

    /// <summary>
    /// Scales the water's <c>reflectionFactor</c> (1 = the original's).
    /// </summary>
    public float ReflectionStrength { get; set; } = 1;

    /// <summary>
    /// The mirror picture's size relative to the screen.
    /// </summary>
    public float ReflectionScale { get; set; } = 0.5f;

    /// <summary>
    /// The mirror camera's far plane, in world units; it never reaches beyond the fog.
    /// </summary>
    public float ReflectionRange { get; set; } = 1000;

    /// <summary>
    /// The mirror picture is drawn every n-th frame.
    /// </summary>
    public int ReflectionRate { get; set; } = 1;

    /// <summary>
    /// Whether map objects appear in the mirror.
    /// </summary>
    public bool ReflectObjects { get; set; } = true;

    /// <summary>
    /// Whether the mirror view draws shadows (a second shadow map).
    /// </summary>
    public bool ReflectionShadows { get; set; }

    /// <summary>
    /// The depth below which the mirror lookups' 1 / depth offsets (the water's wave noise, the bump of mirroring terrain)
    /// stop growing, in world units (global <c>sadk_mirror_min_depth</c>). The remake's own setting: 0 is the original,
    /// which adds the offsets before the projective divide and so smears the picture's edge right in front of the camera.
    /// </summary>
    public float MirrorMinDepth { get; set; } = 20;

    /// <summary>
    /// The fog's relation to the zoom.
    /// </summary>
    public FogMode Fog { get; set; } = FogMode.Dynamic;

    /// <summary>
    /// The sky.
    /// </summary>
    public SkyStyle Sky { get; set; } = SkyStyle.Clouds;

    /// <summary>
    /// The sun's shadow map.
    /// </summary>
    public bool Shadows { get; set; } = true;

    /// <summary>
    /// How far the shadow map reaches, relative to the camera's eye distance.
    /// </summary>
    public float ShadowRange { get; set; } = 2.5f;

    /// <summary>
    /// How much of the direct light a shadow takes away, relative to the world's own strength (1).
    /// </summary>
    public float ShadowDarkness { get; set; } = 1;

    /// <summary>
    /// The object light's N · L per pixel instead of per vertex (the remake's option; global <c>sadk_pixel_light</c>).
    /// </summary>
    public bool PixelLight { get; set; } = true;

    /// <summary>
    /// The foliage the original blends, drawn blended and sorted instead of as opaque cutouts (renderer.md §12).
    /// </summary>
    public bool BlendedFoliage { get; set; }

    /// <summary>
    /// The side of a batching region in the world's blocks (a map's terrain blocks of 4 × 4 cells; renderer.md §4.3).
    /// </summary>
    public int RegionBlocks { get; set; } = 4;

    /// <summary>
    /// Anisotropic filtering of the views (2, 4, 8 or 16 samples; 0 off).
    /// </summary>
    public int Anisotropy { get; set; } = 16;

    /// <summary>
    /// Raised by <see cref="NotifyChanged"/>.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Applies changed values to the renderers that use these settings.
    /// </summary>
    public void NotifyChanged() => Changed?.Invoke();
}
