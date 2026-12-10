using System.Text;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// View, Map data (docs/remake/map-editor.md §3, View): a window beside the map with a check box for every overlay of the map's
/// data (<see cref="MapDataLayers"/>) by group,
/// the legend of those shown, and everything the map stores about the cell under the cursor (the viewer's inspector: the cell's
/// grids and every listed thing on it).
/// </summary>
internal sealed partial class MapDataWindow : Window
{
    readonly EditorView view = null!;
    readonly EditorContext c = null!;
    readonly RichTextLabel legend = null!, cell = null!;
    readonly Dictionary<string, CheckBox> checks = new();
    readonly Dictionary<MapPos, List<string>> entries = new();
    int indexed = -1;
    MapPos? shownCell;
    int legendState;

    public MapDataWindow() { }

    public MapDataWindow(EditorView view, EditorContext c)
    {
        this.view = view;
        this.c = c;
        Title = Locale.Fetch("!core.mapeditor.data.title");
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        Transient = true;
        Exclusive = false;
        Unresizable = false;
        CloseRequested += QueueFree;
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(panel);
        var split = new HBoxContainer();
        panel.AddChild(split);

        var left = new ScrollContainer { CustomMinimumSize = new Vector2(260, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var layers = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        left.AddChild(layers);
        split.AddChild(left);
        string? group = null;
        foreach (var (key, g, _) in MapDataLayers.All)
        {
            if (g != group)
            {
                group = g;
                layers.AddChild(new Label { Text = Locale.Fetch($"!core.mapeditor.data.group.{g}"), Modulate = new Color(1, 0.85f, 0.5f) });
            }
            var id = MapDataLayers.Prefix + key;
            var box = new CheckBox { Text = Locale.Fetch($"!core.mapeditor.data.layer.{key}"), ButtonPressed = view.OverlaysShown.Contains(id),
                AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            box.Toggled += on => view.ShowOverlay(id, on);
            layers.AddChild(box);
            checks[id] = box;
        }

        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(right);
        right.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.data.cell"), Modulate = new Color(1, 0.85f, 0.5f) });
        cell = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(380, 220), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        right.AddChild(cell);
        right.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.data.legend"), Modulate = new Color(1, 0.85f, 0.5f) });
        legend = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        right.AddChild(legend);
    }

    public override void _Process(double delta)
    {
        if (!GodotObject.IsInstanceValid(view)) return;
        // the legend follows the layers shown and each one's drawing
        int state = 17;
        foreach (var (id, box) in checks)
        {
            var o = view.OverlayOf(id) as SnapshotOverlay;
            box.SetPressedNoSignal(o is not null);
            state = state * 31 + (o is null ? 0 : o.Draws + 1);
        }
        if (state != legendState) ShowLegend(state);
        var at = c.Hover?.Cell;
        if (at != shownCell || indexed != c.SnapshotVersion)
        {
            shownCell = at;
            cell.Text = at is { } p && c.Map.InMap(p) ? Describe(p) : "";
        }
    }

    void ShowLegend(int state)
    {
        legendState = state;
        var sb = new StringBuilder();
        foreach (var (key, _, _) in MapDataLayers.All)
        {
            if (view.OverlayOf(MapDataLayers.Prefix + key) is not SnapshotOverlay o) continue;
            sb.Append($"[b]{Locale.Fetch($"!core.mapeditor.data.layer.{key}")}[/b]\n");
            foreach (var (colour, text) in o.Legend) sb.Append($"[color=#{colour.ToHtml(false)}]■[/color] {text}\n");
        }
        legend.Text = sb.ToString();
    }

    // ── the cell under the cursor ───────────────────────────────────────────────────────────

    // every listed thing of the map by its cell, made again after each edit
    void Index(S2mMap m)
    {
        entries.Clear();
        indexed = c.SnapshotVersion;
        var r = c.Registry;
        void Add(Cell at, string s) => AddAt(MapDataLayers.Pos(at), s);
        void AddAt(MapPos at, string s)
        {
            if (!entries.TryGetValue(at, out var l)) entries[at] = l = new();
            l.Add(s);
        }
        foreach (var d in m.Deposits)
            Add(d.Cell, MapDataLayers.T("!core.mapeditor.data.cell.deposit", MapDataLayers.Name(r, BaseKinds.Deposit, d.PropertyId),
                MapDataLayers.Def<DepositDef>(r, BaseKinds.Deposit, d.PropertyId)?.GfxName, d.Growth.ToString("0.##"), d.FinePos));
        string[] lists = [Locale.Fetch("!core.mapeditor.data.cell.static"), Locale.Fetch("!core.mapeditor.data.cell.temporary"), Locale.Fetch("!core.mapeditor.data.cell.blocking")];
        for (int l = 0; l < 3; l++)
            foreach (var d in m.Doodads[l])
                AddAt(MapDataLayers.DoodadCell(m, d), MapDataLayers.T("!core.mapeditor.data.cell.doodad", MapDataLayers.Name(r, BaseKinds.Doodad, d.PropertyId), lists[l],
                    d.Lifetime is { } t ? MapDataLayers.T("!core.mapeditor.data.cell.lifetime", t) : ""));
        foreach (var a in m.Animals)
        {
            var range = MapDataLayers.Def<AnimalDef>(r, BaseKinds.Animal, a.PropertyId)?.Range;
            Add(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home, MapDataLayers.T("!core.mapeditor.data.cell.animal", MapDataLayers.Name(r, BaseKinds.Animal, a.PropertyId),
                a.Home, range, a.State, a.Counter));
        }
        foreach (var s in m.Spawns)
            Add(s.Cell, MapDataLayers.T("!core.mapeditor.data.cell.spawn", MapDataLayers.Name(r, BaseKinds.SpawnPointType, s.PropertyId),
                MapDataLayers.Def<SpawnPointTypeDef>(r, BaseKinds.SpawnPointType, s.PropertyId)?.Type));
        foreach (var h in m.Harbors)
        {
            Add(h.Cell, MapDataLayers.T("!core.mapeditor.data.cell.harbour", MapDataLayers.Name(r, BaseKinds.Harbour, unchecked((int)h.PropertyId)), h.Id, h.Exits.Count));
            foreach (var e in h.Exits)
            {
                Add(e.Cell, MapDataLayers.T("!core.mapeditor.data.cell.exit", h.Id) + (e.Route is { } route
                    ? MapDataLayers.T("!core.mapeditor.data.cell.exitroute", route) : Locale.Fetch("!core.mapeditor.data.cell.exitnoroute")));
                foreach (var d in e.Docks) Add(d.Cell, MapDataLayers.T("!core.mapeditor.data.cell.dock", h.Id));
            }
        }
        foreach (var route in m.Routes)
            for (int i = 0; i < route.Path.Count; i++) Add(route.Path[i], MapDataLayers.T("!core.mapeditor.data.cell.route", route.Id, i + 1, route.Path.Count));
        for (int i = 0; i < m.Info.StartPositions.Count; i++) Add(m.Info.StartPositions[i], MapDataLayers.T("!core.mapeditor.data.cell.start", i + 1));
        foreach (var chest in m.Info.ChestPositions) Add(chest, Locale.Fetch("!core.mapeditor.data.cell.chest"));
        foreach (var a in m.Ambients) Add(a.Cell, MapDataLayers.T("!core.mapeditor.data.cell.ambient", MapDataLayers.Name(r, BaseKinds.Sound, a.Type)));
    }

    // the cell's grids from the world, the things on it from the map as it would be saved
    string Describe(MapPos p)
    {
        if (indexed != c.SnapshotVersion) Index(c.Snapshot);
        var map = c.Map;
        var r = c.Registry;
        var sb = new StringBuilder();
        var v = p.SampleVertex;
        int h = map.HeightAt(v);
        sb.Append(MapDataLayers.T("!core.mapeditor.data.cell.head", $"({p.X}, {p.Y})", v.X, v.Y, h))
            .Append(h < map.WaterLevel ? Locale.Fetch("!core.mapeditor.data.cell.underwater") : "").Append('\n');
        int pattern = map.PatternAt(p);
        sb.Append(MapDataLayers.T("!core.mapeditor.data.cell.pattern", MapDataLayers.Name(r, BaseKinds.Pattern, pattern),
            MapDataLayers.Def<PatternDef>(r, BaseKinds.Pattern, pattern)?.GfxName)).Append('\n');
        uint bits = map.GridStateAt(p);
        var set = MapDataLayers.GridBits.Where(b => (bits & b.Bit) != 0).Select(b => Locale.Fetch($"!core.mapeditor.data.layer.{b.Key}")).ToList();
        sb.Append(MapDataLayers.T("!core.mapeditor.data.cell.grid", bits.ToString("x"), set.Count > 0 ? string.Join(", ", set) : "-")).Append('\n');
        int cont = map.ContinentAt(p);
        var ci = map.Continents.FirstOrDefault(x => x.Id == cont);
        sb.Append(cont < 0 ? Locale.Fetch("!core.mapeditor.data.cell.nocontinent")
            : MapDataLayers.T("!core.mapeditor.data.cell.continent", cont, Locale.Fetch(ci?.IsWater == true ? "!core.mapeditor.data.cell.water" : "!core.mapeditor.data.cell.land"),
                ci?.CellCount)).Append('\n');
        var res = map.ResourceAt(p);
        if (res.Type != -1) sb.Append(MapDataLayers.T("!core.mapeditor.data.cell.resource", MapDataLayers.GoodName(r, res.Type), res.Amount)).Append('\n');
        if (entries.TryGetValue(p, out var list))
            foreach (var s in list.Take(14)) sb.Append(s).Append('\n');
        return sb.ToString();
    }
}
