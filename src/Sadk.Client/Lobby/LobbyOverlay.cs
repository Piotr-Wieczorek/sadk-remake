using System.Net;
using Godot;
using Sadk.Net.Lobby;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;
using Sadk.Session.Net;
using Core.Game.Rendering.FreeGame;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// <c>core.game.lobby {host?, port?, user?, password?, cdkey?, autoconnect?}</c>: online lobby overlay opened from the
/// main menu's <c>BtLobby</c>. Shows <see cref="LobbyLoginDialog"/> (<c>lobbyLoginDialog.xml</c>), authenticates against
/// the TinCat lobby server from <c>lobby/config/LobbySettings.ini</c> (or overrides), immediately opens
/// <see cref="LobbyBrowseGameDialog"/> (<c>lobbyBrowseGameDialog.xml</c>) — skipping character selection and the 3D
/// village — and transitions into <see cref="LobbySetupGameDialog"/> (<c>lobbySetupGameDialog.xml</c>) and then into a
/// live networked <c>core.game.match</c> (via <see cref="TinCatRefereeClient"/> and <see cref="NetworkMatchBridge"/>).
/// <para>
/// [TODO] lobby-screens.md: the account and avatar screens (character selection) and the 3D village (<c>WorldScreen</c>)
/// with the village connection; the room is opened from the game list instead. [TODO] MATCH_START.md: the referee's
/// connection in and after the match (<c>0xDC0 FinishGame</c>, <c>0xDD4 GiveUpGame</c>, <c>0xDAC ClaimChest</c>): the
/// staged client is held by the match but not pumped.
/// </para>
/// </summary>
[Overlay("core.game.lobby", Modal = true)]
public sealed class LobbyOverlay : Overlay<LobbyParams>
{
    readonly LobbyScreen screen;
    readonly NetworkMatchBridge networkMatch;
    readonly ModContext ctx;
    LobbyOverlayView? view;

    public LobbyOverlay(LobbyScreen screen, NetworkMatchBridge networkMatch, ModContext ctx)
    {
        this.screen = screen;
        this.networkMatch = networkMatch;
        this.ctx = ctx;
    }

    protected override object? Open(LobbyParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        int? bodySize = FreeGameOverlay.BodyFontSize(rc);

        var config = ResolveServerConfig(rc, p);
        var maps = FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch);
        var commands = ctx.Simulation?.Commands ?? new CommandRegistry();
        int remakeContentHash = ctx.Simulation is not null
            ? NetSession.ContentHash(MatchIdentity.Of(ctx.Simulation, ctx.Registry))
            : 0;
        int originalBuildChecksum = unchecked((int)ctx.OriginalBuildChecksum);

        view = new LobbyOverlayView(
            ui,
            rc.Document(LobbyLoginDialog.LayoutFile),
            rc.Document(LobbyBrowseGameDialog.LayoutFile),
            rc.Document(LobbyPasswordDialog.LayoutFile),
            rc.Document(LobbySetupGameDialog.LayoutFile),
            rc.Document(LobbySelectMapDialog.LayoutFile),
            rc.Document(LobbySetPasswordDialog.LayoutFile),
            config,
            maps,
            name => LoadMapAndPreview(rc, maps, name),
            guid => MatchMaps.FindByGuid(rc.Vfs, guid),
            commands,
            remakeContentHash,
            originalBuildChecksum,
            ctx.Settings,
            networkMatch,
            Intents,
            bodySize);

        view.CloseRequested += Close;
        screen.View = view;

        view.LoginDialog.ServerAddress = config.FormatEndpoint();
        bool remember = CoreGameSettings.Values.Get<bool>(CoreGameSettings.LobbySaveUsername);
        view.LoginDialog.SaveLogin = remember;
        if (!string.IsNullOrEmpty(p.User)) view.LoginDialog.Username = p.User;
        else if (remember) view.LoginDialog.Username = CoreGameSettings.Values.Get<string>(CoreGameSettings.LobbySavedUsername);

        if (!string.IsNullOrEmpty(p.CdKey)) view.LoginDialog.CdKey = p.CdKey;
        else if (remember) view.LoginDialog.CdKey = CoreGameSettings.Values.Get<string>(CoreGameSettings.LobbySavedCdKey);

        if (!string.IsNullOrEmpty(p.Password)) view.LoginDialog.Password = p.Password;

        if (p.AutoConnect && !string.IsNullOrEmpty(view.LoginDialog.Username))
            view.LoginDialog.Submit(createAccount: false);

        return view;
    }

    public override void Closed()
    {
        if (screen.View == view) screen.View = null;
        view?.Shutdown();
        view = null;
    }

    static LobbyServerConfig ResolveServerConfig(RenderContext rc, LobbyParams p)
    {
        LobbyServerConfig cfg = new("", LobbyServerConfig.DefaultPort);
        if (rc.Vfs.Find(LobbyServerConfig.DefaultConfigPath) is { } entry)
            cfg = LobbyServerConfig.Parse(rc.Vfs.ReadAllBytes(entry));

        string hostOverride = CoreGameSettings.Values.Get<string>(CoreGameSettings.LobbyServerHost).Trim().Trim('"', '\'').Trim();
        int portOverride = CoreGameSettings.Values.Get<int>(CoreGameSettings.LobbyServerPort);
        string rawHost = !string.IsNullOrWhiteSpace(p.Host) ? p.Host : (!string.IsNullOrWhiteSpace(hostOverride) ? hostOverride : cfg.Host);
        string host = rawHost.Trim().Trim('"', '\'').Trim();
        int port = p.Port > 0 ? p.Port : (portOverride > 0 ? portOverride : cfg.Port);
        return new LobbyServerConfig(host, port);
    }

    /// <summary>
    /// The map of the name <paramref name="mapName"/> (a list entry's name or path) and its preview picture, or nulls; the room
    /// dialogs' loader (the online lobby's and the LAN's).
    /// </summary>
    internal static (S2mMap? Map, byte[]? Preview) LoadMapAndPreview(RenderContext rc, IReadOnlyList<FreeGameMap> maps, string mapName)
    {
        if (string.IsNullOrWhiteSpace(mapName)) return (null, null);
        var entry = maps.FirstOrDefault(m =>
            string.Equals(m.Name, mapName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Path, mapName, StringComparison.OrdinalIgnoreCase));
        string path = entry?.Path ?? mapName;
        try
        {
            var loaded = MatchMaps.Load(rc.Vfs, rc.Registry, path);
            return (loaded.Map, FreeGameMaps.Preview(rc.Vfs, loaded.Ref.Path));
        }
        catch
        {
            return (null, null);
        }
    }
}

/// <summary>
/// Full-screen container node for <see cref="LobbyOverlay"/>: owns <see cref="TinCatLobbyClient"/>, pumps network events
/// every frame, and transitions <see cref="LobbyLoginDialog"/> → <see cref="LobbyBrowseGameDialog"/> →
/// <see cref="LobbySetupGameDialog"/> → live <c>core.game.match</c>.
/// </summary>
public sealed partial class LobbyOverlayView : Control
{
    LobbyServerConfig config = new("", LobbyServerConfig.DefaultPort);
    readonly IReadOnlyList<FreeGameMap> maps = Array.Empty<FreeGameMap>();
    readonly Func<string, (S2mMap? Map, byte[]? Preview)> loadMap = _ => (null, null);
    readonly Func<Guid, InstalledMap?> findMap = _ => null;
    readonly CommandRegistry commands = new();
    readonly int remakeContentHash;
    readonly int originalBuildChecksum;
    readonly ModSettings? settings;
    readonly NetworkMatchBridge? networkMatch;
    readonly IntentEmitter? intents;
    readonly TinCatLobbyClient lobby = new();

    NetSession? activeSession;
    // the room's handler on the active session's description, taken off before the session goes into the match
    Action<SessionDescription>? descriptionHandler;
    TinCatRefereeClient? referee;
    bool matchLaunchPending;
    bool matchLaunched;
    bool pendingSaveLogin;
    string pendingUsername = "";
    string pendingCdKey = "";
    LobbyGameInfo? pendingJoinGame;
    string? pendingJoinPassword;
    int[] pendingJoinChecksums = Array.Empty<int>();
    int pendingJoinAttempt;

    public LobbyOverlayView() { }

    public LobbyOverlayView(
        UiBuilder ui,
        System.Xml.Linq.XDocument? loginLayout,
        System.Xml.Linq.XDocument? browseLayout,
        System.Xml.Linq.XDocument? passwordLayout,
        System.Xml.Linq.XDocument? setupLayout,
        System.Xml.Linq.XDocument? selectMapLayout,
        System.Xml.Linq.XDocument? setPasswordLayout,
        LobbyServerConfig config,
        IReadOnlyList<FreeGameMap> maps,
        Func<string, (S2mMap? Map, byte[]? Preview)> loadMap,
        Func<Guid, InstalledMap?> findMap,
        CommandRegistry commands,
        int remakeContentHash,
        int originalBuildChecksum,
        ModSettings? settings,
        NetworkMatchBridge networkMatch,
        IntentEmitter intents,
        int? bodySize)
    {
        this.config = config;
        this.maps = maps;
        this.loadMap = loadMap;
        this.findMap = findMap;
        this.commands = commands;
        this.remakeContentHash = remakeContentHash;
        this.originalBuildChecksum = originalBuildChecksum;
        this.settings = settings;
        this.networkMatch = networkMatch;
        this.intents = intents;

        Name = "LobbyOverlay";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        LoginDialog = new LobbyLoginDialog(ui, loginLayout, bodySize);
        BrowseDialog = new LobbyBrowseGameDialog(ui, browseLayout, passwordLayout, bodySize) { Visible = false };
        SetupDialog = new LobbySetupGameDialog(ui, setupLayout, selectMapLayout, setPasswordLayout, maps, loadMap, bodySize) { Visible = false };
        AddChild(LoginDialog);
        AddChild(BrowseDialog);
        AddChild(SetupDialog);

        LoginDialog.LoginRequested += OnLoginRequested;
        LoginDialog.CloseRequested += () => CloseRequested?.Invoke();

        BrowseDialog.JoinRequested += OnJoinRequested;
        BrowseDialog.CreateRequested += OnCreateRequested;
        BrowseDialog.CloseRequested += () => CloseRequested?.Invoke();

        SetupDialog.LeaveRequested += OnLeaveRoom;
        SetupDialog.HostRoomChanged += PushHostRoomUpdate;

        lobby.LoggedIn += OnLobbyLoggedIn;
        lobby.LoginFailed += OnLobbyLoginFailed;
        lobby.GameAddedOrUpdated += _ => BrowseDialog.SyncGames(lobby.Games);
        lobby.GameRemoved += _ => BrowseDialog.SyncGames(lobby.Games);
        lobby.GameCreated += OnGameCreated;
        lobby.GameCreateFailed += OnGameCreateFailed;
        lobby.ConnectionDataReceived += OnConnectionDataReceived;
        lobby.Disconnected += OnLobbyDisconnected;
    }

    public LobbyLoginDialog LoginDialog { get; } = null!;
    public LobbyBrowseGameDialog BrowseDialog { get; } = null!;
    public LobbySetupGameDialog SetupDialog { get; } = null!;
    public TinCatLobbyClient Client => lobby;
    public NetSession? ActiveSession => activeSession;

    public event Action? CloseRequested;

    public override void _Process(double delta)
    {
        lobby.Pump();
        referee?.Pump();

        if (activeSession is not null)
        {
            activeSession.Pump();
            while (activeSession.TryTakeNotice(out var notice))
            {
                if (notice.Kind == SessionNoticeKind.Kicked
                    && pendingJoinGame is not null
                    && notice.Text.Contains("!CHECKSUM MISMATCH", StringComparison.OrdinalIgnoreCase)
                    && pendingJoinAttempt + 1 < pendingJoinChecksums.Length)
                {
                    int rejected = pendingJoinChecksums[pendingJoinAttempt];
                    int nextIndex = pendingJoinAttempt + 1;
                    int nextHash = pendingJoinChecksums[nextIndex];
                    GD.Print($"core.game.lobby: host rejected checksum 0x{rejected:x8}; retrying with compatible checksum 0x{nextHash:x8}");
                    StartJoinAttempt(pendingJoinGame, pendingJoinPassword, NetSession.OriginalProtocolVersion, pendingJoinChecksums, nextIndex);
                    return;
                }

                bool isErr = notice.Kind is SessionNoticeKind.Kicked or SessionNoticeKind.ConnectionLost or SessionNoticeKind.Error;
                var text = LobbyDialogHelper.NoticeText(notice.Text);
                if (SetupDialog.Visible) SetupDialog.SetStatus(text, isErr);
                else BrowseDialog.SetStatus(text, isErr);

                if (notice.Kind is SessionNoticeKind.Kicked or SessionNoticeKind.ConnectionLost)
                {
                    LeaveRoomToBrowser(text, isError: true);
                    return;
                }
            }

            if (activeSession.LoadingRequested && !matchLaunchPending)
                BeginMatchStart();
        }

        PumpRefereeLogin();
    }

    public void Shutdown()
    {
        if (!matchLaunched)
            CloseActiveSession();
        lobby.Dispose();
    }

    void OnLoginRequested(string serverAddress, string username, string password, string cdKey, bool saveLogin, bool createAccount)
    {
        if (!LobbyServerConfig.TryParseEndpoint(serverAddress, out string host, out int port))
        {
            LoginDialog.SetStatus("Invalid server address. Use host or host:port (e.g. 127.0.0.1:7070).", isError: true);
            return;
        }
        config = new LobbyServerConfig(host, port);
        PersistServerChoice(host, port);
        pendingSaveLogin = saveLogin;
        pendingUsername = username;
        pendingCdKey = cdKey;
        LoginDialog.SetBusy(true, $"Connecting to {host}:{port}...");
        GD.Print($"core.game.lobby: connecting to {host}:{port} as '{username}' (create={createAccount})");
        lobby.ConnectAndLogin(host, port, username, password, cdKey, createAccount);
    }

    void OnLobbyLoggedIn()
    {
        GD.Print($"core.game.lobby: logged in as '{lobby.Username}' (perm_id={lobby.PermId})");
        PersistLoginChoice();
        LoginDialog.SetBusy(false, "");
        // Go straight from login to the server browser (no character selection, no 3D village).
        LoginDialog.Visible = false;
        SetupDialog.Visible = false;
        BrowseDialog.Visible = true;
        BrowseDialog.SyncGames(lobby.Games);
        BrowseDialog.SetStatus($"Logged in as {lobby.Username} (ID {lobby.PermId}).", isError: false);
    }

    void OnLobbyLoginFailed(string reason)
    {
        GD.PrintErr($"core.game.lobby: login failed: {reason}");
        LoginDialog.SetBusy(false);
        LoginDialog.SetStatus(reason, isError: true);
    }

    void OnLobbyDisconnected(string reason)
    {
        GD.PrintErr($"core.game.lobby: disconnected: {reason}");
        if (matchLaunched) return;
        CloseActiveSession();
        SetupDialog.Visible = false;
        BrowseDialog.Visible = false;
        LoginDialog.Visible = true;
        LoginDialog.SetBusy(false);
        LoginDialog.SetStatus(reason, isError: true);
    }

    void OnJoinRequested(LobbyGameInfo game, string? password)
    {
        CloseActiveSession();
        if (string.IsNullOrWhiteSpace(game.Ip) || game.Port == 0)
        {
            BrowseDialog.SetStatus("Hosted game has no reachable address.", isError: true);
            return;
        }
        int proto = game.BuildVersion == NetSession.RemakeProtocolVersion
            ? NetSession.RemakeProtocolVersion
            : NetSession.OriginalProtocolVersion;
        int[] checksums = proto == NetSession.RemakeProtocolVersion
            ? new[] { remakeContentHash }
            : NetSession.BuildCrossplayChecksums(originalBuildChecksum);
        StartJoinAttempt(game, password, proto, checksums, attemptIndex: 0);
    }

    void StartJoinAttempt(LobbyGameInfo game, string? password, int proto, int[] checksums, int attemptIndex)
    {
        CloseActiveSession();
        int checksum = checksums[attemptIndex];
        pendingJoinGame = game;
        pendingJoinPassword = password;
        pendingJoinChecksums = checksums;
        pendingJoinAttempt = attemptIndex;
        try
        {
            GD.Print($"core.game.lobby: joining '{game.Name}' ({game.Ip}:{game.Port}) proto={proto} checksum=0x{checksum:x8} (attempt {attemptIndex + 1}/{checksums.Length})");
            var link = TinCatLink.ConnectInBackground(game.Ip, (int)game.Port, TimeSpan.FromSeconds(10));
            var opts = new NetSessionOptions
            {
                Name = lobby.Username,
                ProtocolVersion = proto,
                ContentHash = checksum,
                Password = password,
                AvatarId = (int)lobby.PermId,
                FindMap = guid => findMap(guid.Value)?.Name,
            };
            AttachSession(NetSession.Join(link, commands, opts));
            OpenRoomView($"Connecting to '{game.Name}' ({game.Ip}:{game.Port})...");
        }
        catch (Exception ex)
        {
            ClearPendingJoin();
            LeaveRoomToBrowser($"Join failed: {ex.Message}", isError: true);
        }
    }

    void ClearPendingJoin()
    {
        pendingJoinGame = null;
        pendingJoinPassword = null;
        pendingJoinChecksums = Array.Empty<int>();
        pendingJoinAttempt = 0;
    }

    void OnCreateRequested()
    {
        CloseActiveSession();
        var map = maps.FirstOrDefault(m => m.Name.Contains("MP_", StringComparison.OrdinalIgnoreCase)) ?? maps.FirstOrDefault();
        if (map is null)
        {
            BrowseDialog.SetStatus("No multiplayer map available.", isError: true);
            return;
        }
        try
        {
            var link = TinCatLink.Listen(IPAddress.Any, 0);
            int[] accepted = NetSession.BuildCrossplayChecksums(originalBuildChecksum);
            int hostChecksum = accepted[0];
            var opts = new NetSessionOptions
            {
                Name = lobby.Username,
                ProtocolVersion = NetSession.OriginalProtocolVersion,
                ContentHash = hostChecksum,
                AcceptedContentHashes = accepted,
                AvatarId = (int)lobby.PermId,
            };
            GD.Print($"core.game.lobby: hosting crossplay room on port {link.Port} checksum=0x{hostChecksum:x8} accepted=[{string.Join(", ", accepted.Select(h => $"0x{h:x8}"))}]");
            int maxP = Math.Clamp(map.Players, 2, SessionDescription.SlotCount);
            AttachSession(NetSession.HostRoom(link, commands, opts, map.Name, LobbySetupGameDialog.MapGuid(loadMap(map.Name).Map), maxP));

            string gameName = $"{lobby.Username}{Locale.Localize("!LOBBY_GAME")}";
            string desc = LobbyGameInfo.BuildDescription(opts.ProtocolVersion, 2, 1, 0, 0, new[] { lobby.Username });
            lobby.CreateGameServer(
                name: gameName,
                description: desc,
                mapName: map.Name,
                gamePort: (uint)link.Port,
                maxPlayers: (ushort)maxP,
                humanPlayers: 1,
                aiPlayers: 0,
                gameMode: 1,
                hardcore: false);
            OpenRoomView($"Hosting on port {link.Port} — registering with lobby...");
        }
        catch (Exception ex)
        {
            CloseActiveSession();
            BrowseDialog.SetStatus($"Host failed: {ex.Message}", isError: true);
        }
    }

    void AttachSession(NetSession session)
    {
        DetachSession();
        activeSession = session;
        descriptionHandler = _ =>
        {
            if (!IsInstanceValid(this) || !IsInstanceValid(SetupDialog)) return;
            if (!session.IsHost) ClearPendingJoin();
            SetupDialog.Refresh();
            if (session.IsHost) PushHostRoomUpdate();
        };
        session.DescriptionChanged += descriptionHandler;
    }

    /// <summary>
    /// The room's handlers come off the session: it goes on into the match (<see cref="LaunchNetworkMatch"/>), whose
    /// simulation pumps it while the room's nodes are freed, or it is closed.
    /// </summary>
    void DetachSession()
    {
        if (activeSession is not null && descriptionHandler is not null) activeSession.DescriptionChanged -= descriptionHandler;
        descriptionHandler = null;
    }

    void OpenRoomView(string status)
    {
        BrowseDialog.Visible = false;
        SetupDialog.BindSession(activeSession);
        SetupDialog.Visible = true;
        SetupDialog.SetStatus(status, isError: false);
    }

    void OnGameCreated(uint gameId)
    {
        activeSession?.SetGameIdAndBroadcast(gameId);
        PushHostRoomUpdate();
        SetupDialog.SetStatus($"Room open (Lobby ID {gameId}).", isError: false);
    }

    void OnGameCreateFailed(byte err, string msg)
    {
        LeaveRoomToBrowser($"Could not register game in lobby: {msg} (error {err}).", isError: true);
    }

    void PushHostRoomUpdate()
    {
        if (activeSession is not { IsHost: true } s) return;
        if (lobby.HostedGameId is TinCatLobbyClient.NoHostedGameId or TinCatLobbyClient.PendingHostedGameId) return;
        var d = s.Description;
        var humans = d.Slots.Where(sl => sl.Kind == SlotKindNet.Human && sl.IsFilled).Select(sl => sl.Name).ToArray();
        ushort aiCount = (ushort)d.Slots.Count(sl => sl.Kind == SlotKindNet.Ai);
        ushort closedCount = (ushort)d.Slots.Take(d.MaxPlayers).Count(sl => sl.Kind == SlotKindNet.Closed);
        ushort openCapacity = (ushort)Math.Max(1, d.MaxPlayers - closedCount);
        string gameName = $"{lobby.Username} {Locale.Localize("!LOBBY_GAME")}";
        string desc = LobbyGameInfo.BuildDescription(s.Options.ProtocolVersion, d.StartResources, d.WinCondition, d.FogOfWar, d.Wager, humans);

        lobby.UpdateGameServer(
            name: gameName,
            description: desc,
            mapName: d.MapName,
            maxPlayers: openCapacity,
            humanPlayers: (ushort)humans.Length,
            aiPlayers: aiCount,
            gameMode: (byte)Math.Clamp((int)d.WinCondition, 0, 255),
            hardcore: d.RankedGame != 0,
            passwordProtected: SetupDialog.HasPassword);
    }

    void OnLeaveRoom() => LeaveRoomToBrowser("Left game room.", isError: false);

    void LeaveRoomToBrowser(string status, bool isError)
    {
        CloseActiveSession();
        SetupDialog.BindSession(null);
        SetupDialog.Visible = false;
        BrowseDialog.Visible = true;
        BrowseDialog.SyncGames(lobby.Games);
        BrowseDialog.SetStatus(status, isError);
    }

    // ---- Referee match-start handoff (docs/MATCH_START.md) ----

    // the referee login of a starting match (WorldScreen +0x3624 armed, +0x3625 a login due, +0x362c tries, +0x3628 delay)
    bool refereeArmed, refereeLoginDue;
    int refereeTries, refereeDelay;

    /// <summary>
    /// The match start after <c>StartLoading</c> (match-setup-room.md §3.6, MATCH_START.md): the host takes its game off
    /// the list, then every peer logs in to the referee and registers the match; the match loads when the referee answers
    /// with the game seed (<c>RegisterGameResult 0xDB8</c>, <c>WorldScreen::OnRefereeRegisterGameResult</c> S 00431800), and
    /// only then: each peer's chests take the seed of its own answer, so a peer that started without it would build another
    /// world. The login is armed as <c>WorldScreen::OnVillageConnectionLoggedOut</c> S 004316c0 arms it (no tries, a delay
    /// of 16 frames). A lobby without a referee (the remake's: no referee server or session key) starts at once with the
    /// session's seed.
    /// </summary>
    void BeginMatchStart()
    {
        matchLaunchPending = true;
        if (activeSession is { IsHost: true } && lobby.HostedGameId is not (TinCatLobbyClient.NoHostedGameId or TinCatLobbyClient.PendingHostedGameId))
            lobby.RemoveGameServer(running: true);

        if (lobby.State == LobbyClientState.LoggedIn && lobby.RefereeServerId != 0 && lobby.SessionKey is { Length: >= 16 })
        {
            SetupDialog.SetStatus("Registering match with referee...", isError: false);
            refereeArmed = refereeLoginDue = true;
            refereeTries = 0;
            refereeDelay = 0x10;
        }
        else
        {
            GD.Print("core.game.lobby: no referee in this lobby: the match starts with the session's game seed");
            LaunchNetworkMatch();
        }
    }

    /// <summary>
    /// The referee login's pump, once per frame (<c>WorldScreen::Update</c> S 00435980): more than four tries, or a session
    /// that ended, abort the match start; else a due login waits out its delay, then goes (the remake's login asks the
    /// lobby for the referee's address first, <c>221 RequestConnectionData</c>).
    /// </summary>
    void PumpRefereeLogin()
    {
        if (!refereeArmed || matchLaunched) return;
        if (refereeTries > 4 || activeSession is null || activeSession.State == NetSessionState.None)
        {
            AbortMatchStart(refereeTries > 4 ? "The referee did not accept the login." : "The session ended before the match started.");
            return;
        }
        if (!refereeLoginDue) return;
        if (refereeDelay > 0) { refereeDelay--; return; }
        refereeLoginDue = false;
        lobby.RequestConnectionData(lobby.RefereeServerId);
    }

    /// <summary>
    /// A failed referee login (<c>LoginFailed 0xDCB</c>, <c>refConn+0x8c</c>; the remake also counts a referee address the
    /// lobby does not give and a connection that fails): one more try, armed again after <c>tries × 8 + 16</c> frames.
    /// </summary>
    void RefereeLoginFailed(string reason)
    {
        if (!refereeArmed || matchLaunched) return;
        GD.Print($"core.game.lobby: referee login failed ({reason}), try {refereeTries + 1}");
        referee?.Dispose();
        referee = null;
        refereeTries++;
        refereeLoginDue = true;
        refereeDelay = refereeTries * 8 + 16;
    }

    /// <summary>
    /// The match start's abort (<c>WorldScreen::Update</c> S 00435980: the flags cleared, the session shut down, back to the
    /// lobby's screen; the remake's is the game list).
    /// </summary>
    void AbortMatchStart(string reason)
    {
        refereeArmed = refereeLoginDue = false;
        GD.PrintErr($"core.game.lobby: match start aborted: {reason}");
        LeaveRoomToBrowser(reason, isError: true);
    }

    void OnConnectionDataReceived(LobbyConnectionData cd)
    {
        if (!refereeArmed || matchLaunched || cd.ServerId != lobby.RefereeServerId) return;
        if (cd.ErrorCode != 0 || string.IsNullOrWhiteSpace(cd.Ip) || cd.Port == 0)
        {
            RefereeLoginFailed($"no referee address (error {cd.ErrorCode})");
            return;
        }

        referee?.Dispose();
        var client = referee = new TinCatRefereeClient();
        // the handlers act for the current referee client only: a client replaced or handed to the match (whose connection
        // the referee closes after its answer) reports nothing to the start any more
        bool Current() => referee == client && refereeArmed && !matchLaunched;
        client.LoginSucceeded += () => { if (Current()) OnRefereeLoginSucceeded(); };
        client.LoginFailed += reason => { if (Current()) RefereeLoginFailed(reason); };
        client.RegisterGameSucceeded += (_, seed) =>
        {
            if (!Current()) return;
            // OnRefereeRegisterGameResult S 00431800: the seed (SetGameSeedIfState2 S 004082e0), then the load
            activeSession?.SetGameSeedIfState2(seed);
            GD.Print($"core.game.lobby: the referee registered the match, game seed 0x{seed:x8}");
            refereeArmed = refereeLoginDue = false;
            LaunchNetworkMatch();
        };
        client.RegisterGameFailed += (_, _, reason) =>
        {
            // [TODO] refConn+0x5c: the original's handler of a refused registration is not read; the remake ends the start
            // as the abort does
            if (Current()) AbortMatchStart($"Referee refused match: {reason}");
        };
        client.Connect(cd.Ip, (int)cd.Port, lobby.PermId, lobby.Username, lobby.SessionKey!, lobby.CdKey);
    }

    void OnRefereeLoginSucceeded()
    {
        if (activeSession is null || referee is null) return;
        var d = activeSession.Description;
        string mapSettings = $"{(char)('0' + d.WinCondition)}{(char)('0' + d.StartResources)}{(char)('0' + d.FogOfWar)}";
        byte aiCount = (byte)d.Slots.Count(s => s.Kind == SlotKindNet.Ai);
        uint[] avatars = new uint[6];
        for (int i = 0; i < 6; i++)
            avatars[i] = d.Slots[i].Kind == SlotKindNet.Human ? d.Slots[i].AvatarId : 0u;
        referee.RegisterGame(d.GameId, d.MapGuid.Value.ToByteArray(), d.MapName, mapSettings, d.RankedGame != 0, d.Wager, aiCount, avatars);
    }

    /// <summary>
    /// The match's map as <c>SetupGameDialog::SetupSession</c> S 004562d0 step 2 finds it on every peer (match-setup-room.md
    /// §3.6): the installed map with the session's map GUID (<c>GameFile_FindMapByGuidAnyType</c> S 005ac2f0), its path for
    /// <c>core.game.match</c>. A miss logs <c>Map not found</c>, a local name other than the session's logs
    /// <c>Mapnamen unterschiedlich</c>, as the original logs them. Null without a map: the original goes on with an empty
    /// map name, the remake starts no match without one and the room ends [inferred: the original's load of an empty name
    /// fails; the 0x30003 lookup has kicked a client without the map before this point].
    /// </summary>
    internal static string? SessionMapPath(SessionDescription d, Func<Guid, InstalledMap?> findMap, string log)
    {
        if (findMap(d.MapGuid.Value) is not { } found)
        {
            GD.PrintErr($"{log}: Map not found: '{d.MapName}'");
            return null;
        }
        if (!string.Equals(found.Name, d.MapName, StringComparison.Ordinal))
            GD.Print($"{log}: Mapnamen unterschiedlich: '{found.Name}' != '{d.MapName}'");
        return found.Path;
    }

    void LaunchNetworkMatch()
    {
        if (matchLaunched || activeSession is null || networkMatch is null || intents is null) return;
        if (SessionMapPath(activeSession.Description, findMap, "core.game.lobby") is not { } mapArg)
        {
            LeaveRoomToBrowser(Locale.Localize(NetSession.MapNotExisting), isError: true);
            return;
        }
        matchLaunched = true;
        var session = activeSession;
        var refClient = referee;
        DetachSession();
        SetupDialog.BindSession(null);
        activeSession = null;
        referee = null;

        networkMatch.Stage(session, refClient);
        CloseRequested?.Invoke();
        intents.Emit("core.game.match", ("map", mapArg), ("loading", true), ("back", "core.mainmenu.main"));
    }

    void CloseActiveSession()
    {
        matchLaunchPending = false;
        refereeArmed = refereeLoginDue = false;
        ClearPendingJoin();
        if (lobby.HostedGameId is not (TinCatLobbyClient.NoHostedGameId or TinCatLobbyClient.PendingHostedGameId))
            lobby.RemoveGameServer();
        referee?.Dispose();
        referee = null;
        DetachSession();
        activeSession?.Dispose();
        activeSession = null;
    }

    void PersistServerChoice(string host, int port)
    {
        if (settings is null || !settings.Has(CoreGameSettings.LobbyServerHost)) return;
        settings.Set(CoreGameSettings.LobbyServerHost, host);
        settings.Set(CoreGameSettings.LobbyServerPort, port);
    }

    void PersistLoginChoice()
    {
        if (settings is null || !settings.Has(CoreGameSettings.LobbySaveUsername)) return;
        settings.Set(CoreGameSettings.LobbySaveUsername, pendingSaveLogin);
        settings.Set(CoreGameSettings.LobbySavedUsername, pendingSaveLogin ? pendingUsername : "");
        settings.Set(CoreGameSettings.LobbySavedCdKey, pendingSaveLogin ? pendingCdKey : "");
    }

    public override void _ExitTree() => Shutdown();
}

/// <summary>Intent parameters for <c>core.game.lobby</c>.</summary>
public sealed record LobbyParams(
    string? Host = null,
    int Port = 0,
    string? User = null,
    string? Password = null,
    string? CdKey = null,
    bool AutoConnect = false);

/// <summary>Holds the active <see cref="LobbyOverlayView"/> for unattended intent handlers.</summary>
public sealed class LobbyScreen
{
    public LobbyOverlayView? View { get; internal set; }
}

/// <summary>Unattended intent handlers for <c>core.game.lobby</c>.</summary>
public sealed class LobbyHandlers
{
    readonly LobbyScreen screen;

    public LobbyHandlers(LobbyScreen screen) => this.screen = screen;

    [Handler("core.game.lobby.login")]
    void Login(LobbyLoginParams p)
    {
        if (screen.View is not { } v) return;
        if (p.Server is not null) v.LoginDialog.ServerAddress = p.Server;
        if (p.User is not null) v.LoginDialog.Username = p.User;
        if (p.Password is not null) v.LoginDialog.Password = p.Password;
        if (p.CdKey is not null) v.LoginDialog.CdKey = p.CdKey;
        if (p.Submit) v.LoginDialog.Submit(p.CreateAccount);
    }

    [Handler("core.game.lobby.browse")]
    void Browse(LobbyBrowseParams p)
    {
        if (screen.View is not { } v) return;
        if (p.Select >= 0) v.BrowseDialog.SelectRow(p.Select);
        if (p.Join) v.BrowseDialog.TriggerJoin();
        if (p.Create) v.BrowseDialog.TriggerCreate();
    }

    [Handler("core.game.lobby.room")]
    void Room(LobbyRoomParams p)
    {
        if (screen.View is not { } v || !v.SetupDialog.Visible) return;
        if (p.Ready) v.SetupDialog.TriggerReady();
    }
}

public sealed record LobbyLoginParams(string? Server = null, string? User = null, string? Password = null, string? CdKey = null, bool Submit = true, bool CreateAccount = false);
public sealed record LobbyBrowseParams(int Select = -1, bool Join = false, bool Create = false);
public sealed record LobbyRoomParams(bool Ready = false);
