using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Session;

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
            var before = (Vector2[])p.Clone();
            for (int i = 1; i < p.Length - 1; i++) p[i] += ((before[i - 1] + before[i + 1]) * 0.5f - before[i]) * strength;
        }
        return p;
    }

    /// <summary>
    /// <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0 step 4: the points <c>(j / (n − 1), sample_j / max)</c> of a whole
    /// series (0..1 each; y up).
    /// </summary>
    public static Vector2[] Points(IReadOnlyList<int> samples, float max)
    {
        int n = samples.Count;
        var p = new Vector2[n];
        float yScale = max == 0 ? 1f : 1f / max;
        for (int j = 0; j < n; j++) p[j] = new Vector2(n > 1 ? j / (float)(n - 1) : 0f, samples[j] * yScale);
        return p;
    }

    /// <summary>
    /// A normalised point in the plot of <paramref name="size"/> pixels: the curve is anchored at the right edge and one sample
    /// is <c>W / range</c> wide (<c>scale.x = n / range</c>, <c>offset.x = W − W · scale.x</c>), y up.
    /// </summary>
    public static Vector2 Place(Vector2 point, int count, int range, Vector2 size)
    {
        float scaleX = range > 0 ? count / (float)range : 1f;
        float offsetX = size.X - size.X * scaleX;
        return new Vector2(offsetX + point.X * size.X * scaleX, (1f - point.Y) * size.Y);
    }

    /// <summary>
    /// <c>RefreshTimeAxisLabels</c> S 0064bd60: label <c>i</c> of 0..6 shows <c>max(now − (6 − i) · (range / 6), 0)</c> with
    /// <c>now</c> the simulated minutes.
    /// </summary>
    public static int TimeLabel(int i, int nowMinutes, int range) => Math.Max(nowMinutes - (6 - i) * (range / 6), 0);
}

/// <summary>
/// The statistics panel (<c>menuStatistics.xml</c>, <c>nMenu::StatisticPanel</c>; ingame-ui.md §3.8.1, hud-panels.md §3.1):
/// built from its layout (frame, close button, the four tabs), with tab 0's player graph: <c>contGraphPlayers</c> with the
/// time slider <c>timeScaling</c> and the category chooser <c>filter</c> (the layout's <c>ComboBoxNew</c>, a
/// <see cref="UiCombo"/> whose header and rows click as the original's buttons do; its eight entries <c>string0..7</c>), <c>graphPlayers</c> with the seven time labels and the two value labels, and one
/// curve per player that is active and spotted by the local player (the own player always), in the player's colour, from
/// the series of the chosen category (<see cref="StatisticsCurves"/>). It redraws when it opens, when the category or the
/// range changes, and on <see cref="StatisticsSampled"/> while shown.
/// <para>
/// Not yet: the player rows, the inventory, buildings and tech tree tabs (their frames are drawn, empty), the curves'
/// ribbon shader (a <c>Line2D</c> with the line texture of the <c>graph</c> template, as wide as the original's ribbon
/// at the layouts' reference height). The curve colours are the interface's player colours ([known]
/// <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0 at 0064335e → <c>Table_0087f8c8_GetEntryForPlayer</c> S 0060ee20: the
/// table S 0087f8c8 at the player's colour index, filled from <c>iconconfig.xml &lt;PlayerColors&gt;</c> by
/// <c>IconConfig::LoadFromXml</c> S 00611320; <see cref="UiPlayerColours"/>), alpha included, not the world's colours of
/// <c>menu.cfg</c> (S 0087ead8).
/// </para>
/// </summary>
public sealed partial class StatisticsPanel : Control
{
    /// <summary>
    /// A curve's colour: the interface table at the player's colour index (S 0060ee20); white while the index is not known.
    /// </summary>
    public static Color CurveColour(IReadOnlyList<Color> table, int colourIndex) =>
        colourIndex >= 0 && colourIndex < table.Count ? table[colourIndex] : Colors.White;

    public const string LayoutFile = "game/ui/layout/menuStatistics.xml";

    /// <summary>
    /// The fade (0.2 s, <c>Game::ToggleStatisticPanel</c> S 005eb780).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    readonly ISimHost host = null!;
    readonly int local;
    readonly PlayerColours colours = null!;
    readonly Color[] uiColours = UiPlayerColours.ImageDefaults.ToArray();
    readonly List<Line2D> curves = new();
    readonly List<Label> timeLabels = new();
    readonly List<Label> valueLabels = new();
    Control? plot;
    UiCombo? filter;
    float strength = 0.2f, thickness = 0.009f;
    int iterations = 5;
    int category, range = 60;
    bool dirty = true;

    public StatisticsPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="host">the tick driver whose world is read</param>
    /// <param name="local">the viewing player</param>
    /// <param name="colours">the players' colour indices</param>
    /// <param name="iconConfig"><c>iconconfig.xml</c>, whose <c>PlayerColors</c> colour the curves</param>
    public StatisticsPanel(UiBuilder ui, XDocument? layout, ISimHost host, int local, PlayerColours colours, XDocument? iconConfig)
    {
        Name = "Statistics";
        this.host = host;
        this.local = local;
        this.colours = colours;
        uiColours = UiPlayerColours.Read(iconConfig);
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        if (layout?.Root is not { } root)
        {
            GD.PrintErr($"core.game.statistics: {LayoutFile} missing; no statistics panel");
            return;
        }
        Build(ui, ui.Templates.Element(root));
    }

    /// <summary>
    /// The category shown (0..7).
    /// </summary>
    public int Category => category;

    /// <summary>
    /// The time range in minutes.
    /// </summary>
    public int Range => range;

    /// <summary>
    /// The players whose curves are drawn.
    /// </summary>
    public IReadOnlyList<int> ShownPlayers { get; private set; } = Array.Empty<int>();

    void Build(UiBuilder ui, UiElement root)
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
        // the tab control is a member the panel loads by name (no controltype)
        if (ui.Build(root.Child("tab"), this, rect.Size, "tabcontrol") is not UiTabs { Pages.Count: >= 1 } tabs)
        {
            GD.PrintErr($"core.game.statistics: {LayoutFile} has no tab control");
            return;
        }
        var page = tabs.Pages[0];
        var contElement = root.Child("contGraphPlayers");
        var cont = ui.Build(contElement, page, page.Size, "picture");
        var graphElement = root.Child("graphPlayers");
        var graph = ui.Build(graphElement, cont, cont.Size, "picture");
        // the plot: the graph template's place (48 34, 722 × 240) and attributes
        var curve = graphElement.Child("graph0");
        var plotRect = curve.Rect(graph.Size, ui.Screen);
        strength = curve.Float("smoothingStrength", 0.2f);
        iterations = curve.Int("smoothingIterations", 5);
        thickness = curve.Float("lineThickness", 0.009f);
        plot = new Control { Name = "plot", Position = plotRect.Position, Size = plotRect.Size, ClipContents = curve.Bool("clipping", true), MouseFilter = MouseFilterEnum.Ignore };
        graph.AddChild(plot);
        var line = ui.Picture(curve.Attr("texture"), LineMapping(curve));
        for (int i = 0; i < 8; i++)
        {
            var l = new Line2D
            {
                Name = $"graph{i}", Width = 2f * thickness * HudFrame.Reference.Y, Texture = line,
                TextureMode = Line2D.LineTextureMode.Stretch, JointMode = Line2D.LineJointMode.Round, Antialiased = true, Visible = false,
            };
            plot.AddChild(l);
            curves.Add(l);
        }
        // the axis labels: each from its own place, in the shared text's look
        var timeText = graphElement.Child("textTimeInfo").Text();
        for (int i = 0; i < 7; i++) timeLabels.Add(AxisLabel(ui, graphElement.Child($"textTimeInfo{i}"), graph, timeText));
        var valueText = graphElement.Child("textHeightInfo").Text();
        for (int i = 0; i < 2; i++) valueLabels.Add(AxisLabel(ui, graphElement.Child($"textHeightInfo{i}"), graph, valueText));
        if (cont.FindChild("timeScaling", true, false) is UiSlider slider)
            slider.ValueChanged += v =>
            {
                range = StatisticsCurves.TimeRange(v);
                dirty = true;
            };
        // filter is a ComboBoxNew (template comboboxSettings): the generic build made a plain node of it, which the combo box
        // takes the place of
        if (cont.FindChild("filter", true, false) is Control place && place.GetParent() is Control holder)
        {
            holder.RemoveChild(place);
            place.QueueFree();
            var combo = filter = ui.Build<UiCombo>(contElement.Child("filter"), holder, holder.Size);
            combo.PopupLayer = this;
            combo.ItemSelected += index =>
            {
                category = index;
                foreach (var c in curves) c.ClearPoints();
                dirty = true;
            };
        }
    }

    static string? LineMapping(UiElement curve)
    {
        var x = UiElement.Numbers(curve.Attr("mappingX"));
        var y = UiElement.Numbers(curve.Attr("mappingY"));
        return x.Length == 4 && y.Length == 2 ? $"{x[0]} {y[0]} {x[3] - x[0]} {y[1] - y[0]}" : null;
    }

    static Label AxisLabel(UiBuilder ui, UiElement e, Control parent, UiText? look)
    {
        var holder = ui.Build(e, parent, parent.Size, "label");
        var text = look ?? new UiText("0", null, null, "center", Vector2.Zero, Vector2.Zero, false);
        var label = UiBuilder.Text(holder, text with { Content = "0" }, centred: false);
        label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        return label;
    }

    /// <summary>
    /// <c>Game::ToggleStatisticPanel</c> S 005eb780: shown → fades out; else fades in.
    /// </summary>
    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    public void Open()
    {
        dirty = true;
        if (Visible) return;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process).TweenProperty(this, "modulate:a", 1f, FadeSeconds);
    }

    public void Close() => Visible = false;

    /// <summary>
    /// A sample arrived (the statistics listener): the curves again while shown.
    /// </summary>
    public void Note(StatisticsSampled e) => dirty = true;

    /// <summary>
    /// Chooses a category as the filter does (unattended runs).
    /// </summary>
    public void Choose(int series)
    {
        if (series < 0 || series >= StatisticsCurves.Series) return;
        category = series;
        if (filter is not null) filter.Selected = series;
        dirty = true;
    }

    void Refresh()
    {
        dirty = false;
        if (host.World is not World world || world.View<IStatisticsView>() is not { } stats || !world.TryGetSystem<PlayerTable>(out var table) || plot is null) return;
        var me = PlayerTable.IsSlot(local) ? table[local] : null;
        var shown = new List<int>();
        int max = int.MinValue;
        for (int i = 0; i < 8 && i < curves.Count; i++)
        {
            var p = table[i];
            bool show = p.Active && stats.IsActive(i) && (i == local || me?.HasSpotted(i) == true);
            curves[i].Visible = show;
            if (!show) continue;
            shown.Add(i);
            var series = stats.Series(i, category);
            if (series.Count > 1) max = Math.Max(max, series.Max());
        }
        ShownPlayers = shown;
        if (shown.Count == 0) return;
        float yMax = max <= 0 ? 1f : max;
        foreach (int i in shown)
        {
            var series = stats.Series(i, category);
            if (series.Count <= 1) continue;
            var points = StatisticsCurves.Smooth(StatisticsCurves.Points(series, yMax), strength, iterations);
            var line = curves[i];
            line.Points = points.Select(pt => StatisticsCurves.Place(pt, series.Count, range, plot.Size)).ToArray();
            line.DefaultColor = CurveColour(uiColours, colours.IndexOf(i));
        }
        int value = Math.Max(max, 0);
        if (valueLabels.Count == 2)
        {
            valueLabels[0].Text = (value >> 1).ToString();
            valueLabels[1].Text = value.ToString();
        }
        int now = (int)MathF.Round((float)(host.Clock.Tick * host.Clock.TickInterval / 60.0));
        for (int i = 0; i < timeLabels.Count; i++) timeLabels[i].Text = StatisticsCurves.TimeLabel(i, now, range).ToString();
    }

    public override void _Process(double delta)
    {
        if (Visible && dirty) Refresh();
    }

    public override void _GuiInput(InputEvent e)
    {
        // a right click closes the panel like any unlocked dialog (nMenu::Dialog::OnMouseButton1Down S 0060e440)
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            AcceptEvent();
            Close();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (Visible && e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(FindChild("closeButton", true, false) as BaseButton);
            Close();
        }
    }
}
