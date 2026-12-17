using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.mapview {map?, back?, x?, z?, yaw?, pitch?, distance?, orbit?, tour?, stats?, missed?, levels?, wire?, switchTo?, switchAt?, lodX?, lodZ?}</c>: a map drawn by core.game's
/// renderer with a free camera, outside a match (nothing moves; renderer.md §23 step 2). <c>map</c> is a package's
/// logical path or name (the first map package when absent); <c>back</c> is the intent the back button emits (the main
/// menu when absent); the camera starts at <c>x</c>, <c>z</c> (Godot axes, the map's centre by default), turned by
/// <c>yaw</c> and tilted by <c>pitch</c> degrees, <c>distance</c> units away. <c>orbit</c> turns it by that many degrees
/// per second of real time, for measuring a moving view unattended; <c>tour</c> moves the camera's focus that many units per
/// second of real time around a circle over the map (centred on the map, its radius 0.35 of the map's shorter side), so that
/// the view passes over most of the map and comes back (for measuring what a travelling camera costs); <c>stats</c> prints the frame's cost every two
/// seconds (renderer.md §20), <c>missed</c> adds the objects the batches missed (a costly check, <see cref="MapViewStats.CheckMissed"/>); <c>levels</c> colours the terrain's levels of detail (finest red, then orange, yellow,
/// green, blue; renderer.md §10.3); <c>wire</c> draws every triangle's edges (Godot's wireframe view); <c>switchTo</c>
/// changes the terrain detail to that setting <c>switchAt</c> seconds of real time after the start, as the options
/// screen would (for checking the switch unattended); <c>lodX</c> and <c>lodZ</c> choose the terrain's levels from that point
/// instead of the camera's (one spot from one camera at different levels). For an unattended picture or measurement:
/// <code><![CDATA[
/// --emit=core.game.mapview?map=MP_2P_steinfjord&distance=150 --shot-after=5 --shot=out.png
/// --quit --emit=core.game.mapview?map=MP_2P_steinfjord&distance=150&orbit=30&stats=true --shot-after=20 --shot=out.png
/// ]]></code>
/// </summary>
[Mode("core.game.mapview")]
public sealed class MapViewMode : Mode<MapViewParams>, IMapMode
{
    readonly ModContext ctx;
    MapView? view;

    public MapViewMode(ModContext ctx) => this.ctx = ctx;

    /// <summary>
    /// The shown map.
    /// </summary>
    public MapUse? MapOf(Intent args) =>
        (args.String("map") ?? ctx.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path) is { } map ? new MapUse(map, RunsScript: false) : null;

    protected override object? Enter(MapViewParams p)
    {
        var rc = new RenderContext(ctx);
        var map = p.Map ?? rc.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        view = new MapView(rc, Intents, map, p);
        return view;
    }

    public override void Exit() => view?.Close();
}

public sealed record MapViewParams(string? Map = null, string? Back = null, float? X = null, float? Z = null,
    float? Yaw = null, float? Pitch = null, float? Distance = null, float? Orbit = null, float? Tour = null, bool Stats = false, bool Missed = false, bool Levels = false,
    bool Wire = false, string? SwitchTo = null, float? SwitchAt = null, float? LodX = null, float? LodZ = null);

/// <summary>
/// The map view's node: the renderer, the engine's orbit camera, and a small HUD (back, the options screen, the engine's
/// render switches, the load report). It draws with the run's render settings (<c>RenderContext.Settings</c>), so the
/// switches and the options screen change the same values, and the game keeps them in <c>settings.xml</c>.
/// </summary>
public sealed partial class MapView : Node3D
{
    readonly MapRenderer renderer = null!;
    readonly OrbitCamera camera = null!;
    readonly Label report = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 0) };
    readonly float orbit;
    // the tour: units per second along its circle, the circle's centre and radius, the angle so far
    readonly float tour;
    Vector3 tourCentre;
    float tourRadius, tourAngle;
    readonly MapViewStats? stats;
    readonly bool wire;
    readonly TerrainDetail? switchTo;
    readonly double switchAt;
    double elapsed;
    MapData? map;
    long shownMs;
    double sinceReport;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapView() { }

    public MapView(RenderContext rc, IntentEmitter intents, string? mapPath, MapViewParams p)
    {
        Name = "MapView";
        orbit = Mathf.DegToRad(p.Orbit ?? 0);
        tour = p.Tour ?? 0;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        camera = new OrbitCamera(renderer);
        AddChild(camera);
        // interface: it answers while the game is paused (the world it sits in pauses)
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always };
        AddChild(hud);
        // a layer of its own: the UI theme reaches it through a root of its own (UiTheme.Root)
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);
        var panel = new PanelContainer { Position = new Vector2(8, 8), ThemeTypeVariation = ThemeVariations.Hud };
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        // texts are keys of core.game's tables (assets/game/language/<lang>/core.game.txt); controls translate them
        var buttons = new HBoxContainer();
        var back = new Button { Text = "!core.game.mapview.back" };
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        buttons.AddChild(back);
        // the options (engine.options, routed to the options panel when core.game is loaded), over the map
        var options = new Button { Text = "!engine.options" };
        options.Pressed += () => intents.Emit(Intent.Parse("engine.options?tab=graphics"));
        buttons.AddChild(options);
        box.AddChild(buttons);
        box.AddChild(new RenderSettingsPanel(rc.Settings));
        box.AddChild(report);

        if (mapPath is null) { report.Text = "!core.game.mapview.nomap"; return; }
        report.AutoTranslateMode = AutoTranslateModeEnum.Disabled;      // the report is data, not text keys
        try { map = MapData.Load(rc, mapPath); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            report.Text = $"{mapPath}: {e.Message}";
            return;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Terrain.TerrainLayer.DebugLevels = p.Levels;
        Terrain.TerrainLayer.DebugSelectionPoint = p.LodX is { } lx && p.LodZ is { } lz ? new System.Numerics.Vector2(lx, lz) : null;
        // the wireframes are made with the meshes: asked for before the map is shown
        wire = p.Wire;
        if (p.SwitchTo is { } to && Enum.TryParse<TerrainDetail>(to, true, out var detail)) { switchTo = detail; switchAt = p.SwitchAt ?? 5; }
        if (wire) RenderingServer.SetDebugGenerateWireframes(true);
        renderer.Show(map);
        if (p.X is { } x || p.Z is not null) camera.Focus = new Vector3(p.X ?? 0, 0, p.Z ?? 0);
        if (p.Yaw is { } yaw) camera.Yaw = Mathf.DegToRad(yaw);
        if (p.Pitch is { } pitch) camera.Pitch = Mathf.DegToRad(pitch);
        if (p.Distance is { } d) camera.Distance = d;
        if (tour != 0)
        {
            var (x0, x1, z0, z1) = map.Geometry.Extent;
            tourCentre = new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2);
            tourRadius = 0.35f * Math.Min(x1 - x0, z1 - z0);
            camera.Focus = tourCentre + new Vector3(tourRadius, 0, 0);
        }
        camera.Apply();
        shownMs = sw.ElapsedMilliseconds;
        GD.Print(string.Join("\n", ShowReport()));
        if (p.Stats) stats = new MapViewStats(renderer, checkMissed: p.Missed);
    }

    // the report as the renderer gives it now (visibility and the reflection mode change while the map is shown)
    List<string> ShowReport()
    {
        var lines = renderer.Report();
        lines.Add($"shown in {shownMs} ms");
        report.Text = string.Join("\n", lines.Take(18));
        return lines;
    }

    public override void _Ready()
    {
        if (stats is not null) AddChild(stats);
        if (wire) GetViewport().DebugDraw = Viewport.DebugDrawEnum.Wireframe;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (map is null) return;
        double real = PresentationClock.Current.RealDelta;
        elapsed += real;
        if (switchTo is { } to && elapsed >= switchAt && renderer.Settings.TerrainDetail != to)
        {
            GD.Print($"map view: terrain detail {renderer.Settings.TerrainDetail} -> {to}");
            renderer.Settings.TerrainDetail = to;
            renderer.Settings.NotifyChanged();
        }
        if (orbit != 0)
        {
            camera.Yaw += orbit * (float)real;
            camera.Apply();
        }
        if (tour != 0 && tourRadius > 0)
        {
            tourAngle += tour * (float)real / tourRadius;
            camera.Focus = tourCentre + new Vector3(tourRadius * MathF.Cos(tourAngle), 0, tourRadius * MathF.Sin(tourAngle));
            camera.Apply();
        }
        sinceReport += real;
        if (sinceReport < 1) return;
        sinceReport = 0;
        ShowReport();
    }

    /// <summary>
    /// Takes the map away and closes it (the mode was left).
    /// </summary>
    public void Close()
    {
        Terrain.TerrainLayer.DebugSelectionPoint = null;
        renderer.Clear();
        map?.Dispose();
        map = null;
    }
}
