using System.Diagnostics;
using System.Text;
using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;
using Sadk.Viewer.Particles;

namespace Sadk.Viewer.Map;

/// <summary>
/// Map viewer: terrain with its pattern blending, animated water, landscape objects and animals of a .s2m map,
/// plus overlay layers for what the map stores (grid bits, resources, spawns, ship routes, ...).
/// <para>
/// Arguments (after <c>--</c>): <c>--map=&lt;path below data&gt;</c>, and for unattended checks <c>--layers=&lt;key,key&gt;</c>,
/// <c>--cam=&lt;x&gt;,&lt;z&gt;,&lt;distance&gt;,&lt;yaw°&gt;,&lt;pitch°&gt;</c>, <c>--focus=&lt;landscape element&gt;</c> (centre on its first object),
/// <c>--hover=&lt;px&gt;,&lt;py&gt;</c>, <c>--hq=&lt;n&gt;</c>, <c>--focus=hq&lt;k&gt;</c>, <c>--place=</c>, <c>--click=</c> (Place tab), <c>--tab=&lt;title&gt;</c>, <c>--noobjects</c>, <c>--noreflection</c>, <c>--reflectobjects</c>, <c>--wait=&lt;frames&gt;</c>, <c>--shot=&lt;png&gt;</c> (save one frame,
/// then quit).
/// </para>
/// </summary>
public partial class MapViewer : Node3D
{
    static GameSettings? settings;
    static PropertyScripts? props;

    ItemList files = null!;
    VBoxContainer layerBox = null!;
    RichTextLabel legend = null!, info = null!, report = null!;
    CheckBox showObjects = null!, showAnimals = null!, showWater = null!, showFog = null!, onTop = null!;
    OptionButton waterReflection = null!;
    float reflectionStrength = 1;
    bool mapHasIce;
    CheckBox reflectObjects = null!;
    Control ui = null!;
    Button showUi = null!;
    float shadowRange = 3f, shadowDarkness = 1f;
    readonly Dictionary<string, CheckBox> layerChecks = new();

    Node3D? world;
    Node3D? objects, animals;
    MeshInstance3D? water;
    List<OverlayLayer> layers = new();
    MapGeometry? geo;
    string loadReport = "";
    Godot.Environment env = null!;
    DirectionalLight3D sun = null!;
    Camera3D camera = null!;
    CameraAttributesPractical dof = null!;
    float focal = -1;
    SubViewport reflView = null!;
    // the remake's default; the original filters trilinearly without anisotropy (shared.inc SAMPLER_0..3)
    // (--aniso=0..4 for unattended checks: trilinear, 2x .. 16x)
    static Viewport.AnisotropicFiltering TextureFiltering =>
        App.Args.TryGetValue("aniso", out var a) && int.TryParse(a, out var n) ? (Viewport.AnisotropicFiltering)Math.Clamp(n, 0, 4)
                                                                             : Viewport.AnisotropicFiltering.Anisotropy16X;
    Camera3D reflCam = null!;
    Godot.Environment reflEnv = null!;
    ShaderMaterial skyMat = null!;

    // Render layers: the reflection camera sees the terrain (and the sky), with the option of the objects, never the
    // water or the overlays.
    const uint LayerTerrain = 1, LayerObjects = 2, LayerWater = 4, LayerOverlays = 8, LayerParticles = 16, LayerBorder = 32;
    // The sun is drawn by the main camera; the reflection camera sees its own copy without a shadow map unless
    // "Shadows in reflection" is on (Godot renders a directional shadow map per camera that sees a shadowed light).
    const uint LayerSun = 1 << 10, LayerReflSun = 1 << 11;
    DirectionalLight3D reflSun = null!;
    float reflScale = 0.5f, reflRange = 3000;
    int reflRate = 1, reflFrame;
    bool reflShadows;
    Label stats = null!;
    double statsTimer;
    // Particle effects (docs/sim/particles.md): the scene's realTime, the resource hints, the gates' fires and the
    // effect started by hand at the orbit target
    ParticleView? particles;
    ResourceHints? hints;
    readonly List<Gate> gates = new();
    sealed class Gate { public Aabb Box; public bool Burning; }
    float fxTime;
    ParticleEmitter? testEffect;
    OptionButton effectChoice = null!;
    CheckBox showParticles = null!;
    Vector3 target;
    float yaw, pitch = Mathf.DegToRad(50), distance = 120;
    MapScene? mapScene;
    Cell? hovered;
    CellIndex? index;

    public override void _Ready()
    {
        BuildWorld();
        BuildUi();
        var install = App.Install;
        if (install is null) { info.Text = "No game installation found. Start with -- --install=<game folder>."; return; }
        try
        {
            settings ??= GameSettings.Load(install.Data);
            props ??= PropertyScripts.Load(Path.Combine(install.Data, "game", "scripts", "properties"));
        }
        catch (Exception e) { info.Text = $"Reading the game settings failed: {e.Message}"; return; }
        FillPlaceChoices();
        foreach (var f in Directory.EnumerateFiles(install.Data, "*.s2m", SearchOption.AllDirectories)
                                   .Select(p => Path.GetRelativePath(install.Data, p).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase))
            files.AddItem(f);
        info.Text = "Pick a map.";
        if (App.Args.TryGetValue("map", out var map)) LoadMap(map);
    }

    // ── World and UI ────────────────────────────────────────────────────────────────────────────────────────
    void BuildWorld()
    {
        skyMat = new ShaderMaterial();
        env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMat },
            // the original's light model (OriginalLight) brings its own ambient
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0, 0, 0),
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            // the map's fog range from the .bin, full strength at its end, as the original's linear table fog
            FogEnabled = App.Args.ContainsKey("fog"), FogDensity = 1,
            // the sky fades into the fog colour by itself (sky_layer.gdshaderinc: below the horizon it is that colour);
            // Godot would otherwise fog the whole sky, which it treats as infinitely far
            FogSkyAffect = 0,
            // scaled for 6-unit cells (Godot's defaults are for metre-sized scenes)
            SsaoEnabled = !App.Args.ContainsKey("nossao"), SsaoRadius = 4f, SsaoIntensity = 4f, SsaoPower = 1.5f, SsaoDetail = 0.5f, SsaoLightAffect = 0.6f,
            // the light-affect value only acts in proportion to this one (scene_forward_clustered.glsl:
            // ao_light_affect = mix(ao_light_affect, max(ao_light_affect, ssao_light_affect), ssao_ao_affect))
            SsaoAOChannelAffect = 1f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        SetOriginalSky(App.Args.ContainsKey("originalsky"));
        sun = new DirectionalLight3D { ShadowEnabled = !App.Args.ContainsKey("noshadow"), DirectionalShadowMaxDistance = 250, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal, ShadowOpacity = 1, Layers = LayerSun };
        AddChild(sun);
        reflSun = new DirectionalLight3D { ShadowEnabled = false, Layers = LayerReflSun };
        AddChild(reflSun);
        camera = new Camera3D { Near = 0.1f, Far = 3000f, Fov = 45, Current = true, CullMask = 0xFFFFF & ~LayerReflSun };
        // Depth of field after the original's post processor (rendering.md §3.13), which blurs fully 25 units
        // (focalScale) in front of and behind the focal distance; much gentler here (the maintainer found the
        // original's strength too much), off by default; Godot's own blur, Forward+ only.
        dof = new CameraAttributesPractical
        {
            DofBlurNearEnabled = true, DofBlurFarEnabled = true, DofBlurAmount = 0.015f,
            DofBlurNearTransition = 60, DofBlurFarTransition = 120,
        };
        camera.Attributes = App.Args.ContainsKey("dof") ? dof : null;
        AddChild(camera);
        // The reflection view (rendering.md §3.1, RenderReflectionPass S 00680ab0): the scene seen from the camera
        // mirrored about the water plane, into a texture the water samples. A second full render, so it can be off.
        reflView = new SubViewport
        {
            Size = new Vector2I(800, 450), RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            AnisotropicFilteringLevel = TextureFiltering,
        };
        AddChild(reflView);
        GetViewport().AnisotropicFilteringLevel = TextureFiltering;
        // Its own environment without fog: the original fogs the reflection view as well, over the mirrored path's
        // length (twice the camera height included), and the water is fogged again on top (presentation quirk).
        reflEnv = (Godot.Environment)env.Duplicate();
        reflEnv.FogEnabled = false;
        reflEnv.SsaoEnabled = false;
        reflCam = new Camera3D { Near = 0.1f, Far = 3000f, Fov = 45, CullMask = LayerTerrain | LayerReflSun, Current = true, Environment = reflEnv };
        reflView.AddChild(reflCam);
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        RenderingServer.ViewportSetMeasureRenderTime(reflView.GetViewportRid(), true);
    }

    void BuildUi()
    {
        var statsLayer = new CanvasLayer { Layer = 2 };
        AddChild(statsLayer);
        stats = new Label { Visible = App.Args.ContainsKey("stats"), Modulate = new Color(1, 1, 0.8f) };
        stats.AddThemeColorOverride("font_outline_color", Colors.Black);
        stats.AddThemeConstantOverride("outline_size", 4);
        stats.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        stats.OffsetLeft = -260; stats.OffsetTop = 4;
        statsLayer.AddChild(stats);
        var layer = new CanvasLayer();
        AddChild(layer);
        ui = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(ui);
        // shown while the panels are hidden (Tab toggles as well)
        showUi = new Button { Text = "Show UI (Tab)", Visible = false, Position = new Vector2(8, 8) };
        showUi.Pressed += ToggleUi;
        layer.AddChild(showUi);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(400, 0) };
        panel.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        var top = new HBoxContainer();
        var mode = App.ModeSwitch(1);
        mode.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        top.AddChild(mode);
        var hide = new Button { Text = "Hide UI (Tab)" };
        hide.Pressed += ToggleUi;
        top.AddChild(hide);
        box.AddChild(top);
        var tabs = new TabContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        box.AddChild(tabs);
        VBoxContainer Tab(string title)
        {
            var scroll = new ScrollContainer { Name = title, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            scroll.AddChild(v);
            tabs.AddChild(scroll);
            return v;
        }

        // ── Map ──
        var mapTab = Tab("Map");
        files = new ItemList { CustomMinimumSize = new Vector2(0, 420), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        files.ItemSelected += i => LoadMap(files.GetItemText((int)i));
        mapTab.AddChild(files);
        report = new RichTextLabel { BbcodeEnabled = true, FitContent = true };
        mapTab.AddChild(report);

        // ── Display ──
        var display = Tab("Display");
        CheckBox Toggle(Container into, string text, bool on, Action<bool> act)
        {
            var c = new CheckBox { Text = text, ButtonPressed = on };
            c.Toggled += v => act(v);
            into.AddChild(c);
            return c;
        }
        HSlider Slider(Container into, string text, double min, double max, double step, double value, Action<double> act)
        {
            var row = new HBoxContainer();
            row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(150, 0) });
            var sl = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = value, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var val = new Label { Text = value.ToString("0.##"), CustomMinimumSize = new Vector2(44, 0) };
            sl.ValueChanged += v => { val.Text = v.ToString("0.##"); act(v); };
            row.AddChild(sl); row.AddChild(val);
            into.AddChild(row);
            return sl;
        }
        OptionButton Choice(Container into, string text, string[] items, int selected, Action<int> act)
        {
            var row = new HBoxContainer();
            row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(150, 0) });
            var o = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            foreach (var it in items) o.AddItem(it);
            o.Selected = selected;
            o.ItemSelected += i => act((int)i);
            row.AddChild(o);
            into.AddChild(row);
            return o;
        }
        var shows = new HFlowContainer();
        display.AddChild(shows);
        showObjects = Toggle(shows, "Objects", !App.Args.ContainsKey("noobjects"), v => { if (objects is not null) objects.Visible = v; });
        showAnimals = Toggle(shows, "Animals", true, v => { if (animals is not null) animals.Visible = v; });
        showWater = Toggle(shows, "Water", true, v => { if (water is not null) water.Visible = v; });
        // the map's fog range (.bin); off by default, since the viewer's overview distances lie far beyond the fog's
        // end (the original's camera stays within about 85 units)
        showFog = Toggle(shows, "Fog", env.FogEnabled, v => { env.FogEnabled = v; UpdateCamera(); });
        Toggle(shows, "Depth of field", App.Args.ContainsKey("dof"), v => camera.Attributes = v ? dof : null);
        Toggle(shows, "Original sky", App.Args.ContainsKey("originalsky"), SetOriginalSky);
        showParticles = Toggle(shows, "Particles", !App.Args.ContainsKey("noparticles"), v => { if (particles is not null) particles.Visible = v; });
        // the original lights its objects and buildings per vertex; per pixel is the remake's default
        Toggle(shows, "Per-pixel lighting", !App.Args.ContainsKey("vertexlight"), v => RenderingServer.GlobalShaderParameterSet("sadk_pixel_light", v));
        RenderingServer.GlobalShaderParameterSet("sadk_pixel_light", !App.Args.ContainsKey("vertexlight"));
        // the original blends most trees, ferns and the wheat; the default draws them as opaque cutouts (a different
        // pass, so the map is built again)
        Toggle(shows, "Blended foliage (original)", MapScene.BlendedFoliage, v =>
        {
            MapScene.BlendedFoliage = v;
            if (currentMap is not null) LoadMap(currentMap);
        });
        // the reflection view draws everything, particles included, only at the highest detail level (rendering.md
        // §3.1), which "Reflect objects" stands for
        reflectObjects = Toggle(shows, "Reflect objects", !App.Args.ContainsKey("noreflectobjects"), _ => reflCam.CullMask = ReflectionMask());
        reflShadows = App.Args.ContainsKey("reflshadows");
        if (App.Args.TryGetValue("reflscale", out var rs) && float.TryParse(rs, System.Globalization.CultureInfo.InvariantCulture, out var rsv)) reflScale = Math.Clamp(rsv, 0.25f, 1);
        if (App.Args.TryGetValue("reflrate", out var rr) && int.TryParse(rr, out var rrv)) reflRate = Math.Clamp(rrv, 1, 4);
        reflCam.CullMask = ReflectionMask();
        var fxRow = new HBoxContainer();
        fxRow.AddChild(new Label { Text = "Effect at target", CustomMinimumSize = new Vector2(150, 0) });
        effectChoice = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        effectChoice.AddItem("(none)");
        effectChoice.ItemSelected += _ => StartTestEffect();
        fxRow.AddChild(effectChoice);
        var again = new Button { Text = "Again" };
        again.Pressed += StartTestEffect;
        fxRow.AddChild(again);
        display.AddChild(fxRow);
        waterReflection = Choice(display, "Water reflection", new[] { "Off (original, no mirror)", "Screen-space", "Planar (2nd camera)" },
            App.Args.TryGetValue("water", out var wm) && int.TryParse(wm, out int wmi) ? wmi : App.Args.ContainsKey("noreflection") ? 0 : 2,
            _ => SetReflection());
        Slider(display, "Reflection strength", 0, 2, 0.05, 1, v =>
        {
            reflectionStrength = (float)v;
            (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_strength", reflectionStrength);
        });
        // the cost of the planar reflection, a second render of the scene (the remake's own settings)
        Slider(display, "Reflection resolution", 0.25, 1, 0.05, reflScale, v => reflScale = (float)v);
        Slider(display, "Reflection range", 100, 3000, 50, reflRange, v => reflRange = (float)v);
        Choice(display, "Reflection updates", new[] { "Every frame", "Every 2nd frame", "Every 3rd frame", "Every 4th frame" }, reflRate - 1,
            i => { reflRate = i + 1; SetReflection(); });
        Toggle(display, "Shadows in reflection", reflShadows, v => { reflShadows = v; reflCam.CullMask = ReflectionMask(); });

        // ── Shadows ──
        var sh = Tab("Shadows");
        Toggle(sh, "Shadows", !App.Args.ContainsKey("noshadow"), v => sun.ShadowEnabled = v);
        Choice(sh, "Shadow map", new[] { "2048", "4096", "8192", "16384" }, 1,
            i => RenderingServer.DirectionalShadowAtlasSetSize(2048 << i, true));
        Choice(sh, "Filter", new[] { "Hard", "Soft, very low", "Soft, low", "Soft, medium", "Soft, high", "Soft, ultra" }, 0,
            i => RenderingServer.DirectionalSoftShadowFilterSetQuality((RenderingServer.ShadowQuality)i));
        Choice(sh, "Splits", new[] { "None (orthogonal)", "2 splits", "4 splits" }, 0,
            i => sun.DirectionalShadowMode = (DirectionalLight3D.ShadowMode)i);
        Slider(sh, "Range (x zoom)", 1, 10, 0.5, shadowRange, v => { shadowRange = (float)v; UpdateCamera(); });
        Slider(sh, "Darkness (x map)", 0, 2, 0.05, 1, v => { shadowDarkness = (float)v; UpdateLight(); });
        Slider(sh, "Softness (deg)", 0, 3, 0.05, 0, v => sun.LightAngularDistance = (float)v);
        Slider(sh, "Blur", 0, 4, 0.1, 1, v => sun.ShadowBlur = (float)v);
        Slider(sh, "Bias", 0, 1, 0.01, sun.ShadowBias, v => sun.ShadowBias = (float)v);
        Slider(sh, "Normal bias", 0, 5, 0.1, sun.ShadowNormalBias, v => sun.ShadowNormalBias = (float)v);
        sh.AddChild(new Label
        {
            Text = "Darkness 1 = the map's own shadow strength (.bin). Softness widens the edges with distance (Forward+).",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f),
        });

        // ── Quality (the remake's own; most of it Forward+ only) ──
        var q = Tab("Quality");
        var vp = GetViewport();
        q.AddChild(new Label { Text = "Anti-aliasing", Modulate = new Color(1, 0.85f, 0.5f) });
        // MSAA also smooths the edges of cutout foliage (alpha to coverage); --msaa=<0..3> for unattended checks
        int msaa = App.Args.TryGetValue("msaa", out var ms) && int.TryParse(ms, out var msv) ? Math.Clamp(msv, 0, 3) : 0;
        vp.Msaa3D = (Viewport.Msaa)msaa;
        Choice(q, "MSAA", new[] { "Off", "2x", "4x", "8x" }, msaa, i => vp.Msaa3D = (Viewport.Msaa)i);
        Choice(q, "Screen-space AA", new[] { "Off", "FXAA", "SMAA" }, 0, i => vp.ScreenSpaceAA = (Viewport.ScreenSpaceAAEnum)i);
        Toggle(q, "TAA (temporal)", false, v => vp.UseTaa = v);
        q.AddChild(new Label { Text = "Upscaling", Modulate = new Color(1, 0.85f, 0.5f) });
        Choice(q, "Scaler", new[] { "Bilinear", "FSR 1.0", "FSR 2.2" }, 0, i => vp.Scaling3DMode = (Viewport.Scaling3DModeEnum)i);
        // above 1 Godot supersamples and downsamples bilinearly, whatever the scaler (FSR only upscales)
        Slider(q, "Render scale", 0.5, 2.0, 0.05, 1.0, v => vp.Scaling3DScale = (float)v);
        Slider(q, "FSR sharpness", 0, 2, 0.05, vp.FsrSharpness, v => vp.FsrSharpness = (float)v);
        // Anisotropic filtering keeps ground and water sharp at the flat angles of the map camera.
        q.AddChild(new Label { Text = "Textures", Modulate = new Color(1, 0.85f, 0.5f) });
        Choice(q, "Filtering", new[] { "Trilinear (original)", "Anisotropic 2x", "Anisotropic 4x", "Anisotropic 8x", "Anisotropic 16x" },
            (int)TextureFiltering, i => vp.AnisotropicFilteringLevel = reflView.AnisotropicFilteringLevel = (Viewport.AnisotropicFiltering)i);
        // negative values pick sharper mipmap levels (FSR adds its own bias when it upscales)
        Slider(q, "Mipmap bias", -2, 1, 0.1, 0, v => vp.TextureMipmapBias = reflView.TextureMipmapBias = (float)v);
        // the original waits for the vertical sync (engine.xml vsync="true") and has no frame limiter
        q.AddChild(new Label { Text = "Frame pacing", Modulate = new Color(1, 0.85f, 0.5f) });
        Choice(q, "VSync", new[] { "Off", "On (original)", "Adaptive", "Mailbox" }, (int)DisplayServer.WindowGetVsyncMode(),
            i => DisplayServer.WindowSetVsyncMode((DisplayServer.VSyncMode)i));
        int[] caps = { 0, 30, 60, 90, 120, 144, 165, 240 };
        Choice(q, "Frame limit", caps.Select(c => c == 0 ? "None (original)" : $"{c} fps").ToArray(), 0, i => Engine.MaxFps = caps[i]);
        Toggle(q, "Show performance", App.Args.ContainsKey("stats"), v => stats.Visible = v);
        q.AddChild(new Label { Text = "Ambient occlusion", Modulate = new Color(1, 0.85f, 0.5f) });
        Toggle(q, "SSAO", !App.Args.ContainsKey("nossao"), v => env.SsaoEnabled = v);
        // Godot's SSAO darkens only Godot's own ambient light, which is black here: the original's ambient is part of
        // the light() functions. "On lit surfaces" applies it to that light as well.
        Slider(q, "On lit surfaces", 0, 1, 0.05, env.SsaoLightAffect, v => env.SsaoLightAffect = (float)v);
        Slider(q, "Intensity", 0, 8, 0.1, env.SsaoIntensity, v => env.SsaoIntensity = (float)v);
        Slider(q, "Radius", 0.5, 16, 0.5, env.SsaoRadius, v => env.SsaoRadius = (float)v);
        q.AddChild(new Label
        {
            Text = "FSR 2.2 at render scale 1 works as anti-aliasing on its own. Render scale above 1 supersamples (bilinear "
                 + "downsampling; 2 = four times the pixels). DLSS is not part of Godot.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f),
        });

        // ── Overlays ──
        var ov = Tab("Overlays");
        onTop = Toggle(ov, "Overlays on top", false, Overlays.SetOnTop);
        layerBox = new VBoxContainer();
        ov.AddChild(layerBox);

        // ── Place ──
        BuildPlaceTab(Tab("Place"));
        if (App.Args.TryGetValue("tab", out var tabName) && tabs.GetNodeOrNull(tabName) is Control shown) tabs.CurrentTab = shown.GetIndex();

        // Right: legend of the shown layers and what the map stores at the cell under the mouse
        var right = new PanelContainer { CustomMinimumSize = new Vector2(420, 0) };
        right.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        right.OffsetLeft = -420;
        ui.AddChild(right);
        var rbox = new VBoxContainer();
        right.AddChild(rbox);
        rbox.AddChild(new Label { Text = "Cell under the mouse", Modulate = new Color(1, 0.85f, 0.5f) });
        info = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(0, 300), ScrollFollowing = false };
        rbox.AddChild(info);
        rbox.AddChild(new Label { Text = "Legend", Modulate = new Color(1, 0.85f, 0.5f) });
        legend = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rbox.AddChild(legend);
        box.AddChild(new Label { Text = "Left drag: move · right drag: turn · wheel: zoom · WASD, Q/E · Tab: UI", Modulate = new Color(1, 1, 1, 0.6f) });
        if (App.Args.ContainsKey("noui")) ToggleUi();
    }

    void ToggleUi()
    {
        ui.Visible = !ui.Visible;
        showUi.Visible = !ui.Visible;
    }

    // ── Loading ─────────────────────────────────────────────────────────────────────────────────────────────
    string? currentMap;

    void LoadMap(string rel)
    {
        bool reload = currentMap == rel;
        currentMap = rel;
        var install = App.Install!;
        world?.QueueFree(); world = null; objects = animals = null; water = null;
        foreach (var c in layerBox.GetChildren()) c.QueueFree();
        layerChecks.Clear(); legend.Text = ""; hovered = null;
        Overlays.Materials.Clear();
        var sw = Stopwatch.StartNew();
        var sbReport = new StringBuilder();
        S2mMap map;
        try { map = S2mReader.Load(install.Full(rel), id => (props!.Get("dd", id)?.Int("setLifeTime") ?? -1) >= 0); }
        catch (Exception e) { report.Text = $"{rel}: {e.Message}"; ShotIfAsked(); return; }
        long tParse = sw.ElapsedMilliseconds;

        if (settings!.MapScaling is not { } scaling) { report.Text = "graphics.xml gives no <Map scaling>"; ShotIfAsked(); return; }
        geo = new MapGeometry(map, scaling);
        world = new Node3D { Name = "World" };
        AddChild(world);
        var mapEnv = EnvData.LoadBin(Path.Combine(Path.GetDirectoryName(install.Full(rel))!, map.Info.Name + ".bin"))
                     ?? settings.DefaultEnvironment ?? new EnvData();
        ApplyEnvironment(mapEnv);
        var preset = settings.WaterPresets.Count == 0 ? new WaterPreset()
            : settings.WaterPresets[map.Info.WaterPreset >= 0 && map.Info.WaterPreset < settings.WaterPresets.Count ? map.Info.WaterPreset : 0];

        var terrain = new TerrainBuilder(geo, settings, props!, install);
        world.AddChild(terrain.Build(preset));
        mapHasIce = terrain.HasIce;
        mirrorBlocks = terrain.MirrorBlocks();
        long tTerrain = sw.ElapsedMilliseconds;
        var scene = mapScene = new MapScene(geo, settings, props!, install);
        water = scene.BuildWater(preset, mapEnv, terrain.Texture);
        water.Visible = showWater.ButtonPressed;
        (water.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("mirror_tex", reflView.GetTexture());
        var border = scene.BuildBorder();
        world.AddChild(border);
        SetLayers(border, LayerBorder);            // like the original's reflection view, the mirror leaves it out
        SetLayers(water, LayerWater);
        world.AddChild(water);
        objects = scene.BuildObjects();
        SetLayers(objects, LayerObjects);
        objects.Visible = showObjects.ButtonPressed;
        world.AddChild(objects);
        long tObjects = sw.ElapsedMilliseconds;
        animals = scene.BuildAnimals();
        SetLayers(animals, LayerObjects);
        animals.Visible = showAnimals.ButtonPressed;
        world.AddChild(animals);
        long tAnimals = sw.ElapsedMilliseconds;
        if (particles is null)
        {
            particles = new ParticleView(settings.Resolve("[data]\\scripts\\effects"), settings.Resolve("[data]\\gfx\\particles_texture.tga"),
                                         settings.Resolve("[data]\\gfx\\sphere_normal.tga")) { Name = "Particles", Layers = LayerParticles };
            particles.Visible = showParticles.ButtonPressed;
            AddChild(particles);
            foreach (var n in particles.EffectNames) effectChoice.AddItem(n);
        }
        particles.Clear();
        testEffect = null;
        fxTime = 0;                                                  // a new scene's realTime
        hints = new ResourceHints(map, geo, props!, particles, settings.ResourceFxMinTime, settings.ResourceFxMaxTime);
        gates.Clear();
        gates.AddRange(scene.GateBoxes.Select(b => new Gate { Box = b }));

        layers = new Overlays(geo, props!).Build();
        string? group = null;
        var wanted = App.Args.GetValueOrDefault("layers", "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        foreach (var l in layers)
        {
            world.AddChild(l.Node);
            SetLayers(l.Node, LayerOverlays);
            if (l.Group != group) { group = l.Group; layerBox.AddChild(new Label { Text = group, Modulate = new Color(1, 0.85f, 0.5f) }); }
            var c = new CheckBox { Text = l.Title, ButtonPressed = wanted.Contains(l.Key) };
            var layerRef = l;
            c.Toggled += v => { layerRef.Node.Visible = v; UpdateLegend(); };
            layerBox.AddChild(c);
            layerChecks[l.Key] = c;
            l.Node.Visible = c.ButtonPressed;
        }
        UpdateLegend();
        index = new CellIndex(map, props!);
        SetReflection();
        PlacementForMap();

        sbReport.Append($"[b]{map.Info.Name}[/b] ({rel}) {map.Width} x {map.Height} cells, {map.Info.StartPositions.Count} start positions, water preset {preset.Name}\n");
        sbReport.Append($"{map.Deposits.Count} deposits, {map.Animals.Count} animals, {map.Doodads.Sum(l => l.Count)} doodads, {map.Harbors.Count} harbors, "
            + $"{map.Routes.Count} routes, {map.Spawns.Count} spawns; {scene.InstanceCount} objects drawn\n");
        if (scene.Missing.Count > 0)
            sbReport.Append("No landscape element for: " + string.Join(", ", scene.Missing.OrderByDescending(k => k.Value).Select(k => $"{k.Key} ×{k.Value}")) + "\n");
        sbReport.Append($"reflection needed over {mirrorBlocks.Count} terrain blocks ({terrain.IceBlocks} with ice)\n");
        sbReport.Append($"particles: {particles.EffectNames.Count()} effects, resource hints over {hints.CandidateCells} cells"
            + (hints.FirstCandidate() is { } fc ? $" (first at {fc.X:0.#}, {fc.Z:0.#})" : "") + $", {gates.Count} gate fires\n");
        foreach (var l in terrain.Log.Concat(scene.Log).Concat(particles.Log).Distinct().Take(12)) sbReport.Append(l + "\n");
        sbReport.Append($"read {tParse} ms, terrain {tTerrain - tParse} ms, objects {tObjects - tTerrain} ms, animals {tAnimals - tObjects} ms, overlays {sw.ElapsedMilliseconds - tAnimals} ms");
        loadReport = sbReport.ToString();
        report.Text = loadReport;
        info.Text = "";

        // Camera: the whole map from the south, or as given; a map built again (a setting changed) keeps the view
        if (!reload)
        {
            target = Vector3.Zero; yaw = 0; pitch = Mathf.DegToRad(55);
            distance = map.Width * 4 * geo.StepX * 1.1f;
            if (App.Args.TryGetValue("cam", out var cam))
            {
                var v = cam.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                target = new Vector3(v[0], 0, v[1]); distance = v[2]; yaw = Mathf.DegToRad(v[3]); pitch = Mathf.DegToRad(v[4]);
            }
            if (App.Args.TryGetValue("focus", out var focus) && (FocusStart(focus) ?? scene.FirstInstance(focus)) is { } at) target = at;
        }
        target.Y = Math.Max(geo.HeightAt(target.X, target.Z), geo.WaterY);
        UpdateCamera();
        if (App.Args.TryGetValue("effect", out var fx))
            for (int i = 0; i < effectChoice.ItemCount; i++)
                if (string.Equals(effectChoice.GetItemText(i), fx, StringComparison.OrdinalIgnoreCase)) { effectChoice.Selected = i; StartTestEffect(); }
        ShotIfAsked();
    }

    /// <summary>
    /// The effect of "Effect at target", started as Particles::StartByIndex starts one (active, emitting, now, the
    /// orbit target; reseeded by that position) and kept until another is chosen.
    /// </summary>
    void StartTestEffect()
    {
        if (particles is null) return;
        if (testEffect is not null) particles.Remove(testEffect);
        testEffect = null;
        if (effectChoice.Selected <= 0) return;
        testEffect = particles.Start(effectChoice.GetItemText(effectChoice.Selected), true, true, fxTime,
                                     new System.Numerics.Vector3(target.X, target.Y, -target.Z), fxTime);
    }

    /// <summary>
    /// One frame of the particle effects (particles.md §4): CMapRenderer::Update starts the resource hints and the
    /// gates' fires, then the manager deletes, culls, updates and draws. --fxstep=&lt;seconds&gt; advances the clock by a
    /// fixed step per frame (unattended checks).
    /// </summary>
    void UpdateParticles(double delta)
    {
        if (particles is null || hints is null) return;
        fxTime += App.Args.TryGetValue("fxstep", out var st) && float.TryParse(st, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : (float)delta;
        particles.FogStart = env.FogDepthBegin;
        particles.FogEnd = env.FogDepthEnd;
        hints.Frame(camera, fxTime);
        var planes = camera.GetFrustum();
        foreach (var gt in gates)
        {
            if (gt.Burning || !ParticleView.InFrustum(planes, gt.Box)) continue;
            // S2CG::Stargate::UpdateAnimation S 006dc410 on the gate's first drawn frame: Fire, active,
            // Restart(realTime), emitting, then the position (the centre of its world bounds); no reseed
            gt.Burning = true;
            var em = particles.Load("Fire", fxTime);
            if (em is null) continue;
            em.Active = true;
            em.Restart(fxTime);
            em.Emitting = true;
            var c = gt.Box.GetCenter();
            em.SetPosition(new System.Numerics.Vector3(c.X, c.Y, -c.Z));
        }
        particles.Frame(camera, fxTime);
    }

    EnvData? mapEnv;

    void ApplyEnvironment(EnvData e)
    {
        mapEnv = e;
        var d = MapScene.LightDirectionD3D(e);
        var dir = new Vector3(d.X, d.Y, -d.Z);
        sun.LookAtFromPosition(Vector3.Zero, dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        // The sky with the skydome of the map's index (CEnviromentMgr::RenderSkydome S 00683e50)
        var dome = e.Skydome >= 0 && e.Skydome < settings!.Skydomes.Count ? settings.Skydomes[e.Skydome] : default;
        var tex = dome.Texture is { Length: > 0 } ? TextureLoader.Load(settings.Resolve(dome.Texture), new List<string>()) : null;
        if (tex is not null) RenderingServer.GlobalShaderParameterSet("sadk_sky_tex", tex);
        RenderingServer.GlobalShaderParameterSet("sadk_sky_has_tex", tex is not null);
        float r = Mathf.DegToRad(dome.Rotation);
        RenderingServer.GlobalShaderParameterSet("sadk_sky_rot", new Vector2(MathF.Cos(r), MathF.Sin(r)));
        UpdateLight();
    }

    /// <summary>
    /// The environment at the camera's ground focus (<c>MapEnvData::Update</c> S 006ae700, focus from
    /// <c>Camera_GetGroundFocusPoint</c> S 0068ce50 as <c>Scene::Update</c> S 006805e0 passes it; <see cref="MapGeometry.GroundFocus"/>).
    /// Per sphere <c>d2 = (cx − fx)² + (cz − fz)²</c> as float: below <c>inner²</c> weight 1, up to <c>outer²</c>
    /// <c>1 − (sqrt d2 − inner) / (outer − inner)</c> (a sphere at exactly the outer radius counts with weight 0; inner = outer
    /// gives 0/0 there, as in the original), beyond it 0 and not counted. The centres are the record's floats at +0x34/+0x38,
    /// world x and z (<c>MapEnvData::LoadBin</c> S 006aea80). Each weight times the float <c>1 / count</c>, summed in float; the
    /// map default fills <c>1 − sum</c> when the sum is below 1 (<c>EnvData::AddWeighted</c> S 006ae170); no sphere counted, the
    /// default alone. Then the light, ambient, shadow and fog of the result are applied (<c>MapEnvData::ApplyToDevice</c>
    /// S 006ae3a0).
    /// </summary>
    void UpdateLight()
    {
        if (mapEnv is not { } e) return;
        float fx = target.X, fz = -target.Z;
        if (geo is not null)
        {
            var c = GetViewport().GetVisibleRect().Size / 2;
            var eye = camera.ProjectRayOrigin(c); var dir = camera.ProjectRayNormal(c);
            (fx, fz) = geo.GroundFocus(new Vector3(eye.X, eye.Y, -eye.Z), new Vector3(dir.X, dir.Y, -dir.Z));
        }
        var weights = new float[e.Spheres.Count];
        int n = 0;
        for (int k = 0; k < weights.Length; k++)
        {
            var sp = e.Spheres[k];
            float ax = sp.CentreX - fx, az = sp.CentreZ - fz;
            float d2 = ax * ax + az * az;
            if (sp.Inner * sp.Inner <= d2)
            {
                if (d2 > sp.Outer * sp.Outer) continue;
                weights[k] = 1f - (MathF.Sqrt(d2) - sp.Inner) / (sp.Outer - sp.Inner);
            }
            else weights[k] = 1f;
            n++;
        }
        float sum = 0;
        float[] bg = new float[3], amb = new float[3], light = new float[3], fog = new float[2];
        float shadow = 0;
        void Add(EnvData v, float w)
        {
            for (int k = 0; k < 3; k++) { bg[k] += w * v.Background[k]; amb[k] += w * v.Ambient[k]; light[k] += w * v.LightColor[k]; }
            fog[0] += w * v.Fog[0]; fog[1] += w * v.Fog[1]; shadow += w * v.ShadowIntensity;
        }
        if (n > 0)
        {
            float r = 1f / n;
            for (int k = 0; k < weights.Length; k++) { float w = r * weights[k]; Add(e.Spheres[k].Env, w); sum += w; }
            if (sum < 1) Add(e, 1 - sum);
        }
        else Add(e, 1);
        Vector3 V(float[] c) => new(c[0], c[1], c[2]);
        var dD3D = MapScene.LightDirectionD3D(e);
        // darkness scales how much direct light the shadow takes away (1 = the map's own strength)
        float factor = 1 - Math.Clamp((1 - OriginalLight.ShadowFactor(e.Elevation, shadow)) * shadowDarkness, 0, 1);
        OriginalLight.Set(V(light), V(amb), factor, dD3D);
        var bgc = new Color(bg[0], bg[1], bg[2]);
        RenderingServer.GlobalShaderParameterSet("sadk_sky_background", new Vector3(bg[0], bg[1], bg[2]));
        env.FogLightColor = bgc;
        env.FogDepthBegin = fog[0];
        env.FogDepthEnd = fog[1];
        ApplyFogRange();
    }

    /// <summary>
    /// With the fog on, nothing beyond its end is seen: it is fog colour, as the sky is below the horizon. The camera's
    /// far plane, the shadow map's range and the reflection then end there, which leaves out everything the fog
    /// hides (and gives the shadow map its resolution for what is seen).
    /// </summary>
    void ApplyFogRange()
    {
        float far = env.FogEnabled && env.FogDepthEnd > 1 ? env.FogDepthEnd * 1.02f : 3000f;
        if (camera.Far != far) camera.Far = far;
        float shadow = Math.Clamp(distance * shadowRange, 30f, 1500f);
        sun.DirectionalShadowMaxDistance = env.FogEnabled && env.FogDepthEnd > 1 ? MathF.Min(shadow, far) : shadow;
    }

    void UpdateLegend()
    {
        var sb = new StringBuilder();
        foreach (var l in layers.Where(l => l.Node.Visible))
        {
            sb.Append($"[b]{l.Title}[/b]\n");
            foreach (var (c, t) in l.Legend) sb.Append($"[color=#{c.ToHtml(false)}]■[/color] {t}\n");
        }
        legend.Text = sb.ToString();
    }

    // ── Camera and picking ──────────────────────────────────────────────────────────────────────────────────
    void UpdateCamera()
    {
        // The shadow map covers what the camera sees, as the original fits it to the view (rendering.md §3.13),
        // instead of a fixed 250 units: close views get sharp shadows; with the fog on, no farther than its end.
        ApplyFogRange();
        var offset = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch)) * distance;
        var eye = target + offset;
        if (geo is not null) eye.Y = MathF.Max(eye.Y, MathF.Max(geo.HeightAt(eye.X, eye.Z), geo.WaterY) + 1.5f);   // stay above ground
        camera.LookAtFromPosition(eye, target, Vector3.Up);
    }

    static void SetLayers(Node n, uint mask)
    {
        if (n is VisualInstance3D v) v.Layers = mask;
        foreach (var c in n.GetChildren()) SetLayers(c, mask);
    }

    /// <summary>
    /// Water: 0 off, 1 screen-space, 2 planar (the second camera, only rendered in this mode). The terrain's ice
    /// mirrors the planar picture, as in the original, so it reflects only in Planar mode.
    /// </summary>
    void SetReflection()
    {
        int mode = waterReflection.Selected;
        // the planar picture is rendered for planar water, and for the ice of maps that have it
        // ice mirrors the planar picture, so it reflects with the water's Planar mode and not otherwise
        bool planar = mode == 2;
        bool ice = mapHasIce && planar;
        reflView.RenderTargetUpdateMode = !planar ? SubViewport.UpdateMode.Disabled
            : reflRate == 1 ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Once;
        reflFrame = 0;
        if (water?.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial wm)
        {
            // only the screen-space variant reads the screen and depth textures (a copy of each per frame)
            var want = mode == 1 ? ShaderFiles.WaterScreenSpace : ShaderFiles.Water;
            if (wm.Shader != want) wm.Shader = want;
        }
        (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_mode", mode);
        (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_strength", reflectionStrength);
        // the ice patterns of the terrain mirror the same picture (terrain_shader.fx type 6)
        RenderingServer.GlobalShaderParameterSet("sadk_mirror_tex", reflView.GetTexture());
        RenderingServer.GlobalShaderParameterSet("sadk_use_mirror", ice);
    }

    /// <summary>
    /// The reflection camera: the main camera mirrored about the water plane (S 006d7cc0 reflects the view by
    /// diag(1, -1, 1), so its picture has the main view's axes). Godot's camera cannot hold a mirror matrix; with the
    /// mirrored eye, view direction and up vector its frustum is the mirrored frustum and the picture comes out
    /// flipped left to right only. The water and the ice look it up by projecting each point through this camera; the
    /// ice also shifts its lookup along the picture's vertical axis (terrain_shader.fx type 6), which therefore has to
    /// point the way the original's does.
    /// </summary>
    void UpdateReflection()
    {
        if (geo is null || waterReflection.Selected != 2) return;
        // only while water or ice is in view, as the original (which then draws only the sky into it)
        var planes = camera.GetFrustum();
        // the count is only shown in the performance readout; otherwise the first block in view is enough
        if (stats.Visible) mirrorInView = (mirrorBlocksInView = mirrorBlocks.Count(b => Particles.ParticleView.InFrustum(planes, b))) > 0;
        else mirrorInView = mirrorBlocks.Any(b => Particles.ParticleView.InFrustum(planes, b));
        if (!mirrorInView)
        {
            reflView.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }
        // every n-th frame: the picture and the camera it was taken with stay until the next one
        if (reflRate > 1)
        {
            if (reflFrame++ % reflRate != 0) return;
            reflView.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        else reflView.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        // a guard band of a quarter of the picture above and below the screen at the same pixel density, so the
        // water's wave offset and the ice's bump offset stay inside the picture (the remake's own; the original's
        // reflection covers the screen exactly and clamps)
        var size = (Vector2I)(GetViewport().GetVisibleRect().Size * reflScale * new Vector2(1, 1 + 2 * ReflectionGuard));
        if (reflView.Size != size && size.X > 0 && size.Y > 0) reflView.Size = size;
        float h = geo.WaterY;
        var t = camera.GlobalTransform;
        var pos = new Vector3(t.Origin.X, 2 * h - t.Origin.Y, t.Origin.Z);
        var fwd = -t.Basis.Z; fwd.Y = -fwd.Y;
        // the main camera's up, mirrored: never parallel to the mirrored view direction, and it keeps the frustum's
        // roll (a fixed up vector rolls the frustum against the main view's when looking straight down, and the
        // reflection loses what falls outside it)
        var up = t.Basis.Y; up.Y = -up.Y;
        // the vertical field of view widened by the guard band; Godot keeps the height, so the horizontal one stays
        reflCam.Fov = Mathf.RadToDeg(2 * MathF.Atan(MathF.Tan(Mathf.DegToRad(camera.Fov) / 2) * (1 + 2 * ReflectionGuard)));
        reflCam.Near = camera.Near; reflCam.Far = MathF.Min(camera.Far, reflRange);
        reflCam.LookAtFromPosition(pos, pos + fwd, up);
        var vp = reflCam.GetCameraProjection() * new Projection(reflCam.GlobalTransform.AffineInverse());
        (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("mirror_vp", vp);
        RenderingServer.GlobalShaderParameterSet("sadk_mirror_vp", vp);
    }

    public override void _Process(double delta)
    {
        // The focal distance eases toward the camera's focus point at focusSpeed 3 (PostProcessor::BeginScene
        // S 00696d20; the focus is the orbit target here).
        float want = camera.GlobalPosition.DistanceTo(target);
        focal = focal < 0 ? want : focal + (want - focal) * MathF.Min(1, 3f * (float)delta);
        dof.DofBlurFarDistance = focal;
        dof.DofBlurNearDistance = MathF.Max(focal, 0.1f);
        // The sky plane follows the active camera's eye, 15 units above it (SkyRenderer::Update S 006af210 takes
        // the eye once per frame, so the reflection view sees the dome of the main camera as well).
        RenderingServer.GlobalShaderParameterSet("sadk_sky_apex", camera.GlobalPosition + new Vector3(0, 15, 0));
        skyTime += delta;
        RenderingServer.GlobalShaderParameterSet("sadk_time", (float)(skyTime % 3600));
        UpdateLight();
        reflSun.GlobalTransform = sun.GlobalTransform;
        UpdateReflection();
        UpdateParticles(delta);
        mapScene?.SortBlended(-camera.GlobalTransform.Basis.Z);
        if (stats.Visible && (statsTimer += delta) >= 0.25) { statsTimer = 0; stats.Text = StatsText(); }
        var move = Vector3.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Z -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Z += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X += 1;
        float turn = (Input.IsKeyPressed(Key.Q) ? 1 : 0) - (Input.IsKeyPressed(Key.E) ? 1 : 0);
        if (move == Vector3.Zero && turn == 0) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return;
        yaw += turn * (float)delta * 1.5f;
        Pan(move.Rotated(Vector3.Up, yaw) * (float)delta * distance * 0.8f);
    }

    void Pan(Vector3 by)
    {
        target += new Vector3(by.X, 0, by.Z);
        if (geo is not null) target.Y = Math.Max(geo.HeightAt(target.X, target.Z), geo.WaterY);
        UpdateCamera();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Tab })
        {
            ToggleUi();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm)
        {
            if ((mm.ButtonMask & MouseButtonMask.Left) != 0)
                Pan(new Vector3(-mm.Relative.X, 0, -mm.Relative.Y).Rotated(Vector3.Up, yaw) * distance * 0.0015f);
            else if ((mm.ButtonMask & MouseButtonMask.Right) != 0)
            {
                yaw -= mm.Relative.X * 0.006f;
                pitch = Math.Clamp(pitch + mm.Relative.Y * 0.006f, Mathf.DegToRad(2), Mathf.DegToRad(89));
                UpdateCamera();
            }
            else Hover(mm.Position);
        }
        else if (e is InputEventMouseButton mb)
        {
            if (PlaceClick(mb)) return;
            if (!mb.Pressed) return;
            if (mb.ButtonIndex == MouseButton.WheelUp) { distance = MathF.Max(distance * 0.88f, 5); UpdateCamera(); }
            if (mb.ButtonIndex == MouseButton.WheelDown) { distance = MathF.Min(distance * 1.12f, 3000); UpdateCamera(); }
        }
    }

    void Hover(Vector2 screen)
    {
        if (geo is null || index is null) return;
        var cell = CellUnder(screen);
        if (cell is null || cell == hovered) return;
        hovered = cell;
        info.Text = cell is { } c ? index.Describe(c, geo) : "";
    }

    /// <summary>
    /// The cell of the first terrain or water point along the mouse ray.
    /// </summary>
    Cell? CellUnder(Vector2 screen)
    {
        if (geo is null) return null;
        var o = camera.ProjectRayOrigin(screen); var d = camera.ProjectRayNormal(screen);
        float Surface(Vector3 p) => MathF.Max(geo.HeightAt(p.X, p.Z), geo.WaterY);
        float t = 0, step = 0.5f, limit = camera.Far;
        while (t < limit && o.Y + d.Y * t > Surface(o + d * t)) t += step * MathF.Max(1, t / 100);
        if (t >= limit) return null;
        var hit = o + d * t;
        return geo.CellAt(hit.X, hit.Z);
    }

    // ── Unattended screenshots ──────────────────────────────────────────────────────────────────────────────
    double skyTime;
    const float ReflectionGuard = 0.25f;
    List<Aabb> mirrorBlocks = new();
    bool mirrorInView;
    int mirrorBlocksInView;

    /// <summary>
    /// The remake's sky reads only globals, so Godot renders its radiance cubemap once and never again (nothing uses
    /// it: ambient and reflected light are off); the original's sky needs the eye of the camera being drawn, which
    /// makes Godot re-render it as the camera moves, so it gets the real-time mode.
    /// </summary>
    void SetOriginalSky(bool original)
    {
        skyMat.Shader = original ? ShaderFiles.SkyOriginal : ShaderFiles.Sky;
        env.Sky.ProcessMode = original ? Sky.ProcessModeEnum.Realtime : Sky.ProcessModeEnum.Quality;
        env.Sky.RadianceSize = original ? Sky.RadianceSizeEnum.Size256 : Sky.RadianceSizeEnum.Size32;
    }

    uint ReflectionMask() => LayerTerrain | (reflectObjects.ButtonPressed ? LayerObjects | LayerParticles : 0)
                             | (reflShadows ? LayerSun : LayerReflSun);

    /// <summary>
    /// Frame rate, the CPU time of the frame, and per view the GPU and CPU time Godot measured and the draw calls of
    /// the visible pass and of the shadow pass.
    /// </summary>
    string StatsText()
    {
        static long Info(Rid v, RenderingServer.ViewportRenderInfoType t, RenderingServer.ViewportRenderInfo i) =>
            RenderingServer.ViewportGetRenderInfo(v, t, i);
        string View(string name, Rid v) =>
            $"{name}: GPU {RenderingServer.ViewportGetMeasuredRenderTimeGpu(v):0.00} ms, CPU {RenderingServer.ViewportGetMeasuredRenderTimeCpu(v):0.00} ms, "
            + $"{Info(v, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)} draws "
            + $"+ {Info(v, RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)} shadow, "
            + $"{Info(v, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame) / 1000}k triangles";
        bool refl = waterReflection.Selected == 2;
        // a reflection drawn every n-th frame keeps the numbers of its last measured frame (Godot reports no times
        // for a viewport that draws once on request, so they may stay at 0 there)
        var rv = reflView.GetViewportRid();
        if (refl && (RenderingServer.ViewportGetMeasuredRenderTimeGpu(rv) > 0 || lastReflStats.StartsWith("reflection: ")))
            lastReflStats = View($"reflection {reflView.Size.X} x {reflView.Size.Y}", rv) + (reflRate > 1 ? $", every {reflRate switch { 2 => "2nd", 3 => "3rd", _ => $"{reflRate}th" }} frame" : "");
        return $"{Engine.GetFramesPerSecond():0} fps, frame CPU {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:0.0} ms, "
             + $"video memory {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB\n"
             + View("main view", GetViewport().GetViewportRid()) + "\n"
             + (!refl ? "reflection: off" : !mirrorInView ? "reflection: not drawn, no water or ice in view"
                : lastReflStats + $" (for {mirrorBlocksInView} water or ice blocks in view)");
    }
    string lastReflStats = "reflection: not drawn yet";

    void ShotIfAsked() { if (App.Args.ContainsKey("shot")) TakeShot(); }

    async void TakeShot()
    {
        if (App.Args.TryGetValue("hover", out var hv))
        {
            var p = hv.Split(',').Select(float.Parse).ToArray();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Hover(new Vector2(p[0], p[1]));
        }
        if (App.Args.TryGetValue("click", out var ck))
        {
            var p = ck.Split(',').Select(float.Parse).ToArray();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ClickAt(new Vector2(p[0], p[1]));
        }
        int wait = App.Args.TryGetValue("wait", out var w) && int.TryParse(w, out int n) ? n : 8;
        for (int i = 0; i < wait; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(App.Args["shot"]);
        GD.Print(report.GetParsedText() + "\n" + info.GetParsedText() + (placement is null ? "" : "\n" + placedLabel.Text));
        if (App.Args.ContainsKey("stats")) GD.Print(StatsText());
        if (hints is not null && particles is not null)
            GD.Print($"particles at {fxTime:0.##} s: {particles.EmitterCount} emitters, {hints.Shown} resource hints, last: {hints.Last}");
        GetTree().Quit();
    }
}
