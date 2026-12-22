using System.Globalization;
using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// The free-game panel (<c>menufreegame.xml</c>, <c>nMenu::FreeGamePanel</c>; frontend-screens.md §2.2, §3.4), built from its
/// layout: the map preview with its start markers and the map chooser's button, the map's name, size and player count, the
/// options (start resources, win condition, fog of war), the eight player rows (the original's six and the remake's two; type, tribe, team, colour, start position)
/// and the buttons Leave and Start. Its state and rules are <see cref="FreeGameSetup"/>; the view shows them and turns the
/// player's clicks into its calls (<c>OnButtonClick</c> S 005e8050, <c>OnComboSelectionChanged</c> S 005e8200), each ending
/// with the row refresh (<c>PlayerRow_Refresh</c> S 005e7830) and the start button rule.
/// <para>
/// Left out: the row portraits (<c>avatar</c>, <c>nMenu::Avatar</c>) and the player previews; the player's own name in row 0
/// (the remake has no profile name yet, so it shows <c>!Player</c> as the original does for an empty one).
/// </para>
/// <para>
/// Added: a line of the mods the map brings and needs (<see cref="MapModsElement"/>; docs/remake/map-editor.md §6.1), whose tip says it whole.
/// A map that needs a mod the player does not have names it there and cannot be started.
/// </para>
/// <para>
/// Added: the remake's debug option <c>GodMode</c> (<see cref="GodModeElement"/>), which the original's layout does not have.
/// </para>
/// <para>
/// Added: the fourth start-resources level, hardcore (the campaign's diamond, <see cref="StartResourceLevels.Hardcore"/>), as
/// the combo's fourth entry <c>!LOBBY_MATCHMAKING_STARTRESOURCES_HARDCORE</c> through core.game's <c>patches/free-game.xml</c>.
/// </para>
/// </summary>
public sealed partial class FreeGamePanel : Control
{
    /// <summary>
    /// The panel's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menufreegame.xml";

    /// <summary>
    /// The rows' container names: the original's six (the name table S 0087f280) and the remake's seventh and eighth (core.game's
    /// <c>patches/free-game-rows.xml</c>).
    /// </summary>
    public static IReadOnlyList<string> RowNames { get; } =
        ["PlayerOne", "PlayerTwo", "PlayerThree", "PlayerFour", "PlayerFive", "PlayerSix", "PlayerSeven", "PlayerEight"];

    /// <summary>
    /// Row 0's first entry, the player, when the profile has no player name (S 005e8820; the original's only one).
    /// </summary>
    public const string PlayerEntry = "!Player";

    /// <summary>
    /// The tooltip of a tribe the map fixes (the remake's own, <see cref="FreeGameSetup.FixedTribe"/>; the lobby's rooms show it too).
    /// </summary>
    public const string FixedTribeTip = "!core.game.freegame.tribefixed";

    /// <summary>
    /// The panel's fade in and out (S 005de8e0, S 005e8050: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    sealed class Row
    {
        public UiCombo? Type, Tribe, Difficulty;
        public UiButton? Team, Colour, Hq;
        public Control? Blob;
        // the team button's emblems by team + 1 (team0 for none; TeamChildren): null where a team has none
        public Control?[] Teams = Array.Empty<Control?>();
        // the remake's slot column (SlotColumn): the mods' slot settings of the row's slot
        public SlotColumnRow? Column;
    }

    readonly UiBuilder ui = null!;
    readonly FreeGameSetup setup = null!;
    readonly Func<int, Color> palette = null!;
    readonly Func<string, (S2mMapOrError Map, byte[]? Preview)> load = null!;
    readonly Func<string, MapOutlook?> look = _ => null;
    Control? mapMods;
    Label? mapModsLine;
    MapOutlook? outlook;
    readonly Row[] rows = Enumerable.Range(0, FreeGameSetup.Rows).Select(_ => new Row()).ToArray();
    Control? dialog, preview;
    Label? mapName, mapSize, maxPlayer;
    UiCombo? resources, win, fog, god;
    UiButton? ready;
    readonly Label?[] markers = new Label?[8];
    Vector2 previewSize;
    Rect2? previewMapping;
    readonly int? bodySize;
    // the mods' victory conditions, entries of the win combo after the layout's own (the original's four)
    readonly IReadOnlyList<(string Name, string Title)> victories = Array.Empty<(string, string)>();
    int winEntries;
    readonly SlotColumn? column;
    readonly TeamEmblems emblems = TeamEmblems.Base;

    /// <summary>
    /// The name of a computer row's difficulty combo (core.game's <c>patches/ai-difficulty.xml</c>; <see cref="AiDifficulties"/>).
    /// </summary>
    public const string DifficultyName = "PlayerDifficulty";

    public FreeGamePanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="chooserLayout">the map chooser's layout (<see cref="SelectMapDialog.LayoutFile"/>)</param>
    /// <param name="setup">the panel's state</param>
    /// <param name="maps">the chooser's list</param>
    /// <param name="palette">the player colour of a colour index</param>
    /// <param name="load">reads a map package: its world part and its preview picture</param>
    /// <param name="bodySize">the size of the texts in no Garamond role (the layouts' <c>Body_Arial</c>, the original bitmap
    /// font's <c>size</c>); null keeps the theme's</param>
    /// <param name="victories">the victory conditions the mod set adds (<see cref="Core.Game.Victory.VictoryConditionNames.Added"/>),
    /// offered in the win condition combo after the original's four (a remake addition); none when null</param>
    /// <param name="look">what a map brings and needs of mods (<see cref="MapGate.Look(string)"/>); null: nothing is said of it</param>
    /// <param name="column">the mod set's slot settings, a control each in every row (<see cref="SlotColumn"/>, the remake's); null
    /// or empty: the rows are the original's</param>
    /// <param name="emblems">the team buttons' emblems (<see cref="TeamEmblems"/>); null: the original's six</param>
    public FreeGamePanel(UiBuilder ui, XDocument? layout, XDocument? chooserLayout, FreeGameSetup setup, IReadOnlyList<FreeGameMap> maps,
                         Func<int, Color> palette, Func<string, (S2mMapOrError, byte[]?)> load, int? bodySize = null,
                         IReadOnlyList<(string Name, string Title)>? victories = null, Func<string, MapOutlook?>? look = null,
                         SlotColumn? column = null, TeamEmblems? emblems = null)
    {
        if (emblems is not null) this.emblems = emblems;
        if (look is not null) this.look = look;
        this.column = column;
        layout = column?.Into(layout) ?? layout;
        this.bodySize = bodySize;
        if (victories is not null) this.victories = victories;
        this.ui = ui;
        this.setup = setup;
        this.palette = palette;
        this.load = load;
        Name = "FreeGamePanel";
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not null)
        {
            // the layout is the asset cache's: the remake's option goes into a copy
            layout = new XDocument(layout);
            layout.Root!.Element("Dialog")?.Element("GameSettingsPanel")?.Add(GodModeElement(), MapModsElement());
            TeamChildren(layout.Root!.Element(SlotColumn.RowTemplate)?.Element("PlayerTeam"), this.emblems);
        }
        if (layout?.Root is not { } root)
        {
            GD.PrintErr($"core.game.freegame: {LayoutFile} missing; no free-game panel");
            return;
        }
        Build(ui.Templates.Element(root));
        Chooser = new SelectMapDialog(ui, chooserLayout, maps, dialog ?? this, this.look);
        Chooser.MapChosen += path => SetMap(path);
        if (bodySize is { } size) PlainTexts(Chooser, size);
    }

    /// <summary>
    /// The remake's own option, not the original's: the local player's god mode (<see cref="FreeGameSetup.GodMode"/>, the match's
    /// <c>god</c>), a combo of the options' kind, built as <c>FogOfWar</c> is (template <c>MatchmakingCombobox</c>, 128 × 18,
    /// right-aligned 16 in, with a <c>Descriptor</c> label) and placed in the next slot of their column: the original's three
    /// options stand 48 apart at y 58, 106 and 154 of <c>GameSettingsPanel</c> (232 high), so this one at 202 ([known: data]
    /// <c>menufreegame.xml</c> <c>GameSettingsPanel</c> 460 × 232, options at −16 58 / 106 / 154, 128 × 18; y 202 is the remake's
    /// own placement, the original has no such element). Its label marks it as the remake's own.
    /// </summary>
    public static XElement GodModeElement() => new("GodMode",
        new XAttribute("controltype", "comboboxnew"), new XAttribute("template", "MatchmakingCombobox"), new XAttribute("size", "2"),
        new XAttribute("string0", "!core.game.freegame.godmode.off"), new XAttribute("string1", "!core.game.freegame.godmode.on"),
        new XElement("deployment", new XAttribute("alignx", "right"), new XAttribute("aligny", "top"), new XAttribute("offset", "-16 202"),
            new XAttribute("size", "128 18")),
        new XElement("description", new XAttribute("template", "Descriptor"), new XAttribute("content", "!core.game.freegame.godmode")));

    /// <summary>
    /// The team button's pictures from the emblems' table (<see cref="TeamEmblems"/>), in place of the layout's own <c>team1</c> ..
    /// <c>team6</c> (the original's six, as the table's base names them): <c>team&lt;t + 1&gt;</c> for each team <c>t</c> with an
    /// emblem, a hidden picture of its template (the template's own place in the button, as the layout's), before the button's
    /// text (core.game's <c>patches/team-numbers.xml</c>), which shows the number of a team without one. The layout's <c>team0</c>
    /// (no team: an empty picture) stays; a table whose emblem of no team is another than the original's gives it that template.
    /// </summary>
    public static void TeamChildren(XElement? team, TeamEmblems emblems)
    {
        if (team is null) return;
        foreach (var e in team.Elements().Where(e => TeamChildIndex(e.Name.LocalName) > 0).ToList()) e.Remove();
        var none = team.Element("team0");
        if (none is null)
        {
            none = new XElement("team0", new XAttribute("controltype", "picture"), new XAttribute("visible", "false"));
            team.AddFirst(none);
        }
        if (emblems.None != TeamEmblems.OriginalNone) none.SetAttributeValue("template", emblems.None);
        var made = new List<XElement>();
        for (int t = 0; t < emblems.Count; t++)
            if (emblems.Of(t) is { } template)
                made.Add(new XElement($"team{t + 1}", new XAttribute("controltype", "picture"), new XAttribute("visible", "false"),
                    new XAttribute("template", template)));
        none.AddAfterSelf(made);
    }

    // the number of a team button's child teamN, −1 for another child
    static int TeamChildIndex(string name) =>
        name.StartsWith("team", StringComparison.Ordinal) && int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int i) ? i : -1;

    /// <summary>
    /// The remake's own line of the map's mods, in the free ground under the map's picture and figures (<c>GameSettingsPanel</c> 460 × 232:
    /// <c>SelectMapButton</c> ends at y 168, <c>MaxPlayer</c> at 178, the options begin at x 316) [the placement is the remake's].
    /// </summary>
    public static XElement MapModsElement() => new("MapMods",
        new XAttribute("controltype", "label"),
        new XElement("deployment", new XAttribute("alignx", "left"), new XAttribute("aligny", "top"), new XAttribute("offset", "14 188"), new XAttribute("size", "288 34")));

    /// <summary>
    /// The map chooser, a dialog inside the panel (<c>BindWidgets</c> creates it on the widget <c>Dialog</c>).
    /// </summary>
    public SelectMapDialog? Chooser { get; }

    public FreeGameSetup Setup => setup;

    /// <summary>
    /// Start was pressed (with the start button rule met).
    /// </summary>
    public event Action? StartRequested;

    /// <summary>
    /// Leave or the close button was pressed.
    /// </summary>
    public event Action? LeaveRequested;

    /// <summary>
    /// The last map that failed to load, with its error; null when the shown map loaded.
    /// </summary>
    public string? MapError { get; private set; }

    void Build(UiElement root)
    {
        var rect = root.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        foreach (var child in root.Created()) ui.Build(child, this, rect.Size);
        dialog = Find("Dialog");
        var dialogElement = root.Child("Dialog");
        var settings = dialogElement.Child("GameSettingsPanel");
        // the descriptions above the three labels and the three combo boxes (template Descriptor)
        foreach (var name in new[] { "MapName", "MapSize", "MaxPlayer", "StartResources", "WinCondition", "FogOfWar", "GodMode" })
            if (Find(name) is { } c && settings.Child(name).Child("description") is { Exists: true } d)
            {
                var label = UiBuilder.Text(c, new UiText(d.Attr("content") ?? "", d.Attr("font"), UiLayout.Colour(d.Attr("color")),
                    d.Attr("align")?.ToLowerInvariant() ?? "left", Vector2.Zero, d.Pair("offset") ?? Vector2.Zero, false), centred: false);
                label.Name = "Description";
            }
        mapName = TextOf("MapName");
        mapSize = TextOf("MapSize");
        maxPlayer = TextOf("MaxPlayer");
        if (mapName is not null) mapName.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        mapMods = Find("MapMods");
        if (mapMods is not null)
        {
            // a text of two lines with an ellipsis, which the layouts' texts (one line at a point) do not have
            mapModsLine = new Label
            {
                Name = "Line", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis, MaxLinesVisible = 2,
            };
            UiFonts.StyleLayout(mapModsLine, "Body_Arial");
            mapModsLine.SetAnchorsPreset(LayoutPreset.FullRect);
            mapMods.AddChild(mapModsLine);
        }
        resources = Find("StartResources") as UiCombo;
        win = Find("WinCondition") as UiCombo;
        fog = Find("FogOfWar") as UiCombo;
        god = Find("GodMode") as UiCombo;
        if (resources is not null) resources.ItemSelected += i => Change(() => setup.StartResources = i);
        if (win is not null)
        {
            winEntries = win.Entries.Count;
            foreach (var (_, title) in victories) win.Add(title);
            win.ItemSelected += i => Change(() => ChooseWin(i));
        }
        if (fog is not null) fog.ItemSelected += i => Change(() => setup.FogOfWar = i);
        if (god is not null) god.ItemSelected += i => Change(() => setup.GodMode = i);
        preview = Find("MapPreview");
        var mapping = UiLayout.Numbers(settings.Child("MapPreviewFrame").Child("MapPreview").Child("shape").Attr("mapping"));
        if (mapping.Length == 4) previewMapping = new Rect2(mapping[0], mapping[1], mapping[2], mapping[3]);
        if (preview is not null)
        {
            previewSize = preview.Size;
            for (int i = 0; i < markers.Length; i++)
                if (preview.FindChild($"start{i}", false, false) is UiNode m) markers[i] = m.Label;
        }
        if (Find("SelectMapButton") is UiButton select) select.Pressed += OpenChooser;
        if (Find("LeaveButton") is UiButton leave) leave.Pressed += Leave;
        if (Find("closeButton") is UiButton close) close.Pressed += Leave;
        ready = Find("ReadyButton") as UiButton;
        if (ready is not null) ready.Pressed += Start;
        for (int r = 0; r < rows.Length; r++) BindRow(r);
        foreach (var c in new[] { resources, win, fog, god }.Concat(rows.SelectMany(x => new[] { x.Type, x.Tribe, x.Difficulty })))
            if (c is not null) c.PopupLayer = this;
        if (bodySize is { } size)
        {
            PlainTexts(this, size);
            foreach (var c in new[] { resources, win, fog, god }.Concat(rows.SelectMany(x => new[] { x.Type, x.Tribe, x.Difficulty })))
                if (c is not null) c.FontSize = size;
        }
    }


    /// <summary>
    /// Gives every label under <paramref name="node"/> without a type variation (a Garamond role has one) the font size.
    /// </summary>
    public static void PlainTexts(Node node, int size)
    {
        if (node is Label label && string.IsNullOrEmpty(label.ThemeTypeVariation)) label.AddThemeFontSizeOverride("font_size", size);
        foreach (var child in node.GetChildren()) PlainTexts(child, size);
    }

    void BindRow(int r)
    {
        if (Find(RowNames[r]) is not { } container) return;
        var row = rows[r];
        row.Type = container.FindChild("PlayerType", false, false) as UiCombo;
        row.Tribe = container.FindChild("PlayerTribe", false, false) as UiCombo;
        row.Team = container.FindChild("PlayerTeam", false, false) as UiButton;
        row.Colour = container.FindChild("PlayerColor", false, false) as UiButton;
        row.Hq = container.FindChild("PlayerHQ", false, false) as UiButton;
        row.Blob = row.Colour?.FindChild("PlayerColorBlob", false, false) as Control;
        if (row.Team is not null)
            row.Teams = Enumerable.Range(0, emblems.Count + 1).Select(i => row.Team.FindChild($"team{i}", false, false) as Control).ToArray();
        if (row.Type is not null)
        {
            row.Type.Clear();
            if (r == 0)
            {
                // the player, then the computer: a computer plays the row and the match is watched (the remake's own)
                row.Type.Add(PlayerEntry);
                foreach (var t in setup.WatchEntries) row.Type.Add(t);
            }
            else foreach (var t in setup.TypeEntries) row.Type.Add(t);
            row.Type.Selected = 0;
            row.Type.ItemSelected += i => Change(() => setup.SetType(r, i));
        }
        // a computer's difficulty (the remake's): the levels, then the offered profiles that are no level
        row.Difficulty = container.FindChild(DifficultyName, false, false) as UiCombo;
        if (row.Difficulty is not null)
        {
            row.Difficulty.Clear();
            foreach (var d in setup.Difficulties) row.Difficulty.Add(d.Text);
            row.Difficulty.ItemSelected += i => Change(() => setup.SetDifficulty(r, i));
        }
        if (row.Tribe is not null)
        {
            for (int t = row.Tribe.Entries.Count; t < setup.Tribes.Count; t++) row.Tribe.Add("!" + setup.Tribes[t]);
            row.Tribe.ItemSelected += i => Change(() => setup.SetTribe(r, i));
        }
        if (row.Team is not null) row.Team.Pressed += () => Change(() => setup.CycleTeam(r));
        if (row.Colour is not null) row.Colour.Pressed += () => Change(() => setup.CycleColour(r));
        if (row.Hq is not null) row.Hq.Pressed += () => Change(() => setup.CycleStart(r));
        row.Column = column?.Bind(container, () => setup.Slot(r).Values, (name, value) => Change(() => setup.SetValue(r, name, value)));
        if (row.Column is not null)
        {
            row.Column.PopupLayer = this;
            foreach (var c in row.Column.Controls)
                if (c is UiCombo combo) combo.PopupLayer = this;
            if (bodySize is { } size)
                foreach (var c in row.Column.Controls)
                    if (c is UiCombo combo) combo.FontSize = size;
        }
    }

    Control? Find(string name) => FindChild(name, true, false) as Control;

    Label? TextOf(string name) => Find(name) is UiNode n ? n.Label : null;

    // a click or a combo change of the player (ignored while the map chooser is open), then the refresh and the start rule
    void Change(Action change)
    {
        if (Chooser?.Visible == true) { Refresh(); return; }
        change();
        Refresh();
    }

    /// <summary>
    /// <c>SetMap</c> S 005e8410: reads the map, shows its name, size, player count and preview, and sets the rows from its
    /// slots (<see cref="FreeGameSetup.SetMap"/>).
    /// </summary>
    public bool SetMap(string path)
    {
        var (map, picture) = load(path);
        if (map.Map is not { } s2m)
        {
            MapError = $"{path}: {map.Error}";
            GD.PrintErr($"core.game.freegame: {MapError}");
            return false;
        }
        MapError = null;
        setup.SetMap(map.Path ?? path, s2m, map.Content);
        outlook = look(map.Path ?? path);
        foreach (var row in rows)
            if (row.Tribe is { } tribes)
            {
                tribes.Truncate(setup.Tribes.Count);
                foreach (var t in setup.MapTribes) tribes.Add(t.Text);
            }
        ShowMods();
        if (mapName is not null) mapName.Text = map.Title?.ShortTitle ?? path;
        if (mapSize is not null) mapSize.Text = $"{setup.Width} x {setup.Height}";
        if (maxPlayer is not null) maxPlayer.Text = $"{setup.StartPositions.Count}";
        ShowPreview(picture);
        Refresh();
        GD.Print($"core.game.freegame: map {setup.Map} ({setup.Width} x {setup.Height}, {setup.StartPositions.Count} start positions)");
        return true;
    }

    // the line of the map's mods, red where one is missing
    void ShowMods()
    {
        if (mapMods is null || mapModsLine is not { } label) return;
        label.Text = outlook?.Line ?? "";
        label.SelfModulate = outlook is { Refused: true } ? MissingModColour : Colors.White;
        mapMods.TooltipText = outlook?.Full ?? "";
        mapMods.MouseFilter = label.Text.Length > 0 ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        if (label.Text.Length > 0) GD.Print($"core.game.freegame: {label.Text}");
    }

    /// <summary>
    /// The colour of a line that names a missing mod.
    /// </summary>
    public static Color MissingModColour => new(1f, 0.45f, 0.4f, 1f);

    /// <summary>
    /// The start button works: the start rule holds (<see cref="FreeGameSetup.CanStart"/>) and no mod the map needs is missing.
    /// </summary>
    public bool CanStart => setup.CanStart && outlook is not { Refused: true };

    // UpdateMapPreviewImage S 005e7220: the package's picture in the preview's shape (its mapping, the inner 120 × 120 of 128)
    void ShowPreview(byte[]? png)
    {
        if (preview is null) return;
        var image = new Image();
        if (png is null || image.LoadPngFromBuffer(png) != Error.Ok) return;
        var texture = ImageTexture.CreateFromImage(image);
        // the preview's own shape (the template's frame picture) is replaced by the map's picture in the shape's mapping
        if (preview.GetNodeOrNull<Control>("Shape") is { } shape)
        {
            preview.RemoveChild(shape);
            shape.QueueFree();
        }
        var region = previewMapping ?? new Rect2(Vector2.Zero, texture.GetSize());
        var picture = new TextureRect
        {
            Name = "Shape", Texture = new AtlasTexture { Atlas = texture, Region = region, FilterClip = true },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        picture.SetAnchorsPreset(LayoutPreset.FullRect);
        preview.AddChild(picture);
        preview.MoveChild(picture, 0);
        preview.Visible = true;
    }

    /// <summary>
    /// Every row (<c>PlayerRow_Refresh</c> S 005e7830), the options, the start markers and the start button.
    /// </summary>
    public void Refresh()
    {
        for (int r = 0; r < rows.Length; r++) RefreshRow(r);
        if (resources is not null) resources.Selected = setup.StartResources;
        if (win is not null) win.Selected = WinEntry();
        // a watched match shows the whole map and has no player to make a god (the remake's own)
        if (fog is not null)
        {
            fog.Selected = setup.RevealsMap ? 1 : 0;
            fog.Enabled = !setup.Watching;
        }
        if (god is not null)
        {
            god.Selected = setup.GodMode;
            god.Enabled = !setup.Watching;
        }
        PlaceMarkers();
        if (ready is not null)
        {
            ready.Disabled = !CanStart;
            ready.Modulate = ready.Disabled ? new Color(0.5f, 0.5f, 0.5f, 1f) : Colors.White;
        }
    }

    void RefreshRow(int r)
    {
        var row = rows[r];
        var slot = setup.Slot(r);
        bool inRange = setup.InRange(r), active = setup.Active(r);
        if (row.Type is not null)
        {
            row.Type.Selected = setup.TypeEntry(r);
            row.Type.Enabled = inRange;
        }
        if (row.Tribe is not null)
        {
            row.Tribe.Selected = setup.TribeEntry(r);
            // a tribe the map fixes (map-editor.md §6) is shown and nobody's to change
            bool locked = setup.FixedTribe(r) is not null;
            row.Tribe.Enabled = active && !locked;
            row.Tribe.Tip = locked ? FixedTribeTip : null;
        }
        // the team's emblem, or its number in the button's text where it has none (TeamEmblems)
        for (int i = 0; i < row.Teams.Length; i++)
            if (row.Teams[i] is { } emblem) emblem.Visible = i == slot.Team + 1;
        if (row.Team?.Label is { } number)
        {
            number.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            number.Text = slot.Team + 1 < row.Teams.Length && row.Teams[slot.Team + 1] is not null ? "" : emblems.Look(slot.Team).Number;
        }
        if (row.Difficulty is not null)
        {
            row.Difficulty.Visible = setup.ShowsDifficulty(r);
            row.Difficulty.Selected = setup.DifficultyEntry(r);
        }
        var colour = palette(slot.Colour);
        if (row.Blob?.GetNodeOrNull<Control>("Shape") is { } blob) blob.SelfModulate = colour;
        if (row.Hq?.Label is { } hq)
        {
            hq.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            hq.Text = setup.StartOf(r) < 0 ? "?" : $"{setup.StartOf(r) + 1}";
            hq.SelfModulate = colour;
        }
        foreach (var b in new[] { row.Team, row.Colour, row.Hq })
            if (b is not null) b.Visible = active;
        if (row.Column is { } columnRow)
        {
            columnRow.Show(active, active, slot.Kind == SlotKind.Computer);
            columnRow.Refresh();
        }
    }

    // MapPreview_PlaceStartMarkers S 005e7cc0: marker i at the start position scaled into the preview (y from the bottom),
    // its number i + 1 in the colour of colour index i
    void PlaceMarkers()
    {
        var starts = setup.StartPositions;
        for (int i = 0; i < markers.Length; i++)
        {
            if (markers[i] is not { } label || label.GetParent() is not Control marker) continue;
            marker.Visible = i < starts.Count && setup.Width > 0 && setup.Height > 0;
            if (!marker.Visible) continue;
            var (x, y) = FreeGameSetup.MarkerAt(starts[i], setup.Width, setup.Height, previewSize.X, previewSize.Y);
            var at = new Vector2(x, y);
            marker.Position = at;
            label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            label.Text = $"{i + 1}";
            label.SelfModulate = palette(i);
        }
    }


    /// <summary>
    /// <c>SelectMapButton</c>: opens the map chooser.
    /// </summary>
    public void OpenChooser() => Chooser?.Open();

    /// <summary>
    /// <c>ReadyButton</c>: the start, when the start rule holds.
    /// </summary>
    public void Start()
    {
        if (Chooser?.Visible == true || !CanStart || setup.Map is null) return;
        StartRequested?.Invoke();
    }

    void Leave() => LeaveRequested?.Invoke();

    /// <summary>
    /// The player's choices through the panel's controls, for an unattended run (<c>core.game.freegame.row</c>): the kind's, the
    /// difficulty's (<paramref name="level"/>, an entry of <see cref="FreeGameSetup.Difficulties"/>) and the tribe's entries (−1
    /// leaves one), and presses of the team, colour and start buttons.
    /// </summary>
    public void ChangeRow(int row, int type, int tribe, int team, int colour, int hq, int level = -1)
    {
        if (row < 0 || row >= rows.Length) return;
        if (type >= 0) rows[row].Type?.Choose(type);
        if (level >= 0)
        {
            // the list is shown once the row is a computer's (the type's choice above refreshes the row)
            Refresh();
            if (rows[row].Difficulty is { Visible: true } difficulty) difficulty.Choose(level);
        }
        if (tribe >= 0) rows[row].Tribe?.Choose(tribe);
        for (int i = 0; i < team; i++) rows[row].Team?.EmitSignal(BaseButton.SignalName.Pressed);
        for (int i = 0; i < colour; i++) rows[row].Colour?.EmitSignal(BaseButton.SignalName.Pressed);
        for (int i = 0; i < hq; i++) rows[row].Hq?.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>
    /// The press of a row's opener of its slot column's rest (<c>core.game.freegame.row?more=true</c>).
    /// </summary>
    public void ToggleSlotRest(int row)
    {
        if (row >= 0 && row < rows.Length) rows[row].Column?.ToggleRest();
    }

    /// <summary>
    /// The slot column's control <paramref name="setting"/> of a row through the control (<c>core.game.freegame.row?setting=</c>):
    /// a combo's entry <paramref name="entry"/>, an edit field's <paramref name="text"/>.
    /// </summary>
    public void ChangeSlotSetting(int row, int setting, int entry, string? text)
    {
        if (row < 0 || row >= rows.Length || rows[row].Column is not { } c || setting < 0 || setting >= c.Controls.Count) return;
        switch (c.Controls[setting])
        {
            case UiCombo combo when entry >= 0:
                combo.Choose(entry);
                break;
            case UiEdit edit when text is not null:
                edit.SetText(text);
                break;
        }
    }

    // an entry of the win combo: the original's win condition number, or a mod's condition by its name (endless by the number,
    // which the chosen condition takes the place of)
    void ChooseWin(int entry)
    {
        bool added = entry >= winEntries && entry - winEntries < victories.Count;
        setup.WinCondition = added ? 0 : entry;
        setup.Victory = added ? victories[entry - winEntries].Name : null;
    }

    int WinEntry()
    {
        for (int i = 0; i < victories.Count; i++)
            if (victories[i].Name == setup.Victory) return winEntries + i;
        return setup.WinCondition;
    }

    /// <summary>
    /// The three options and the remake's god mode through their combo boxes (−1 leaves one).
    /// </summary>
    public void ChangeOptions(int startResources, int winCondition, int fogOfWar, int godMode = -1)
    {
        if (startResources >= 0) resources?.Choose(startResources);
        if (winCondition >= 0) win?.Choose(winCondition);
        if (fogOfWar >= 0) fog?.Choose(fogOfWar);
        if (godMode >= 0) god?.Choose(godMode);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        // the layout's hotkeys: Esc (LeaveButton; the chooser's closeButton first), Enter (ReadyButton), m (SelectMapButton)
        // each key clicks its button while it is shown and enabled (HandleHotkey S 0049ffc0): uiClick0 first
        bool chooser = Chooser?.Visible == true;
        switch (key.Keycode)
        {
            case Key.Escape:
                Sadk.Presentation.Audio.UiSounds.HotkeyClick((chooser ? Chooser!.FindChild("closeButton", true, false) : Find("LeaveButton")) as BaseButton);
                if (chooser) Chooser!.Abort();
                else Leave();
                break;
            case Key.Enter or Key.KpEnter:
                Sadk.Presentation.Audio.UiSounds.HotkeyClick((chooser ? Chooser!.FindChild("OkayButton", true, false) : Find("ReadyButton")) as BaseButton);
                if (chooser) Chooser!.Confirm();
                else Start();
                break;
            case Key.M when !chooser:
                Sadk.Presentation.Audio.UiSounds.HotkeyClick(Find("SelectMapButton") as BaseButton);
                OpenChooser();
                break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}

/// <summary>
/// A map package as the panel reads it: its logical path, its world part (null with an error) and its chooser entry.
/// </summary>
public sealed record S2mMapOrError(string? Path, Sadk.Formats.Map.S2mMap? Map, FreeGameMap? Title, string? Error = null)
{
    /// <summary>
    /// What the map notes of its mods' content.
    /// </summary>
    public MapContent Content { get; init; } = MapContent.None;
}
