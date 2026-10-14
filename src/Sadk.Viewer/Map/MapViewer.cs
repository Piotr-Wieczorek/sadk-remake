using System.Diagnostics;
using System.Text;
using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;

namespace Sadk.Viewer.Map;

/// Map viewer: terrain with its pattern blending, animated water, landscape objects and animals of a .s2m map,
/// plus overlay layers for what the map stores (grid bits, resources, spawns, ship routes, ...).
///
/// Arguments (after `--`): `--map=<path below data>`, and for unattended checks `--layers=<key,key>`,
/// `--cam=<x>,<z>,<distance>,<yaw°>,<pitch°>`, `--focus=<landscape element>` (centre on its first object),
/// `--hover=<px>,<py>`, `--noreflection`, `--reflectobjects`, `--wait=<frames>`, `--shot=<png>` (save one frame,
/// then quit).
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
    CheckBox ssr = null!, reflectObjects = null!;
    ReflectionProbe? probe;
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
    Camera3D reflCam = null!;
    Godot.Environment reflEnv = null!;
    ShaderMaterial skyMat = null!;

    // Render layers: the reflection camera sees the terrain (and the sky), with the option of the objects, never the
    // water or the overlays.
    const uint LayerTerrain = 1, LayerObjects = 2, LayerWater = 4, LayerOverlays = 8;
    Vector3 target;
    float yaw, pitch = Mathf.DegToRad(50), distance = 120;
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
        foreach (var f in Directory.EnumerateFiles(install.Data, "*.s2m", SearchOption.AllDirectories)
                                   .Select(p => Path.GetRelativePath(install.Data, p).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase))
            files.AddItem(f);
        info.Text = "Pick a map.";
        if (App.Args.TryGetValue("map", out var map)) LoadMap(map);
    }

    // ── World and UI ────────────────────────────────────────────────────────────────────────────────────────
    void BuildWorld()
    {
        skyMat = new ShaderMaterial { Shader = ShaderFiles.Sky };
        skyMat.SetShaderParameter("original_sky", App.Args.ContainsKey("originalsky"));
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
            // SSR tuned to the map's scale (a cell is 6 units wide; Godot's defaults are for metre-sized scenes)
            SsrMaxSteps = 128, SsrDepthTolerance = 2.0f, SsrFadeIn = 0.1f, SsrFadeOut = 1.0f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        sun = new DirectionalLight3D { ShadowEnabled = true, DirectionalShadowMaxDistance = 250, ShadowOpacity = 1 };
        AddChild(sun);
        camera = new Camera3D { Near = 0.1f, Far = 3000f, Fov = 45, Current = true };
        // Depth of field as the original's post processor (rendering.md §3.13): sharp at the focal distance, fully
        // blurred 25 units (focalScale) in front of and behind it; Godot's own blur, Forward+ only.
        dof = new CameraAttributesPractical
        {
            DofBlurNearEnabled = true, DofBlurFarEnabled = true, DofBlurAmount = 0.08f,
            DofBlurNearTransition = 25, DofBlurFarTransition = 25,
        };
        camera.Attributes = dof;
        AddChild(camera);
        // The reflection view (rendering.md §3.1, RenderReflectionPass S 00680ab0): the scene seen from the camera
        // mirrored about the water plane, into a texture the water samples. A second full render, so it can be off.
        reflView = new SubViewport { Size = new Vector2I(800, 450), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(reflView);
        // Its own environment without fog: the original fogs the reflection view as well, over the mirrored path's
        // length (twice the camera height included), and the water is fogged again on top (presentation quirk).
        reflEnv = (Godot.Environment)env.Duplicate();
        reflEnv.FogEnabled = false;
        reflEnv.SsrEnabled = false;
        reflCam = new Camera3D { Near = 0.1f, Far = 3000f, Fov = 45, CullMask = LayerTerrain, Current = true, Environment = reflEnv };
        reflView.AddChild(reflCam);
    }

    void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(400, 0) };
        panel.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        layer.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        box.AddChild(App.ModeSwitch(1));
        files = new ItemList { CustomMinimumSize = new Vector2(0, 170) };
        files.ItemSelected += i => LoadMap(files.GetItemText((int)i));
        box.AddChild(files);

        var shows = new HFlowContainer();
        box.AddChild(shows);
        CheckBox Toggle(string text, bool on, Action<bool> act)
        {
            var c = new CheckBox { Text = text, ButtonPressed = on };
            c.Toggled += v => act(v);
            shows.AddChild(c);
            return c;
        }
        showObjects = Toggle("Objects", true, v => { if (objects is not null) objects.Visible = v; });
        showAnimals = Toggle("Animals", true, v => { if (animals is not null) animals.Visible = v; });
        showWater = Toggle("Water", true, v => { if (water is not null) water.Visible = v; });
        showFog = Toggle("Fog", !App.Args.ContainsKey("nofog"), v => env.FogEnabled = v);   // the map's fog range (.bin)
        Toggle("Depth of field", !App.Args.ContainsKey("nodof"), v => camera.Attributes = v ? dof : null);
        ssr = Toggle("Screen-space reflections", !App.Args.ContainsKey("nossr"), v => SetReflection());
        Toggle("Original sky", App.Args.ContainsKey("originalsky"), v => skyMat.SetShaderParameter("original_sky", v));
        reflectObjects = Toggle("Reflect objects", App.Args.ContainsKey("reflectobjects"), v => reflCam.CullMask = LayerTerrain | (v ? LayerObjects : 0));
        reflCam.CullMask = LayerTerrain | (reflectObjects.ButtonPressed ? LayerObjects : 0);
        onTop = Toggle("Overlays on top", false, Overlays.SetOnTop);

        var wr = new HBoxContainer();
        wr.AddChild(new Label { Text = "Water reflection" });
        waterReflection = new OptionButton();
        waterReflection.AddItem("Off (original, no mirror)");
        waterReflection.AddItem("Screen-space");
        waterReflection.AddItem("Planar (2nd camera)");
        waterReflection.Selected = App.Args.TryGetValue("water", out var wm) && int.TryParse(wm, out int wmi) ? wmi
            : App.Args.ContainsKey("noreflection") ? 0 : 2;
        waterReflection.ItemSelected += _ => SetReflection();
        wr.AddChild(waterReflection);
        box.AddChild(wr);
        var ws = new HBoxContainer();
        ws.AddChild(new Label { Text = "Reflection strength" });
        var strength = new HSlider { MinValue = 0, MaxValue = 2, Step = 0.05, Value = 1, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        strength.ValueChanged += v =>
        {
            reflectionStrength = (float)v;
            (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_strength", reflectionStrength);
        };
        ws.AddChild(strength);
        box.AddChild(ws);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        box.AddChild(scroll);
        var inner = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(inner);
        layerBox = new VBoxContainer();
        inner.AddChild(layerBox);

        // Right: legend of the shown layers and what the map stores at the cell under the mouse
        var right = new PanelContainer { CustomMinimumSize = new Vector2(420, 0) };
        right.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        right.OffsetLeft = -420;
        layer.AddChild(right);
        var rbox = new VBoxContainer();
        right.AddChild(rbox);
        rbox.AddChild(new Label { Text = "Cell under the mouse", Modulate = new Color(1, 0.85f, 0.5f) });
        info = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(0, 300), ScrollFollowing = false };
        rbox.AddChild(info);
        rbox.AddChild(new Label { Text = "Legend", Modulate = new Color(1, 0.85f, 0.5f) });
        legend = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rbox.AddChild(legend);
        report = new RichTextLabel { BbcodeEnabled = true, FitContent = true };
        box.AddChild(report);
        box.AddChild(new Label { Text = "Left drag: move · right drag: turn · wheel: zoom · WASD, Q/E", Modulate = new Color(1, 1, 1, 0.6f) });
    }

    // ── Loading ─────────────────────────────────────────────────────────────────────────────────────────────
    void LoadMap(string rel)
    {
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

        geo = new MapGeometry(map, settings!.MapScaling);
        world = new Node3D { Name = "World" };
        AddChild(world);
        var mapEnv = EnvData.LoadBin(Path.Combine(Path.GetDirectoryName(install.Full(rel))!, map.Info.Name + ".bin")) ?? settings.DefaultEnvironment;
        ApplyEnvironment(mapEnv);
        var preset = settings.WaterPresets.Count == 0 ? new WaterPreset()
            : settings.WaterPresets[map.Info.WaterPreset >= 0 && map.Info.WaterPreset < settings.WaterPresets.Count ? map.Info.WaterPreset : 0];

        var terrain = new TerrainBuilder(geo, settings, props!, install);
        world.AddChild(terrain.Build(preset));
        long tTerrain = sw.ElapsedMilliseconds;
        var scene = new MapScene(geo, settings, props!, install);
        water = scene.BuildWater(preset, mapEnv, terrain.Texture);
        water.Visible = showWater.ButtonPressed;
        (water.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("mirror_tex", reflView.GetTexture());
        // One reflection probe over the whole map, captured once: what screen-space reflections fall back to where
        // their ray leaves the screen (the remake's own; the original has a fixed cube map)
        float ex = map.Width * 4 * geo.StepX, ez = map.Height * 4 * geo.StepZ;
        probe = new ReflectionProbe
        {
            Size = new Vector3(ex + 40, 120, ez + 40), Position = new Vector3(0, 30, 0), UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            CullMask = LayerTerrain | LayerObjects, MaxDistance = 2000, AmbientMode = ReflectionProbe.AmbientModeEnum.Disabled,
        };
        world.AddChild(probe);
        var border = scene.BuildBorder(water);
        world.AddChild(border);
        SetLayers(border, LayerTerrain);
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

        sbReport.Append($"[b]{map.Info.Name}[/b] ({rel}) {map.Width} x {map.Height} cells, {map.Info.StartPositions.Count} start positions, water preset {preset.Name}\n");
        sbReport.Append($"{map.Deposits.Count} deposits, {map.Animals.Count} animals, {map.Doodads.Sum(l => l.Count)} doodads, {map.Harbors.Count} harbors, "
            + $"{map.Routes.Count} routes, {map.Spawns.Count} spawns; {scene.InstanceCount} objects drawn\n");
        if (scene.Missing.Count > 0)
            sbReport.Append("No landscape element for: " + string.Join(", ", scene.Missing.OrderByDescending(k => k.Value).Select(k => $"{k.Key} ×{k.Value}")) + "\n");
        foreach (var l in terrain.Log.Concat(scene.Log).Distinct().Take(12)) sbReport.Append(l + "\n");
        sbReport.Append($"read {tParse} ms, terrain {tTerrain - tParse} ms, objects {tObjects - tTerrain} ms, animals {tAnimals - tObjects} ms, overlays {sw.ElapsedMilliseconds - tAnimals} ms");
        loadReport = sbReport.ToString();
        report.Text = loadReport;
        info.Text = "";

        // Camera: the whole map from the south, or as given
        target = Vector3.Zero; yaw = 0; pitch = Mathf.DegToRad(55);
        distance = map.Width * 4 * geo.StepX * 1.1f;
        if (App.Args.TryGetValue("cam", out var cam))
        {
            var v = cam.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            target = new Vector3(v[0], 0, v[1]); distance = v[2]; yaw = Mathf.DegToRad(v[3]); pitch = Mathf.DegToRad(v[4]);
        }
        if (App.Args.TryGetValue("focus", out var focus) && scene.FirstInstance(focus) is { } at) target = at;
        target.Y = Math.Max(geo.HeightAt(target.X, target.Z), geo.WaterY);
        UpdateCamera();
        ShotIfAsked();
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

    /// The environment at the camera's ground focus, with the map's local environment spheres
    /// (MapEnvData::Update S 006ae700 [inferred]: weight 1 inside the inner radius, falling linearly to 0 at the outer
    /// one, by 2D distance; the weights divided by the number of spheres that have any; the map default fills the
    /// rest up to 1). The sphere centres are taken as world x, z of the original [inferred], then the light, ambient,
    /// shadow and fog of the result are applied (MapEnvData::ApplyToDevice S 006ae3a0).
    void UpdateLight()
    {
        if (mapEnv is not { } e) return;
        float fx = target.X, fz = -target.Z;
        var weights = e.Spheres.Select(sp =>
        {
            float dist = MathF.Sqrt((fx - sp.CentreX) * (fx - sp.CentreX) + (fz - sp.CentreZ) * (fz - sp.CentreZ));
            return dist <= sp.Inner ? 1f : dist >= sp.Outer ? 0f : 1 - (dist - sp.Inner) / Math.Max(sp.Outer - sp.Inner, 1e-6f);
        }).ToList();
        int n = weights.Count(w => w > 0);
        float sum = 0;
        float[] bg = new float[3], amb = new float[3], light = new float[3], fog = new float[2];
        float shadow = 0;
        void Add(EnvData v, float w)
        {
            for (int k = 0; k < 3; k++) { bg[k] += w * v.Background[k]; amb[k] += w * v.Ambient[k]; light[k] += w * v.LightColor[k]; }
            fog[0] += w * v.Fog[0]; fog[1] += w * v.Fog[1]; shadow += w * v.ShadowIntensity;
        }
        for (int k = 0; k < weights.Count; k++)
            if (weights[k] > 0) { float w = weights[k] / n; Add(e.Spheres[k].Env, w); sum += w; }
        if (sum < 1) Add(e, 1 - sum);
        Vector3 V(float[] c) => new(c[0], c[1], c[2]);
        var dD3D = MapScene.LightDirectionD3D(e);
        OriginalLight.Set(V(light), V(amb), OriginalLight.ShadowFactor(e.Elevation, shadow), dD3D);
        var bgc = new Color(bg[0], bg[1], bg[2]);
        RenderingServer.GlobalShaderParameterSet("sadk_sky_background", new Vector3(bg[0], bg[1], bg[2]));
        env.FogLightColor = bgc;
        env.FogDepthBegin = fog[0];
        env.FogDepthEnd = fog[1];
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

    /// Water: 0 off, 1 screen-space, 2 planar (the second camera, only rendered in this mode). Opaque surfaces:
    /// Godot's screen-space reflections (Forward+) on the swamp water and ice of the terrain, the original's cube map
    /// and mirror when off.
    void SetReflection()
    {
        int mode = waterReflection.Selected;
        bool planar = mode == 2;
        reflView.RenderTargetUpdateMode = planar ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_mode", mode);
        (water?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("reflection_strength", reflectionStrength);
        env.SsrEnabled = ssr.ButtonPressed;
        RenderingServer.GlobalShaderParameterSet("sadk_ssr", ssr.ButtonPressed);
        // the ice patterns of the terrain mirror the same picture when SSR is off (terrain_shader.fx type 6)
        RenderingServer.GlobalShaderParameterSet("sadk_mirror_tex", reflView.GetTexture());
        RenderingServer.GlobalShaderParameterSet("sadk_use_mirror", planar);
    }

    /// The reflection camera: the main camera mirrored about the water plane (S 006d7cc0 reflects the view by
    /// diag(1, -1, 1)); kept upright here, which renders the same picture flipped, and the water looks it up by
    /// projecting each water point through this camera, so the flip does not matter.
    void UpdateReflection()
    {
        if (geo is null || waterReflection.Selected != 2) return;
        var size = (Vector2I)(GetViewport().GetVisibleRect().Size / 2);
        if (reflView.Size != size && size.X > 0 && size.Y > 0) reflView.Size = size;
        float h = geo.WaterY;
        var t = camera.GlobalTransform;
        var pos = new Vector3(t.Origin.X, 2 * h - t.Origin.Y, t.Origin.Z);
        var fwd = -t.Basis.Z; fwd.Y = -fwd.Y;
        reflCam.Fov = camera.Fov; reflCam.Near = camera.Near; reflCam.Far = camera.Far;
        reflCam.LookAtFromPosition(pos, pos + fwd, MathF.Abs(fwd.Y) > 0.999f ? Vector3.Forward : Vector3.Up);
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
        skyMat.SetShaderParameter("apex", camera.GlobalPosition + new Vector3(0, 15, 0));
        UpdateLight();
        UpdateReflection();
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
        else if (e is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) { distance = MathF.Max(distance * 0.88f, 5); UpdateCamera(); }
            if (mb.ButtonIndex == MouseButton.WheelDown) { distance = MathF.Min(distance * 1.12f, 3000); UpdateCamera(); }
        }
    }

    void Hover(Vector2 screen)
    {
        if (geo is null || index is null) return;
        var o = camera.ProjectRayOrigin(screen); var d = camera.ProjectRayNormal(screen);
        float Surface(Vector3 p) => MathF.Max(geo.HeightAt(p.X, p.Z), geo.WaterY);
        float t = 0, step = 0.5f, limit = camera.Far;
        while (t < limit && o.Y + d.Y * t > Surface(o + d * t)) t += step * MathF.Max(1, t / 100);
        if (t >= limit) return;
        var hit = o + d * t;
        var cell = geo.CellAt(hit.X, hit.Z);
        if (cell == hovered) return;
        hovered = cell;
        info.Text = cell is { } c ? index.Describe(c, geo) : "";
    }

    // ── Unattended screenshots ──────────────────────────────────────────────────────────────────────────────
    void ShotIfAsked() { if (App.Args.ContainsKey("shot")) TakeShot(); }

    async void TakeShot()
    {
        if (App.Args.TryGetValue("hover", out var hv))
        {
            var p = hv.Split(',').Select(float.Parse).ToArray();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Hover(new Vector2(p[0], p[1]));
        }
        int wait = App.Args.TryGetValue("wait", out var w) && int.TryParse(w, out int n) ? n : 8;
        for (int i = 0; i < wait; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(App.Args["shot"]);
        GD.Print(report.GetParsedText() + "\n" + info.GetParsedText());
        GetTree().Quit();
    }
}
