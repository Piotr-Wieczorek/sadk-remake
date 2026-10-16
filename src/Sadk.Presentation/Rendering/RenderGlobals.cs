using Godot;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The world renderers' global shader parameters (docs/remake/renderer.md §7.3). The engine declares them once when the
/// game starts (<see cref="DeclareAll"/>), so they exist before any shader compiles and for as long as the game runs,
/// whichever mods come and go; the game's project declares none. The shaders read them through the engine's
/// <c>shaders/sadk/globals.gdshaderinc</c> (and <c>fog.gdshaderinc</c>), which declare each one once. Switches are globals
/// so that they apply at once without recompiling a shader.
/// <para>
/// A mod that needs globals of its own declares them with <see cref="Declare"/> in its <c>OnLoad</c> and takes them away
/// with <see cref="Remove"/> in its <c>OnUnload</c>; the names of the engine's globals start with <c>sadk_</c>.
/// </para>
/// </summary>
public static class RenderGlobals
{
    /// <summary>
    /// One global: name, type and the value it has before a renderer sets it.
    /// </summary>
    public sealed record Global(string Name, GlobalType Type, Variant Default);

    /// <summary>
    /// The renderer's globals. Their declared values only stand until a renderer sets them from the map, the settings
    /// files and the render settings, so they are neutral (no light, no sky, unit scales), never values of the original's
    /// data.
    /// </summary>
    public static IReadOnlyList<Global> All { get; } = new Global[]
    {
        // light (the original's model, set by the environment from the map and its spheres)
        new("sadk_light_color", GlobalType.Vec3, Vector3.Zero),
        new("sadk_ambient", GlobalType.Vec3, Vector3.Zero),
        new("sadk_shadow", GlobalType.Float, 1f),
        new("sadk_light_dir", GlobalType.Vec3, new Vector3(0, -1, 0)),
        new("sadk_pixel_light", GlobalType.Bool, true),
        // sky
        new("sadk_sky_tex", GlobalType.Sampler2D, default(Variant)),
        new("sadk_sky_has_tex", GlobalType.Bool, false),
        new("sadk_sky_background", GlobalType.Vec3, Vector3.Zero),
        new("sadk_sky_rot", GlobalType.Vec2, new Vector2(1, 0)),
        new("sadk_sky_apex", GlobalType.Vec3, Vector3.Zero),
        // time: the presentation clock, which stops when the game is paused (shaders read it instead of TIME)
        new("sadk_time", GlobalType.Float, 0f),
        new("sadk_real_time", GlobalType.Float, 0f),
        // mirror (the planar reflection picture, read by the water and the ice); the minimum depth of the 1 / depth
        // offsets is the remake's own setting (0 = the original)
        new("sadk_mirror_tex", GlobalType.Sampler2D, default(Variant)),
        new("sadk_mirror_vp", GlobalType.Mat4, Projection.Identity),
        new("sadk_mirror_min_depth", GlobalType.Float, 0f),
        new("sadk_mirror_enabled", GlobalType.Bool, false),
        // the mirror picture is taller than the screen (MirrorView.GuardBand): the original's offsets, in screen fractions,
        // shrink by that much vertically in its coordinates
        new("sadk_mirror_offset_scale", GlobalType.Vec2, Vector2.One),
        // the world: the mirror plane (EnvironmentRig.MirrorPlaneY; a map's water level), the world's rectangle beyond
        // which lies its border, and the height scale, set by the world-specific renderer when it shows its world
        new("sadk_water_level", GlobalType.Float, 0f),
        new("sadk_map_rect", GlobalType.Vec4, new Vector4(-1e9f, 1e9f, -1e9f, 1e9f)),
        new("sadk_height_scale", GlobalType.Float, 1f),
        // the world's own fog distances without the scaling with the zoom (shaders/sadk/fog.gdshaderinc), set every
        // frame by the environment (EnvironmentRig.SetLight)
        new("sadk_fog_start", GlobalType.Float, 0f),
        new("sadk_fog_end", GlobalType.Float, 0f),
        // the fog in effect (start, end; scaled with the zoom per RenderSettings.Fog; no fog while the end is not beyond
        // the start), whether the mirror view is fogged, and the main camera's forward direction, which the sky's fog
        // needs (EnvironmentRig.Frame)
        new("sadk_fog_range", GlobalType.Vec2, Vector2.Zero),
        // the fog's curve (RenderSettings.FogCurve): the original's linear one on the view depth, or Godot's smoothstep on
        // the distance
        new("sadk_fog_smooth", GlobalType.Bool, true),
        new("sadk_mirror_fog", GlobalType.Bool, true),
        new("sadk_view_forward", GlobalType.Vec3, new Vector3(0, 0, -1)),
        // animation: graphics.xml <Animations globalSpeed>, set by whoever animates
        new("sadk_anim_speed", GlobalType.Float, 1f),
        // the characters' looping clips from each one's own start instead of in phase (RenderSettings.CharacterOwnPhase)
        new("sadk_anim_own_phase", GlobalType.Bool, false),
    };

    // the rendering server lists its globals only in the editor, so the declared ones are tracked here
    static readonly HashSet<string> declared = new(StringComparer.Ordinal);

    /// <summary>
    /// Declares the engine's globals (once, when the game starts).
    /// </summary>
    public static void DeclareAll()
    {
        foreach (var g in All) Declare(g.Name, g.Type, g.Default);
    }

    /// <summary>
    /// Takes away every global declared through this class (when the game ends, or a test's cleanup).
    /// </summary>
    public static void RemoveAll()
    {
        foreach (var name in declared.ToArray()) Remove(name);
    }

    /// <summary>
    /// Declares one global unless this class declared it already.
    /// </summary>
    public static void Declare(string name, GlobalType type, Variant value)
    {
        if (!declared.Add(name)) return;
        RenderingServer.GlobalShaderParameterAdd(name, type, value);
    }

    /// <summary>
    /// Takes one global away.
    /// </summary>
    public static void Remove(string name)
    {
        if (declared.Remove(name)) RenderingServer.GlobalShaderParameterRemove(name);
    }

    /// <summary>
    /// Sets a global's value.
    /// </summary>
    public static void Set(string name, Variant value) => RenderingServer.GlobalShaderParameterSet(name, value);
}
