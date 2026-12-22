using Core.Game.ReadModel.Queries;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <remarks>
/// <para>
/// Page 0 (hud-panels.md §3.1.4, §3.1.6): the player rows playerInfo0..5 (nMenu::StatsPlayerInfo), the remake's playerInfo6
/// and 7 with the slider that scrolls them (core.game's patches/statistics-players.xml, <see cref="Panels.PlayerCardStrip"/>),
/// and the player graph (nMenu::StatsGraphPlayers).
/// </para>
/// </remarks>
public sealed partial class StatisticsPanel
{
    sealed class PlayerRow
    {
        public required Control Root;
        public UiNode? Name, State, Empty;
        public UiButton? Button;
        public Control? Avatar;
        public required string TextFriendly, TextInWar;
        public required Color ColRed, ColGreen;
        // the name the label shows, as RefreshPlayerRows was given it (null: nothing set yet): the text is set, and a key
        // translated, only when the name, whether it is a key, or the language changed (_Notification)
        public string? ShownName;
        public bool ShownNameIsKey;
    }

    readonly List<PlayerRow> playerRows = new();
    readonly List<UiGraph> curves = new();
    readonly List<int> shownPlayers = new();
    bool[] graphEnabled = [];
    Panels.PlayerCardStrip? cardStrip;
    GraphAxes playerAxes = new();
    UiCombo? filter;
    int category, range = 60;

    /// <summary>
    /// The category shown (<c>StatsGraphPlayers +0x2b34</c>): the series' id, 0..7 the original's, a mod's from 8
    /// (<see cref="FilterSeries"/>).
    /// </summary>
    public int Category => category;

    /// <summary>
    /// The player graph's time range in minutes (<c>StatsGraph +0x1600</c>, 60 from the constructor).
    /// </summary>
    public int Range => range;

    /// <summary>
    /// The players whose curves are drawn.
    /// </summary>
    public IReadOnlyList<int> ShownPlayers { get; private set; } = Array.Empty<int>();

    /// <summary>
    /// The curves <c>graph0..7</c>.
    /// </summary>
    public IReadOnlyList<UiGraph> Curves => curves;

    /// <summary>
    /// <c>OnXmlLoaded</c> S 006225d0: <c>contPlayerInfo</c> on page 0, and the rows under it, one per <c>playerInfo&lt;i&gt;</c> of
    /// the layout from 0 on (the original's six, <c>StatsPlayerInfo::ctor</c> S 00645650 with the ids 0..5, and the two of
    /// core.game's patch; row <c>i</c> shows slot <c>i</c>): the avatar attached first, then <c>name</c>, <c>state</c>, <c>playerButton</c>,
    /// <c>textEmpty</c>, so the button draws over the avatar), each loaded from the shared <c>playerInfo</c> and then its own
    /// <c>playerInfo&lt;i&gt;</c>
    /// (<c>StatsPlayerInfo::LoadFromXml</c> S 006458a0: the picture, the members <c>name</c>, <c>state</c>, <c>playerButton</c>,
    /// <c>textEmpty</c>, the strings <c>textFriendly</c>, <c>textInWar</c>, the colours <c>colRed</c>, <c>colGreen</c>, and
    /// <c>avatar</c>). The rows that stand inside <c>contPlayerInfo</c> show at once; a match of more players scrolls them by the
    /// container's slider <c>playerScroll</c> (<see cref="Panels.PlayerCardStrip"/>).
    /// </summary>
    void BuildPlayers(UiElement root, Control page)
    {
        var cont = ui.Build(root.Child("contPlayerInfo"), page, page.Size, "picture");
        var shared = root.Child("playerInfo");
        for (int i = 0; root.Child($"playerInfo{i}").Exists; i++)
        {
            int id = i;
            var e = shared.Then(root.Child($"playerInfo{i}"));
            var c = ui.Build(e, cont, cont.Size, "picture");
            // the children in the order StatsPlayerInfo::ctor S 00645650 attaches them, which is the order they are drawn: the
            // avatar first (under everything), then name, state, playerButton and textEmpty over it
            var row = new PlayerRow
            {
                Root = c,
                // the row's 3D in-game avatar (nMenu::Avatar: Garibald, heading 0, dist 14, elevation 10, clipping, offset 0 60),
                // its name set per player by Avatar::SetupForPlayer S 0060eac0 (RefreshPlayerRows)
                Avatar = ui.Build(e.Child("avatar"), c, c.Size, Avatars.AvatarView.Kind),
                Name = ui.Build(e.Child("name"), c, c.Size, "label") as UiNode,
                State = ui.Build(e.Child("state"), c, c.Size, "label") as UiNode,
                Button = ui.Build(e.Child("playerButton"), c, c.Size, "button") as UiButton,
                Empty = ui.Build(e.Child("textEmpty"), c, c.Size, "label") as UiNode,
                TextFriendly = e.Attr("textFriendly") ?? "",
                TextInWar = e.Attr("textInWar") ?? "",
                ColRed = UiLayout.Colour(e.Attr("colRed")) ?? Colors.Red,
                ColGreen = UiLayout.Colour(e.Attr("colGreen")) ?? Colors.Green,
            };
            if (row.Button is { } b)
            {
                // the background (the curve icon) under the button's pictures (PictureButton::Draw S 004b3a60 draws it first)
                if (b.Icon is { } icon) icon.ShowBehindParent = true;
                // checkbutton="true" (Button::OnClicked S 004b12d0 toggles marked before the panel hears the click), marked="true"
                b.Marked = e.Child("playerButton").Bool("marked", false);
                bool check = e.Child("playerButton").Bool("checkbutton", false);
                b.Pressed += () =>
                {
                    if (check) b.Marked = !b.Marked;
                    PlayerSwitched(id, b.Marked);
                };
            }
            playerRows.Add(row);
        }
        cardStrip = new Panels.PlayerCardStrip(cont, playerRows.Select(r => r.Root).ToList(),
            cont.FindChild("playerScroll", true, false) as UiSlider);
    }

    /// <summary>
    /// <c>StatisticPanel::OnButtonClick</c> S 00621910, a row's button: <c>graphEnabled[playerId]</c> takes the button's marked
    /// state and the graph refreshes.
    /// </summary>
    void PlayerSwitched(int id, bool marked)
    {
        if (id >= graphEnabled.Length) return;
        graphEnabled[id] = marked;
        RefreshPlayerGraph(Shown());
    }

    /// <summary>
    /// A row's switch as a click on it (unattended runs); a row out of view is scrolled into it first.
    /// </summary>
    public void ClickPlayerRow(int row)
    {
        if (row < 0 || row >= playerRows.Count) return;
        cardStrip?.Reveal(row);
        if (playerRows[row].Button is { Visible: true } b) b.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>
    /// The player rows shown (the ones that fit, or every row of the layout in a match of more players) and the first in view.
    /// </summary>
    public (int Shown, int Fits, int First) PlayerCardsShown => cardStrip is { } s ? (s.Shown, s.Fits, s.First) : (0, 0, 0);

    /// <summary>
    /// Scrolls the player rows so that row <paramref name="row"/> is in view (unattended runs).
    /// </summary>
    public void RevealPlayerRow(int row) => cardStrip?.Reveal(row);

    /// <summary>
    /// The switch of player <paramref name="id"/>'s curve (<c>graphEnabled</c>).
    /// </summary>
    public bool CurveEnabled(int id) => id >= 0 && id < graphEnabled.Length && graphEnabled[id];

    /// <summary>
    /// <c>StatsPlayerInfo::Refresh</c> S 00645400 for the rows shown (every frame; <see cref="Panels.PlayerCards.Needed"/> says how
    /// many the match's players need, <see cref="Panels.PlayerCardStrip.Show"/> shows them): a row whose player is listed
    /// (<c>StatisticsRules.Shows</c>) shows the display name (<c>Player_GetDisplayName</c> S 00645da0,
    /// <c>DiplomacyRules.DisplayName</c>) in the player's interface colour (S 0060ee20), the state <c>textInWar</c> in
    /// <c>colRed</c> when the viewer is an enemy of the player (<c>Player::IsEnemyOf</c> S 005be280), else <c>textFriendly</c> in
    /// <c>colGreen</c>, the switch and the avatar, with <c>textEmpty</c> hidden; any other row only <c>textEmpty</c>. The name's
    /// text is set when the name or the language changed, so a frame that changes nothing makes no string; what the row shows
    /// is the same.
    /// </summary>
    [Sadk.Engine.HotPath]
    void RefreshPlayerRows()
    {
        if (!PlayerTable.IsSlot(local)) return;
        var me = players.Of(local);
        var setup = World.Setup;
        cardStrip?.Show(Panels.PlayerCards.Needed(players, map));
        int rows = cardStrip?.Shown ?? playerRows.Count;
        for (int i = 0; i < rows; i++)
        {
            var row = playerRows[i];
            var p = players.Of(i);
            bool shows = StatisticsRules.Shows(p, me, map.MapType);
            Show(row.Empty, !shows);
            Show(row.Name, shows);
            Show(row.State, shows);
            Show(row.Button, shows);
            Show(row.Avatar, shows);
            if (!shows) continue;
            if (row.Avatar is Avatars.AvatarView avatar) avatar.AvatarName = Avatars.AvatarNames.ForPlayer(map.MapType, setup, p, out _);
            if (row.Name?.Label is { } name)
            {
                var (text, isKey) = DiplomacyRules.DisplayName(p, local, map.MapType, setup.Network);
                name.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                if (text != row.ShownName || isKey != row.ShownNameIsKey)
                {
#pragma warning disable SADK1004, SADK1009 // a key is translated only when the name or the language changed
                    name.Text = isKey ? TranslationServer.Translate(text).ToString() : text;
#pragma warning restore SADK1004, SADK1009
                    (row.ShownName, row.ShownNameIsKey) = (text, isKey);
                }
                var c = CurveColour(uiColours, colours.IndexOf(i));
                name.SelfModulate = c;
            }
            if (row.State?.Label is { } state)
            {
                bool enemy = DiplomacyRules.IsEnemy(p, me);
                // Text::SetText(…, true): the key is translated
                state.Text = enemy ? row.TextInWar : row.TextFriendly;
                state.SelfModulate = enemy ? row.ColRed : row.ColGreen;
            }
        }
    }

    /// <summary>
    /// A change of the language (<c>TranslationServer.SetLocale</c>, Godot's <c>NOTIFICATION_TRANSLATION_CHANGED</c>) sets the
    /// player rows' names again at the next refresh, a key translated into the new language.
    /// </summary>
    public override void _Notification(int what)
    {
        if (what != NotificationTranslationChanged) return;
        foreach (var row in playerRows) row.ShownName = null;
    }

    static void Show(Control? c, bool visible)
    {
        if (c is not null && c.Visible != visible) c.Visible = visible;
    }

    /// <summary>
    /// <c>contGraphPlayers</c> and <c>graphPlayers</c> on page 0 with the curves <c>graph0..7</c> (<c>StatsGraphPlayers::LoadFromXml</c>
    /// S 006435c0; one per <c>graph&lt;i&gt;</c> of the layout, curve <c>i</c> slot <c>i</c>'s), the axis labels, the slider
    /// (<c>BindWidgets</c> S 00622380) and the filter.
    /// </summary>
    void BuildPlayerGraph(UiElement root, Control page)
    {
        var contElement = root.Child("contGraphPlayers");
        var cont = ui.Build(contElement, page, page.Size, "picture");
        var graphElement = root.Child("graphPlayers");
        var graph = ui.Build(graphElement, cont, cont.Size, "picture");
        for (int i = 0; graphElement.Child($"graph{i}").Exists; i++)
        {
            var curve = UiGraph.Make(ui, graphElement.Child($"graph{i}"), graph, graph.Size);
            curve.Visible = false;
            curves.Add(curve);
        }
        graphEnabled = Enumerable.Repeat(true, Math.Max(curves.Count, playerRows.Count)).ToArray();
        playerAxes = AxisLabels(graphElement, graph);
        if (cont.FindChild("timeScaling", true, false) is UiSlider slider)
            slider.ValueChanged += v => SetPlayerRange(StatisticsCurves.TimeRange(v));
        // filter is a ComboBoxNew (template comboboxSettings): the generic build made a plain node of it, which the combo box
        // takes the place of
        if (cont.FindChild("filter", true, false) is Control place && place.GetParent() is Control holder)
        {
            holder.RemoveChild(place);
            place.QueueFree();
            var combo = filter = ui.Build<UiCombo>(contElement.Child("filter"), holder, holder.Size);
            combo.PopupLayer = this;
            FilterBuilt(combo);
        }
    }

    /// <summary>
    /// <c>StatsGraph::SetTimeRange</c> S 0064bea0 (slot 34): nothing when unchanged; else stored, the labels rewritten and the
    /// curves rebuilt (S 00643590).
    /// </summary>
    void SetPlayerRange(int minutes)
    {
        if (minutes == range) return;
        range = minutes;
        RefreshTimeLabels(playerAxes, range);
        RefreshPlayerGraph(Shown());
    }

    /// <summary>
    /// <c>StatsGraphPlayers::SetStatisticCategory</c> S 00642d60 and the refresh (<c>OnButtonClick</c> S 00621910, a filter entry):
    /// the eight point lists emptied, the index stored. <paramref name="series"/> is the series' id; one no filter entry shows
    /// (<see cref="FilterSeries"/>) changes nothing.
    /// </summary>
    public void Choose(int series)
    {
        if (EntryOf(series) < 0)
        {
            // a mod's series before the match's series are known: chosen when they are, if the match has it
            if (filterListed is null && series >= layoutEntries) wanted = series;
            return;
        }
        foreach (var c in curves) c.ClearPoints();
        category = series;
        AskAnew();
        if (filter is not null && filter.Selected != EntryOf(series)) filter.Selected = EntryOf(series);
        RefreshPlayerGraph(Shown());
    }

    /// <summary>
    /// <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0 (hud-panels.md §3.1.4):
    /// <list type="number">
    /// <item><description>a curve shows when its switch is on and the player is listed (<c>StatisticsRules.Shows</c>);</description></item>
    /// <item><description>for each shown player with <c>n</c> samples of the category: with <c>n &gt; 1</c> the point list is resized
    /// to <c>n</c> and the maximum raised to the largest sample of the whole series; then the curve's place from its point
    /// list's size (<see cref="StatisticsCurves.Horizontal"/>) and its colour, the interface colour at the player's colour
    /// index;</description></item>
    /// <item><description>one maximum for all (1 when 0); the points of each shown curve (<see cref="StatisticsCurves.FillPoints"/>,
    /// <c>Graph::SetPoints</c>);</description></item>
    /// <item><description>the value labels (<c>SetValueAxisMax</c>).</description></item>
    /// </list>
    /// Nothing more when no player is shown. With no series of two or more samples the maximum stays the smallest integer: the
    /// labels show 0 and the curves keep their points.
    /// </summary>
    void RefreshPlayerGraph(StatisticsShown? answer)
    {
        // the filter's entries for the match's mod series; a graph whose series is no entry any more chose series 0 and asked anew
        if (answer is not null && RefreshFilterEntries(answer)) return;
        RefreshTimeLabels(playerAxes, range);
        if (!PlayerTable.IsSlot(local)) return;
        var me = players.Of(local);
        var shown = shownPlayers;
        shown.Clear();
        for (int i = 0; i < curves.Count; i++)
        {
            bool show = graphEnabled[i] && StatisticsRules.Shows(players.Of(i), me, map.MapType);
            curves[i].Visible = show;
            if (show) shown.Add(i);
        }
        // Publish a new snapshot only when the selection changes. A caller may still hold the old one.
        if (!SamePlayers(shown, ShownPlayers)) ShownPlayers = shown.ToArray();
        // the series are the answer's: none before the first answer of a question (the curves keep their points)
        if (shown.Count == 0 || answer is null || answer.Series.Length < curves.Count) return;
        int max = int.MinValue;
        foreach (int i in shown)
        {
            var series = answer.Series[i];
            var curve = curves[i];
            if (series.Length > 1)
            {
                curve.Resize(series.Length);
                max = Math.Max(max, series.Max());
            }
            var (scale, offset) = StatisticsCurves.Horizontal(curve.Points.Count, range, curve.Size.X);
            curve.SetHorizontal(scale, offset);
            curve.Colour = CurveColour(uiColours, colours.IndexOf(i));
        }
        foreach (int i in shown) SetCurvePoints(curves[i], answer.Series[i], max);
        playerAxes.SetMaximum(max);
    }

    static bool SamePlayers(List<int> shown, IReadOnlyList<int> previous)
    {
        if (shown.Count != previous.Count) return false;
        for (int i = 0; i < shown.Count; i++)
            if (shown[i] != previous[i]) return false;
        return true;
    }
}
