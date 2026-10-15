using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.mapview {map?, back?, x?, z?, yaw?, pitch?, distance?}</c>: a map drawn by core.game's renderer with a
/// free camera, outside a match (nothing moves; renderer.md §23 step 2). <c>map</c> is a package's logical path or name
/// (the first map package when absent); <c>back</c> is the intent the back button emits (the main menu when absent);
/// the camera starts at <c>x</c>, <c>z</c> (Godot axes, the map's centre by default), turned by <c>yaw</c> and tilted by
/// <c>pitch</c> degrees, <c>distance</c> units away. For an unattended picture:
/// <code><![CDATA[
/// --emit=core.game.mapview?map=MP_2P_steinfjord&distance=150 --shot-after=5 --shot=out.png
/// ]]></code>
/// </summary>
[Mode("core.game.mapview")]
public sealed class MapViewMode : Mode<MapViewParams>
{
    readonly ModContext ctx;
    MapView? view;

    public MapViewMode(ModContext ctx) => this.ctx = ctx;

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
    float? Yaw = null, float? Pitch = null, float? Distance = null);

/// <summary>
/// The map view's node: the renderer, its camera controller, and a small HUD (back, the load report, the renderer's
/// switches).
/// </summary>
public sealed partial class MapView : Node3D
{
    readonly MapRenderer renderer = null!;
    readonly MapCamera camera = null!;
    readonly RenderSettings settings = new();
    readonly Label report = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 0) };
    MapData? map;

    /// <summary>
    /// For Redot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapView() { }

    public MapView(RenderContext rc, IntentEmitter intents, string? mapPath, MapViewParams p)
    {
        Name = "MapView";
        renderer = new MapRenderer(rc, settings);
        AddChild(renderer);
        camera = new MapCamera(renderer);
        AddChild(camera);
        var hud = new CanvasLayer { Name = "Hud" };
        AddChild(hud);
        var panel = new PanelContainer { Position = new Vector2(8, 8) };
        hud.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        // texts are keys of core.game's tables (assets/game/language/<lang>/core.game.txt); controls translate them
        var back = new Button { Text = "!core.game.mapview.back", SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        box.AddChild(back);
        box.AddChild(Switches());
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
        renderer.Show(map);
        if (p.X is { } x || p.Z is not null) camera.Focus = new Vector3(p.X ?? 0, 0, p.Z ?? 0);
        if (p.Yaw is { } yaw) camera.Yaw = Mathf.DegToRad(yaw);
        if (p.Pitch is { } pitch) camera.Pitch = Mathf.DegToRad(pitch);
        if (p.Distance is { } d) camera.Distance = d;
        camera.Apply();
        var lines = renderer.Report();
        lines.Add($"shown in {sw.ElapsedMilliseconds} ms");
        report.Text = string.Join("\n", lines.Take(16));
        GD.Print(string.Join("\n", lines));
    }

    /// <summary>
    /// The renderer's switches that apply at once.
    /// </summary>
    Control Switches()
    {
        var grid = new GridContainer { Columns = 2 };
        void Choice<T>(string label, T current, Action<T> set) where T : struct, Enum
        {
            grid.AddChild(new Label { Text = label });
            var o = new OptionButton();
            var values = Enum.GetValues<T>();
            foreach (var v in values) o.AddItem($"!core.game.{typeof(T).Name}.{v}");
            o.Selected = Array.IndexOf(values, current);
            o.ItemSelected += i => { set(values[i]); settings.NotifyChanged(); };
            grid.AddChild(o);
        }
        void Toggle(string label, bool current, Action<bool> set)
        {
            grid.AddChild(new Label { Text = label });
            var c = new CheckBox { ButtonPressed = current };
            c.Toggled += v => { set(v); settings.NotifyChanged(); };
            grid.AddChild(c);
        }
        Choice("!core.game.mapview.reflection", settings.WaterReflection, v => settings.WaterReflection = v);
        Choice("!core.game.mapview.fog", settings.Fog, v => settings.Fog = v);
        Choice("!core.game.mapview.sky", settings.Sky, v => settings.Sky = v);
        Toggle("!core.game.mapview.shadows", settings.Shadows, v => settings.Shadows = v);
        Toggle("!core.game.mapview.pixellight", settings.PixelLight, v => settings.PixelLight = v);
        Toggle("!core.game.mapview.foliage", settings.BlendedFoliage, v => settings.BlendedFoliage = v);
        return grid;
    }

    /// <summary>
    /// Takes the map away and closes it (the mode was left).
    /// </summary>
    public void Close()
    {
        renderer.Clear();
        map?.Dispose();
        map = null;
    }
}
