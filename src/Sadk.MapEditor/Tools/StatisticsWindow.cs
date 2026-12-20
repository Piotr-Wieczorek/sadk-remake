using System.Globalization;
using System.Text;
using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Tools, Statistics (docs/remake/map-editor.md §3; the maintainer's tester, 2026-12-11, after DnG's statistics window): the map's
/// figures (<see cref="MapStatistics"/>) for one scope at a time, chosen at the top (the whole map, a player's start area, the
/// selection): the heights' distribution as a histogram (water blue, land orange, logarithmic at first, linear on demand) with the lowest,
/// highest and mean height and the water level; the usable area (land, water, building spots by size, each with its share of
/// the scope's cells); and a card per kind of object (doodads, blocking doodads, deposits, animals, caves, ground resources,
/// ambient sounds, textures, other objects), each listing its types by count with their share. Refresh counts anew; Save to file
/// writes every scope as CSV to <c>&lt;user data&gt;/mapeditor/statistics/</c> and shows the file.
/// </summary>
internal sealed partial class StatisticsWindow : Window
{
    const int Bins = 120;

    static readonly Color Accent = new(1f, 0.85f, 0.5f);
    static readonly Color Dim = new(1f, 1f, 1f, 0.6f);

    // the object cards in their order, by their group
    // the groups shown as cards, in their cards' order
    static IEnumerable<StatisticsGroup> Cards => MapStatistics.Groups.All().Where(g => g.Card is not null).OrderBy(g => g.Card);

    readonly EditorContext c = null!;
    List<StatisticsRow> rows = new();
    HeightStatistics? heights;
    List<string> scopeNames = new();
    int scope;

    OptionButton scopeChoice = null!;
    HeightHistogram histogram = null!;
    HBoxContainer heightFigures = null!;
    GridContainer area = null!;
    GridContainer cards = null!;
    Label saved = null!;

    public StatisticsWindow() { }

    public StatisticsWindow(EditorContext c)
    {
        this.c = c;
        Title = Locale.Fetch("!core.mapeditor.stats.title");
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        Transient = true;
        Exclusive = false;
        Unresizable = false;
        MinSize = new Vector2I(760, 520);
        CloseRequested += QueueFree;
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(panel);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 12);
        panel.AddChild(margin);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        margin.AddChild(box);

        box.AddChild(TopBar());
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 10);
        top.AddChild(HeightsCard());
        top.AddChild(AreaCard());
        box.AddChild(top);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        cards = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cards.AddThemeConstantOverride("h_separation", 10);
        cards.AddThemeConstantOverride("v_separation", 10);
        scroll.AddChild(cards);
        box.AddChild(scroll);
        // as many cards side by side as the window's width holds
        SizeChanged += () => cards.Columns = Math.Max(1, (Size.X - 24) / 300);

        Count();
        ShowScope();
    }

    HBoxContainer TopBar()
    {
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 8);
        bar.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.stats.scope"), AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        scopeChoice = new OptionButton { CustomMinimumSize = new Vector2(220, 0), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        scopeChoice.ItemSelected += i =>
        {
            scope = (int)i;
            ShowScope();
        };
        bar.AddChild(scopeChoice);
        saved = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, Modulate = Dim,
            HorizontalAlignment = HorizontalAlignment.Right, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        bar.AddChild(saved);
        var refresh = new Button { Text = Locale.Fetch("!core.mapeditor.stats.refresh"), AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            FocusMode = Control.FocusModeEnum.None };
        refresh.Pressed += () =>
        {
            Count();
            ShowScope();
        };
        bar.AddChild(refresh);
        var save = new Button { Text = Locale.Fetch("!core.mapeditor.stats.save"), AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            FocusMode = Control.FocusModeEnum.None };
        save.Pressed += Save;
        bar.AddChild(save);
        return bar;
    }

    PanelContainer HeightsCard()
    {
        var (card, body) = Card("!core.mapeditor.stats.heights", out _);
        card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        histogram = new HeightHistogram { CustomMinimumSize = new Vector2(0, 170), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(histogram);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 18);
        heightFigures = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        heightFigures.AddThemeConstantOverride("separation", 18);
        row.AddChild(heightFigures);
        // logarithmic at first: a map's flat sea floor is one bin that would flatten every other bar
        var log = new CheckBox { Text = Locale.Fetch("!core.mapeditor.stats.log"), AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            FocusMode = Control.FocusModeEnum.None, ButtonPressed = true };
        histogram.Log = true;
        log.Toggled += on =>
        {
            histogram.Log = on;
            histogram.QueueRedraw();
        };
        row.AddChild(log);
        body.AddChild(row);
        return card;
    }

    PanelContainer AreaCard()
    {
        var (card, body) = Card("!core.mapeditor.stats.area", out _);
        card.CustomMinimumSize = new Vector2(300, 0);
        area = new GridContainer { Columns = 3 };
        area.AddThemeConstantOverride("h_separation", 12);
        area.AddThemeConstantOverride("v_separation", 6);
        body.AddChild(area);
        return card;
    }

    // a card: a rounded panel with a title (and a figure beside it) over its body
    static (PanelContainer Card, VBoxContainer Body) Card(string title, out Label total)
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(1, 1, 1, 0.045f), BorderColor = new Color(1, 1, 1, 0.09f),
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(8);
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", style);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 8);
        card.AddChild(body);
        var head = new HBoxContainer();
        head.AddChild(new Label { Text = Locale.Fetch(title), Modulate = Accent, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        total = new Label { Modulate = Dim, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        head.AddChild(total);
        body.AddChild(head);
        return (card, body);
    }

    // the counts anew, from the map as Save would write it
    void Count()
    {
        var selection = c.Session.Selection;
        Func<Sadk.Engine.Simulation.MapPos, bool>? selected = selection.IsEmpty ? null : selection.Contains;
        rows = MapStatistics.Compute(c.Snapshot, c.Map, c.Registry, selected);
        heights = MapStatistics.Heights(c.Snapshot, c.Map, Bins, selected);
        scopeNames = [Locale.Fetch("!core.mapeditor.stats.map")];
        for (int i = 0; i < c.Snapshot.Info.StartPositions.Count; i++)
            scopeNames.Add(string.Format(Locale.Fetch("!core.mapeditor.view.start"), i + 1));
        if (!selection.IsEmpty) scopeNames.Add(Locale.Fetch("!core.mapeditor.stats.selection"));
        scope = Math.Min(scope, scopeNames.Count - 1);
        scopeChoice.Clear();
        foreach (var n in scopeNames) scopeChoice.AddItem(n);
        scopeChoice.Select(scope);
    }

    long CountOf(string group, string name) => rows.FirstOrDefault(r => r.Group == group && r.Name == name)?.Counts[scope] ?? 0;

    static string N(double v) => v.ToString("N0", CultureInfo.CurrentCulture);

    static string Share(long part, long whole) => whole <= 0 ? "" : part == 0 ? "0 %"
        : (part * 100.0 / whole).ToString(part * 100 < whole ? "0.0" : "0", CultureInfo.CurrentCulture) + " %";

    // the figures of the scope chosen
    void ShowScope()
    {
        if (heights is not { } h) return;
        var hs = h.Scopes[scope];
        histogram.Data = h;
        histogram.Scope = scope;
        histogram.QueueRedraw();
        foreach (var child in heightFigures.GetChildren()) child.QueueFree();
        void Figure(string key, string value)
        {
            var f = new VBoxContainer();
            f.AddThemeConstantOverride("separation", 0);
            f.AddChild(new Label { Text = Locale.Fetch(key), Modulate = Dim, AutoTranslateMode = AutoTranslateModeEnum.Disabled });
            f.AddChild(new Label { Text = value, AutoTranslateMode = AutoTranslateModeEnum.Disabled });
            heightFigures.AddChild(f);
        }
        Figure("!core.mapeditor.stats.lowest", hs.Vertices > 0 ? N(hs.Min) : "–");
        Figure("!core.mapeditor.stats.highest", hs.Vertices > 0 ? N(hs.Max) : "–");
        Figure("!core.mapeditor.stats.mean", hs.Vertices > 0 ? N(hs.Mean) : "–");
        Figure("!core.mapeditor.stats.waterlevel", N(h.WaterLevel));

        foreach (var child in area.GetChildren()) child.QueueFree();
        long cells = CountOf("cells", "land") + CountOf("cells", "water");
        foreach (var name in new[] { "land", "water", "spot.large", "spot.medium", "spot.small", "spot.mine", "spot.harbour" })
        {
            long n = CountOf("cells", name);
            area.AddChild(new Label { Text = Locale.Fetch($"!core.mapeditor.stats.{name}"), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled });
            area.AddChild(new Label { Text = N(n), HorizontalAlignment = HorizontalAlignment.Right, AutoTranslateMode = AutoTranslateModeEnum.Disabled });
            area.AddChild(new Label { Text = Share(n, cells), Modulate = Dim, HorizontalAlignment = HorizontalAlignment.Right,
                CustomMinimumSize = new Vector2(56, 0), AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        }

        foreach (var child in cards.GetChildren()) child.QueueFree();
        foreach (var group in Cards) cards.AddChild(ListCard(group.Id, group.Text));
    }

    // a kind's card: its types by count, largest first, with their share
    PanelContainer ListCard(string group, string text)
    {
        var (card, body) = Card(text, out var total);
        card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var listed = rows.Where(r => r.Group == group && r.Counts[scope] > 0).OrderByDescending(r => r.Counts[scope])
            .ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        long sum = listed.Sum(r => r.Counts[scope]);
        total.Text = group == "objects" ? "" : N(sum);
        var tree = new Tree
        {
            Columns = 3, HideRoot = true, ColumnTitlesVisible = true, CustomMinimumSize = new Vector2(260, 180),
            SelectMode = Tree.SelectModeEnum.Row, AutoTranslateMode = AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None,
        };
        tree.SetColumnTitle(0, Locale.Fetch("!core.mapeditor.stats.count"));
        tree.SetColumnTitle(1, Locale.Fetch("!core.mapeditor.stats.name"));
        tree.SetColumnTitle(2, Locale.Fetch("!core.mapeditor.stats.share"));
        tree.SetColumnExpand(0, false);
        tree.SetColumnCustomMinimumWidth(0, 64);
        tree.SetColumnExpand(1, true);
        tree.SetColumnExpand(2, false);
        tree.SetColumnCustomMinimumWidth(2, 64);
        var root = tree.CreateItem();
        // a ground resource's share is among the goods on its ground (water or land), as the tester's mineable goods add up
        var water = rows.Where(r => r.Group == "resources.water").ToDictionary(r => r.Name, r => r.Counts[scope]);
        bool OnWater(StatisticsRow r) => water.GetValueOrDefault(r.Name) * 2 > r.Counts[scope];
        foreach (var r in listed)
        {
            var item = tree.CreateItem(root);
            long n = r.Counts[scope];
            item.SetText(0, N(n));
            item.SetTextAlignment(0, HorizontalAlignment.Right);
            item.SetText(1, NameOf(r));
            item.SetTooltipText(1, NameOf(r));
            if (group == "resources")
            {
                long whole = listed.Where(o => OnWater(o) == OnWater(r)).Sum(o => o.Counts[scope]);
                item.SetText(2, Share(n, whole));
                item.SetTooltipText(0, string.Format(Locale.Fetch("!core.mapeditor.stats.amount"), N(CountOf("amounts", r.Name))));
            }
            else if (group != "objects") item.SetText(2, Share(n, sum));
            item.SetTextAlignment(2, HorizontalAlignment.Right);
            item.SetCustomColor(2, Dim);
        }
        if (listed.Count == 0)
        {
            var none = tree.CreateItem(root);
            none.SetText(1, Locale.Fetch("!core.mapeditor.stats.none"));
            none.SetCustomColor(1, Dim);
        }
        body.AddChild(tree);
        return card;
    }

    // the cells' and the objects' rows are named by the texts, the others by the data's names
    static string NameOf(StatisticsRow r) => r.Group switch
    {
        "cells" => Locale.Fetch($"!core.mapeditor.stats.{r.Name}"),
        "objects" when r.Name.StartsWith("spawn.", StringComparison.Ordinal) =>
            string.Format(Locale.Fetch("!core.mapeditor.stats.spawn"), r.Name["spawn.".Length..]),
        "objects" => Locale.Fetch($"!core.mapeditor.stats.{r.Name}"),
        _ => r.Name,
    };

    // every scope as CSV beside the user's maps, then the file shown
    void Save()
    {
        var text = new StringBuilder();
        static string Csv(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        text.Append("group,name");
        foreach (var n in scopeNames) text.Append(',').Append(Csv(n));
        text.Append('\n');
        foreach (var r in rows)
        {
            text.Append(Csv(r.Group)).Append(',').Append(Csv(NameOf(r)));
            foreach (long n in r.Counts) text.Append(',').Append(n.ToString(CultureInfo.InvariantCulture));
            text.Append('\n');
        }
        if (heights is { } h)
            foreach (var (name, value) in new (string, Func<HeightScope, string>)[]
            {
                ("lowest", s => s.Min.ToString(CultureInfo.InvariantCulture)),
                ("highest", s => s.Max.ToString(CultureInfo.InvariantCulture)),
                ("mean", s => s.Mean.ToString("0.#", CultureInfo.InvariantCulture)),
            })
            {
                text.Append("heights,").Append(name);
                foreach (var s in h.Scopes) text.Append(',').Append(value(s));
                text.Append('\n');
            }
        string folder = Path.Combine(Sadk.Engine.UserData.Root, "mapeditor", "statistics");
        string file = string.Concat((c.Session.Name is { Length: > 0 } mapName ? mapName : "map").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        string path = Path.Combine(folder, file + ".csv");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            saved.Text = string.Format(Locale.Fetch("!core.mapeditor.stats.saved"), path);
            OS.ShellShowInFileManager(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            saved.Text = e.Message;
        }
    }
}

/// <summary>
/// The heights' distribution of Tools, Statistics: a bar per bin of the map's range (<see cref="HeightStatistics"/>), below the
/// water level blue and above it orange, the water level marked, the range's ends written under it; a bar's tooltip names its
/// heights and how many vertices lie there. With <see cref="Log"/> the bars' heights are logarithmic, so the few highest
/// vertices show beside a sea of low ones.
/// </summary>
internal sealed partial class HeightHistogram : Control
{
    static readonly Color Water = new(0.24f, 0.55f, 0.99f);
    static readonly Color Land = new(0.94f, 0.58f, 0.17f);

    public HeightStatistics? Data { get; set; }

    public int Scope { get; set; }

    public bool Log { get; set; }

    public HeightHistogram()
    {
        TooltipText = " ";
        MouseFilter = MouseFilterEnum.Stop;
    }

    float Axis => GetThemeDefaultFontSize() + 4;

    public override void _Draw()
    {
        var size = Size;
        DrawRect(new Rect2(Vector2.Zero, size), new Color(0, 0, 0, 0.3f));
        if (Data is not { } d || Scope >= d.Scopes.Count) return;
        var bins = d.Scopes[Scope].Bins;
        long top = bins.Length == 0 ? 0 : bins.Max();
        float plot = size.Y - Axis - 4;
        float w = size.X / bins.Length;
        if (top > 0)
            for (int i = 0; i < bins.Length; i++)
            {
                if (bins[i] == 0) continue;
                double v = Log ? Math.Log(1 + bins[i]) / Math.Log(1 + top) : bins[i] / (double)top;
                float h = Math.Max(1, (float)(v * plot));
                var colour = d.BinStart(i + 1, bins.Length) <= d.WaterLevel ? Water : Land;
                // whole pixels, each bar meeting the next, so no seams show between them
                float x0 = MathF.Floor(i * w), x1 = MathF.Max(x0 + 1, MathF.Floor((i + 1) * w));
                DrawRect(new Rect2(x0, MathF.Floor(4 + plot - h), x1 - x0, MathF.Ceiling(h)), colour);
            }
        var font = GetThemeDefaultFont();
        int fontSize = GetThemeDefaultFontSize() - 2;
        float baseline = size.Y - 4;
        if (d.WaterLevel > d.Low && d.WaterLevel < d.High)
        {
            float x = (float)((d.WaterLevel - d.Low) / (double)(d.High - d.Low + 1) * size.X);
            DrawDashedLine(new Vector2(x, 4), new Vector2(x, 4 + plot), new Color(1, 1, 1, 0.55f), 1, 4);
            string label = d.WaterLevel.ToString("N0", CultureInfo.CurrentCulture);
            float lw = font.GetStringSize(label, HorizontalAlignment.Left, -1, fontSize).X;
            DrawString(font, new Vector2(Math.Clamp(x - lw / 2, 40, size.X - lw - 40), baseline), label, HorizontalAlignment.Left, -1, fontSize, new Color(1, 1, 1, 0.7f));
        }
        string low = d.Low.ToString("N0", CultureInfo.CurrentCulture), high = d.High.ToString("N0", CultureInfo.CurrentCulture);
        DrawString(font, new Vector2(2, baseline), low, HorizontalAlignment.Left, -1, fontSize, new Color(1, 1, 1, 0.7f));
        float hw = font.GetStringSize(high, HorizontalAlignment.Left, -1, fontSize).X;
        DrawString(font, new Vector2(size.X - hw - 2, baseline), high, HorizontalAlignment.Left, -1, fontSize, new Color(1, 1, 1, 0.7f));
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        if (Data is not { } d || Scope >= d.Scopes.Count) return "";
        var bins = d.Scopes[Scope].Bins;
        int i = Math.Clamp((int)(atPosition.X / Size.X * bins.Length), 0, bins.Length - 1);
        return string.Format(Locale.Fetch("!core.mapeditor.stats.bin"), ((int)d.BinStart(i, bins.Length)).ToString("N0", CultureInfo.CurrentCulture),
            ((int)d.BinStart(i + 1, bins.Length) - 1).ToString("N0", CultureInfo.CurrentCulture), bins[i].ToString("N0", CultureInfo.CurrentCulture));
    }
}
