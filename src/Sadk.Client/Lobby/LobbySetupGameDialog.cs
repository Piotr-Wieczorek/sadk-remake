using System.Xml.Linq;
using Godot;
using Sadk.Formats.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Text;
using Sadk.Session.Net;
using Core.Game.Map;
using Core.Game.Rendering.FreeGame;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Pre-game multiplayer room dialog built from <c>lobby/ui/layout/lobbySetupGameDialog.xml</c>
/// (<c>LobbyMenu::SetupGameDialog</c> S 004549b0; <c>docs/sim/match-setup-room.md</c> §2.1, §3.4–§3.6):
/// pure view/editor of a live <see cref="NetSession"/> (<see cref="SessionDescription"/>), with map preview and start
/// markers, map picker (<see cref="LobbySelectMapDialog"/>), password editor (<see cref="LobbySetPasswordDialog"/>),
/// settings drop-downs, eight player rows (the original's six and the remake's two, <see cref="RoomRows"/>), Ready and Leave.
/// </summary>
public sealed partial class LobbySetupGameDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbySetupGameDialog.xml";

    // Original room colour swatches (S 0087a958; docs/sim/match-setup-room.md §2.6), shown only without a palette: they are not the
    // colours the match draws (see Swatch)
    static readonly Color[] RoomColours =
    {
        new(0f, 0f, 1f, 1f),
        new(1f, 0f, 0f, 1f),
        new(0f, 1f, 0f, 1f),
        new(1f, 1f, 0f, 1f),
        new(1f, 1f, 1f, 1f),
        new(0f, 0.4f, 0.4f, 1f),
        new(1f, 0f, 1f, 1f),
        new(0.1f, 0.7f, 0.7f, 1f),
    };

    /// <summary>
    /// The kind combo's entry of a computer seat (<see cref="FreeGameSetup.AiEntry"/>, as the free game's); its difficulty
    /// is the row's own list (<see cref="AiDifficulties"/>). The original's host combo lists the three levels in its place
    /// (<c>PopulatePlayerTypeMenu</c> S 004550f0).
    /// </summary>
    public const string AiEntry = FreeGameSetup.AiEntry;

    sealed class RowWidgets
    {
        public Label? Status, WayIn, NotAvailable;
        public UiCombo? Type, Tribe, Difficulty;
        public UiButton? Team, Colour, Hq;
        public TextureRect? TeamIcon;
        public Control? ColourBlob;
        // the remake's slot column (FreeGame.SlotColumn): the mods' slot settings of the slot
        public SlotColumnRow? Column;
        public List<SlotKindNet> TypeChoices { get; } = new();
    }

    /// <summary>
    /// The player rows of the layout (<see cref="RoomRows.Names"/>: the original's six of <c>lobbySetupGameDialog.xml</c> and the
    /// remake's seventh and eighth of core.game's <c>patches/lobby-rows.xml</c>), one per slot a session can have
    /// (<see cref="SessionDescription.MaxSlots"/>). A layout without a row (a mod's that replaced them) leaves its slot unshown.
    /// </summary>
    public static int Rows => RoomRows.Count;

    readonly RowWidgets[] rows = Enumerable.Range(0, Rows).Select(_ => new RowWidgets()).ToArray();
    // what a row past the description's slots shows: a cleared slot, the original's slot a map does not have (RoomRows.Shows)
    static readonly SessionSlot Unshown = ClearedSlot();
    // the team emblems' pictures by template (TeamEmblems), made when first shown
    readonly Dictionary<string, AtlasTexture?> teamIcons = new(StringComparer.Ordinal);
    readonly UiBuilder? ui;
    // the computer seats' difficulty list of the registry it was made for (AiDifficulties)
    (Sadk.Engine.Registry.Registry Registry, IReadOnlyList<AiDifficulty> List)? difficulties;
    // the seats whose stored AI profile the list does not offer, said once in the log
    readonly HashSet<(int Slot, string Profile)> hiddenSaid = new();
    readonly Label?[] markers = new Label?[8];
    readonly IReadOnlyList<FreeGameMap> maps = Array.Empty<FreeGameMap>();
    readonly Func<string, (S2mMap? Map, byte[]? Preview)> loadMap = _ => (null, null);
    readonly RoomEntry? entry;
    readonly SlotColumn? column;

    Control? preview;
    Rect2? previewMapping;
    Label? mapNameLabel, mapSizeLabel, maxPlayerLabel, statusLabel;
    UiButton? selectMapButton, loadSaveButton, betButton, privateButton, minimizeButton, leaveButton, readyButton;
    UiCombo? resourcesCombo, winCombo, fogCombo, rankedCombo;
    LobbySelectMapDialog? selectMapDialog;
    Hud.LoadSavePanel? savePicker;
    // the save the host chose, until its map is the room's (SetMap)
    (string Name, byte[] Plain, Sadk.Engine.Simulation.MatchSetup Setup, int Tick, string MapPath, string Path)? pendingSave;

    /// <summary>
    /// The file of the save the host chose for a room on <paramref name="mapPath"/> that is not open yet (<see cref="ChooseSave"/>): when
    /// the map needs another mod set the overlay opens again in it and chooses the save there once the room is open, so the choice
    /// is kept. Null when no save waits for that map.
    /// </summary>
    public string? PendingSaveFor(string mapPath) =>
        pendingSave is { } s && string.Equals(s.MapPath, mapPath, StringComparison.OrdinalIgnoreCase) ? s.Path : null;
    LobbySetPasswordDialog? setPasswordDialog;

    NetSession? session;
    string currentPasswordText = "";
    string previewedMapName = "";
    S2mMap? previewedMap;
    IReadOnlyDictionary<int, int> fixedTribes = new Dictionary<int, int>();
    bool refreshing;

    public LobbySetupGameDialog() { }

    public LobbySetupGameDialog(
        UiBuilder ui,
        XDocument? layout,
        XDocument? selectMapLayout,
        XDocument? setPasswordLayout,
        IReadOnlyList<FreeGameMap> maps,
        Func<string, (S2mMap? Map, byte[]? Preview)> loadMap,
        int? bodySize = null,
        RoomEntry? entry = null,
        SlotColumn? column = null)
    {
        this.entry = entry;
        this.column = column;
        // the mods' slot settings in every row (the remake's; the rows are the original's without any)
        layout = column?.Into(layout) ?? layout;
        this.maps = maps;
        this.loadMap = loadMap;

        Name = "LobbySetupGameDialog";
        MouseFilter = MouseFilterEnum.Ignore;

        var (dialog, dialogEl) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null)
        {
            GD.PrintErr($"core.game.lobby: {LayoutFile} missing; cannot build room dialog");
            return;
        }

        this.ui = ui;

        var settingsEl = dialogEl?.Child("GameSettingsPanel");
        var settingsPanel = dialog.FindChild("GameSettingsPanel", true, false) as Control;
        if (settingsPanel is not null && settingsEl is { Exists: true })
        {
            foreach (var name in new[] { "MapName", "MapSize", "MaxPlayer", "StartResources", "WinCondition", "FogOfWar", "RankedGame" })
                AttachSettingsDescription(settingsPanel, settingsEl, name);
        }

        mapNameLabel = LabelOf(dialog, "MapName");
        mapSizeLabel = LabelOf(dialog, "MapSize");
        maxPlayerLabel = LabelOf(dialog, "MaxPlayer");
        if (mapNameLabel is not null) mapNameLabel.AutoTranslateMode = AutoTranslateModeEnum.Disabled;

        selectMapButton = dialog.FindChild("SelectMapButton", true, false) as UiButton;
        betButton = dialog.FindChild("BetGame", true, false) as UiButton;
        privateButton = dialog.FindChild("PrivateGame", true, false) as UiButton;
        resourcesCombo = dialog.FindChild("StartResources", true, false) as UiCombo;
        winCombo = dialog.FindChild("WinCondition", true, false) as UiCombo;
        fogCombo = dialog.FindChild("FogOfWar", true, false) as UiCombo;
        rankedCombo = dialog.FindChild("RankedGame", true, false) as UiCombo;
        minimizeButton = dialog.FindChild("MinimizeButton", true, false) as UiButton;
        leaveButton = dialog.FindChild("LeaveButton", true, false) as UiButton;
        readyButton = dialog.FindChild("ReadyButton", true, false) as UiButton;

        preview = dialog.FindChild("MapPreview", true, false) as Control;
        if (preview is not null)
        {
            var mapping = settingsEl is { Exists: true }
                ? UiLayout.Numbers(settingsEl.Child("MapPreviewFrame").Child("MapPreview").Child("shape").Attr("mapping"))
                : Array.Empty<float>();
            if (mapping.Length == 4) previewMapping = new Rect2(mapping[0], mapping[1], mapping[2], mapping[3]);
            for (int i = 0; i < markers.Length; i++)
                if (preview.FindChild($"start{i}", false, false) is UiNode m) markers[i] = m.Label;
        }

        if (selectMapButton is not null) selectMapButton.Pressed += () => selectMapDialog?.Open();
        // the remake's: a save instead of a map (docs/remake/multiplayer.md §9; the button is core.game's patch of the layout)
        loadSaveButton = dialog.FindChild("LoadSaveButton", true, false) as UiButton;
        if (loadSaveButton is not null) loadSaveButton.Pressed += () => savePicker?.Toggle();
        if (privateButton is not null) privateButton.Pressed += () => setPasswordDialog?.Open(currentPasswordText);
        // No 3D village wallet or minimize-to-village target in direct browser mode
        if (betButton is not null) LobbyDialogHelper.SetButtonEnabled(betButton, false);
        if (minimizeButton is not null) LobbyDialogHelper.SetButtonEnabled(minimizeButton, false);
        if (leaveButton is not null) leaveButton.Pressed += () => LeaveRequested?.Invoke();
        if (readyButton is not null) readyButton.Pressed += OnReadyClicked;

        foreach (var combo in new[] { resourcesCombo, winCombo, fogCombo, rankedCombo })
        {
            if (combo is null) continue;
            combo.PopupLayer = this;
            if (bodySize is { } fs) combo.FontSize = fs;
            combo.ItemSelected += _ => ApplySettingsFromCombos();
        }

        for (int i = 0; i < rows.Length; i++)
            BindRow(dialog, i, bodySize);

        // Status line above bottom buttons
        statusLabel = new Label
        {
            Name = "Status",
            Position = new Vector2(32, dialog.Size.Y - 82),
            Size = new Vector2(Math.Max(100, dialog.Size.X - 64), 22),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Pass,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        UiFonts.StyleLayout(statusLabel, "Body_Arial");
        if (bodySize is { } bfs) statusLabel.AddThemeFontSizeOverride("font_size", bfs);
        dialog.AddChild(statusLabel);

        selectMapDialog = new LobbySelectMapDialog(ui, selectMapLayout, maps, bodySize, entry is null ? null : entry.Look);
        selectMapDialog.MapChosen += map =>
        {
            if (session is { IsHost: true }) MapRequested?.Invoke(map);
        };
        AddChild(selectMapDialog);

        setPasswordDialog = new LobbySetPasswordDialog(ui, setPasswordLayout, bodySize);
        setPasswordDialog.PasswordChanged += OnPasswordChanged;
        AddChild(setPasswordDialog);
    }

    /// <summary>Raised when the player clicks Leave (or Esc).</summary>
    public event Action? LeaveRequested;

    /// <summary>Raised on the host after any room setting/slot edit so the lobby entry (<c>177 ChangeGameServer</c>) updates.</summary>
    public event Action? HostRoomChanged;

    /// <summary>
    /// The host chose another map: the overlay lets the room in there (<see cref="RoomEntry.Host"/>) and then sets it
    /// (<see cref="SetMap"/>).
    /// </summary>
    public event Action<FreeGameMap>? MapRequested;

    /// <summary>
    /// The host's room password, empty for none.
    /// </summary>
    public string Password => currentPasswordText;

    /// <summary>True when this host currently has a non-empty room password set.</summary>
    public bool HasPassword => !string.IsNullOrEmpty(currentPasswordText);

    /// <summary>
    /// The mod set's registry: names the tribes a map fixes (<see cref="RoomTribes"/>). Without it none is shown as fixed.
    /// </summary>
    public Sadk.Engine.Registry.Registry? Registry { get; set; }

    /// <summary>
    /// The players' colours (<see cref="PlayerPalette"/>): the colour button cycles through them and shows each as the match draws
    /// it (its world colour, as the free game's). Without it the room has the original's eight swatches.
    /// </summary>
    public PlayerPalette? Palette { get; set; }

    /// <summary>
    /// The team buttons' emblems (<see cref="TeamEmblems"/>): a team without one shows its number. The original's six by default.
    /// </summary>
    public TeamEmblems Emblems { get; set; } = TeamEmblems.Base;

    /// <summary>
    /// A computer seat's difficulty list (<see cref="AiDifficulties"/>): the mod set's levels, then its offered profiles that are no
    /// level; none without a registry.
    /// </summary>
    IReadOnlyList<AiDifficulty> Difficulties()
    {
        if (Registry is not { } registry) return [];
        if (difficulties is not { } d || d.Registry != registry) difficulties = d = (registry, AiDifficulties.Of(registry));
        return d.List;
    }

    public override void _EnterTree() => Refresh();

    // the emblem at its template's place in the team button (the template's deployment: 24 x 24 centred), as the free game's
    // team pictures stand by their templates; the room's own PlayerTeamIcon has no size in its layout, so the emblem would not
    // show at all
    void PlaceTeamIcon(TextureRect icon, UiButton button, string template)
    {
        // the template's place needs the screen: a room bound before the dialog is in the tree places its emblems when it enters
        if (!IsInsideTree() || ui?.Templates.Template(template) is not { Exists: true } t || icon.GetParent() is not Control host) return;
        var rect = t.Rect(button.Size, GetViewportRect().Size);
        if (rect.Size.X <= 0 || rect.Size.Y <= 0) return;
        host.Position = rect.Position;
        host.Size = rect.Size;
        icon.Position = Vector2.Zero;
        icon.Size = rect.Size;
    }

    // an emblem's picture by its template (templates.xml), null for none
    AtlasTexture? TeamIcon(string template)
    {
        if (teamIcons.TryGetValue(template, out var icon)) return icon;
        var shape = ui?.Templates.Template(template)?.Child("shape");
        icon = shape is { Exists: true } ? ui!.Picture(shape.Attr("texture"), shape.Attr("mapping")) : null;
        teamIcons[template] = icon;
        return icon;
    }

    /// <summary>
    /// The remake's save picker of the room (docs/remake/multiplayer.md §9): the load panel of the match's menu
    /// (<c>menuLoadSave.xml</c>, <see cref="Hud.LoadSavePanel"/>) over the player's saves folder, opened by the room's
    /// <c>LoadSaveButton</c>; the host's choice starts the room from that save (<see cref="ChooseSave"/>).
    /// </summary>
    public void AttachSavePicker(UiBuilder ui, XDocument? layout)
    {
        if (savePicker is not null || layout is null) return;
        savePicker = new Hud.LoadSavePanel(ui, layout, () => CurrentMatch.SaveFolder);
        savePicker.LoadRequested += path =>
        {
            savePicker.HideNow();
            ChooseSave(path);
        };
        AddChild(savePicker);
    }

    /// <summary>
    /// The host starts the room from a save (docs/remake/multiplayer.md §9): the save's map becomes the room's the way a chosen map
    /// does (<see cref="MapRequested"/>, the overlay's room entry, then <see cref="SetMap"/>), and with it the room takes the save's
    /// humans as its slots (<see cref="NetSession.SetRoomSave"/>). A save of a map the player does not have, or one of the original's
    /// (no setup), is refused with a line in the status.
    /// </summary>
    public void ChooseSave(string path)
    {
        if (session is not { IsHost: true }) return;
        try
        {
            var plain = Sadk.Engine.Simulation.SaveGame.ReadPlain(path);
            var (setup, _) = Sadk.Engine.Simulation.SaveGame.ReadStartOf(plain);
            if (setup?.Map is not { } mapRef)
            {
                SetStatus(Locale.Fetch("!core.game.lobby.loadsave.nosetup"), isError: true);
                return;
            }
            var map = maps.FirstOrDefault(m => string.Equals(m.Path, mapRef.Path, StringComparison.OrdinalIgnoreCase));
            if (map is null)
            {
                SetStatus(Locale.Format("!core.game.lobby.loadsave.nomap", mapRef.Path), isError: true);
                return;
            }
            int tick = Registry is { } registry ? Sadk.Engine.Simulation.SaveGame.Parse(plain, registry).Tick : 0;
            pendingSave = (Path.GetFileNameWithoutExtension(path), plain, setup, tick, map.Path, path);
            MapRequested?.Invoke(map);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Sadk.Engine.Simulation.SaveFormatException)
        {
            SetStatus(Locale.Format("!core.game.lobby.loadsave.failed", e.Message), isError: true);
        }
    }

    /// <summary>
    /// The room's save by its name in the saves folder (<c>core.game.lan.room?save=</c>, unattended runs).
    /// </summary>
    public void TriggerSave(string name)
    {
        if (Sadk.Engine.Simulation.SaveGame.Find(CurrentMatch.SaveFolder, name) is { } path) ChooseSave(path);
        else SetStatus(Locale.Format("!core.game.lobby.loadsave.failed", name), isError: true);
    }

    /// <summary>
    /// The Load save button's press (<c>core.game.lan.room?picker=true</c>, unattended runs).
    /// </summary>
    public void TogglePicker() => savePicker?.Toggle();

    /// <summary>
    /// The nation a player starts the room with: the original's room tribe 0's (<c>EventUserInformation +0x4c</c>, Bavarian), -1
    /// without a registry.
    /// </summary>
    public int DefaultNation => Registry is { } registry ? RoomTribes.NationOf(registry, 0) : -1;

    public void BindSession(NetSession? netSession)
    {
        session = netSession;
        currentPasswordText = "";
        previewedMapName = "";
        previewedMap = null;
        fixedTribes = new Dictionary<int, int>();
        if (privateButton?.Label is { } pl) pl.Text = "";
        Refresh();
    }

    public void SetStatus(string text, bool isError = false)
    {
        if (statusLabel is null) return;
        statusLabel.Text = statusLabel.TooltipText = text;
        statusLabel.SelfModulate = isError ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(0.95f, 0.92f, 0.78f, 1f);
    }

    /// <summary>
    /// The password of a room that opened with one (<see cref="RoomSettings"/>).
    /// </summary>
    public void ShowPassword(string password)
    {
        currentPasswordText = password;
        if (privateButton?.Label is { } label) label.Text = password;
    }

    /// <summary>
    /// The room's map list and its choice (<c>core.game.lan.room?map=</c>, unattended runs).
    /// </summary>
    public void TriggerMap(string map)
    {
        if (maps.FirstOrDefault(m => string.Equals(m.Path, map, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Name, map, StringComparison.OrdinalIgnoreCase)) is { } found)
            MapRequested?.Invoke(found);
    }

    /// <summary>Refreshes every widget in the dialog from the bound <see cref="NetSession.Description"/>.</summary>
    public void Refresh()
    {
        if (session is null) return;
        refreshing = true;
        try
        {
            var desc = session.Description;
            bool isHost = session.IsHost;
            int ownSlot = session.LocalSlot;

            RefreshSettings(desc, isHost);
            for (int i = 0; i < rows.Length; i++)
                RefreshRow(i, desc, isHost, ownSlot);
            RefreshReadyAndStart(desc, isHost);
        }
        finally
        {
            refreshing = false;
        }
        // the host gives a seat whose stored profile the list does not offer its level (RefreshRow said so in the log)
        if (session is { IsHost: true } host && host.Description.Save is null)
            for (int i = 0; i < rows.Length && i < host.Description.Slots.Length; i++)
            {
                var slot = host.Description.Slots[i];
                if (!RoomRows.Shows(host.Description, i) || slot.Kind != SlotKindNet.Ai || ProfileOf(slot) is not { Length: > 0 } profile) continue;
                AiDifficulties.EntryOf(Difficulties(), Registry, slot.AiLevel, profile, out bool hidden);
                if (hidden && host.SetSlotValues(i, slot.Values.Where(v => v.Name != AiDifficulties.Setting))) HostRoomChanged?.Invoke();
            }
    }

    // a seat's chosen AI profile (core.game's slot value; AiDifficulties.Setting), null for none
    static string? ProfileOf(SessionSlot slot)
    {
        foreach (var (name, value) in slot.Values)
            if (name == AiDifficulties.Setting) return value;
        return null;
    }

    void BindRow(Control dialog, int slotIndex, int? bodySize)
    {
        if (dialog.FindChild(RoomRows.Names[slotIndex], true, false) is not Control container) return;
        var row = rows[slotIndex];
        row.Status = LabelOf(container, "PlayerStatus");
        row.WayIn = LabelOf(container, "PlayerWayIn");
        if (row.WayIn is not null) row.WayIn.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        row.NotAvailable = LabelOf(container, "NotAvailable");
        if (row.Status is not null) row.Status.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        row.Type = container.FindChild("PlayerType", false, false) as UiCombo;
        row.Tribe = container.FindChild("PlayerTribe", false, false) as UiCombo;
        row.Team = container.FindChild("PlayerTeam", false, false) as UiButton;
        row.Hq = container.FindChild("PlayerHQ", false, false) as UiButton;
        row.Colour = container.FindChild("PlayerColor", false, false) as UiButton;
        row.ColourBlob = row.Colour?.FindChild("PlayerColorBlob", false, false) as Control;

        if (row.Team?.FindChild("PlayerTeamIcon", false, false) is Control teamIconHost)
            row.TeamIcon = teamIconHost.GetNodeOrNull<TextureRect>("Shape");

        if (row.Type is not null)
        {
            row.Type.PopupLayer = this;
            if (bodySize is { } fs) row.Type.FontSize = fs;
            row.Type.ItemSelected += idx => OnPlayerTypeSelected(slotIndex, idx);
        }
        // a computer's difficulty (the remake's, core.game's patches/ai-difficulty.xml)
        row.Difficulty = container.FindChild(FreeGamePanel.DifficultyName, false, false) as UiCombo;
        if (row.Difficulty is not null)
        {
            row.Difficulty.PopupLayer = this;
            if (bodySize is { } fs) row.Difficulty.FontSize = fs;
            row.Difficulty.ItemSelected += idx => OnDifficultySelected(slotIndex, idx);
        }
        if (row.Tribe is not null)
        {
            row.Tribe.PopupLayer = this;
            if (bodySize is { } fs) row.Tribe.FontSize = fs;
            row.Tribe.Clear();
            foreach (var (text, _) in RoomTribes.Entries(Registry)) row.Tribe.Add(text);
            row.Tribe.ItemSelected += idx => OnPlayerTribeSelected(slotIndex, idx);
        }
        if (row.Team is not null) row.Team.Pressed += () => CycleTeam(slotIndex);
        if (row.Hq is not null) row.Hq.Pressed += () => CycleStart(slotIndex);
        if (row.Colour is not null) row.Colour.Pressed += () => CycleColour(slotIndex);
        row.Column = column?.Bind(container, () => SlotValuesOf(slotIndex), (name, value) => SetSlotValue(slotIndex, name, value));
        if (row.Column is not null) row.Column.PopupLayer = this;
        foreach (var c in row.Column?.Controls ?? [])
            if (c is UiCombo combo)
            {
                combo.PopupLayer = this;
                if (bodySize is { } fs) combo.FontSize = fs;
            }
    }

    // the slot's values as the session's description holds them (the slot column's)
    IReadOnlyDictionary<string, string> SlotValuesOf(int slotIndex) =>
        session is { } s && slotIndex < s.Description.Slots.Length
            ? s.Description.Slots[slotIndex].Values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal)
            : new Dictionary<string, string>();

    // a slot setting of the slot column: a player's own slot goes to the host (NetSession.SendSlotValues), the host sets any
    // slot's (SetSlotValues, a computer's too); the slot's other values are kept
    void SetSlotValue(int slotIndex, string name, string? value)
    {
        if (refreshing || session is null || !RoomRows.Shows(session.Description, slotIndex)) return;
        var values = SlotValuesOf(slotIndex).Where(v => v.Key != name).Select(v => (v.Key, v.Value)).ToList();
        if (value is not null) values.Add((name, value));
        if (session.IsHost)
        {
            if (session.SetSlotValues(slotIndex, values)) HostRoomChanged?.Invoke();
        }
        else if (slotIndex == session.LocalSlot) session.SendSlotValues(values);
        Refresh();
    }

    void RefreshSettings(SessionDescription desc, bool isHost)
    {
        if (!string.IsNullOrEmpty(desc.MapName) && !string.Equals(previewedMapName, desc.MapName, StringComparison.OrdinalIgnoreCase))
            LoadPreview(desc.MapName);

        if (mapNameLabel is not null)
        {
            string title = Locale.Localize(desc.MapName);
            int paren = title.IndexOf('(');
            if (paren > 0) title = title[..paren].TrimEnd();
            // a room's save: its name over the map's (§9)
            mapNameLabel.Text = desc.Save is { } save ? save.Name : title;
            mapNameLabel.TooltipText = desc.Save is { } shown ? Locale.Format("!core.game.lobby.savetip", shown.Name, title, shown.Players.Count(p => !p.Human)) : "";
        }
        if (mapSizeLabel is not null)
            mapSizeLabel.Text = previewedMap is not null ? $"{previewedMap.Width} x {previewedMap.Height}" : "";
        if (maxPlayerLabel is not null)
            maxPlayerLabel.Text = desc.MaxPlayers.ToString();

        // a room's save holds its start resources, win condition and fog in its world: not changed in the room (§9)
        bool settings = isHost && desc.Save is null;
        if (resourcesCombo is not null)
        {
            resourcesCombo.Selected = Math.Clamp((int)desc.StartResources, 0, Math.Max(0, resourcesCombo.Entries.Count - 1));
            resourcesCombo.Enabled = settings;
        }
        if (winCombo is not null)
        {
            winCombo.Selected = Math.Clamp(desc.WinCondition - 1, 0, Math.Max(0, winCombo.Entries.Count - 1));
            winCombo.Enabled = settings;
        }
        if (fogCombo is not null)
        {
            fogCombo.Selected = Math.Clamp((int)desc.FogOfWar, 0, Math.Max(0, fogCombo.Entries.Count - 1));
            fogCombo.Enabled = settings;
        }
        if (rankedCombo is not null)
        {
            rankedCombo.Selected = desc.RankedGame != 0 ? 1 : 0;
            rankedCombo.Enabled = isHost && desc.MaxPlayers == 2 && desc.CountConnectedHumans() == 2;
        }
        if (betButton?.Label is { } bl) bl.Text = desc.Wager.ToString();

        LobbyDialogHelper.SetButtonEnabled(selectMapButton, isHost);
        LobbyDialogHelper.SetButtonEnabled(loadSaveButton, isHost && savePicker is not null);
        LobbyDialogHelper.SetButtonEnabled(privateButton, isHost);
        if (!isHost && privateButton?.Label is { } pl) pl.Text = Locale.Localize("!DUMMY_PASSWORD_STARS");
    }

    // the remake's: over the ready state (core.game's patches/lobby-wayin.xml), how a joined player came in to the host (its own network, direct, punched, relayed;
    // NetSession.WayInOf, docs/remake/multiplayer.md §3); nothing for the host's row, a computer's and while it is not known
    string WayIn(SessionSlot slot) =>
        slot.Kind == SlotKindNet.Human && session?.WayInOf(slot.Owner) is { } way and not LinkPath.Unknown
            ? Locale.Localize(Core.Game.Rendering.Hud.NetInfoLines.WayKey(way)) : "";

    void RefreshRow(int i, SessionDescription desc, bool isHost, int ownSlot)
    {
        var row = rows[i];
        // a row past the description's slots (a room of six has no seventh) shows as one the map does not have
        var slot = i < desc.Slots.Length ? desc.Slots[i] : Unshown;
        bool inRange = RoomRows.Shows(desc, i);
        bool isOwn = i == ownSlot;
        bool active = inRange && slot.Kind is SlotKindNet.Human or SlotKindNet.Ai;
        bool canEdit = isOwn || (isHost && slot.Kind == SlotKindNet.Ai);

        // Status / NotAvailable
        if (row.NotAvailable?.GetParent() is Control naParent) naParent.Visible = !inRange;
        if (row.Status?.GetParent() is Control stParent) stParent.Visible = inRange;
        if (inRange && row.Status is not null)
        {
            bool ok = slot.IsReady(allowDropped: false) && desc.ArePlayerIndicesUnique() && desc.AreColorsUnique();
            row.Status.Text = Locale.Localize(ok ? "!LOBBY_PLAYER_READY" : "!LOBBY_PLAYER_NOT_READY");
            row.Status.SelfModulate = ok ? new Color(0f, 1f, 0f, 1f) : new Color(1f, 0f, 0f, 1f);
        }
        if (row.WayIn is not null) row.WayIn.Text = inRange ? WayIn(slot) : "";

        // PlayerType combo
        if (row.Type is not null)
        {
            row.Type.Visible = inRange;
            row.Type.Clear();
            row.TypeChoices.Clear();
            if (!inRange)
            {
                row.Type.Enabled = false;
            }
            else if (isOwn)
            {
                row.Type.Add(slot.Name);
                row.TypeChoices.Add(SlotKindNet.Human);
                row.Type.Selected = 0;
                row.Type.Enabled = false;
            }
            else if (isHost)
            {
                // who sits there (the original's S 004550f0 lists the three levels where the computer stands; the remake's row
                // chooses a computer's difficulty in its own list)
                if (slot.Kind == SlotKindNet.Human)
                {
                    row.Type.Add(slot.Name);
                    row.TypeChoices.Add(SlotKindNet.Human);
                }
                row.Type.Add(AiEntry); row.TypeChoices.Add(SlotKindNet.Ai);
                row.Type.Add("!LOBBY_SLOT_CLOSED"); row.TypeChoices.Add(SlotKindNet.Closed);
                row.Type.Add("!LOBBY_SLOT_OPEN"); row.TypeChoices.Add(SlotKindNet.Open);
                row.Type.Selected = Math.Max(0, row.TypeChoices.IndexOf(slot.Kind));
                row.Type.Enabled = true;
            }
            else
            {
                string label = slot.Kind switch
                {
                    SlotKindNet.Human => slot.Name,
                    SlotKindNet.Open => "!LOBBY_SLOT_OPEN",
                    SlotKindNet.Closed => "!LOBBY_SLOT_CLOSED",
                    SlotKindNet.Ai => AiEntry,
                    _ => "!LOBBY_SLOT_DISABLED",
                };
                row.Type.Add(label);
                row.TypeChoices.Add(slot.Kind);
                row.Type.Selected = 0;
                row.Type.Enabled = false;
            }
        }

        // a computer's difficulty: shown for a computer seat alone, chosen by the host (a room's save brings its computers with
        // its world, the seats are its humans)
        if (row.Difficulty is not null)
        {
            bool computer = inRange && slot.Kind == SlotKindNet.Ai;
            row.Difficulty.Visible = computer;
            if (computer)
            {
                var list = Difficulties();
                if (row.Difficulty.Entries.Count != list.Count)
                {
                    row.Difficulty.Clear();
                    foreach (var d in list) row.Difficulty.Add(d.Text);
                }
                string? profile = ProfileOf(slot);
                row.Difficulty.Selected = AiDifficulties.EntryOf(list, Registry, slot.AiLevel, profile, out bool hidden);
                if (hidden && hiddenSaid.Add((i, profile!)))
                    GD.Print($"core.game.lobby: seat {i + 1}'s AI profile '{profile}' is not offered in the set-ups: the seat plays its level {slot.AiLevel}");
                row.Difficulty.Enabled = isHost && desc.Save is null;
            }
        }

        // Tribe
        if (row.Tribe is not null)
        {
            row.Tribe.Visible = active;
            if (active)
            {
                var entries = RoomTribes.Entries(Registry);
                var (entry, added) = RoomTribes.Fixed(slot, fixedTribes) is { } tribe && Registry is { } registry
                    ? RoomTribes.EntryOf(tribe, registry)
                    : (-1, null);
                // a tribe the room does not offer is an entry only while the map fixes it
                if (row.Tribe.Entries.Count != entries.Count || added is not null)
                {
                    row.Tribe.Clear();
                    foreach (var (text, _) in entries) row.Tribe.Add(text);
                    if (added is not null) row.Tribe.Add(added);
                }
                bool locked = entry >= 0;
                int own = entries.ToList().FindIndex(e => e.Nation == slot.Tribe);
                row.Tribe.Selected = locked ? entry : Math.Max(own, 0);
                row.Tribe.Enabled = canEdit && !locked;
                row.Tribe.Tip = locked ? FreeGamePanel.FixedTribeTip : null;
            }
        }

        // Team, HQ, Colour
        if (row.Team is not null)
        {
            row.Team.Visible = active;
            bool allowTeam = canEdit && desc.RankedGame == 0 && desc.Wager == 0;
            LobbyDialogHelper.SetButtonEnabled(row.Team, allowTeam);
            // a team without an emblem (TeamEmblems: the original's six, then the data's) shows its number in the button's text
            var (template, number) = Emblems.Look(slot.Team);
            if (row.TeamIcon is not null)
            {
                var icon = template is null ? null : TeamIcon(template);
                row.TeamIcon.Visible = icon is not null;
                if (icon is not null)
                {
                    row.TeamIcon.Texture = icon;
                    PlaceTeamIcon(row.TeamIcon, row.Team, template!);
                }
            }
            if (row.Team.Label is { } tl)
            {
                tl.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                tl.Text = number;
            }
        }
        if (row.Hq is not null)
        {
            row.Hq.Visible = active;
            LobbyDialogHelper.SetButtonEnabled(row.Hq, canEdit);
            if (row.Hq.Label is { } hl)
            {
                hl.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                hl.Text = slot.PlayerIndex == 0xff ? "?" : (slot.PlayerIndex + 1).ToString();
                hl.SelfModulate = Swatch(slot.Colour);
            }
        }
        if (row.Colour is not null)
        {
            row.Colour.Visible = active;
            LobbyDialogHelper.SetButtonEnabled(row.Colour, canEdit);
            if (row.ColourBlob?.GetNodeOrNull<Control>("Shape") is { } shape)
                shape.SelfModulate = Swatch(slot.Colour);
        }
        // the slot column: a room's save keeps the save's values (the session takes none, docs/remake/multiplayer.md §9)
        if (row.Column is { } columnRow)
        {
            columnRow.Show(active, canEdit && desc.Save is null, slot.Kind == SlotKindNet.Ai);
            columnRow.Refresh();
        }
    }

    void RefreshReadyAndStart(SessionDescription desc, bool isHost)
    {
        if (session is null) return;
        // a room's save brings its computer players with its world: one human is a match (§9)
        bool parties = desc.Save is not null || desc.CountParties() > 1;
        bool canReady =
            desc.ArePlayerIndicesUnique() &&
            desc.AreColorsUnique() &&
            desc.CountConnectedHumans() >= 1 &&
            parties &&
            !session.LoadingRequested;
        LobbyDialogHelper.SetButtonEnabled(readyButton, canReady);

        // SetupGameDialog::Update S 00457c4f: once every slot is ready, host immediately broadcasts StartLoading (0x30012).
        if (isHost && !session.LoadingRequested && desc.AreAllSlotsReady() && desc.ArePlayerIndicesUnique() && desc.AreColorsUnique() && parties)
        {
            SetStatus("All players ready — starting match...", isError: false);
            session.StartLoading();
        }
    }

    void OnPlayerTypeSelected(int slotIndex, int choiceIndex)
    {
        if (refreshing || session is null || !session.IsHost || !RoomRows.Shows(session.Description, slotIndex)) return;
        var choices = rows[slotIndex].TypeChoices;
        if (choiceIndex < 0 || choiceIndex >= choices.Count) return;
        var kind = choices[choiceIndex];
        var slot = session.Description.Slots[slotIndex];

        // a seat that becomes a computer (OnPlayerTypeSelected S 00453030: tribe slot mod 3, team, colour and start the slot's);
        // its level the session's (SetSlotSetup's) where the set-ups offer it, else the lowest offered; one that is a computer
        // already keeps its difficulty
        if (kind == SlotKindNet.Ai && slot.Kind != SlotKindNet.Ai)
        {
            int tribe = Registry is { } registry ? RoomTribes.NationOf(registry, slotIndex % 3) : -1;
            session.SetSlotSetup(slotIndex, SlotKindNet.Ai, tribe, (sbyte)slotIndex, (sbyte)slotIndex, (sbyte)slotIndex);
            int level = session.Description.Slots[slotIndex].AiLevel;
            session.SetSlotAiLevel(slotIndex, (sbyte)AiDifficulties.StartLevel(Difficulties(), level));
        }
        else if (kind is SlotKindNet.Open or SlotKindNet.Closed)
        {
            session.SetSlotSetup(slotIndex, kind, -1, -1, -1, -1);
        }
        HostRoomChanged?.Invoke();
        Refresh();
    }

    // the host's choice of a computer seat's difficulty: a level sets the level and takes the chosen profile away, a profile sets
    // it and its level (AiDifficulties.Choose); the session checks both (NetSessionOptions.AcceptAiLevel, AcceptComputerValue)
    void OnDifficultySelected(int slotIndex, int entry)
    {
        if (refreshing || session is not { IsHost: true } || session.Description.Save is not null || !RoomRows.Shows(session.Description, slotIndex)) return;
        var list = Difficulties();
        var slot = session.Description.Slots[slotIndex];
        if (slot.Kind != SlotKindNet.Ai || entry < 0 || entry >= list.Count) return;
        var (level, profile) = AiDifficulties.Choose(list[entry], slot.AiLevel);
        var values = slot.Values.Where(v => v.Name != AiDifficulties.Setting).ToList();
        if (profile is not null) values.Add((AiDifficulties.Setting, profile));
        bool changed = session.SetSlotValues(slotIndex, values);
        changed |= session.SetSlotAiLevel(slotIndex, (sbyte)level);
        if (changed) HostRoomChanged?.Invoke();
        Refresh();
    }

    void OnPlayerTribeSelected(int slotIndex, int tribeIndex)
    {
        if (refreshing || session is null) return;
        var entries = RoomTribes.Entries(Registry);
        if (tribeIndex < 0 || tribeIndex >= entries.Count) return;
        ApplySlotValues(slotIndex, tribe: entries[tribeIndex].Nation);
    }

    void CycleTeam(int slotIndex)
    {
        if (session is null || !RoomRows.Shows(session.Description, slotIndex)) return;
        ApplySlotValues(slotIndex, team: RoomRows.NextTeam(session.Description, slotIndex));
    }

    void CycleStart(int slotIndex)
    {
        if (session is null || !RoomRows.Shows(session.Description, slotIndex)) return;
        var desc = session.Description;
        // a room's save: the host gives the slot the next human of the save, the slot that had it takes this one's (§9)
        if (desc.Save is { } save)
        {
            if (!session.IsHost) return;
            var humans = save.HumanIndices.ToList();
            int at = humans.IndexOf(desc.Slots[slotIndex].PlayerIndex);
            if (humans.Count > 1 && session.SetSaveSeat(slotIndex, humans[(at + 1) % humans.Count])) HostRoomChanged?.Invoke();
            Refresh();
            return;
        }
        ApplySlotValues(slotIndex, playerIndex: RoomRows.NextStart(desc, slotIndex));
    }

    void CycleColour(int slotIndex)
    {
        if (session is null || !RoomRows.Shows(session.Description, slotIndex)) return;
        // the original's (colour + 1) mod 8, through the palette's colours
        int next = (session.Description.Slots[slotIndex].Colour + 1) % (Palette?.Count ?? PlayerPalette.OriginalCount);
        ApplySlotValues(slotIndex, colour: (sbyte)next);
    }

    void ApplySlotValues(int slotIndex, int? tribe = null, sbyte? team = null, sbyte? colour = null, sbyte? playerIndex = null)
    {
        // a row that shows no slot sends nothing (RoomRows.Shows)
        if (session is null || !RoomRows.Shows(session.Description, slotIndex)) return;
        var slot = session.Description.Slots[slotIndex];
        int t = tribe ?? slot.Tribe;
        sbyte tm = team ?? slot.Team;
        sbyte col = colour ?? slot.Colour;
        sbyte hq = playerIndex ?? (slot.PlayerIndex == 0xff ? (sbyte)-1 : (sbyte)slot.PlayerIndex);

        if (slotIndex == session.LocalSlot)
        {
            if (session.IsHost)
            {
                session.SetSlotSetup(slotIndex, SlotKindNet.Human, t, tm, col, hq);
                HostRoomChanged?.Invoke();
            }
            else
            {
                session.SendPlayerInformation(t, tm, col, hq);
            }
        }
        else if (session.IsHost && slot.Kind == SlotKindNet.Ai)
        {
            session.SetSlotSetup(slotIndex, SlotKindNet.Ai, t, tm, col, hq);
            HostRoomChanged?.Invoke();
        }
        Refresh();
    }

    void ApplySettingsFromCombos()
    {
        if (refreshing || session is null || !session.IsHost) return;
        var desc = session.Description;
        sbyte res = (sbyte)Math.Clamp(resourcesCombo?.Selected ?? desc.StartResources, 0, 2);
        sbyte win = (sbyte)(Math.Clamp(winCombo?.Selected ?? (desc.WinCondition - 1), 0, 2) + 1);
        sbyte fog = (sbyte)Math.Clamp(fogCombo?.Selected ?? desc.FogOfWar, 0, 1);
        sbyte ranked = (sbyte)((rankedCombo?.Selected ?? 0) != 0 && desc.MaxPlayers == 2 ? 1 : 0);
        session.SetGameSettings(desc.MapName, desc.MapGuid, desc.MaxPlayers, res, win, fog, desc.MapFileType, desc.FetchMapFromHost, ranked);
        HostRoomChanged?.Invoke();
        Refresh();
    }

    /// <summary>
    /// The host's room plays another map from now on, whose mod set is the loaded one.
    /// </summary>
    public void SetMap(FreeGameMap map)
    {
        if (session is null || !session.IsHost) return;
        var desc = session.Description;
        sbyte maxP = (sbyte)RoomRows.Seats(map.Players);
        sbyte ranked = maxP == 2 ? desc.RankedGame : (sbyte)0;
        // the map's GUID: an original joiner looks the map up by it on every GameInformation (network-session.md §3.6)
        var guid = MapGuid(loadMap(map.Path).Map);
        session.SetGameSettings(map.Name, guid, maxP, desc.StartResources, desc.WinCondition, desc.FogOfWar, 0, false, ranked,
            needs: entry?.NeedsOf(map.Path, map.Name, guid));
        // a save the host chose on this map: the room starts from it; any other map: from the map
        if (pendingSave is { } chosen && string.Equals(chosen.MapPath, map.Path, StringComparison.OrdinalIgnoreCase))
        {
            if (!session.SetRoomSave(RoomSave.Of(chosen.Name, chosen.Plain, chosen.Setup, chosen.Tick), chosen.Plain))
                SetStatus(Locale.Fetch("!core.game.lobby.loadsave.refused"), isError: true);
        }
        else session.ClearRoomSave();
        pendingSave = null;
        HostRoomChanged?.Invoke();
        Refresh();
    }

    /// <summary>
    /// The GUID a map's header carries (<c>MapInfo</c>), the session's <c>mapGuid</c>; empty for a map without one.
    /// </summary>
    public static NetGuid MapGuid(S2mMap? map) =>
        map is { Info.GuidValid: true } ? new NetGuid(new Guid(map.Info.Guid)) : NetGuid.Empty;

    void OnPasswordChanged(string newPassword)
    {
        if (session is null || !session.IsHost) return;
        currentPasswordText = newPassword;
        if (privateButton?.Label is { } pl) pl.Text = newPassword;
        session.SetGamePassword(newPassword);
        HostRoomChanged?.Invoke();
        Refresh();
    }

    /// <summary>
    /// The ready button's press (<c>core.game.lobby.room?ready=true</c>, unattended runs).
    /// </summary>
    public void TriggerReady() => OnReadyClicked();

    /// <summary>
    /// The slot column's control <paramref name="setting"/> of a row (<c>core.game.lan.room?row=&amp;setting=</c>, unattended runs):
    /// a combo's entry, an edit field's text; the slot's values after it go to the log.
    /// </summary>
    public void TriggerSlotSetting(int row, int setting, int entry, string? text)
    {
        if (row < 0 || row >= rows.Length || rows[row].Column is not { } c || setting < 0 || setting >= c.Controls.Count) return;
        if (c.Controls[setting] is UiCombo combo && entry >= 0) combo.Choose(entry);
        else if (c.Controls[setting] is UiEdit edit && text is not null) edit.SetText(text);
        GD.Print($"core.game.lobby: slot {row}'s values: {string.Join(", ", SlotValuesOf(row).Select(v => $"{v.Key}={v.Value}"))}");
    }

    /// <summary>
    /// A row's type combo entry <paramref name="entry"/> (<c>core.game.lan.room?row=&amp;type=</c>, unattended runs): the host's
    /// choice of a computer, open or closed slot.
    /// </summary>
    public void TriggerType(int row, int entry)
    {
        if (row >= 0 && row < rows.Length && rows[row].Type is { } combo && entry >= 0) combo.Choose(entry);
    }

    /// <summary>
    /// A computer row's difficulty entry <paramref name="entry"/> (<c>core.game.lan.room?row=&amp;level=</c>, unattended runs): the
    /// host's choice of a level or a profile (<see cref="AiDifficulties"/>); the seat's level and values after it go to the log.
    /// </summary>
    public void TriggerDifficulty(int row, int entry)
    {
        if (row < 0 || row >= rows.Length || rows[row].Difficulty is not { } combo || entry < 0) return;
        combo.Choose(entry);
        if (session is { } s && row < s.Description.Slots.Length)
            GD.Print($"core.game.lobby: seat {row + 1}: level {s.Description.Slots[row].AiLevel}, profile '{ProfileOf(s.Description.Slots[row]) ?? ""}'");
    }

    /// <summary>
    /// The press of a row's opener of its slot column's rest (<c>core.game.lan.room?row=&amp;more=true</c>, unattended runs).
    /// </summary>
    public void TriggerSlotRest(int row)
    {
        if (row >= 0 && row < rows.Length) rows[row].Column?.ToggleRest();
    }

    /// <summary>
    /// The leave button's press (<c>core.game.lan.room?leave=true</c>, unattended runs).
    /// </summary>
    public void TriggerLeave() => LeaveRequested?.Invoke();

    void OnReadyClicked()
    {
        if (session is null) return;
        session.SendPlayerReady(true);
        Refresh();
    }

    void LoadPreview(string mapName)
    {
        previewedMapName = mapName;
        var (s2m, png) = loadMap(mapName);
        previewedMap = s2m;
        fixedTribes = s2m is null ? new Dictionary<int, int>() : FixedTribes.Of(s2m);
        if (preview is null) return;

        if (png is not null)
        {
            var img = new Image();
            if (img.LoadPngFromBuffer(png) == Error.Ok)
            {
                var tex = ImageTexture.CreateFromImage(img);
                if (preview.GetNodeOrNull<Control>("Shape") is { } oldShape)
                {
                    preview.RemoveChild(oldShape);
                    oldShape.QueueFree();
                }
                var region = previewMapping ?? new Rect2(Vector2.Zero, tex.GetSize());
                var pic = new TextureRect
                {
                    Name = "Shape",
                    Texture = new AtlasTexture { Atlas = tex, Region = region, FilterClip = true },
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.Scale,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                pic.SetAnchorsPreset(LayoutPreset.FullRect);
                preview.AddChild(pic);
                preview.MoveChild(pic, 0);
                preview.Visible = true;
            }
        }

        // Place start markers (MapPreview_PlaceStartMarkers S 005e7cc0)
        var starts = s2m?.Info.StartPositions;
        for (int i = 0; i < markers.Length; i++)
        {
            if (markers[i]?.GetParent() is not Control holder) continue;
            if (starts is null || s2m is null || i >= starts.Count || s2m.Width <= 0 || s2m.Height <= 0)
            {
                holder.Visible = false;
                continue;
            }
            var sp = starts[i];
            float x = sp.X / (float)s2m.Width * preview.Size.X;
            float y = (s2m.Height - sp.Y - 1) / (float)s2m.Height * preview.Size.Y;
            holder.Position = new Vector2(x, y);
            holder.Visible = true;
            markers[i]!.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            markers[i]!.Text = (i + 1).ToString();
        }
    }

    static void AttachSettingsDescription(Control panel, UiElement panelEl, string childName)
    {
        if (panel.FindChild(childName, true, false) is not Control target) return;
        var d = panelEl.Child(childName).Child("description");
        if (!d.Exists) return;
        var label = UiBuilder.Text(target, new UiText(
            d.Attr("content") ?? "",
            d.Attr("font") ?? "Subline_Garamond",
            UiLayout.Colour(d.Attr("color")),
            d.Attr("align")?.ToLowerInvariant() ?? "left",
            Vector2.Zero,
            d.Pair("offset") ?? new Vector2(0, -16),
            false), centred: false);
        label.Name = "Description";
    }

    static SessionSlot ClearedSlot()
    {
        var slot = new SessionSlot();
        slot.Clear();
        return slot;
    }

    static Label? LabelOf(Control root, string name) =>
        root.FindChild(name, true, false) is UiNode n ? n.Label : null;

    // the room's swatch of a colour: the colour the match draws the player in (the palette's world colour, as the free game's
    // swatch). The original's room table (S 0087a958) is a UI bug fixed outright: its colour 5 is a dark teal close to colour 7's
    // cyan where the match draws a dark grey, and its others are brighter than the match's. Without a palette the original's eight.
    Color Swatch(int colour) =>
        Palette is { } palette ? palette.Of(colour) : colour >= 0 && colour < RoomColours.Length ? RoomColours[colour] : Colors.White;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || (selectMapDialog?.Visible ?? false) || (setPasswordDialog?.Visible ?? false)) return;
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport().SetInputAsHandled();
            LeaveRequested?.Invoke();
        }
    }
}
