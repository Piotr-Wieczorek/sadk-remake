using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The lobby world's materials as the original draws them (lobby-rendering.md §3): the default provider of
/// <see cref="LobbyMaterialProviders"/>. Per surface the material of <c>materials.xml</c> (by the KEX material's lower-cased
/// name, else <c>default_opacity</c>; the view's request), its pass table (<see cref="LobbyMaterialVariants"/>), the variant
/// of the game's render settings (<see cref="Options"/>: shadows, per-pixel light; instanced) and the techniques of its three views
/// (<see cref="LobbyMaterialPlan"/>), each technique a Godot shader at <see cref="LobbyMaterialPlan.ShaderPath"/> under
/// <c>shaders/lobby/</c> loaded through the virtual file system and freed with the last view (<see cref="ViewFreed"/>). Texture stage i is the KEX material's i-th
/// texture (uniforms <c>tex0</c>..<c>tex3</c>).
/// <para>
/// Per zone (<see cref="ZoneShown"/>) the zone's light, ambient, fog, shadow intensity, planar light map and its projection
/// from the light-map object's box, and the static water reflection go into global shader parameters (<c>sadk_lobby_*</c>,
/// <see cref="Globals"/>, declared by this class in the process's scope, independent of the match renderer's); per frame (<see cref="Frame"/>) the application clock (the
/// effects' <c>TIMER.y</c>), the main eye, the mirror view and the shadow map's reach. The zone's sun casts the shadow
/// map (Godot's directional shadow, orthogonal, reaching the far corner of the zone's box, <c>SHADOW_INTENSITY</c> applied by
/// the shaders; the map's size and filter are the settings' <c>ShadowMapSize</c> and <c>ShadowFilter</c>, as in the match); a
/// shadowless copy lights the mirror view when <see cref="LobbyRenderOptions.ReflectionShadows"/> is off. The mirror picture
/// is sized as the match's planar mirror (<c>ReflectionScale</c> of the screen, no wider than <c>MirrorQuality</c> allows,
/// <see cref="MirrorView.MaxWidth"/>), where the original's is 256 × 256. A change of the settings
/// (<see cref="Sadk.Engine.Settings.SettingsSection.NotifyChanged"/>) is applied at once.
/// </para>
/// <para>
/// Not ported: [TODO] S 005099c0 the effect system's state caching (Godot owns render state); blended surfaces blend in
/// Godot's colour space, which on Forward+ is linear light where the original blends gamma-encoded values (the grass, the
/// clouds and the water look slightly lighter where half transparent); the instances of a <c>MultiMesh</c> cell are drawn
/// in their cell's order, not sorted back to front per object (S 00509880 sorts every item).
/// </para>
/// </summary>
[ModApi]
public sealed class OriginalLobbyMaterials : ILobbyMaterials
{
    /// <summary>
    /// The instance the lobby world uses unless a mod registers other materials.
    /// </summary>
    public static OriginalLobbyMaterials Shared { get; } = new();

    /// <summary>
    /// The texture the water shows with the mirror off (<c>CLobby +0x68</c>, the name at S 007e5878), found by its bare name
    /// as the original's texture manager finds it (S 00504aa0).
    /// </summary>
    public const string StaticReflectionTexture = "skyWaterReflection.dds";

    /// <summary>
    /// The shader of a surface that is never drawn.
    /// </summary>
    public const string NotDrawnShader = "shaders/lobby/not_drawn.gdshader";

    sealed class Entry(LobbyMaterialRequest request)
    {
        public readonly LobbyMaterialRequest Request = request;
        public readonly ShaderMaterial Root = new() { ResourceName = request.Surface.Name };

        /// <summary>The view's light nodes the material was first shown under (null until its zone is shown).</summary>
        public LobbyZoneEnvironment? View;
    }

    /// <summary>
    /// The lobby shaders' globals, declared by the engine in the process's scope when the first zone is shown (they stay for as
    /// long as the game runs, as the engine's own).
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => globals ??= new RenderGlobals.Global[]
    {
        new("sadk_lobby_time", GlobalType.Float, 0f),
        new("sadk_lobby_light_dir", GlobalType.Vec3, new Vector3(0, -1, 0)),
        new("sadk_lobby_light_color", GlobalType.Vec3, Vector3.Zero),
        new("sadk_lobby_ambient", GlobalType.Vec3, Vector3.One),
        new("sadk_lobby_shadow_intensity", GlobalType.Float, 1f),
        new("sadk_lobby_fog_color", GlobalType.Vec3, Vector3.Zero),
        new("sadk_lobby_fog_range", GlobalType.Vec2, Vector2.Zero),
        new("sadk_lobby_lm_u", GlobalType.Vec4, Vector4.Zero),
        new("sadk_lobby_lm_v", GlobalType.Vec4, Vector4.Zero),
        new("sadk_lobby_light_map", GlobalType.Sampler2D, default(Variant)),
        new("sadk_lobby_eye", GlobalType.Vec3, Vector3.Zero),
        new("sadk_lobby_reflection", GlobalType.Sampler2D, default(Variant)),
        new("sadk_lobby_reflection_vp", GlobalType.Mat4, Projection.Identity),
        new("sadk_lobby_mirror", GlobalType.Bool, false),
        new("sadk_lobby_static_reflection", GlobalType.Sampler2D, default(Variant)),
        new("sadk_lobby_clip", GlobalType.Vec2, new Vector2(0.1f, 500f)),
    };

    static RenderGlobals.Global[]? globals;
    static bool globalsDeclared;

    readonly List<Entry> entries = new();
    readonly Dictionary<LobbyMaterial, LobbyMaterialVariants> tables = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, Shader?> shaders = new(StringComparer.Ordinal);
    LobbyRenderOptions options = new();
    RenderSettings? settings;
    LobbyZoneContext? zone;
    LobbyMirror? mirror;
    DirectionalLight3D? mirrorSun;

    /// <summary>
    /// The options in effect, from the render settings of the context the materials were last asked through.
    /// </summary>
    public LobbyRenderOptions Options => options;

    /// <summary>
    /// Takes up the render settings (once per settings object); their changes are applied by <see cref="SettingsChanged"/>.
    /// </summary>
    void Follow(RenderSettings s)
    {
        if (ReferenceEquals(settings, s)) return;
        if (settings is not null) settings.Changed -= SettingsChanged;
        settings = s;
        s.Changed += SettingsChanged;
        options = LobbyRenderOptions.From(s);
    }

    /// <summary>
    /// A change of the settings: every material made so far is rebuilt in place (a variant may pick other techniques), the
    /// shadow map and the mirror follow.
    /// </summary>
    void SettingsChanged()
    {
        if (settings is null) return;
        var o = LobbyRenderOptions.From(settings);
        if (o != options)
        {
            options = o;
            foreach (var e in entries) Build(e);
        }
        ApplyNodes();
    }

    public bool FadesObjects => true;

    public bool NeedsTangents => true;

    /// <summary>
    /// The pass table of a material (cached per definition).
    /// </summary>
    public LobbyMaterialVariants Table(LobbyMaterial material)
    {
        if (!tables.TryGetValue(material, out var t)) tables[material] = t = LobbyMaterialVariants.Of(material);
        return t;
    }

    public Material For(LobbyMaterialRequest request)
    {
        EnsureGlobals();
        Follow(request.Context.Settings);
        var e = new Entry(request);
        entries.Add(e);
        Build(e);
        return e.Root;
    }

    public bool CastsShadow(LobbyMaterialRequest request)
    {
        if (request.Definition is null) return false;
        var table = Table(request.Definition);
        bool fades = LobbyObjectRules.Fade(request.Class) is not null;
        bool Casts(bool perPixel) => LobbyMaterialPlan.Plan(table, request.Instanced, fades, new LobbyRenderOptions(true, perPixel, false))
            .Any(p => (p.Passes & LobbyPassMask.Shadow) != 0);
        return Casts(false) || Casts(true);
    }

    void Build(Entry e)
    {
        var r = e.Request;
        var fade = LobbyObjectRules.Fade(r.Class);
        var plan = LobbyMaterialPlan.Plan(r.Definition is null ? null : Table(r.Definition), r.Instanced, fade is not null, options);
        var chain = new List<(Shader Shader, LobbyPlannedPass Pass)>();
        foreach (var p in plan)
        {
            for (int i = 0; ; i++)
            {
                var path = LobbyMaterialPlan.ShaderPath(p.Technique, i);
                var shader = LoadShader(r.Context, path, report: i == 0);
                if (shader is null)
                {
                    if (i == 0) r.Context.Log.Add($"lobby: no shader for {p.Technique} ({path}); {r.Surface.Name} is not drawn there");
                    break;
                }
                chain.Add((shader, p));
            }
        }
        ShaderMaterial? previous = null;
        if (chain.Count == 0)
        {
            e.Root.Shader = LoadShader(r.Context, NotDrawnShader, report: true);
            e.Root.NextPass = null;
            return;
        }
        for (int i = 0; i < chain.Count; i++)
        {
            var m = i == 0 ? e.Root : new ShaderMaterial { ResourceName = $"{r.Surface.Name} {i}" };
            var (shader, pass) = chain[i];
            m.Shader = shader;
            for (int stage = 0; stage < 4; stage++)
                m.SetShaderParameter($"tex{stage}", r.Texture(stage) is { } tex ? tex : default(Variant));
            m.SetShaderParameter("lobby_passes", (int)pass.Passes);
            m.SetShaderParameter("lobby_fade_part", (int)pass.Part);
            m.SetShaderParameter("lobby_fade", fade is { } f ? new Vector2(f.Start, f.End) : new Vector2(-1, -1));
            m.RenderPriority = r.RenderPriority;
            m.NextPass = null;
            if (previous is not null) previous.NextPass = m;
            previous = m;
        }
    }

    /// <summary>
    /// A technique's shader through the virtual file system (a mod's file replaces it), owned by this class and not by the
    /// asset cache: Godot compiles a shader's variants in the background, and one freed late at shutdown while that runs
    /// (the asset cache's are disposed with the scripting language, after the scene) left Forward+ waiting at exit for good.
    /// The shaders are freed with the last view (<see cref="ViewFreed"/>), on the main thread.
    /// </summary>
    Shader? LoadShader(RenderContext rc, string path, bool report)
    {
        if (shaders.TryGetValue(path, out var known)) return known;
        Shader? shader = null;
        if (rc.Vfs.Resolve(path, AssetKinds.Shader) is { } entry)
        {
            shader = ResourceLoader.Load<Shader>(VfsResourceLoader.PathOf(entry.Path), "Shader", ResourceLoader.CacheMode.Ignore);
            if (shader is null && report) rc.Log.Add($"lobby: {path}: not loaded");
        }
        return shaders[path] = shader;
    }

    // the lobby's globals, once, in the process's scope beside the engine's (which the rendering server follows from the start)
    static void EnsureGlobals()
    {
        if (globalsDeclared) return;
        globalsDeclared = true;
        RenderGlobals.DeclareAll();
        RenderGlobals.Register(Sadk.Engine.Mods.RegistrySet.Default.For(RenderGlobals.EngineOwner), Globals);
    }

    public void ZoneShown(LobbyZoneContext zone)
    {
        EnsureGlobals();
        this.zone = zone;
        var s = zone.Settings;
        var rc = zone.Context;
        Follow(rc.Settings);
        var u = LobbyZoneLight.From(s, zone.LightMapBox);
        RenderGlobals.Set("sadk_lobby_light_dir", ToGodot(u.LightDirection));
        RenderGlobals.Set("sadk_lobby_light_color", ToGodot(u.LightColor));
        RenderGlobals.Set("sadk_lobby_ambient", ToGodot(u.Ambient));
        RenderGlobals.Set("sadk_lobby_shadow_intensity", u.ShadowIntensity);
        RenderGlobals.Set("sadk_lobby_fog_color", ToGodot(u.FogColor));
        zoneFog = new Vector2(u.FogRange.X, u.FogRange.Y);
        RenderGlobals.Set("sadk_lobby_lm_u", ToGodot(u.LightMapU));
        RenderGlobals.Set("sadk_lobby_lm_v", ToGodot(u.LightMapV));
        RenderGlobals.Set("sadk_lobby_light_map", s is { LightMap.Length: > 0 } && rc.Texture(s.LightMap) is { } lm ? lm : default(Variant));
        RenderGlobals.Set("sadk_lobby_static_reflection", rc.Texture(StaticReflectionTexture) is { } sr ? sr : default(Variant));
        // a view that is gone takes its materials with it; those made since the last zone change belong to this one
        entries.RemoveAll(e => e.View is not null && !GodotObject.IsInstanceValid(e.View));
        foreach (var e in entries) e.View ??= zone.Environment;
        if (mirror is not null && !GodotObject.IsInstanceValid(mirror)) mirror = null;
        if (mirrorSun is not null && !GodotObject.IsInstanceValid(mirrorSun)) mirrorSun = null;
        if (zone.Environment is { } env && (mirror is null || mirror.GetParent() != env))
        {
            mirror?.QueueFree();
            mirrorSun?.QueueFree();
            mirror = new LobbyMirror();
            mirrorSun = new DirectionalLight3D { Name = "MirrorSun", ShadowEnabled = false, Layers = LobbyLayers.MirrorSun };
            env.AddChild(mirror);
            env.AddChild(mirrorSun);
        }
        ApplyNodes();
    }

    public void ViewFreed(LobbyZoneEnvironment environment)
    {
        // the view's materials and every material of their chains (a view's materials are made in ShowZone right before its
        // ZoneShown, which marks them as its own)
        foreach (var e in entries.Where(e => e.View == environment).ToList())
        {
            entries.Remove(e);
            for (Material? m = e.Root; m is not null;)
            {
                var next = m.NextPass;
                m.Dispose();
                m = next;
            }
        }
        // with the last view the shaders go too (LoadShader)
        if (entries.Count == 0)
        {
            foreach (var shader in shaders.Values) shader?.Dispose();
            shaders.Clear();
        }
        if (zone?.Environment != environment) return;
        // its nodes go with the tree; the globals let go of the textures
        mirror = null;
        mirrorSun = null;
        zone = null;
        foreach (var name in new[] { "sadk_lobby_light_map", "sadk_lobby_static_reflection", "sadk_lobby_reflection" })
            RenderGlobals.Set(name, default(Variant));
        RenderGlobals.Set("sadk_lobby_mirror", false);
    }

    /// <summary>
    /// The shown zone's fog range (<c>fog_start</c>, <c>fog_end</c>), drawn while <see cref="LobbyRenderOptions.Fog"/> is on.
    /// </summary>
    Vector2 zoneFog;

    /// <summary>
    /// The fog range, the sun's shadow map and layers and the mirror's state, from the options.
    /// </summary>
    void ApplyNodes()
    {
        RenderGlobals.Set("sadk_lobby_fog_range", options.Fog ? zoneFog : Vector2.Zero);
        if (zone?.Environment is not { } env || !GodotObject.IsInstanceValid(env)) return;
        var sun = env.Sun;
        sun.Layers = LobbyLayers.Sun;
        sun.ShadowEnabled = options.Shadows;
        sun.ShadowOpacity = 1;
        sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal;
        if (options.Shadows && settings is { } st)
        {
            RenderingServer.DirectionalShadowAtlasSetSize(st.ShadowMapSize, true);
            RenderingServer.DirectionalSoftShadowFilterSetQuality(st.ShadowFilter switch
            {
                ShadowFilter.SoftVeryLow => RenderingServer.ShadowQuality.SoftVeryLow,
                ShadowFilter.SoftLow => RenderingServer.ShadowQuality.SoftLow,
                ShadowFilter.SoftMedium => RenderingServer.ShadowQuality.SoftMedium,
                ShadowFilter.SoftHigh => RenderingServer.ShadowQuality.SoftHigh,
                ShadowFilter.SoftUltra => RenderingServer.ShadowQuality.SoftUltra,
                _ => RenderingServer.ShadowQuality.Hard,
            });
        }
        bool mirrorAlive = mirror is not null && GodotObject.IsInstanceValid(mirror);
        if (mirrorSun is not null && GodotObject.IsInstanceValid(mirrorSun)) mirrorSun.Transform = sun.Transform;
        if (mirrorAlive) mirror!.RenderTargetUpdateMode = options.Mirror ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        RenderGlobals.Set("sadk_lobby_mirror", options.Mirror && mirrorAlive);
    }

    public void Frame(Camera3D camera, double delta)
    {
        EnsureGlobals();
        double seconds = camera is LobbyMenuCamera { FixedTime: { } fixedTime } ? fixedTime : Time.GetTicksMsec() / 1000.0;
        RenderGlobals.Set("sadk_lobby_time", (float)seconds);
        var eye = camera.GlobalPosition;
        RenderGlobals.Set("sadk_lobby_eye", eye);
        RenderGlobals.Set("sadk_lobby_clip", new Vector2(camera.Near, camera.Far));
        // the main view sees the sun and neither the mirror's marker nor the shadowless copy
        camera.CullMask = (camera.CullMask | LobbyLayers.Sun) & ~(LobbyLayers.MirrorMarker | LobbyLayers.MirrorSun);
        bool mirrorOn = options.Mirror && mirror is not null && GodotObject.IsInstanceValid(mirror) && mirror.IsInsideTree();
        if (mirrorOn)
        {
            uint mask = (LobbyLayers.All & ~(LobbyLayers.Sun | LobbyLayers.MirrorSun)) | LobbyLayers.MirrorMarker
                        | (options.ReflectionShadows ? LobbyLayers.Sun : LobbyLayers.MirrorSun);
            var st = settings ?? RenderSettings.Current;
            RenderGlobals.Set("sadk_lobby_reflection_vp", mirror!.Follow(camera, mask, st.ReflectionScale, MirrorView.MaxWidth(st.MirrorQuality)));
            RenderGlobals.Set("sadk_lobby_reflection", mirror.GetTexture());
        }
        RenderGlobals.Set("sadk_lobby_mirror", mirrorOn);
        if (zone?.Environment is { } env && GodotObject.IsInstanceValid(env))
        {
            if (mirrorSun is not null && GodotObject.IsInstanceValid(mirrorSun)) mirrorSun.GlobalTransform = env.Sun.GlobalTransform;
            // the shadow map covers the camera's frustum inside the zone's box (S 0076a3d0): out to the box's far corner
            if (options.Shadows && zone.LightMapBox is { } box)
            {
                float far = box.WorldCorners().Max(c => new Vector3(c.X, c.Y, c.Z).DistanceTo(eye));
                env.Sun.DirectionalShadowMaxDistance = Math.Min(far, camera.Far);
            }
        }
    }

    static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    static Vector4 ToGodot(System.Numerics.Vector4 v) => new(v.X, v.Y, v.Z, v.W);
}
