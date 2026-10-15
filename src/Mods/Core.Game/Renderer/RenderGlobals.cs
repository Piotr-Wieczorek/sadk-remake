using Godot;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering;

/// <summary>
/// The renderer's global shader parameters (docs/remake/renderer.md §7.3). core.game declares them when it loads and
/// takes them away when it unloads, so the game's project declares none; the shaders read them through
/// <c>shaders/sadk/globals.gdshaderinc</c>, which declares each one once. Switches are globals so that they apply at once
/// without recompiling a shader.
/// <para>
/// A mod that needs globals of its own declares them the same way (<see cref="Declare"/> in its <c>OnLoad</c>,
/// <see cref="Remove"/> in its <c>OnUnload</c>); the names of the renderer's globals start with <c>sadk_</c>.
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
        // map: set from the map's geometry when it is shown
        new("sadk_water_level", GlobalType.Float, 0f),
        new("sadk_map_rect", GlobalType.Vec4, new Vector4(-1e9f, 1e9f, -1e9f, 1e9f)),
        new("sadk_height_scale", GlobalType.Float, 1f),
        // animation: graphics.xml <Animations globalSpeed>, set by whoever animates
        new("sadk_anim_speed", GlobalType.Float, 1f),
    };

    // the rendering server lists its globals only in the editor, so the declared ones are tracked here
    static readonly HashSet<string> declared = new(StringComparer.Ordinal);

    /// <summary>
    /// Declares the renderer's globals (core.game's <c>OnLoad</c>).
    /// </summary>
    public static void DeclareAll()
    {
        foreach (var g in All) Declare(g.Name, g.Type, g.Default);
    }

    /// <summary>
    /// Takes away every global declared through this class (core.game's <c>OnUnload</c>).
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
