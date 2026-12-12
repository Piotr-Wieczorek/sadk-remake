using System.Xml.Linq;
using Godot;
using Sadk.Net.Lobby;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Hosted multiplayer game browser built from <c>lobby/ui/layout/lobbyBrowseGameDialog.xml</c>
/// (<c>LobbyMenu::BrowseGameDialog</c> S 00457ff0; <c>docs/sim/match-setup-room.md</c> §2.3, §3.2):
/// displays live games from <see cref="TinCatLobbyClient"/> (<c>Protected</c>, <c>RankedGame</c>, <c>GameName</c>,
/// <c>PlayerCount</c>, <c>MapName</c>, <c>GameType</c>), updates the <c>GameSettings</c> and <c>PlayerList</c> detail
/// blocks on selection, prompts via <see cref="LobbyPasswordDialog"/> when joining a password-protected game, and exposes
/// Join, Create and Close.
/// </summary>
public sealed partial class LobbyBrowseGameDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbyBrowseGameDialog.xml";

    // Browser setting text tables (S 0087aa78, S 0087aad0, S 0087ab20; docs/sim/match-setup-room.md §2.6)
    static readonly string[] StartResourcesKeys =
    {
        "!LOBBY_MATCHMAKING_STARTRESOURCES_HIGH",
        "!LOBBY_MATCHMAKING_STARTRESOURCES_MEDIUM",
        "!LOBBY_MATCHMAKING_STARTRESOURCES_LOW",
    };

    static readonly string[] WinConditionKeys =
    {
        "!LOBBY_MATCHMAKING_WINCONDITION_ENDLESS",
        "!LOBBY_MATCHMAKING_WINCONDITION_DESTROYALLENEMIES",
        "!LOBBY_MATCHMAKING_WINCONDITION_CONQUER",
        "!LOBBY_MATCHMAKING_WINCONDITION_COIN",
    };

    static readonly string[] FogOfWarKeys =
    {
        "!LOBBY_MATCHMAKING_FOW_ENABLED",
        "!LOBBY_MATCHMAKING_FOW_DISABLED",
    };

    readonly List<LobbyGameInfo> displayed = new();
    UiList? gameList;
    UiButton? closeButton;
    UiButton? joinButton;
    UiButton? createButton;
    Label? gameSettingsLabel;
    Label? playerListLabel;
    Label? statusLabel;
    LobbyPasswordDialog? passwordDialog;
    uint selectedServerId;
    uint pendingPasswordServerId;

    public LobbyBrowseGameDialog() { }

    public LobbyBrowseGameDialog(UiBuilder ui, XDocument? layout, XDocument? passwordLayout, int? bodySize = null)
    {
        Name = "LobbyBrowseGameDialog";
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null)
        {
            GD.PrintErr($"core.game.lobby: {LayoutFile} missing; cannot build server browser");
            return;
        }

        gameList = dialog.FindChild("GameList", true, false) as UiList;
        closeButton = dialog.FindChild("CloseButton", true, false) as UiButton;
        joinButton = dialog.FindChild("JoinButton", true, false) as UiButton;
        createButton = dialog.FindChild("CreateButton", true, false) as UiButton;

        gameSettingsLabel = LobbyDialogHelper.AttachTextBlock(dialog, "GameSettings", bodySize);
        playerListLabel = LobbyDialogHelper.AttachTextBlock(dialog, "PlayerList", bodySize);

        if (gameList is not null)
        {
            gameList.RowSelected += OnRowSelected;
            gameList.RowActivated += idx =>
            {
                gameList.Select(idx);
                TriggerJoin();
            };
        }

        if (closeButton is not null) closeButton.Pressed += () => CloseRequested?.Invoke();
        if (joinButton is not null) joinButton.Pressed += TriggerJoin;
        if (createButton is not null) createButton.Pressed += () => CreateRequested?.Invoke();

        // Status line between containerJoin (bottom y=440) and bottom buttons (y≈476).
        statusLabel = new Label
        {
            Name = "Status",
            Position = new Vector2(36, 448),
            Size = new Vector2(Math.Max(100, dialog.Size.X - 72), 22),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Pass,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        UiFonts.StyleLayout(statusLabel, "Body_Arial");
        if (bodySize is { } fs) statusLabel.AddThemeFontSizeOverride("font_size", fs);
        dialog.AddChild(statusLabel);

        passwordDialog = new LobbyPasswordDialog(ui, passwordLayout, bodySize);
        passwordDialog.Submitted += OnPasswordSubmitted;
        passwordDialog.Cancelled += () => pendingPasswordServerId = 0;
        AddChild(passwordDialog);

        UpdateDetails();
    }

    public event Action<LobbyGameInfo, string?>? JoinRequested;

    /// <summary>
    /// What a listed room asks of this player; null for one that says nothing.
    /// </summary>
    public Func<LobbyGameInfo, RoomVerdict?>? Check { get; set; }

    public event Action? CreateRequested;
    public event Action? CloseRequested;

    public LobbyGameInfo? SelectedGame =>
        selectedServerId != 0 ? displayed.FirstOrDefault(g => g.ServerId == selectedServerId) : null;

    /// <summary>Synchronizes the browser rows with the live <see cref="TinCatLobbyClient.Games"/> snapshot.</summary>
    public void SyncGames(IReadOnlyList<LobbyGameInfo> games)
    {
        displayed.Clear();
        displayed.AddRange(games);

        if (gameList is null) return;
        gameList.Clear();

        int reselect = -1;
        for (int i = 0; i < displayed.Count; i++)
        {
            var g = displayed[i];
            var row = gameList.Add("", Colors.White);
            FillRow(row, g);
            if (g.ServerId == selectedServerId) reselect = i;
        }

        if (reselect >= 0) gameList.Select(reselect);
        else selectedServerId = 0;

        UpdateDetails();
    }

    public void SetStatus(string text, bool isError = false)
    {
        if (statusLabel is null) return;
        statusLabel.Text = statusLabel.TooltipText = text;
        statusLabel.SelfModulate = isError ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(0.95f, 0.92f, 0.78f, 1f);
    }

    public void SelectRow(int index)
    {
        if (gameList is not null && index >= 0 && index < displayed.Count)
            gameList.Select(index);
    }

    /// <summary>
    /// The create button's press (<c>core.game.lobby.browse?create=true</c>, unattended runs).
    /// </summary>
    public void TriggerCreate() => CreateRequested?.Invoke();

    public void TriggerJoin()
    {
        var game = SelectedGame;
        if (game is null || !game.CanJoin) return;
        if (game.PasswordRequired && passwordDialog is not null)
        {
            pendingPasswordServerId = game.ServerId;
            passwordDialog.Open();
            return;
        }
        JoinRequested?.Invoke(game, null);
    }

    void OnPasswordSubmitted(string password)
    {
        uint id = pendingPasswordServerId;
        pendingPasswordServerId = 0;
        var game = displayed.FirstOrDefault(g => g.ServerId == id);
        if (game is null) return;
        if (!game.CanJoin)
        {
            SetStatus(Locale.Localize("!LOBBY_MATCHMAKING_GAMEISFULL"), isError: true);
            return;
        }
        JoinRequested?.Invoke(game, password);
    }

    void OnRowSelected(int index)
    {
        selectedServerId = index >= 0 && index < displayed.Count ? displayed[index].ServerId : 0;
        UpdateDetails();
        // what the room needs, as far as this player has not got it or should know it
        if (SelectedGame is { } game && Check?.Invoke(game) is { Text.Length: > 0 } verdict) SetStatus(verdict.Text, verdict.Step == RoomStep.Refuse);
    }

    void UpdateDetails()
    {
        var game = SelectedGame;
        if (game is null)
        {
            if (gameSettingsLabel is not null) gameSettingsLabel.Text = "";
            if (playerListLabel is not null) playerListLabel.Text = "";
            LobbyDialogHelper.SetButtonEnabled(joinButton, false);
            return;
        }

        if (playerListLabel is not null)
            playerListLabel.Text = string.Join('\n', game.PlayerNames);

        if (gameSettingsLabel is not null)
        {
            var lines = new List<string>(4)
            {
                $"{Locale.Localize("!LOBBY_START_RESOURCES_LABEL")} {Lookup(StartResourcesKeys, game.StartResources)}",
                $"{Locale.Localize("!LOBBY_WIN_CONDITION_LABEL")} {Lookup(WinConditionKeys, game.WinCondition)}",
                $"{Locale.Localize("!LOBBY_FOG_OF_WAR_LABEL")} {Lookup(FogOfWarKeys, game.FogOfWar)}",
            };
            if (game.Wager > 0)
                lines.Add($"{Locale.Localize("!LOBBY_BETGAME_LABEL")} {game.Wager}");
            gameSettingsLabel.Text = string.Join('\n', lines);
        }

        LobbyDialogHelper.SetButtonEnabled(joinButton, game.CanJoin);
    }

    static void FillRow(UiButton row, LobbyGameInfo g)
    {
        if (row.FindChild("Protected", true, false) is Control prot)
            prot.Visible = g.PasswordRequired;
        if (row.FindChild("RankedGame", true, false) is Control ranked)
            ranked.Visible = g.Hardcore;
        SetRowLabel(row, "GameName", g.Name, localize: false);
        SetRowLabel(row, "PlayerCount", $"{g.Occupied}/{g.MaxPlayers}", localize: false);
        SetRowLabel(row, "MapName", g.MapName, localize: true);
        SetRowLabel(row, "GameType", g.Category, localize: true);
    }

    static void SetRowLabel(Control row, string childName, string value, bool localize)
    {
        if (row.FindChild(childName, true, false) is not Control c) return;
        Label? lbl = c as Label ?? c.FindChild("Text", false, false) as Label;
        if (lbl is null) return;
        lbl.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        lbl.Text = localize ? Locale.Localize(value) : value;
    }

    static string Lookup(string[] keys, int index) =>
        index >= 0 && index < keys.Length ? Locale.Localize(keys[index]) : index.ToString();

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || (passwordDialog?.Visible ?? false) || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode == Key.Escape)
        {
            GetViewport().SetInputAsHandled();
            CloseRequested?.Invoke();
        }
    }
}
