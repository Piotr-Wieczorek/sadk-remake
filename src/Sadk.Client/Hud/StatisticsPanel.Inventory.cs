using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

// Page 1 (hud-panels.md §3.1.5): the goods list and the soldier list (nMenu::StatsGoodList, rows nMenu::StatsGoodInfo) in
// contInventory, and the inventory graph (nMenu::StatsGraphInventory) in contGraphInventory.
public sealed partial class StatisticsPanel
{
    /// <summary>
    /// A good row (<c>nMenu::StatsGoodInfo</c>, a picture button): the good, the button, its icon (the button's picture member
    /// <c>+0x468</c>) and the members <c>countDepots</c>, <c>countOutside</c>.
    /// </summary>
    sealed class GoodRowView
    {
        public required UiButton Button;
        public required TextureRect Icon;
        public Label? Depots, Outside;
        public RegistryEntry? Good;
    }

    sealed class GoodListView
    {
        public required Control Root;
        public required int FillMode;
        public readonly List<GoodRowView> Rows = new();
        public int OffsetX, OffsetY, PerLine, SpreadX, SpreadY;
    }

    readonly GoodColours goodColours = null!;
    readonly Selection.GoodIcons goodIcons = null!;
    readonly Dictionary<string, Texture2D?> iconCache = new(StringComparer.Ordinal);
    readonly List<GoodListView> goodLists = new();
    readonly SortedDictionary<int, (RegistryEntry Good, UiGraph Curve)> inventoryCurves = new();
    Control? inventoryGraph;
    UiElement? curveTemplate;
    List<Label> inventoryTimeLabels = new(), inventoryValueLabels = new();
    int inventoryRange = 60;
    bool inventoryDirty = true;
    (int Count, int Last)[] seenHistories = Array.Empty<(int, int)>();

    /// <summary>
    /// The inventory graph's time range in minutes.
    /// </summary>
    public int InventoryRange => inventoryRange;

    /// <summary>
    /// The goods whose inventory curve exists, in good id order.
    /// </summary>
    public IReadOnlyList<RegistryEntry> InventoryGoods => inventoryCurves.Values.Select(v => v.Good).ToList();

    /// <summary>
    /// The goods list's (0) or the soldier list's (1) shown goods, in row order.
    /// </summary>
    public IReadOnlyList<RegistryEntry> ListGoods(int list) =>
        list >= 0 && list < goodLists.Count ? goodLists[list].Rows.Where(r => r.Button.Visible && r.Good is not null).Select(r => r.Good!).ToList()
            : Array.Empty<RegistryEntry>();

    /// <summary>
    /// <c>OnXmlLoaded</c> S 006225d0: <c>contInventory</c> on page 1 with the lists <c>goods</c> (fill mode 0) and <c>soldiers</c>
    /// (fill mode 1) under it, <c>contGraphInventory</c> with <c>graphInventory</c>; <c>BindWidgets</c> S 00622380 binds the second
    /// <c>timeScaling</c> to the inventory graph.
    /// </summary>
    void BuildInventory(UiElement root, Control page)
    {
        var cont = ui.Build(root.Child("contInventory"), page, page.Size, "picture");
        goodLists.Add(BuildGoodList(root.Child("goods"), cont, 0));
        goodLists.Add(BuildGoodList(root.Child("soldiers"), cont, 1));
        var graphCont = ui.Build(root.Child("contGraphInventory"), page, page.Size, "picture");
        var graphElement = root.Child("graphInventory");
        var graph = inventoryGraph = ui.Build(graphElement, graphCont, graphCont.Size, "picture");
        (inventoryTimeLabels, inventoryValueLabels) = AxisLabels(graphElement, graph);
        // StatsGraphInventory::LoadFromXml S 00642100 loads no curve: the layout's graphInventory/graph is never read; the curves
        // come from templates.xml's graph by name (CreateGraph S 00642970, Configurable::ApplyTemplate)
        curveTemplate = ui.Templates.Template("graph");
        if (graphCont.FindChild("timeScaling", true, false) is UiSlider slider)
            slider.ValueChanged += v => SetInventoryRange(StatisticsCurves.TimeRange(v));
    }

    /// <summary>
    /// <c>StatsGoodList::LoadFromXml</c> S 00644ff0: the list's picture, the ints <c>itemsOffsetX/Y</c>, <c>itemsPerLine</c>,
    /// <c>itemsSpreadX/Y</c>, <c>count</c> rows (<c>SetItemCount</c>), each loaded from the shared <c>goodInfos</c> (and, when
    /// <c>itemsPerLine</c> is below 1, from its own <c>goodInfo&lt;k&gt;</c>), then laid out (<c>LayoutItems</c> S 00644a50). A row
    /// (<c>StatsGoodInfo::LoadFromXml</c> S 0064c5a0) is a picture button with the pictures <c>picDepots</c>, <c>picOutside</c> and
    /// the labels <c>countDepots</c>, <c>countOutside</c>.
    /// </summary>
    GoodListView BuildGoodList(UiElement e, Control parent, int fillMode)
    {
        var root = ui.Build(e, parent, parent.Size, "picture");
        var list = new GoodListView
        {
            Root = root, FillMode = fillMode, OffsetX = e.Int("itemsOffsetX", 0), OffsetY = e.Int("itemsOffsetY", 0),
            PerLine = e.Int("itemsPerLine", 0), SpreadX = e.Int("itemsSpreadX", 0), SpreadY = e.Int("itemsSpreadY", 0),
        };
        int count = e.Int("count", 0);
        var shared = e.Child("goodInfos");
        for (int k = 0; k < count; k++)
        {
            var re = list.PerLine < 1 ? shared.Then(e.Child($"goodInfo{k}")) : shared;
            var b = (UiButton)ui.Build(re, root, root.Size, "picturebutton");
            b.Name = $"goodInfo{k}";
            // the good's icon goes on the button's picture member (IconConfig::ApplyGoodIconToChild468), which
            // PictureButton::Draw S 004b3a60 draws first, under the button's own pictures (the hover and marked frames, white
            // glows tinted with the good's colour)
            var icon = b.Icon ?? new TextureRect
            {
                Name = "Icon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            if (icon.GetParent() is null)
            {
                icon.SetAnchorsPreset(LayoutPreset.FullRect);
                b.AddChild(icon);
            }
            icon.ShowBehindParent = true;
            ui.Build(re.Child("picDepots"), b, b.Size, "picture");
            ui.Build(re.Child("picOutside"), b, b.Size, "picture");
            var depots = ui.Build(re.Child("countDepots"), b, b.Size, "label") as UiNode;
            var outside = ui.Build(re.Child("countOutside"), b, b.Size, "label") as UiNode;
            var row = new GoodRowView { Button = b, Icon = icon, Depots = depots?.Label, Outside = outside?.Label };
            if (row.Depots is not null) row.Depots.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            if (row.Outside is not null) row.Outside.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            b.Pressed += () => GoodRowClicked(row);
            b.Visible = false;
            list.Rows.Add(row);
        }
        LayoutGoodList(list);
        return list;
    }

    /// <summary>
    /// <c>StatsGoodList::LayoutItems</c> S 00644a50 (nothing when <c>itemsPerLine</c> is below 1): row <c>k</c> at
    /// <c>(itemsOffsetX + column · itemsSpreadX, itemsOffsetY + line · itemsSpreadY)</c> pixels; the goods list wraps after
    /// <c>itemsPerLine</c>, the soldier list starts a line per kind with as many rows as the local tribe has levels of it, and
    /// its rows after those are hidden.
    /// </summary>
    void LayoutGoodList(GoodListView list)
    {
        if (list.PerLine < 1) return;
        if (list.FillMode == 1)
        {
            int k = 0;
            var lines = SoldierLines();
            for (int line = 0; line < lines.Count; line++)
                for (int col = 0; col < lines[line].Count && k < list.Rows.Count; col++, k++)
                    list.Rows[k].Button.Position = new Vector2(list.OffsetX + col * list.SpreadX, list.OffsetY + line * list.SpreadY);
            for (; k < list.Rows.Count; k++) list.Rows[k].Button.Visible = false;
            return;
        }
        for (int k = 0; k < list.Rows.Count; k++)
            list.Rows[k].Button.Position = new Vector2(list.OffsetX + k % list.PerLine * list.SpreadX, list.OffsetY + k / list.PerLine * list.SpreadY);
    }

    List<List<RegistryEntry?>> SoldierLines()
    {
        if (!PlayerTable.IsSlot(local) || World.View<IPlayersView>()?.PlayerOf(local).Tribe is not { } tribe) return new List<List<RegistryEntry?>>();
        // the registry's military configuration, its constructor defaults without one (as the village reads it)
        var config = World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e) && e.Definition is MilitaryConfigDef c
            ? c : new MilitaryConfigDef();
        return StatisticsRules.SoldierRowGoods(config, tribe);
    }

    /// <summary>
    /// <c>StatsGoodList::Update</c> S 00644840 for both lists (every frame): <c>FillFromGoodVectors</c> S 00644430 (goods) or
    /// <c>FillFromGoodTable</c> S 006446c0 (soldiers) fill the rows in order (<see cref="StatisticsRules.GoodRowGoods"/>,
    /// <see cref="StatisticsRules.SoldierRowGoods"/>) and hide the rest.
    /// </summary>
    void RefreshGoodLists(IWorldView w)
    {
        if (!PlayerTable.IsSlot(local) || w.View<IPlayersView>() is not { } table || w.View<IPlayerStockView>() is not { } stock) return;
        var tribeDef = table.PlayerOf(local).Tribe?.Definition as TribeDef;
        foreach (var list in goodLists)
        {
            IEnumerable<RegistryEntry?> goods = list.FillMode == 0
                ? tribeDef is { } tribe ? StatisticsRules.GoodRowGoods(tribe, list.Rows.Count) : Enumerable.Empty<RegistryEntry?>()
                : SoldierLines().SelectMany(l => l);
            int k = 0;
            foreach (var good in goods)
            {
                if (k >= list.Rows.Count) break;
                var row = list.Rows[k++];
                if (good is null)
                {
                    row.Button.Visible = false;
                    continue;
                }
                SetGoodData(row, StatisticsRules.GoodRow(stock, local, good));
                row.Button.Visible = true;
            }
            for (; k < list.Rows.Count; k++) list.Rows[k].Button.Visible = false;
        }
    }

    /// <summary>
    /// <c>StatsGoodInfo::SetGoodData</c> S 0064c8e0: the good's icon on the button's picture member, the good's curve colour on
    /// the button's shape (its hover and marked pictures, the legend of the good's curve), the good as the button's value,
    /// <c>countDepots</c> the count, red when 0, else white, <c>countOutside</c> the trend with <c>+</c> before a positive one,
    /// red when negative, else white, and the good's name as the tip.
    /// </summary>
    void SetGoodData(GoodRowView row, StatsGoodRow data)
    {
        row.Good = data.Good;
        string? name = (data.Good.Definition as GoodDef)?.Name;
        row.Icon.Texture = name is null ? null : GoodIcon(name);
        row.Button.SelfModulate = goodColours.Of(data.Good);
        if (row.Depots is not null)
        {
            var (text, colour) = data.CountText;
            row.Depots.Text = text;
            row.Depots.SelfModulate = new Color(colour, row.Depots.SelfModulate.A);
        }
        if (row.Outside is not null)
        {
            var (text, colour) = data.DeltaText;
            row.Outside.Text = text;
            row.Outside.SelfModulate = new Color(colour, row.Outside.SelfModulate.A);
        }
        row.Button.TooltipText = name ?? "";
    }

    Texture2D? GoodIcon(string name)
    {
        if (!iconCache.TryGetValue(name, out var t)) iconCache[name] = t = ui.Picture(goodIcons.Of(name));
        return t;
    }

    /// <summary>
    /// <c>StatsGoodInfo::OnClick</c> S 0064c650: <c>StatisticPanel::SetGoodGraphShown(good, !marked)</c> (S 006217c0), then the row's
    /// marked state inverted (<c>Button::SetMarked</c>).
    /// </summary>
    void GoodRowClicked(GoodRowView row)
    {
        if (row.Good is not { } good) return;
        SetGoodGraphShown(good, !row.Button.Marked);
        row.Button.Marked = !row.Button.Marked;
    }

    /// <summary>
    /// Clicks a row of a list (0 goods, 1 soldiers) as the left button does (unattended runs).
    /// </summary>
    public void ClickGoodRow(int list, int row)
    {
        if (list >= 0 && list < goodLists.Count && row >= 0 && row < goodLists[list].Rows.Count && goodLists[list].Rows[row].Button is { Visible: true } b)
            b.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>
    /// <c>StatisticPanel::SetGoodGraphShown</c> S 006217c0: on, <c>StatsGraphInventory::CreateGraph</c> S 00642970 (nothing when the
    /// good has a curve; else a <c>Graph</c> made under the graph, <c>templates.xml</c>'s <c>graph</c> applied, the good's colour
    /// with alpha 0.9 (<c>0x3f666666</c>), stored by the good's id, the curves refreshed); off, <c>DestroyGraph</c> S 00642bb0 (the
    /// curve removed, the rest refreshed).
    /// </summary>
    void SetGoodGraphShown(RegistryEntry good, bool shown)
    {
        int id = good.Id;
        if (shown)
        {
            if (inventoryCurves.ContainsKey(id) || inventoryGraph is null || curveTemplate is null) return;
            var curve = UiGraph.Make(ui, curveTemplate, inventoryGraph, inventoryGraph.Size);
            var c = goodColours.Of(good);
            curve.Colour = new Color(c.R, c.G, c.B, 0.9f);
            inventoryCurves[id] = (good, curve);
        }
        else
        {
            if (!inventoryCurves.Remove(id, out var gone)) return;
            gone.Curve.QueueFree();
        }
        RefreshInventoryGraph(World);
    }

    /// <summary>
    /// <c>StatsGraph::SetTimeRange</c> S 0064bea0 on the inventory graph (S 00642940: the curves rebuilt).
    /// </summary>
    void SetInventoryRange(int minutes)
    {
        if (minutes == inventoryRange) return;
        inventoryRange = minutes;
        RefreshTimeLabels(inventoryTimeLabels, inventoryRange);
        RefreshInventoryGraph(World);
    }

    /// <summary>
    /// The listener's refresh of the inventory graph: the original redraws it whenever a history grows (<c>AddGoodAmount</c>,
    /// <c>CommitSamplePeriod</c>, <c>AddSample</c> notify it, S 00642930); the remake looks every frame whether a shown history's
    /// length or last element changed. The time labels are rewritten every frame (S 0064be30).
    /// </summary>
    void RefreshInventoryGraphIfChanged(IWorldView w)
    {
        RefreshTimeLabels(inventoryTimeLabels, inventoryRange);
        var stats = w.View<IStatisticsView>();
        var seen = inventoryCurves.Values.Select(v => stats?.History(local, v.Good) is { Count: > 0 } h ? (h.Count, h[^1]) : (0, 0)).ToArray();
        if (!inventoryDirty && seen.SequenceEqual(seenHistories)) return;
        RefreshInventoryGraph(w);
    }

    /// <summary>
    /// <c>StatsGraphInventory::RefreshGraphs</c> S 00642590 for the viewing player's histories (hud-panels.md §3.1.5): per curve,
    /// a history of one or more elements resizes the point list and raises the maximum to its largest element from index 1
    /// (<see cref="StatisticsRules.InventoryMax"/>), then the curve's place from its point list's size; one maximum for all (1
    /// when 0); the points (<see cref="StatisticsCurves.Points"/>, element 0 included); the value labels.
    /// </summary>
    void RefreshInventoryGraph(IWorldView w)
    {
        inventoryDirty = false;
        var stats = w.View<IStatisticsView>();
        int max = int.MinValue;
        var histories = new List<IReadOnlyList<int>>();
        foreach (var (good, curve) in inventoryCurves.Values)
        {
            var h = stats?.History(local, good) ?? Array.Empty<int>();
            histories.Add(h);
            if (h.Count != 0)
            {
                curve.Resize(h.Count);
                max = Math.Max(max, StatisticsRules.InventoryMax(new[] { h }));
            }
            var (scale, offset) = StatisticsCurves.Horizontal(curve.Points.Count, inventoryRange, curve.Size.X);
            curve.SetHorizontal(scale, offset);
        }
        int i = 0;
        foreach (var (_, curve) in inventoryCurves.Values)
        {
            var h = histories[i++];
            curve.SetPoints(StatisticsCurves.Points(h, max, curve.Points.Count));
        }
        SetValueLabels(inventoryValueLabels, max);
        seenHistories = histories.Select(h => h.Count > 0 ? (h.Count, h[^1]) : (0, 0)).ToArray();
    }
}
