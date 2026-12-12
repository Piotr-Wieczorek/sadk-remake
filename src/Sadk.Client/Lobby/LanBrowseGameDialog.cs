using System.Xml.Linq;
using Godot;
using Sadk.Engine.Text;
using Sadk.Net.Lan;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The LAN game list built from core.game's <c>game/ui/layout/lanBrowseGameDialog.xml</c> (a remake layout after the online game
/// list, <see cref="LobbyBrowseGameDialog"/>: the original has the LAN discovery but no screen for it, lan-and-transport.md §3.2).
/// A row is a LAN record (<see cref="LanGameInfo"/>, §2.3): <c>GameName</c>, <c>PlayerCount</c> (connected humans of
/// <c>maxPlayers</c>), <c>MapName</c>, <c>HostAddress</c> (address and game port); a row is the same game while host address and
/// port stay (S 0041c070). Close (Esc), Join (Enter, a double click on a row: the selected game), Join with IP (an address
/// typed into <see cref="LanJoinIpDialog"/>), Create and Refresh list.
/// </summary>
public sealed partial class LanBrowseGameDialog : Control
{
    /// <summary>
    /// The layout (core.game's assets).
    /// </summary>
    public const string LayoutFile = "game/ui/layout/lanBrowseGameDialog.xml";

    readonly List<LanGameInfo> displayed = new();
    UiList? gameList;
    UiButton? closeButton, refreshButton, joinButton, joinIpButton, createButton;
    Label? statusLabel;
    (System.Net.IPAddress? Address, int Port)? selected;
    bool syncing;

    public LanBrowseGameDialog() { }

    public LanBrowseGameDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        Name = "LanBrowseGameDialog";
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null)
        {
            GD.PrintErr($"core.game.lan: {LayoutFile} missing; cannot build the LAN game list");
            return;
        }

        gameList = dialog.FindChild("GameList", true, false) as UiList;
        closeButton = dialog.FindChild("CloseButton", true, false) as UiButton;
        refreshButton = dialog.FindChild("RefreshButton", true, false) as UiButton;
        joinButton = dialog.FindChild("JoinButton", true, false) as UiButton;
        joinIpButton = dialog.FindChild("JoinIpButton", true, false) as UiButton;
        createButton = dialog.FindChild("CreateButton", true, false) as UiButton;
        statusLabel = LobbyDialogHelper.AttachTextBlock(dialog, "Status", bodySize);
        if (statusLabel is not null) statusLabel.HorizontalAlignment = HorizontalAlignment.Center;

        if (gameList is not null)
        {
            gameList.RowSelected += OnRowSelected;
            gameList.RowActivated += idx =>
            {
                gameList.Select(idx);
                OnRowSelected(idx);
                TriggerJoin();
            };
        }
        if (closeButton is not null) closeButton.Pressed += () => CloseRequested?.Invoke();
        if (refreshButton is not null) refreshButton.Pressed += TriggerRefresh;
        if (joinButton is not null) joinButton.Pressed += TriggerJoin;
        if (joinIpButton is not null) joinIpButton.Pressed += TriggerJoinIp;
        if (createButton is not null) createButton.Pressed += TriggerCreate;
        UpdateButtons();
    }

    /// <summary>
    /// Join: the selected game, which has an address.
    /// </summary>
    public event Action<LanGameInfo>? JoinRequested;

    /// <summary>
    /// What a listed game asks of this player; null for one that says nothing.
    /// </summary>
    public Func<LanGameInfo, RoomVerdict?>? Check { get; set; }

    /// <summary>
    /// Join with IP: the player types the host's address.
    /// </summary>
    public event Action? JoinIpRequested;

    /// <summary>
    /// Create: the player opens a room.
    /// </summary>
    public event Action? CreateRequested;

    /// <summary>
    /// Refresh list: the query goes out again.
    /// </summary>
    public event Action? RefreshRequested;

    /// <summary>
    /// Close (Esc): back to the main menu.
    /// </summary>
    public event Action? CloseRequested;

    /// <summary>
    /// The games shown.
    /// </summary>
    public IReadOnlyList<LanGameInfo> Games => displayed;

    /// <summary>
    /// The selected game, or null.
    /// </summary>
    public LanGameInfo? SelectedGame =>
        selected is { } s ? displayed.FirstOrDefault(g => Equals(g.HostAddress, s.Address) && g.GamePort == s.Port) : null;

    /// <summary>
    /// The rows made anew from <paramref name="games"/>; the selected game stays selected while it is listed.
    /// </summary>
    public void SyncGames(IReadOnlyList<LanGameInfo> games)
    {
        // every refresh cycle reports each answering host as updated: the rows stay when nothing in them changed
        if (games.SequenceEqual(displayed)) return;
        displayed.Clear();
        displayed.AddRange(games);
        if (gameList is null) return;
        gameList.Clear();
        int reselect = -1;
        for (int i = 0; i < displayed.Count; i++)
        {
            var g = displayed[i];
            FillRow(gameList.Add("", Colors.White), g);
            if (selected is { } s && Equals(s.Address, g.HostAddress) && s.Port == g.GamePort) reselect = i;
        }
        syncing = true;
        if (reselect >= 0) gameList.Select(reselect);
        else selected = null;
        syncing = false;
        UpdateButtons();
    }

    /// <summary>
    /// The status line below the list (an error in red).
    /// </summary>
    public void SetStatus(string text, bool isError = false)
    {
        if (statusLabel is null) return;
        statusLabel.Text = text;
        statusLabel.SelfModulate = isError ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(0.95f, 0.92f, 0.78f, 1f);
    }

    /// <summary>
    /// Selects the row <paramref name="index"/> (unattended runs).
    /// </summary>
    public void SelectRow(int index)
    {
        if (gameList is not null && index >= 0 && index < displayed.Count) gameList.Select(index);
        OnRowSelected(index);
    }

    /// <summary>
    /// Join's press: the selected game joined (nothing without a selection).
    /// </summary>
    public void TriggerJoin()
    {
        if (SelectedGame is { HostAddress: not null } game) JoinRequested?.Invoke(game);
    }

    /// <summary>
    /// Join with IP's press.
    /// </summary>
    public void TriggerJoinIp() => JoinIpRequested?.Invoke();

    /// <summary>
    /// Create's press.
    /// </summary>
    public void TriggerCreate() => CreateRequested?.Invoke();

    /// <summary>
    /// Refresh list's press.
    /// </summary>
    public void TriggerRefresh() => RefreshRequested?.Invoke();

    void OnRowSelected(int index)
    {
        if (syncing || index < 0 || index >= displayed.Count) return;
        var g = displayed[index];
        selected = (g.HostAddress, g.GamePort);
        UpdateButtons();
        // what the game needs, as far as this player has not got it or should know it
        if (Check?.Invoke(g) is { Text.Length: > 0 } verdict) SetStatus(verdict.Text, verdict.Step == RoomStep.Refuse);
    }

    void UpdateButtons() => LobbyDialogHelper.SetButtonEnabled(joinButton, SelectedGame is not null);

    static void FillRow(UiButton row, LanGameInfo g)
    {
        SetRowLabel(row, "GameName", g.GameName, localize: false);
        SetRowLabel(row, "PlayerCount", $"{g.ConnectedHumans}/{g.MaxPlayers}", localize: false);
        SetRowLabel(row, "MapName", MapTitle(g.MapName), localize: true);
        SetRowLabel(row, "HostAddress", LanAddress.Format(g), localize: false);
    }

    /// <summary>
    /// A record's map as the list shows it: a map given by its path (<c>maps/MP_2P_steinfjord.sadkmap</c>, as a remake's
    /// headless host names it) by its file name without the extension; a map name as it is.
    /// </summary>
    public static string MapTitle(string mapName) =>
        mapName.Contains('/') || mapName.Contains('\\') ? Path.GetFileNameWithoutExtension(mapName.Replace('\\', '/')) : mapName;

    static void SetRowLabel(Control row, string childName, string value, bool localize)
    {
        if (row.FindChild(childName, true, false) is not Control c) return;
        Label? lbl = c as Label ?? c.FindChild("Text", false, false) as Label;
        if (lbl is null) return;
        lbl.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        lbl.Text = localize ? Locale.Localize(value) : value;
        // a cell stays in its column (the cell's rectangle is the column's, from the layout): a long text is cut at its edge
        // instead of running into the next
        if (c != lbl) c.ClipContents = true;
    }

    /// <summary>
    /// Esc closes the list, Enter joins the selected game (the layout's <c>hotkey="27"</c> and <c>hotkey="13"</c>; an open
    /// <see cref="LanJoinIpDialog"/> takes them first).
    /// </summary>
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!IsVisibleInTree() || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode == Key.Escape)
        {
            GetViewport().SetInputAsHandled();
            CloseRequested?.Invoke();
        }
        else if (k.Keycode is Key.Enter or Key.KpEnter)
        {
            GetViewport().SetInputAsHandled();
            TriggerJoin();
        }
    }
}
