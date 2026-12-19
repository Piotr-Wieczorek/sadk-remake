using Godot;
using Sadk.Engine.Assets;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The light and fog of one frame, as the world's environment layer computes them (a map blends its environment and its
/// spheres at the focus; the lobby takes its zone's settings). Colours are the original's, in gamma space;
/// <c>Shadow</c> is the factor of the direct light in shadow (1 = no shadow); a fog end of 0 means no fog.
/// </summary>
public readonly record struct WorldLight(Vector3 LightColor, Vector3 Ambient, float Shadow, Vector3 Background, float FogStart, float FogEnd)
{
    /// <summary>
    /// A world without an environment, drawn unlit: white ambient, no sun light, no shadow, no fog, a black sky — the
    /// remake's neutral choice, never values of the original's data.
    /// </summary>
    public static WorldLight Unlit => new(Vector3.Zero, Vector3.One, 1, Vector3.Zero, 0, 0);
}

/// <summary>
/// What every world renderer's environment has (docs/remake/renderer.md §8.3, §8.4, §11, §11.1): the
/// <c>WorldEnvironment</c>, the sun and its shadowless copy for the mirror, the sky, the planar <see cref="MirrorView"/>, and
/// the fog that follows the zoom. The world's environment layer feeds it (<see cref="SetLightDirection"/>,
/// <see cref="SetSky"/>, every frame <see cref="SetLight"/>, the mirror plane); after the layers' frame it applies the fog,
/// the far plane, the shadow range and the mirror.
/// <para>
/// The original's light model brings its own ambient and computes every colour itself (<c>shaders/sadk/</c>), so Godot's
/// ambient and reflected light are off and the tone mapper is linear; Godot's sun is used for its direction and its
/// shadow map.
/// </para>
/// <para>
/// The fog is the original's, linear on view depth in the background colour (sadk-resurrected docs/sim/rendering.md
/// §3.13), written by every world pass through Godot's <c>FOG</c> output (<c>shaders/sadk/fog.gdshaderinc</c>) from
/// the globals this rig sets each frame; the original's sky dome fogs itself the same way, the remake's cloud sky fades
/// into the fog colour at the horizon by itself. Godot's own depth fog (a smoothstep on the radial distance) stays on
/// with the same distances only for materials that write no fog, such as a mod's standard material.
/// </para>
/// </summary>
public sealed partial class EnvironmentRig : Node3D
{
    readonly WorldRenderer renderer = null!;
    readonly ShaderMaterial skyMaterial = new();
    // the mirror view's sky: the same shader, told that its camera is the mirrored one (the dome's fog needs the
    // camera's forward direction, which a sky shader is not given)
    readonly ShaderMaterial mirrorSkyMaterial = new();
    SkyStyle? skyStyle;
    bool mirrorTextureSet;
    // the depth of field's blur around the eased focal distance, made when it is switched on (the Compatibility renderer
    // warns about a blur it cannot draw)
    CameraAttributesPractical? depthOfField;
    float focal = -1;

    /// <summary>
    /// The main view's environment.
    /// </summary>
    public Godot.Environment Environment { get; } = null!;

    /// <summary>
    /// The mirror view's environment: the main one with a sky of its own (<c>mirror_view</c>). The original fogs the
    /// reflection view over the mirrored path's length and the water again on top; the passes fog themselves, so this
    /// environment's Godot fog only follows the main one's for materials that write no fog.
    /// </summary>
    public Godot.Environment MirrorEnvironment { get; } = null!;

    /// <summary>
    /// The sun: its direction lights the world (N · L) and its shadow map shades everything (<see cref="RenderLayers.Sun"/>).
    /// </summary>
    public DirectionalLight3D Sun { get; } = null!;

    /// <summary>
    /// The sun's shadowless copy that lights the mirror view (<see cref="RenderLayers.MirrorSun"/>), so the mirror needs no
    /// second shadow map.
    /// </summary>
    public DirectionalLight3D MirrorSun { get; } = null!;

    /// <summary>
    /// The planar mirror, drawn in the planar reflection mode while a requested box is in view
    /// (<see cref="WorldRenderer.Mirror"/>).
    /// </summary>
    public MirrorView Mirror { get; } = null!;

    /// <summary>
    /// The light and fog set for this frame.
    /// </summary>
    public WorldLight Light { get; private set; } = WorldLight.Unlit;

    /// <summary>
    /// The world's light without its local zones: what a picture of the whole world from above shows (the minimap's overview, the
    /// map editor's preview), where no zone is nearer than another. The shaders take it in an orthographic view.
    /// </summary>
    public WorldLight WorldsOwn { get; private set; } = WorldLight.Unlit;

    /// <summary>
    /// The fog's distances in the last frame (scaled with the zoom), or null without fog.
    /// </summary>
    public (float Start, float End)? Fog { get; private set; }

    /// <summary>
    /// The far plane in the last frame: just beyond the fog's end.
    /// </summary>
    public float FarPlane { get; private set; } = EnvironmentMath.FarPlane(null);

    /// <summary>
    /// The height of the plane the mirror reflects about (a map's water level; global <c>sadk_water_level</c>, which the
    /// mirror pass clips below).
    /// </summary>
    public float MirrorPlaneY
    {
        get => mirrorPlaneY;
        set
        {
            mirrorPlaneY = value;
            RenderGlobals.Set("sadk_water_level", value);
        }
    }

    float mirrorPlaneY;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public EnvironmentRig() { }

    public EnvironmentRig(WorldRenderer renderer)
    {
        this.renderer = renderer;
        Name = "Environment";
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
        MirrorEnvironment.Sky = new Sky { SkyMaterial = mirrorSkyMaterial };
        mirrorSkyMaterial.SetShaderParameter("mirror_view", true);
        AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = Environment });
        // the shadow map's size, cascades and filter are settings (RenderSettings; by default a light preset close to the
        // original's single map of at most 2048 × 2048, renderer.md §8.4: two cascades over the view's range, hard
        // filtering), applied in ApplySettings
        Sun = new DirectionalLight3D { Name = "Sun", Layers = RenderLayers.Sun, ShadowOpacity = 1 };
        MirrorSun = new DirectionalLight3D { Name = "MirrorSun", Layers = RenderLayers.MirrorSun, ShadowEnabled = false };
        AddChild(Sun);
        AddChild(MirrorSun);
        Mirror = new MirrorView(MirrorEnvironment);
        AddChild(Mirror);
        renderer.Mirror.Changed += MirrorChanged;
        Reset();
    }

    public override void _ExitTree() => renderer.Mirror.Changed -= MirrorChanged;

    /// <summary>
    /// The direction the light travels, in the original's axes (Godot's with z negated): the sun's direction and the
    /// global <c>sadk_light_dir</c>.
    /// </summary>
    public void SetLightDirection(Vector3 travelD3D)
    {
        var dir = new Vector3(travelD3D.X, travelD3D.Y, -travelD3D.Z);
        // the renderer is not moved: the suns' own transform is their world transform
        Sun.Transform = Transform3D.Identity.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        MirrorSun.Transform = Sun.Transform;
        RenderGlobals.Set("sadk_light_dir", travelD3D);
    }

    /// <summary>
    /// The sky's cloud texture and its rotation in degrees (globals <c>sadk_sky_tex</c>, <c>sadk_sky_has_tex</c>,
    /// <c>sadk_sky_rot</c>); null: a sky without clouds.
    /// </summary>
    public void SetSky(Texture2D? texture, float rotationDegrees)
    {
        if (texture is not null) RenderGlobals.Set("sadk_sky_tex", texture);
        RenderGlobals.Set("sadk_sky_has_tex", texture is not null);
        float rad = Mathf.DegToRad(rotationDegrees);
        RenderGlobals.Set("sadk_sky_rot", new Vector2(MathF.Cos(rad), MathF.Sin(rad)));
    }

    /// <summary>
    /// The frame's light and fog (globals <c>sadk_light_color</c>, <c>sadk_ambient</c>, <c>sadk_shadow</c>,
    /// <c>sadk_sky_background</c>, and the world's own unscaled fog <c>sadk_fog_start</c>, <c>sadk_fog_end</c>).
    /// </summary>
    /// <param name="light">the light of the frame, at the place the camera looks at</param>
    /// <param name="worldsOwn">the world's light without its local zones, which the pictures of the whole world show
    /// (<see cref="WorldsOwn"/>; globals <c>sadk_map_light_color</c>, <c>sadk_map_ambient</c>); null: the same</param>
    public void SetLight(WorldLight light, WorldLight? worldsOwn = null)
    {
        Light = light;
        WorldsOwn = worldsOwn ?? light;
        RenderGlobals.Set("sadk_map_light_color", WorldsOwn.LightColor);
        RenderGlobals.Set("sadk_map_ambient", WorldsOwn.Ambient);
        RenderGlobals.Set("sadk_light_color", light.LightColor);
        RenderGlobals.Set("sadk_ambient", light.Ambient);
        RenderGlobals.Set("sadk_shadow", light.Shadow);
        RenderGlobals.Set("sadk_sky_background", light.Background);
        RenderGlobals.Set("sadk_fog_start", light.FogStart);
        RenderGlobals.Set("sadk_fog_end", light.FogEnd);
    }

    /// <summary>
    /// The remake's additions of the world's environment for this frame (docs/remake/renderer.md §11.3): the sky's colour overhead
    /// (gamma space) with how much of it stands in for the remake's gradient (<c>W</c>, 0: the gradient; global
    /// <c>sadk_sky_zenith</c>), the picture's exposure (Godot's tone mapper, both views; 1 changes nothing) and the sun's disc in
    /// degrees across (global <c>sadk_sun_disc</c>, 0: none).
    /// </summary>
    public void SetExtras(Vector4 zenith, float exposure, float sunDisc)
    {
        RenderGlobals.Set("sadk_sky_zenith", zenith);
        RenderGlobals.Set("sadk_sun_disc", sunDisc);
        if (Environment.TonemapExposure != exposure)
        {
            Environment.TonemapExposure = exposure;
            MirrorEnvironment.TonemapExposure = exposure;
        }
    }

    /// <summary>
    /// The pictures of the sun's disc and of the moon (<c>graphics.xml</c> <c>&lt;Sun&gt;</c>, <c>&lt;Moon&gt;</c>; docs/remake/renderer.md
    /// §11.3): the sun's picture stands for the drawn disc, the moon is drawn opposite the sun while the sun is below the horizon,
    /// its disc <paramref name="moonScale"/> times the sun's; null draws the disc without a picture or no moon.
    /// </summary>
    public void SetCelestials(Texture2D? sun, Texture2D? moon, float moonScale)
    {
        if (sun is not null) RenderGlobals.Set("sadk_sun_tex", sun);
        if (moon is not null) RenderGlobals.Set("sadk_moon_tex", moon);
        RenderGlobals.Set("sadk_celestial", new Vector3(sun is null ? 0 : 1, moon is null ? 0 : 1, moonScale));
    }

    /// <summary>
    /// Back to neutral (no world shown): unlit, no sky texture, the sun straight down, no mirror, none of the remake's additions.
    /// </summary>
    public void Reset()
    {
        SetLight(WorldLight.Unlit);
        SetSky(null, 0);
        SetLightDirection(new Vector3(0, -1, 0));
        SetExtras(Vector4.Zero, 1, 0);
        SetCelestials(null, null, 0);
        RenderGlobals.Set("sadk_mirror_enabled", false);
    }

    /// <summary>
    /// The settings the environment applies at once: the sky style, the sun's shadow map (the atlas size and filter are
    /// Godot's globals), ambient occlusion, depth of field, the mirror's.
    /// </summary>
    public void ApplySettings()
    {
        var s = renderer.Settings;
        ShaderSettings.Apply(s);
        Sun.ShadowEnabled = s.Shadows;
        Sun.DirectionalShadowMode = s.ShadowSplits switch
        {
            ShadowSplits.None => DirectionalLight3D.ShadowMode.Orthogonal,
            ShadowSplits.Four => DirectionalLight3D.ShadowMode.Parallel4Splits,
            _ => DirectionalLight3D.ShadowMode.Parallel2Splits,
        };
        Sun.LightAngularDistance = s.ShadowSoftness;
        Sun.ShadowBlur = s.ShadowBlur;
        RenderingServer.DirectionalShadowAtlasSetSize(s.ShadowMapSize, true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(s.ShadowFilter switch
        {
            ShadowFilter.SoftVeryLow => RenderingServer.ShadowQuality.SoftVeryLow,
            ShadowFilter.SoftLow => RenderingServer.ShadowQuality.SoftLow,
            ShadowFilter.SoftMedium => RenderingServer.ShadowQuality.SoftMedium,
            ShadowFilter.SoftHigh => RenderingServer.ShadowQuality.SoftHigh,
            ShadowFilter.SoftUltra => RenderingServer.ShadowQuality.SoftUltra,
            _ => RenderingServer.ShadowQuality.Hard,
        });
        // the main view only; the mirror's environment has none (power, detail and the AO channel are the viewer's)
        Environment.SsaoEnabled = s.Ssao;
        Environment.SsaoIntensity = s.SsaoIntensity;
        Environment.SsaoRadius = s.SsaoRadius;
        Environment.SsaoLightAffect = s.SsaoLightAffect;
        Environment.SsaoPower = 1.5f;
        Environment.SsaoDetail = 0.5f;
        Environment.SsaoAOChannelAffect = 1;
        if (s.DepthOfField && depthOfField is null)
        {
            // the viewer's gentle transitions (the remake's own; much weaker than the original's post processor,
            // rendering.md §3.13)
            depthOfField = new CameraAttributesPractical
            {
                DofBlurNearEnabled = true, DofBlurFarEnabled = true, DofBlurNearTransition = 60, DofBlurFarTransition = 120,
            };
        }
        if (depthOfField is not null) depthOfField.DofBlurAmount = s.DepthOfFieldStrength;
        renderer.Camera.Attributes = s.DepthOfField ? depthOfField : null;
        if (skyStyle != s.Sky)
        {
            bool original = s.Sky == SkyStyle.Original;
            try
            {
                skyMaterial.Shader = renderer.Context.Assets.Load<Shader>(original ? "shaders/sky/sky_original.gdshader" : "shaders/sky/sky.gdshader",
                    AssetKinds.Shader);
                mirrorSkyMaterial.Shader = skyMaterial.Shader;
                // both styles' mirror copy meets the main camera's sky from the mirrored eye (sky/layer.gdshaderinc)
                mirrorSkyMaterial.SetShaderParameter("mirror_view", true);
                skyStyle = s.Sky;
            }
            catch (AssetLoadException e) { renderer.Context.Log.Add($"sky: {e.Message}"); }
            // the cloud sky reads only globals, so Godot renders its radiance once and never again (nothing uses it:
            // ambient and reflected light are off); the dome needs the eye of the camera being drawn, which makes Godot
            // re-render it as the camera moves, so it gets the real-time mode
            foreach (var sky in new[] { Environment.Sky, MirrorEnvironment.Sky })
            {
                sky.ProcessMode = original ? Sky.ProcessModeEnum.Realtime : Sky.ProcessModeEnum.Quality;
                sky.RadianceSize = original ? Sky.RadianceSizeEnum.Size256 : Sky.RadianceSizeEnum.Size32;
            }
        }
        RenderGlobals.Set("sadk_mirror_min_depth", s.MirrorMinDepth);
        RenderGlobals.Set("sadk_mirror_fog", s.ReflectionFog);
        RenderGlobals.Set("sadk_fog_smooth", s.FogCurve == FogCurve.Smooth);
        Mirror.Apply(s);
        MirrorChanged();
        Frame();
    }

    void MirrorChanged()
    {
        // the picture is drawn in the planar mode for whoever asks for it; the planar shaders find nothing otherwise
        // (shaders/sadk/reflection_planar.gdshaderinc); its texture is valid once the mirror is in the tree
        RenderGlobals.Set("sadk_mirror_enabled", renderer.IsShowing && renderer.Settings.Reflections == ReflectionMode.Planar && renderer.Mirror.Any);
        if (Mirror.IsInsideTree()) RenderGlobals.Set("sadk_mirror_tex", Mirror.GetTexture());
    }

    /// <summary>
    /// After the layers' frame: the sky's apex, the fog scaled with the zoom (globals <c>sadk_fog_range</c>,
    /// <c>sadk_view_forward</c>), what ends with the fog (the far plane, the shadow range, the mirror's range), and the
    /// mirror.
    /// </summary>
    public void Frame()
    {
        var s = renderer.Settings;
        var eye = renderer.Camera.IsInsideTree() ? renderer.Camera.GlobalPosition : renderer.Camera.Position;
        // the sky dome follows the main camera's eye, 15 units above it (SkyRenderer::Update S 006af210 takes the eye
        // once per frame, so the mirror sees the main camera's dome as well)
        RenderGlobals.Set("sadk_sky_apex", eye + new Vector3(0, 15, 0));
        Fog = renderer.IsShowing ? EnvironmentMath.Fog(Light.FogStart, Light.FogEnd, renderer.EyeDistance, s.Fog, renderer.ReferenceEyeDistance) : null;
        RenderGlobals.Set("sadk_fog_range", Fog is { } range ? new Vector2(range.Start, range.End) : Vector2.Zero);
        RenderGlobals.Set("sadk_view_forward", renderer.Camera.IsInsideTree() ? -renderer.Camera.GlobalBasis.Z : -renderer.Camera.Basis.Z);
        // Godot's fog, for materials that write none (the world's passes write the original's)
        foreach (var env in new[] { Environment, MirrorEnvironment })
        {
            if (Fog is { } f)
            {
                env.FogLightColor = new Color(Light.Background.X, Light.Background.Y, Light.Background.Z);
                env.FogDepthBegin = f.Start;
                env.FogDepthEnd = f.End;
            }
            env.FogEnabled = Fog is not null && (env == Environment || s.ReflectionFog);
        }
        FarPlane = EnvironmentMath.FarPlane(Fog, EnvironmentMath.Reach(eye, renderer.Bounds));
        if (renderer.Camera.Far != FarPlane) renderer.Camera.Far = FarPlane;
        Sun.DirectionalShadowMaxDistance = EnvironmentMath.ShadowDistance(renderer.EyeDistance, s.ShadowRange, FarPlane);
        MirrorSun.Transform = Sun.Transform;
        if (s.DepthOfField && depthOfField is not null)
        {
            // the focal distance eases toward the eye distance at focusSpeed 3 (PostProcessor::BeginScene S 00696d20)
            // real time: the focus follows the camera, which the player moves also while the game is paused
            float dt = (float)renderer.Clock.RealDelta;
            focal = focal < 0 ? renderer.EyeDistance : focal + (renderer.EyeDistance - focal) * MathF.Min(1, 3f * dt);
            depthOfField.DofBlurFarDistance = focal;
            depthOfField.DofBlurNearDistance = MathF.Max(focal, 0.1f);
        }
        if (!renderer.IsInsideTree() || !renderer.IsShowing)
        {
            Mirror.Rest();
            return;
        }
        if (!mirrorTextureSet && Mirror.IsInsideTree())
        {
            RenderGlobals.Set("sadk_mirror_tex", Mirror.GetTexture());
            mirrorTextureSet = true;
        }
        Mirror.Frame(renderer, MirrorPlaneY, FarPlane, s);
    }

    /// <summary>
    /// The report's lines: the reflection mode, who asks for the mirror, and whether it was drawn.
    /// </summary>
    public void Report(List<string> lines)
    {
        var requests = renderer.Mirror.All.ToList();
        if (requests.Count == 0) { lines.Add($"reflections: {renderer.Settings.Reflections}; mirror not requested"); return; }
        lines.Add($"reflections: {renderer.Settings.Reflections}; mirror requested by "
                  + string.Join(", ", requests.Select(q => $"{(q.Requester as IWorldLayer)?.Name ?? q.Requester.GetType().Name} ({q.Bounds.Count} boxes)"))
                  + (Mirror.Frames > 0 ? $"; {(Mirror.BoxesInView > 0 ? "drawn" : "not drawn")} in the last frame ({Mirror.BoxesInView}{(Mirror.CountAll ? "" : "+")} boxes in view)" : ""));
    }
}
