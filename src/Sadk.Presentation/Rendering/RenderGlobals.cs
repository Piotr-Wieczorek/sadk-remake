using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The world renderers' global shader parameters (docs/remake/renderer.md §7.3). Every global is declared by name in the open
/// registry <see cref="Registry"/> (an entry <see cref="ShaderGlobal"/>: its type and its value until a renderer sets it), and
/// the rendering server holds what the followed scopes declare (<see cref="Server"/>): the engine's globals (<see cref="All"/>)
/// in the process's scope from the game's start (<see cref="DeclareAll"/>), so they exist before any shader compiles and for as
/// long as the game runs; core.game's and every mod's in the loaded set's scope, from their <c>OnLoad</c> until the set
/// unloads. The game's project declares none. The shaders read them through the engine's <c>shaders/sadk/globals.gdshaderinc</c>
/// (and <c>fog.gdshaderinc</c>), which declare each one once. Switches are globals so that they apply at once without
/// recompiling a shader.
/// <para>
/// A mod declares a global of its own as an entry, which goes with the mod (and the global with its last declaration), and sets
/// it with <see cref="Set(string, Variant)"/>:
/// <code><![CDATA[
/// ctx.Register(RenderGlobals.Registry, "mymod_tint", new ShaderGlobal(RenderingServer.GlobalShaderParameterType.Color, Colors.White));
/// ]]></code>
/// A name has one type: a declaration of a declared name with another type is left out and reported, naming both owners
/// (<see cref="Registry{T}.Problems"/>, <see cref="ShaderGlobalServer.Problems"/>); a second one of the same type holds the
/// global too, and the first one's value stands. The names of the engine's globals start with <c>sadk_</c>.
/// </para>
/// </summary>
public static class RenderGlobals
{
    /// <summary>
    /// One global of a list: name, type and the value it has before a renderer sets it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public sealed record Global(string Name, GlobalType Type, Variant Default)
    {
        /// <summary>
        /// The global as a registry entry.
        /// </summary>
        public ShaderGlobal Declaration => new(Type, Default);
    }

    /// <summary>
    /// The declarations of the global shader parameters by name (<c>engine.shaderGlobals</c>, mods.md §14.5). A declaration of
    /// a declared name with another type is refused and reported (<see cref="RegistryKey{T}.Conflict"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly RegistryKey<ShaderGlobal> Registry = new("engine.shaderGlobals")
    {
        Conflict = (below, over) => below.Type == over.Type ? null : $"a {over.Type}, not a {below.Type}",
    };

    /// <summary>
    /// Declares every global of a list for the registrar's owner (a layer's globals: <c>RenderGlobals.Register(ctx.Registrar,
    /// MyLayer.Globals)</c>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static void Register(Registrar to, IEnumerable<Global> globals)
    {
        foreach (var g in globals) to.Register(Registry, g.Name, g.Declaration);
    }

    /// <summary>
    /// The engine's owner of its declarations in the process's scope.
    /// </summary>
    public const string EngineOwner = "engine";

    /// <summary>
    /// The renderer's globals. Their declared values only stand until a renderer sets them from the map, the settings
    /// files and the render settings, so they are neutral (no light, no sky, unit scales), never values of the original's
    /// data. Made at the first read (a matrix's value is Godot's to make).
    /// </summary>
    public static IReadOnlyList<Global> All => all ??= new Global[]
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

    static Global[]? all;

    /// <summary>
    /// What Godot's rendering server holds of the declarations: the process's (<see cref="DeclareAll"/>) and those of each scope
    /// the host follows (the loaded mod set's), a conflict between two scopes printed once.
    /// </summary>
    public static ShaderGlobalServer Server => server ??= new ShaderGlobalServer(new RenderingServerTarget(), GD.PrintErr);

    static ShaderGlobalServer? server;
    static IDisposable? processFollowed;

    /// <summary>
    /// Declares the engine's globals (once, when the game starts; again does nothing): they are registered in the process's
    /// scope for <see cref="EngineOwner"/>, which <see cref="Server"/> follows from now on, so they stay for as long as the game runs.
    /// </summary>
    public static void DeclareAll()
    {
        if (processFollowed is not null) return;
        Register(RegistrySet.Default.For(EngineOwner), All);
        processFollowed = Server.Follow(RegistrySet.Default);
    }

    /// <summary>
    /// Holds every global the server holds now, until the result is disposed (<see cref="ShaderGlobalServer.Hold"/>): for the time
    /// between two mod sets.
    /// </summary>
    public static IDisposable HoldDeclared() => Server.Hold();

    // Godot's rendering server; a global declared or taken away forgets what Set last gave it
    sealed class RenderingServerTarget : ShaderGlobalServer.ITarget
    {
        public void Add(string name, GlobalType type, Variant value)
        {
            Forget(name);
            RenderingServer.GlobalShaderParameterAdd(name, type, value);
        }

        public void Remove(string name)
        {
            Forget(name);
            RenderingServer.GlobalShaderParameterRemove(name);
        }
    }

    static void Forget(string name)
    {
        heldObjects.Remove(name);
        heldProjections.Remove(name);
    }

    /// <summary>
    /// Sets a global's value. A texture (any object) that the global holds already is not set again: Godot compares
    /// nothing, and for a sampler global it queues every material that reads the global for an update, after which every
    /// instance that uses one of those materials has its dependencies, its surfaces and its place in the scene's tree worked
    /// out again. On a late match that was 30 ms of the main thread per call (2026-12-17: the mirror's texture was set
    /// again after every height change). Values of the other types go into the globals' buffer, which costs nothing of the
    /// kind, and are passed on as they come.
    /// </summary>
    [ModApi(Since = "0.4")]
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
    [ModApi(Since = "0.4")]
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
