using Godot;
using Sadk.Engine.Assets;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's environment layer (docs/remake/renderer.md §8.3, §8.4, §11, §11.1): the light, fog and sky of a shown
/// map, and the planar mirror that every layer may ask for. It owns the <c>WorldEnvironment</c>, the sun and its
/// shadowless copy for the mirror, and the <see cref="MirrorView"/>; every frame it blends the map's environment and its
/// spheres at the camera's focus and sets the light, sky and fog globals.
/// <para>
/// The original's light model brings its own ambient and computes every colour itself (shaders/sadk/), so Godot's
/// ambient and reflected light are off and the tone mapper is linear; Godot's sun is used for its direction and its
/// shadow map. The fog is Godot's depth fog with the map's distances, linear and at full strength at its end, as the
/// original's table fog; the sky is not fogged, it fades into the fog colour at the horizon by itself.
/// </para>
/// <para>
/// Without an environment (the map has none and <c>local_enviroment.xml</c> gives no complete default) the map is drawn
/// unlit: white ambient, no sun light, no fog, a black sky — the remake's neutral choice, reported, never values of the
/// original's data.
/// </para>
/// </summary>
public sealed class EnvironmentLayer : IMapLayer
{
    MapRenderer? renderer;
    readonly ShaderMaterial skyMaterial = new();
    SkyStyle? skyStyle;
    Node3D? root;
    readonly List<string> report = new();

    public string Name => "environment";

    /// <summary>
    /// The main view's environment.
    /// </summary>
    public Godot.Environment Environment { get; }

    /// <summary>
    /// The mirror view's environment: the main one without fog (the original fogs the reflection view over the mirrored
    /// path's length and the water again on top; drawn here without).
    /// </summary>
    public Godot.Environment MirrorEnvironment { get; }

    /// <summary>
    /// The sun: its direction lights the terrain (N · L) and its shadow map shades everything (<see cref="RenderLayers.Sun"/>).
    /// </summary>
    public DirectionalLight3D? Sun { get; private set; }

    /// <summary>
    /// The sun's shadowless copy that lights the mirror view (<see cref="RenderLayers.MirrorSun"/>), so the mirror needs
    /// no second shadow map.
    /// </summary>
    public DirectionalLight3D? MirrorSun { get; private set; }

    /// <summary>
    /// The planar mirror, drawn in the planar reflection mode while a requested box is in view (<see cref="MapRenderer.Mirror"/>).
    /// </summary>
    public MirrorView? Mirror { get; private set; }

    /// <summary>
    /// The values blended at the focus in the last frame.
    /// </summary>
    public EnvValues Current { get; private set; }

    /// <summary>
    /// The fog's distances in the last frame (scaled with the zoom), or null without fog.
    /// </summary>
    public (float Start, float End)? Fog { get; private set; }

    /// <summary>
    /// The far plane in the last frame: just beyond the fog's end.
    /// </summary>
    public float FarPlane { get; private set; } = EnvironmentMath.FarPlane(null);

    public EnvironmentLayer()
    {
        // the map's own fog distances, unscaled (shaders/sadk/fog.gdshaderinc)
        RenderGlobals.Declare("sadk_fog_start", RenderingServer.GlobalShaderParameterType.Float, 0f);
        RenderGlobals.Declare("sadk_fog_end", RenderingServer.GlobalShaderParameterType.Float, 0f);
        Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMaterial },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0, 0, 0),
            AmbientLightEnergy = 0,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogDensity = 1,
            FogDepthCurve = 1,
            FogSkyAffect = 0,
            FogSunScatter = 0,
            FogLightEnergy = 1,
        };
        MirrorEnvironment = (Godot.Environment)Environment.Duplicate();
        MirrorEnvironment.FogEnabled = false;
    }

    /// <summary>
    /// Takes up a map: the nodes, the sun's direction, the skydome, the sky style and the first frame's values.
    /// </summary>
    public void Show(MapRenderer r, MapData map)
    {
        renderer = r;
        report.Clear();
        root = new Node3D { Name = "Environment" };
        root.AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = Environment });
        // a light preset close to the original's single map of at most 2048 × 2048 (renderer.md §8.4): two cascades over
        // the view's range, hard filtering (the remake's choice of preset)
        Sun = new DirectionalLight3D
        {
            Name = "Sun", Layers = RenderLayers.Sun, ShadowOpacity = 1,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
        };
        MirrorSun = new DirectionalLight3D { Name = "MirrorSun", Layers = RenderLayers.MirrorSun, ShadowEnabled = false };
        root.AddChild(Sun);
        root.AddChild(MirrorSun);
        RenderingServer.DirectionalShadowAtlasSetSize(4096, true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(RenderingServer.ShadowQuality.Hard);
        Mirror = new MirrorView(MirrorEnvironment);
        mirrorTextureSet = false;
        root.AddChild(Mirror);
        r.AddChild(root);
        r.Mirror.Changed += MirrorChanged;

        if (map.Environment is { } env)
        {
            var d = MapData.LightDirectionD3D(env);
            var dir = new Vector3(d.X, d.Y, -d.Z);
            // the renderer is not moved: the suns' own transform is their world transform
            Sun.Transform = Transform3D.Identity.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
            RenderGlobals.Set("sadk_light_dir", d);
            ShowSkydome(r, map, env.Skydome);
        }
        else
        {
            report.Add("environment: none, drawn unlit (white ambient, no sun light, no fog, black sky)");
            Sun.Transform = Transform3D.Identity.LookingAt(Vector3.Down, Vector3.Forward);
            RenderGlobals.Set("sadk_light_dir", new Vector3(0, -1, 0));
            RenderGlobals.Set("sadk_sky_has_tex", false);
        }
        MirrorSun.Transform = Sun.Transform;
        skyStyle = null;
        ApplySettings();
    }

    /// <summary>
    /// The skydome of the map's index in graphics.xml <c>&lt;Enviroment&gt;&lt;Skydome&gt;</c> (CEnviromentMgr::RenderSkydome
    /// S 00683e50): its texture and rotation.
    /// </summary>
    void ShowSkydome(MapRenderer r, MapData map, int index)
    {
        var domes = map.Settings.Skydomes;
        Texture2D? tex = null;
        float rotation = 0;
        if (index >= 0 && index < domes.Count)
        {
            tex = r.Context.Texture(domes[index].Texture);
            rotation = domes[index].Rotation;
            if (tex is null) report.Add($"sky: skydome {index} ({domes[index].Name}): texture {domes[index].Texture} not loaded");
        }
        else report.Add($"sky: graphics.xml has no skydome {index} ({domes.Count} skydomes): no cloud texture");
        if (tex is not null) RenderGlobals.Set("sadk_sky_tex", tex);
        RenderGlobals.Set("sadk_sky_has_tex", tex is not null);
        float rad = Mathf.DegToRad(rotation);
        RenderGlobals.Set("sadk_sky_rot", new Vector2(MathF.Cos(rad), MathF.Sin(rad)));
    }

    public void Clear()
    {
        if (renderer is not null) renderer.Mirror.Changed -= MirrorChanged;
        root?.QueueFree();
        root = null;
        Sun = MirrorSun = null;
        Mirror = null;
        RenderGlobals.Set("sadk_sky_has_tex", false);
        RenderGlobals.Set("sadk_mirror_enabled", false);
        renderer = null;
    }

    /// <summary>
    /// The settings the environment applies at once: the sky style, the sun's shadow and the mirror's.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || Sun is null) return;
        var s = renderer.Settings;
        Sun.ShadowEnabled = s.Shadows;
        if (skyStyle != s.Sky)
        {
            skyStyle = s.Sky;
            bool original = s.Sky == SkyStyle.Original;
            skyMaterial.Shader = renderer.Context.Assets.Load<Shader>(original ? "shaders/sky/sky_original.gdshader" : "shaders/sky/sky.gdshader",
                AssetKinds.Shader);
            // the cloud sky reads only globals, so Godot renders its radiance once and never again (nothing uses it:
            // ambient and reflected light are off); the dome needs the eye of the camera being drawn, which makes Godot
            // re-render it as the camera moves, so it gets the real-time mode
            Environment.Sky.ProcessMode = original ? Sky.ProcessModeEnum.Realtime : Sky.ProcessModeEnum.Quality;
            Environment.Sky.RadianceSize = original ? Sky.RadianceSizeEnum.Size256 : Sky.RadianceSizeEnum.Size32;
        }
        RenderGlobals.Set("sadk_mirror_min_depth", s.MirrorMinDepth);
        Mirror?.Apply(s, renderer.IsInsideTree() ? renderer.GetViewport().AnisotropicFilteringLevel : Viewport.AnisotropicFiltering.Anisotropy16X);
        MirrorChanged();
        Frame(0);
    }

    void MirrorChanged()
    {
        if (renderer is null || Mirror is null) return;
        // the picture is drawn in the planar mode for whoever asks for it; the planar shaders find nothing otherwise
        // (shaders/sadk/reflection_planar.gdshaderinc); its texture is valid once the mirror is in the tree
        RenderGlobals.Set("sadk_mirror_enabled", renderer.Settings.Reflections == ReflectionMode.Planar && renderer.Mirror.Any);
        if (Mirror.IsInsideTree()) RenderGlobals.Set("sadk_mirror_tex", Mirror.GetTexture());
    }

    /// <summary>
    /// The frame's environment: the values at the focus, the light and sky globals, the fog scaled with the zoom, what ends
    /// with the fog (the far plane, the shadow range, the mirror's range), and the mirror.
    /// </summary>
    public void Frame(double delta)
    {
        if (renderer?.Map is not { } map || Sun is null) return;
        var s = renderer.Settings;
        var eye = renderer.Camera.IsInsideTree() ? renderer.Camera.GlobalPosition : renderer.Camera.Position;
        // the sky dome follows the main camera's eye, 15 units above it (SkyRenderer::Update S 006af210 takes the eye
        // once per frame, so the mirror sees the main camera's dome as well)
        RenderGlobals.Set("sadk_sky_apex", eye + new Vector3(0, 15, 0));
        if (map.Environment is { } env)
        {
            var focus = renderer.Focus;
            var v = Current = EnvironmentMath.Blend(env, focus.X, -focus.Z);
            RenderGlobals.Set("sadk_light_color", v.LightColor);
            RenderGlobals.Set("sadk_ambient", v.Ambient);
            RenderGlobals.Set("sadk_shadow", EnvironmentMath.ShadowFactor(env.Elevation, v.ShadowIntensity, s.ShadowDarkness));
            RenderGlobals.Set("sadk_sky_background", v.Background);
            RenderGlobals.Set("sadk_fog_start", v.FogStart);
            RenderGlobals.Set("sadk_fog_end", v.FogEnd);
            Fog = EnvironmentMath.Fog(v.FogStart, v.FogEnd, renderer.EyeDistance, s.Fog);
            if (Fog is { } f)
            {
                Environment.FogLightColor = new Color(v.Background.X, v.Background.Y, v.Background.Z);
                Environment.FogDepthBegin = f.Start;
                Environment.FogDepthEnd = f.End;
            }
        }
        else
        {
            RenderGlobals.Set("sadk_light_color", Vector3.Zero);
            RenderGlobals.Set("sadk_ambient", Vector3.One);
            RenderGlobals.Set("sadk_shadow", 1f);
            RenderGlobals.Set("sadk_sky_background", Vector3.Zero);
            RenderGlobals.Set("sadk_fog_start", 0f);
            RenderGlobals.Set("sadk_fog_end", 0f);
            Fog = null;
        }
        Environment.FogEnabled = Fog is not null;
        FarPlane = EnvironmentMath.FarPlane(Fog);
        if (renderer.Camera.Far != FarPlane) renderer.Camera.Far = FarPlane;
        Sun.DirectionalShadowMaxDistance = EnvironmentMath.ShadowDistance(renderer.EyeDistance, s.ShadowRange, FarPlane);
        MirrorSun!.Transform = Sun.Transform;
        if (renderer.IsInsideTree())
        {
            if (!mirrorTextureSet && Mirror is { } m && m.IsInsideTree())
            {
                RenderGlobals.Set("sadk_mirror_tex", m.GetTexture());
                mirrorTextureSet = true;
            }
            Mirror?.Frame(renderer, map.Geometry.WaterY, FarPlane, s);
        }
    }

    bool mirrorTextureSet;

    public void Report(List<string> lines)
    {
        lines.AddRange(report);
        if (renderer is null) return;
        var requests = renderer.Mirror.All.ToList();
        if (requests.Count == 0) { lines.Add($"reflections: {renderer.Settings.Reflections}; mirror not requested"); return; }
        lines.Add($"reflections: {renderer.Settings.Reflections}; mirror requested by " + string.Join(", ", requests.Select(q => $"{(q.Requester as IMapLayer)?.Name ?? q.Requester.GetType().Name} ({q.Bounds.Count} boxes)"))
                  + (Mirror is { Frames: > 0 } m ? $"; {(m.BoxesInView > 0 ? "drawn" : "not drawn")} in the last frame ({m.BoxesInView}{(m.CountAll ? "" : "+")} boxes in view)" : ""));
    }
}
