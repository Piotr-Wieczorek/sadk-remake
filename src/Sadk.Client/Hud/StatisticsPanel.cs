using System.Xml.Linq;
using Godot;
using Sadk.Engine.Content;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The statistics panel's curve rules (hud-panels.md §3.1.2 to §3.1.4), without Godot: the time range of the slider, the
/// smoothing of <c>nUi::Graph</c>, the points of a player's series and where the curve stands in the plot.
/// </summary>
public static class StatisticsCurves
{
    /// <summary>
    /// The series' labels in <c>filter</c> order (hud-panels.md §3.1.1; the layout's <c>string0..7</c> give the keys).
    /// </summary>
    public const int Series = 8;

    /// <summary>
    /// <c>StatisticPanel::OnSliderChanged</c> S 00621820: <c>(uint(round(v · 900 + 60)) / 6) · 6</c>, 60 .. 960 minutes.
    /// </summary>
    public static int TimeRange(float v) => (int)((uint)MathF.Round(v * 900f + 60f) / 6 * 6);

    /// <summary>
    /// <c>Graph::SmoothPoints</c> S 004c9410: nothing for fewer than 3 points; else <paramref name="iterations"/> passes, each
    /// moving every inner point toward the middle of its neighbours as they were before the pass by
    /// <paramref name="strength"/>; the first and last stay.
    /// </summary>
    public static Vector2[] Smooth(IReadOnlyList<Vector2> points, float strength, int iterations)
    {
        var p = points.ToArray();
        if (p.Length < 3) return p;
        for (int k = 0; k < iterations; k++)
        {
            // Only the left neighbour has already been overwritten in this pass.
            var left = p[0];
            for (int i = 1; i < p.Length - 1; i++)
            {
                var current = p[i];
                p[i] += ((left + p[i + 1]) * 0.5f - current) * strength;
                left = current;
            }
        }
        return p;
    }

    /// <summary>
    /// <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0 step 4 and <c>StatsGraphInventory::RefreshGraphs</c> S 00642590 step 3:
    /// the points <c>(j · (1 / (n − 1)), value_j · (1 / max))</c> with <paramref name="max"/> 1 when 0, for <c>j</c> below
    /// <paramref name="count"/>, the size of the curve's point list (the values' length when it was resized to them). y is up.
    /// A point list longer than the values (which the original reads past their end, failing) is cut to them.
    /// </summary>
    public static Vector2[] Points(IReadOnlyList<int> values, int max, int count)
    {
        var p = new Vector2[Math.Min(count, values.Count)];
        FillPoints(values, max, p);
        return p;
    }

    /// <summary>Writes the points that fit, with the spacing of the entire series. Leaves any unused tail alone.</summary>
    public static void FillPoints(IReadOnlyList<int> values, int max, Span<Vector2> destination)
    {
        int n = values.Count;
        float xStep = 1f / (n - 1);
        float yScale = 1f / (max == 0 ? 1 : max);
        int length = Math.Min(destination.Length, n);
        for (int j = 0; j < length; j++) destination[j] = new Vector2(j * xStep, values[j] * yScale);
    }

    /// <summary>
    /// The curve's horizontal place (<c>RefreshGraphs</c> S 00642fe0, S 00642590): <c>scale.x = 1 / (range / points)</c> and
    /// <c>offset.x = −(W · scale.x − W)</c>, so the curve ends at the right edge and one sample is <c>W / range</c> wide.
    /// </summary>
    public static (float Scale, float Offset) Horizontal(int points, int range, float width)
    {
        float scale = 1f / (range / (float)points);
        return (scale, -(width * scale - width));
    }

    /// <summary>
    /// <c>RefreshTimeAxisLabels</c> S 0064bd60: label <c>i</c> of 0..6 shows <c>max(now − (6 − i) · (range / 6), 0)</c> with
    /// <c>now</c> the simulated minutes.
    /// </summary>
    public static int TimeLabel(int i, int nowMinutes, int range) => Math.Max(nowMinutes - (6 - i) * (range / 6), 0);

    /// <summary>
    /// <c>SetValueAxisMax</c> S 0064bde0: the maximum clamped to 0 or more; label 1 shows it, label 0 half of it
    /// (<c>max &gt;&gt; 1</c>).
    /// </summary>
    public static (string Half, string Top) ValueLabels(int max)
    {
        int value = Math.Max(max, 0);
        return ((value >> 1).ToString(), value.ToString());
    }
}

/// <summary>
/// The statistics panel (<c>menuStatistics.xml</c>, <c>nMenu::StatisticPanel</c> S 00621d20, <c>OnXmlLoaded</c> S 006225d0;
/// ingame-ui.md §3.8.1, hud-panels.md §3.1), built from its layout: the frame, the close button and the tab control with its
/// four pages.
/// <list type="bullet">
/// <item><description>Page 0: the player rows <c>playerInfo0..5</c> and core.game's <c>playerInfo6</c>, <c>playerInfo7</c> in
/// <c>contPlayerInfo</c> (a match of more players than fit scrolls them, <see cref="Panels.PlayerCardStrip"/>) and the player graph in
/// <c>contGraphPlayers</c>: the time slider <c>timeScaling</c>, the category chooser <c>filter</c> (the layout's
/// <c>ComboBoxNew</c> as a <see cref="UiCombo"/>), <c>graphPlayers</c> with its seven time and two value labels and the curves
/// <c>graph0..7</c> (<see cref="UiGraph"/>; <c>StatisticsPanel.Players.cs</c>).</description></item>
/// <item><description>Page 1: the goods and soldier lists in <c>contInventory</c> and the inventory graph in
/// <c>contGraphInventory</c> (<c>StatisticsPanel.Inventory.cs</c>).</description></item>
/// <item><description>Page 2: one row per building type of the local tribe; page 3: the local tribe's tech tree picture
/// (<c>StatisticsPanel.Buildings.cs</c>).</description></item>
/// </list>
/// Opening and closing fade over 0.2 s (<c>Game::ToggleStatisticPanel</c> S 005eb780, <c>OnHide</c> S 006217f0). The panel is
/// made once per match and keeps its page, category, ranges, switches and marked goods between openings, as the original's
/// object does.
/// </summary>
public sealed partial class StatisticsPanel : Control
{
    /// <summary>
    /// A curve's colour: the interface table at the player's colour index (S 0060ee20); white while the index is not known.
    /// </summary>
    public static Color CurveColour(IReadOnlyList<Color> table, int colourIndex) =>
        colourIndex >= 0 && colourIndex < table.Count ? table[colourIndex] : Colors.White;

    // Both graphs copy the points they keep, so one buffer serves all their curves.
    Vector2[] pointBuffer = Array.Empty<Vector2>();

    void SetCurvePoints(UiGraph curve, int[] series, int max)
    {
        int count = Math.Min(curve.Points.Count, series.Length);
        if (pointBuffer.Length < count) Array.Resize(ref pointBuffer, count);
        var points = pointBuffer.AsSpan(0, count);
        StatisticsCurves.FillPoints(series, max, points);
        curve.SetPoints(points);
    }

    public const string LayoutFile = "game/ui/layout/menuStatistics.xml";

    /// <summary>
    /// The fades in and out (0.2 s, <c>Game::ToggleStatisticPanel</c> S 005eb780, <c>StatisticPanel::OnHide</c> S 006217f0).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    readonly IMatchHost host = null!;
    readonly PlayerRoster players = null!;
    readonly MapFacts map = null!;
    readonly int local;
    // the panel's question of the world, watched while the panel is shown; made anew when what the panel shows changes
    readonly WatchedAnswer<StatisticsQuestion, StatisticsShown> watched = new();
    StatisticsQuestion? question;
    readonly PlayerColours colours = null!;
    readonly IReadOnlyList<Color> uiColours = UiPlayerColours.ImageDefaults;
    readonly UiBuilder ui = null!;
    UiTabs? tabs;

    public StatisticsPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="host">the tick driver whose world is read</param>
    /// <param name="local">the viewing player</param>
    /// <param name="colours">the players' colour indices</param>
    /// <param name="icons">the match's <c>iconconfig.xml</c>: <c>PlayerColors</c> colour the curves and names, <c>GoodColors</c>
    /// the goods' curves, <c>Goods</c> and <c>Buildings</c> give the icons</param>
    /// <param name="players">the match's player roster (the player rows and which curves show)</param>
    /// <param name="map">the match's map facts (the map type the rows go by)</param>
    public StatisticsPanel(UiBuilder ui, XDocument? layout, IMatchHost host, int local, PlayerColours colours, Panels.IconConfig icons,
                           PlayerRoster players, MapFacts map)
    {
        Name = "Statistics";
        this.ui = ui;
        this.host = host;
        this.players = players;
        this.map = map;
        this.local = local;
        this.colours = colours;
        // the interface colours by colour index: the palette's, the original's eight of iconconfig.xml without one
        uiColours = colours.Palette?.Interface ?? UiPlayerColours.Read(icons.Document);
        goodColours = GoodColours.Read(icons.Document);
        goodIcons = icons.Goods;
        buildingIcons = icons.Buildings;
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        if (layout?.Root is not { } root)
        {
            GD.PrintErr($"core.game.statistics: {LayoutFile} missing; no statistics panel");
            return;
        }
        Build(ui.Templates.Element(root));
    }

    IWorldView World => host.World;

    // the local player's tribe, null while the player table has none for it
    TribeDef? LocalTribe => PlayerTable.IsSlot(local) ? players.TribeOf(local) : null;

    // what the panel shows of the world: the answer of its question for this frame, null until the first answer is there
    // (the widgets keep what they showed)
    StatisticsShown? Shown()
    {
        question ??= new StatisticsQuestion(local, category, curves.Count, RowGoods(), inventoryCurves.Values.Select(v => v.Good).ToArray(),
            buildingRows.Select(r => r.Type).ToArray());
        return watched.TryAnswer(host, World, question, out var shown) ? shown : null;
    }

    // what the panel shows changed (the series, a curve): the question is made anew
    void AskAnew() => question = null;

    /// <summary>
    /// The page shown (0 statistics, 1 inventory, 2 buildings, 3 tech tree).
    /// </summary>
    public int Tab => tabs?.Active ?? -1;

    /// <summary>
    /// A fade runs (the panel's owned-animation count, <c>nUi::Object +0x13c</c>).
    /// </summary>
    public bool Fading => UiFader.Of(this).Fading;

    void Build(UiElement root)
    {
        var rect = root.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        ui.Shape(this, root.Child("shape"), root);
        foreach (var child in root.Created()) ui.Build(child, this, rect.Size);
        if (FindChild("closeButton", true, false) is BaseButton close) close.Pressed += Close;
        // the tab control is a member the panel loads by name (no controltype); the constructor makes pages 0..2, the layout's
        // count="4" adds page 3 (TabControl::LoadFromXml S 004bad00)
        if (ui.Build(root.Child("tab"), this, rect.Size, "tabcontrol") is not UiTabs { Pages.Count: >= 3 } t)
        {
            GD.PrintErr($"core.game.statistics: {LayoutFile} has no tab control with three pages");
            return;
        }
        tabs = t;
        BuildPlayers(root, t.Pages[0]);
        BuildPlayerGraph(root, t.Pages[0]);
        BuildInventory(root, t.Pages[1]);
        BuildBuildings(root, t.Pages[2]);
        if (t.Pages.Count > 3) ShowTechTree(t.Pages[3]);
    }

    /// <summary>
    /// The axis labels of a graph (<c>nMenu::StatsGraph</c> S 0064bef0: <c>textTimeInfo0..6</c>, <c>textHeightInfo0..1</c>), each at
    /// its own place in the shared text's look.
    /// </summary>
    GraphAxes AxisLabels(UiElement graphElement, Control graph)
    {
        var axes = new GraphAxes();
        var timeText = graphElement.Child("textTimeInfo").Text();
        for (int i = 0; i < 7; i++) axes.Time.Add(AxisLabel(graphElement.Child($"textTimeInfo{i}"), graph, timeText));
        var valueText = graphElement.Child("textHeightInfo").Text();
        for (int i = 0; i < 2; i++) axes.Value.Add(AxisLabel(graphElement.Child($"textHeightInfo{i}"), graph, valueText));
        return axes;
    }

    Label AxisLabel(UiElement e, Control parent, UiText? look)
    {
        var holder = ui.Build(e, parent, parent.Size, "label");
        var text = look ?? new UiText("0", null, null, "center", Vector2.Zero, Vector2.Zero, false);
        var label = UiBuilder.Text(holder, text with { Content = "0" }, centred: false);
        label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        return label;
    }

    /// <summary>
    /// <c>RefreshTimeAxisLabels</c> S 0064bd60 (every frame, <c>StatsGraph</c>'s update S 0064be30): <c>now</c> is the next
    /// tick's time in simulated minutes, rounded.
    /// </summary>
    void RefreshTimeLabels(GraphAxes axes, int range)
    {
        int now = (int)MathF.Round((float)(host.Clock.Tick * host.Clock.TickInterval / 60.0));
        if (axes.Window == (now, range)) return;
        axes.Window = (now, range);
        for (int i = 0; i < axes.Time.Count; i++) axes.Time[i].Text = StatisticsCurves.TimeLabel(i, now, range).ToString();
    }

    // The two graphs have distinct ranges and maxima. Format and send labels only on a change.
    sealed class GraphAxes
    {
        public readonly List<Label> Time = new(), Value = new();
        public (int Now, int Range)? Window;
        int? maximum;

        public void SetMaximum(int max)
        {
            if (Value.Count != 2 || maximum == max) return;
            maximum = max;
            var (half, top) = StatisticsCurves.ValueLabels(max);
            Value[0].Text = half;
            Value[1].Text = top;
        }
    }

    /// <summary>
    /// <c>Game::ToggleStatisticPanel</c> S 005eb780: shown and not fading → fades out (<c>OnHide</c> S 006217f0); in every other
    /// case (hidden, or still fading) it fades in.
    /// </summary>
    public void Toggle()
    {
        if (Visible && !Fading) Close();
        else Open();
    }

    /// <summary>
    /// Fades the panel in over 0.2 s (<c>nUi::Object::FadeIn</c>), from the opacity it has.
    /// </summary>
    public void Open()
    {
        UiFader.Of(this).Stop();
        if (!Visible) Modulate = new Color(1, 1, 1, 0);
        Visible = true;
        RefreshAll();
        UiFader.Of(this).In(FadeSeconds);
    }

    /// <summary>
    /// <c>StatisticPanel::OnHide</c> S 006217f0: fades out over 0.2 s, then hidden.
    /// </summary>
    public void Close()
    {
        UiFader.Of(this).Out(FadeSeconds);
    }

    /// <summary>
    /// Shows a page as a click on its tab button does (unattended runs).
    /// </summary>
    public void ShowTab(int index)
    {
        if (tabs is not null && index >= 0 && index < tabs.Pages.Count) tabs.Click(index);
    }

    /// <summary>
    /// A sample arrived (the statistics listener, <c>PlayerStatistics::NotifyListeners</c> S 0053ae10): the inventory graph again (the
    /// player graph refreshes every frame).
    /// </summary>
    public void Note(StatisticsSampled e) => inventoryDirty = true;

    void RefreshAll()
    {
        inventoryDirty = true;
        Refresh();
    }

    // the widgets from the roster and from the answer of the panel's question; the lists and graphs that need the answer stay
    // as they are until it is there (a frame after the panel opens, or after what it shows changed)
    void Refresh()
    {
        RefreshPlayerRows();
        var shown = Shown();
        RefreshPlayerGraph(shown);
        if (shown is null)
        {
            RefreshTimeLabels(inventoryAxes, inventoryRange);
            return;
        }
        RefreshGoodLists(shown);
        RefreshInventoryGraphIfChanged(shown);
        RefreshBuildingRows(shown);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        TakeNearest();
        if (!Visible)
        {
            watched.Dispose();
            return;
        }
        // the widgets update while visible, every frame (hud-panels.md §4): the player rows, the player graph (its update thunk
        // S 00643570 refreshes it every frame), the good lists, the inventory graph (on the listener: here when a shown history
        // changed), the building rows and both graphs' time labels
        Refresh();
    }

    public override void _ExitTree() => watched.Dispose();

    public override void _GuiInput(InputEvent e)
    {
        // a right click closes the panel like any unlocked dialog (nMenu::Dialog::OnMouseButton1Down S 0060e440); while a fade
        // runs it does not close and the click goes on unhandled
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && !Fading)
        {
            AcceptEvent();
            Close();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (Visible && e.IsActionPressed(InputActions.Name("ui_cancel")))
        {
            GetViewport().SetInputAsHandled();
            // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(FindChild("closeButton", true, false) as BaseButton);
            Close();
        }
    }
}
