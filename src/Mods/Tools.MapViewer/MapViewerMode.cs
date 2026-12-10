using Core.Game.Rendering;
using Core.Game.Rendering.FreeGame;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Tools.MapViewer;

/// <summary>
/// <c>tools.mapviewer.open {map?, overlay?, ontop?, back?, x?, z?, yaw?, pitch?, distance?}</c>: the map viewer. It lists
/// every map package of the installation and draws the chosen one with core.game's renderer and a free camera, outside a
/// match (nothing moves, as <c>core.game.mapview</c>), with the overlays of what the map stores, their legend and an
/// inspector of the cell under the mouse. <c>map</c> is a package's logical path or name (no map: only the list);
/// <c>overlay</c> names the layers shown at the start, comma-separated (<c>resources,starts</c>; <c>all</c> for every
/// layer); <c>ontop</c> draws them through the hills; <c>back</c> is the intent the back button emits (the main menu
/// when absent); the camera parameters are <c>core.game.mapview</c>'s (Godot axes, degrees). For an unattended picture:
/// <code><![CDATA[
/// --emit=tools.mapviewer.open?map=MP_2P_steinfjord&overlay=resources,starts&distance=250 --shot-after=8 --shot=out.png
/// ]]></code>
/// </summary>
[Mode("tools.mapviewer.open")]
public sealed class MapViewerMode : Mode<MapViewerParams>
{
    readonly ModContext ctx;
    MapViewerView? view;

    public MapViewerMode(ModContext ctx) => this.ctx = ctx;

    protected override object? Enter(MapViewerParams p)
    {
        view = new MapViewerView(ctx, new RenderContext(ctx), Intents, p);
        return view;
    }

    public override void Exit() => view?.Close();
}

/// <summary>
/// The parameters of <c>tools.mapviewer.open</c> (see <see cref="MapViewerMode"/>).
/// </summary>
public sealed record MapViewerParams(string? Map = null, string? Overlay = null, bool OnTop = false, string? Back = null,
    float? X = null, float? Z = null, float? Yaw = null, float? Pitch = null, float? Distance = null);

/// <summary>
/// The map viewer's node: core.game's map renderer, the engine's orbit camera, the overlay layers and the interface (the
/// map list and the layer switches on the left, the cell under the mouse and the legend on the right).
/// </summary>
public sealed partial class MapViewerView : Node3D
{
    readonly MapRenderer renderer = null!;
    readonly OrbitCamera camera = null!;
    readonly IntentEmitter intents = null!;
    readonly MapViewerParams p = null!;
    readonly RichTextLabel info = null!, legend = null!;
    readonly Label status = null!;
    readonly CheckBox onTop = null!;
    readonly Dictionary<string, CheckBox> checks = new();
    readonly Node3D overlayRoot = new() { Name = "Overlays" };
    MapData? map;
    Overlays? overlays;
    CellInspector? inspector;
    MeshInstance3D? marker;
    Cell? hovered;
    Vector2 lastMouse = new(-1, -1);
    Action? fillMaps;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapViewerView() { }

    public MapViewerView(ModContext ctx, RenderContext rc, IntentEmitter intents, MapViewerParams p)
    {
        Name = "MapViewer";
        this.intents = intents;
        this.p = p;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        camera = new OrbitCamera(renderer);
        AddChild(camera);
        AddChild(overlayRoot);

        // interface: a layer of its own, answering while the game is paused; the UI theme reaches it through its root
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always };
        AddChild(hud);
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);

        // left: back and options, the map list, the overlay switches
        var left = new PanelContainer { ThemeTypeVariation = ThemeVariations.Hud, CustomMinimumSize = new Vector2(330, 0) };
        left.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        left.OffsetRight = 330;
        ui.AddChild(left);
        var lbox = new VBoxContainer();
        left.AddChild(lbox);
        var buttons = new HBoxContainer();
        var back = new Button { Text = "!tools.mapviewer.back" };
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        buttons.AddChild(back);
        var options = new Button { Text = "!engine.options" };
        options.Pressed += () => intents.Emit(Intent.Parse("engine.options?tab=graphics"));
        buttons.AddChild(options);
        lbox.AddChild(buttons);
        lbox.AddChild(Heading("!tools.mapviewer.maps"));
        lbox.AddChild(MapList(rc));
        status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        lbox.AddChild(status);
        lbox.AddChild(Heading("!tools.mapviewer.overlays"));
        onTop = new CheckBox { Text = "!tools.mapviewer.ontop", ButtonPressed = p.OnTop };
        onTop.Toggled += v => { if (overlays is not null) overlays.OnTop = v; };
        lbox.AddChild(onTop);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var layerBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(layerBox);
        lbox.AddChild(scroll);
        lbox.AddChild(new Label { Text = "!tools.mapviewer.help", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f) });

        // right: the cell under the mouse and the legend of the shown layers
        var right = new PanelContainer { ThemeTypeVariation = ThemeVariations.Hud, CustomMinimumSize = new Vector2(420, 0) };
        right.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        right.OffsetLeft = -420;
        ui.AddChild(right);
        var rbox = new VBoxContainer();
        right.AddChild(rbox);
        rbox.AddChild(Heading("!tools.mapviewer.cell"));
        info = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(0, 300), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        rbox.AddChild(info);
        rbox.AddChild(Heading("!tools.mapviewer.legend"));
        legend = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        rbox.AddChild(legend);

        if (p.Map is null) { status.Text = Locale.Fetch("!tools.mapviewer.pick"); return; }
        try { map = MapData.Load(rc, p.Map); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            status.Text = $"{p.Map}: {e.Message}";
            map = null;
            return;
        }
        renderer.Show(map);
        status.Text = $"{map.Path}: {map.Map.Width} × {map.Map.Height}";
        if (p.X is not null || p.Z is not null) camera.Focus = new Vector3(p.X ?? 0, 0, p.Z ?? 0);
        if (p.Yaw is { } yaw) camera.Yaw = Mathf.DegToRad(yaw);
        if (p.Pitch is { } pitch) camera.Pitch = Mathf.DegToRad(pitch);
        if (p.Distance is { } d) camera.Distance = d;
        camera.Apply();

        var normal = ctx.Assets!.Load<Shader>("shaders/tools.mapviewer/overlay.gdshader", AssetKinds.Shader);
        var through = ctx.Assets!.Load<Shader>("shaders/tools.mapviewer/overlay_on_top.gdshader", AssetKinds.Shader);
        overlays = new Overlays(map, overlayRoot, normal, through) { OnTop = p.OnTop };
        inspector = new CellInspector(map, overlays);
        var wanted = (p.Overlay ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool all = wanted.Contains("all");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string? group = null;
        foreach (var l in overlays.Layers)
        {
            if (l.Group != group) { group = l.Group; layerBox.AddChild(Heading($"!tools.mapviewer.group.{group}")); }
            var c = new CheckBox { Text = $"!tools.mapviewer.layer.{l.Key}" };
            var layer = l;
            c.Toggled += v => { overlays.Show(layer, v); UpdateLegend(); };
            layerBox.AddChild(c);
            checks[l.Key] = c;
            if (all || wanted.Contains(l.Key)) c.ButtonPressed = true;      // builds and shows it (Toggled)
        }
        foreach (var k in wanted.Where(k => k != "all" && !checks.ContainsKey(k))) GD.PushWarning($"tools.mapviewer: no overlay '{k}'");
        GD.Print($"tools.mapviewer: {map.Path} shown, overlays: {string.Join(",", checks.Where(c => c.Value.ButtonPressed).Select(c => c.Key))} (built in {sw.ElapsedMilliseconds} ms)");
    }

    static Label Heading(string text) => new() { Text = text, Modulate = new Color(1, 0.85f, 0.5f) };

    // every map package of the installation (and of the mods), by its title where the package gives one
    VBoxContainer MapList(RenderContext rc)
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch)) titles[f.Path] = f.Title;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { GD.PushWarning($"tools.mapviewer: map titles: {e.Message}"); }
        var maps = rc.Vfs.Enumerate(AssetKinds.Map).Select(e => e.Path).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var box = new VBoxContainer();
        var filter = new LineEdit { PlaceholderText = "!tools.mapviewer.filter" };
        var list = new ItemList { CustomMinimumSize = new Vector2(0, 220), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        void Fill()
        {
            list.Clear();
            foreach (var path in maps)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var text = titles.TryGetValue(path, out var t) && t != name ? $"{name} — {t}" : name;
                if (filter.Text.Length > 0 && !text.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)) continue;
                int i = list.AddItem(text);
                list.SetItemMetadata(i, path);
                list.SetItemTooltip(i, path);
                if (map is not null && string.Equals(path, map.Path, StringComparison.OrdinalIgnoreCase)) list.Select(i);
            }
        }
        filter.TextChanged += _ => Fill();
        list.ItemClicked += (i, _, button) => { if (button == (long)MouseButton.Left) Open(list.GetItemMetadata((int)i).AsString()); };
        box.AddChild(filter);
        box.AddChild(list);
        fillMaps = Fill;      // when the view is ready: after the map is loaded, so it is selected
        return box;
    }

    // the viewer again with another map, keeping the shown layers, the mode of drawing them and the way back
    void Open(string path)
    {
        if (map is not null && string.Equals(path, map.Path, StringComparison.OrdinalIgnoreCase)) return;
        var shown = checks.Where(c => c.Value.ButtonPressed).Select(c => c.Key).ToList();
        var overlay = shown.Count > 0 ? shown : (p.Overlay ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var q = $"tools.mapviewer.open?map={Uri.EscapeDataString(path)}";
        if (overlay.Count > 0) q += $"&overlay={Uri.EscapeDataString(string.Join(",", overlay))}";
        if (onTop.ButtonPressed) q += "&ontop=true";
        if (p.Back is not null) q += $"&back={Uri.EscapeDataString(p.Back)}";
        intents.Emit(Intent.Parse(q));
    }

    void UpdateLegend()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var l in overlays!.Layers.Where(l => l.Node?.Visible == true))
        {
            sb.Append($"[b]{Locale.Fetch($"!tools.mapviewer.layer.{l.Key}")}[/b]\n");
            foreach (var (c, t) in l.Legend) sb.Append($"[color=#{c.ToHtml(false)}]■[/color] {t}\n");
        }
        legend.Text = sb.ToString();
    }

    public override void _Ready() => fillMaps?.Invoke();

    public override void _Process(double delta)
    {
        if (map is null || inspector is null || overlays is null) return;
        var vp = GetViewport();
        var mouse = vp.GetMousePosition();
        if (mouse == lastMouse) return;
        lastMouse = mouse;
        Cell? cell = vp.GuiGetHoveredControl() is null && renderer.Pick(mouse) is { } at ? renderer.CellAt(at.X, at.Z) : null;
        if (cell == hovered) return;
        hovered = cell;
        info.Text = cell is { } c ? inspector.Describe(c) : "";
        marker?.QueueFree();
        marker = null;
        if (cell is { } h)
        {
            marker = overlays.HexMesh(new[] { (h, new Color(1, 1, 1, 0.9f)) });
            overlayRoot.AddChild(marker);
        }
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
