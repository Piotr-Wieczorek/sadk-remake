using Godot;
using Sadk.Engine;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The world renderers' global shader parameters (docs/remake/renderer.md §7.3). The engine declares them once when the
/// game starts (<see cref="DeclareAll"/>), so they exist before any shader compiles and for as long as the game runs,
/// whichever mods come and go; the game's project declares none. The shaders read them through the engine's
/// <c>shaders/sadk/globals.gdshaderinc</c> (and <c>fog.gdshaderinc</c>), which declare each one once. Switches are globals
/// so that they apply at once without recompiling a shader.
/// <para>
/// A mod that needs globals of its own declares them with <see cref="Declare"/> in its <c>OnLoad</c> and hands the
/// declarations to its context (<c>ctx.Own(RenderGlobals.Declare(...))</c>), so they go with the mod; a global stays declared
/// while any declaration of it is held. The names of the engine's globals start with <c>sadk_</c>.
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
        // the world's own light without local zones, for the pictures of the whole world (EnvironmentRig.WorldsOwn)
        new("sadk_map_light_color", GlobalType.Vec3, Vector3.Zero),
        new("sadk_map_ambient", GlobalType.Vec3, Vector3.Zero),
        new("sadk_shadow", GlobalType.Float, 1f),
        new("sadk_light_dir", GlobalType.Vec3, new Vector3(0, -1, 0)),
        new("sadk_pixel_light", GlobalType.Bool, true),
        // sky
        new("sadk_sky_tex", GlobalType.Sampler2D, default(Variant)),
        new("sadk_sky_has_tex", GlobalType.Bool, false),
        new("sadk_sky_background", GlobalType.Vec3, Vector3.Zero),
        new("sadk_sky_rot", GlobalType.Vec2, new Vector2(1, 0)),
        new("sadk_sky_apex", GlobalType.Vec3, Vector3.Zero),
        // the remake's additions of a world's environment (EnvironmentRig.SetExtras): the sky's colour overhead and its weight, the
        // sun's disc in degrees (0: none)
        new("sadk_sky_zenith", GlobalType.Vec4, Vector4.Zero),
        new("sadk_sun_disc", GlobalType.Float, 0f),
        // the sun's and the moon's pictures on the disc (graphics.xml <Sun>, <Moon>; EnvironmentRig.SetCelestials): x the sun's
        // shown, y the moon's, z the moon's disc over the sun's
        new("sadk_sun_tex", GlobalType.Sampler2D, default(Variant)),
        new("sadk_moon_tex", GlobalType.Sampler2D, default(Variant)),
        new("sadk_celestial", GlobalType.Vec3, Vector3.Zero),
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
        // animation: graphics.xml <Animations globalSpeed>, set by the map renderer when it shows a map
        new("sadk_anim_speed", GlobalType.Float, 1f),
        // the characters' looping clips from each one's own start instead of in phase (RenderSettings.CharacterOwnPhase)
        new("sadk_anim_own_phase", GlobalType.Bool, false),
    };

    // the rendering server lists its globals only in the editor, so the declared ones are tracked here, each with the number
    // of declarations held
    static readonly Dictionary<string, int> declared = new(StringComparer.Ordinal);

    sealed class Declaration(string name) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Release(name);
        }
    }

    /// <summary>
    /// Declares the engine's globals (once, when the game starts); they stay until <see cref="RemoveAll"/>.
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
        foreach (var name in declared.Keys.ToArray()) RenderingServer.GlobalShaderParameterRemove(name);
        declared.Clear();
        heldObjects.Clear();
        heldProjections.Clear();
    }

    /// <summary>
    /// Declares one global unless it is declared already (then the first declaration's type and value stand). Dispose the
    /// result to give the declaration back: the global is taken away when no declaration of it is held any more.
    /// </summary>
    [ModApi]
    public static IDisposable Declare(string name, GlobalType type, Variant value)
    {
        if (declared.TryGetValue(name, out int held)) declared[name] = held + 1;
        else
        {
            declared[name] = 1;
            heldObjects.Remove(name);
            heldProjections.Remove(name);
            RenderingServer.GlobalShaderParameterAdd(name, type, value);
        }
        return new Declaration(name);
    }

    /// <summary>
    /// Holds every global declared now, until the result is disposed: for the time between two mod sets. The materials of the old
    /// set's world are freed by the garbage collector after its globals' declarations go, and a global taken away under them is
    /// an engine warning per material; the new set declares the same ones again.
    /// </summary>
    public static IDisposable HoldDeclared()
    {
        var names = declared.Keys.ToArray();
        foreach (var name in names) declared[name]++;
        return new Held(names);
    }

    sealed class Held(string[] names) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var name in names) Release(name);
        }
    }

    static void Release(string name)
    {
        if (!declared.TryGetValue(name, out int held)) return;
        if (held > 1) declared[name] = held - 1;
        else
        {
            declared.Remove(name);
            heldObjects.Remove(name);
            heldProjections.Remove(name);
            RenderingServer.GlobalShaderParameterRemove(name);
        }
    }

    /// <summary>
    /// Sets a global's value. A texture (any object) that the global holds already is not set again: Godot compares
    /// nothing, and for a sampler global it queues every material that reads the global for an update, after which every
    /// instance that uses one of those materials has its dependencies, its surfaces and its place in the scene's tree worked
    /// out again. On a late match that was 30 ms of the main thread per call (2026-12-17: the mirror's texture was set
    /// again after every height change). Values of the other types go into the globals' buffer, which costs nothing of the
    /// kind, and are passed on as they come.
    /// </summary>
    public static void Set(string name, Variant value)
    {
        heldProjections.Remove(name);
        if (value.VariantType == Variant.Type.Object)
        {
            var held = HeldObject.Of(value.AsGodotObject());
            if (heldObjects.TryGetValue(name, out var before) && before == held) return;
            heldObjects[name] = held;
        }
        else heldObjects.Remove(name);
        RenderingServer.GlobalShaderParameterSet(names.GetOrAdd(name, static n => new StringName(n)), value);
    }

    /// <summary>
    /// Sets a matrix global (<c>mat4</c>). A matrix the global holds already is not set again: Godot keeps a matrix of a
    /// <see cref="Variant"/> outside it, so each one passed is a tracked object with a finalizer whose bookkeeping outlives a
    /// young collection, and the mirror's matrix is set every frame (unchanged while the camera stands). The one passed is
    /// released at once.
    /// </summary>
    public static void Set(string name, Projection value)
    {
        if (heldProjections.TryGetValue(name, out var before) && before == value) return;
        using (var v = Variant.From(value)) Set(name, v);
        heldProjections[name] = value;
    }

    // the matrix each matrix global was last set to through Set(string, Projection), by name; any other setting of the global, and
    // a declaration made again, forget it
    static readonly Dictionary<string, Projection> heldProjections = new(StringComparer.Ordinal);

    // which object a global holds: the object and, for a texture, the rendering server's texture behind it (the same object
    // with another texture behind it is another value)
    readonly record struct HeldObject(ulong Object, Rid Texture)
    {
        public static HeldObject Of(GodotObject? o) => o is null ? default : new(o.GetInstanceId(), o is Texture t ? t.GetRid() : default);
    }

    // the object each global was last set to, by name (main thread, as the setting is); a global declared again starts
    // without one
    static readonly Dictionary<string, HeldObject> heldObjects = new(StringComparer.Ordinal);

    // the globals' names as Godot's StringName, made once per name: the renderers set some of them every frame, and a string
    // passed as a StringName makes a new native name (with a finalizer) per call. One entry per name ever set, as many as
    // there are.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, StringName> names = new(StringComparer.Ordinal);
}
