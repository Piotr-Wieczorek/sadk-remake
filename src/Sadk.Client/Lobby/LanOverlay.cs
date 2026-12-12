using System.Net;
using System.Net.Sockets;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;
using Sadk.Session.Net;
using Core.Game.Rendering.FreeGame;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// <c>core.game.lan {name?, address?, host?, join?}</c>: the games of the local network, opened from the main menu's multiplayer
/// panel (<c>BtLan</c>). The original's LAN roles (1 client, 2 host; lan-and-transport.md §3.1) have the whole code path below the
/// menu, but no screen starts them; this overlay does, over the same session as the online lobby's games:
/// <list type="bullet">
/// <item><description>The list (<see cref="LanBrowseGameDialog"/>): TinCat's LAN discovery as the client's <c>BC_Start</c> /
/// <c>BC_Update</c> run it (<see cref="LanBrowser"/>, S 0041aa90, S 0041adb0), on the ports of <c>network.ini</c>
/// (<see cref="NetworkIni"/>). The player's callsign, the host port and whether a hosted game is public are settings of the
/// options' Multiplayer tab (<see cref="CoreGameSettings.Callsign"/>, <see cref="CoreGameSettings.HostPort"/>,
/// <see cref="CoreGameSettings.PublicLanGame"/>).</description></item>
/// <item><description>Create: the host's TinCat server on the host port (<c>TinCatNetwork::StartUp</c> S 0041e610 with the host's
/// mode, on <c>gamePort</c>; the remake falls back to a free port when it is taken, e.g. by a second game on the machine,
/// which the record announces as ever); a game that is not public takes only the peers of the host's own networks
/// (<see cref="LanNetworks"/>), a public one anyone who reaches the port [the remake's own]; the room as the online lobby's
/// create opens it (<see cref="NetSession.HostRoom"/>), and the room announced (<see cref="LanAnnouncement"/>: <c>BC_Start</c>,
/// <c>BC_Update</c> at every game information broadcast, <c>BC_Stop</c> when the match starts loading).</description></item>
/// <item><description>Join: the TinCat client to the selected row's address and port, or with Join with IP to an
/// <c>&lt;ip&gt;:&lt;port&gt;</c> the player types (<see cref="LanJoinIpDialog"/>; <c>ConnectToServer</c> S 0041a1b0), then the
/// room; a host's password is asked when the host refuses the join with <c>!PASSWORD_MISMATCH</c> (a LAN record carries no
/// password flag).</description></item>
/// <item><description>The room (<see cref="LobbySetupGameDialog"/>) and the match as after the online lobby, without the lobby
/// server and the referee: the session's game seed stays 0 (the referee's <c>RegisterGameResult</c> is its only writer,
/// <c>SetGameSeedIfState2</c> S 004082e0, and a LAN session has no game id), so the match has no lobby chests
/// (<c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0), as a role 2 session of the original would have none.</description></item>
/// </list>
/// The sessions speak the remake's protocol (<see cref="NetSession.RemakeProtocolVersion"/>, the content hash as the join's
/// second gate): only remakes offer LAN games.
/// </summary>
[Overlay("core.game.lan", Modal = true)]
public sealed class LanOverlay : Overlay<LanParams>
{
    readonly LanScreen screen;
    readonly NetworkMatchBridge networkMatch;
    readonly ModContext ctx;
    LanOverlayView? view;

    public LanOverlay(LanScreen screen, NetworkMatchBridge networkMatch, ModContext ctx)
    {
        this.screen = screen;
        this.networkMatch = networkMatch;
        this.ctx = ctx;
    }

    protected override object? Open(LanParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        int? bodySize = FreeGameOverlay.BodyFontSize(rc);
        var maps = FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch);
        var commands = ctx.Simulation?.Commands ?? new CommandRegistry();
        int contentHash = ctx.Simulation is not null ? NetSession.ContentHash(MatchIdentity.Of(ctx.Simulation, ctx.Registry)) : 0;
        var ini = rc.Vfs.Find(NetworkIni.FileName) is { } entry ? NetworkIni.Parse(rc.Vfs.ReadAllBytes(entry)) : new NetworkIni();

        view = new LanOverlayView(
            ui,
            rc.Document(LanBrowseGameDialog.LayoutFile),
            rc.Document(LanJoinIpDialog.LayoutFile),
            rc.Document(LobbyPasswordDialog.LayoutFile),
            rc.Document(LobbySetupGameDialog.LayoutFile),
            rc.Document(LobbySelectMapDialog.LayoutFile),
            rc.Document(LobbySetPasswordDialog.LayoutFile),
            ini,
            maps,
            name => LobbyOverlay.LoadMapAndPreview(rc, maps, name),
            guid => MatchMaps.FindByGuid(rc.Vfs, guid),
            commands,
            contentHash,
            ctx.Settings,
            networkMatch,
            Intents,
            bodySize);
        view.SetupDialog.Registry = rc.Registry;
        view.CloseRequested += Close;
        screen.View = view;

        if (p.Name is { Length: > 0 } name) view.CallsignOverride = name;
        if (p.Host) view.BrowseDialog.TriggerCreate();
        else if (p.Join && p.Address is { } address) view.JoinAddress(address);
        return view;
    }

    public override void Closed()
    {
        if (screen.View == view) screen.View = null;
        view?.Shutdown();
        view = null;
    }
}

/// <summary>
/// The LAN overlay's node: owns the list's <see cref="LanBrowser"/>, the room's <see cref="NetSession"/> and its
/// <see cref="LanAnnouncement"/>, pumps them every frame, and goes from <see cref="LanBrowseGameDialog"/> to
/// <see cref="LobbySetupGameDialog"/> and on into a networked <c>core.game.match</c> (<see cref="NetworkMatchBridge"/>).
/// </summary>
public sealed partial class LanOverlayView : Control
{
    readonly NetworkIni ini = new();
    readonly IReadOnlyList<FreeGameMap> maps = Array.Empty<FreeGameMap>();
    readonly Func<string, (S2mMap? Map, byte[]? Preview)> loadMap = _ => (null, null);
    readonly Func<Guid, InstalledMap?> findMap = _ => null;
    readonly CommandRegistry commands = new();
    readonly int contentHash;
    readonly ModSettings? settings;
    readonly NetworkMatchBridge? networkMatch;
    readonly IntentEmitter? intents;
    readonly LobbyPasswordDialog? passwordDialog;
    readonly LanJoinIpDialog? joinIpDialog;

    LanBrowser? browser;
    int shownVersion = -1;
    bool statusHeld;
    NetSession? activeSession;
    Action<SessionDescription>? descriptionHandler;
    LanAnnouncement? announcement;
    (string Host, int Port)? pendingJoin;
    bool matchLaunched, skipOwnJoin;

    public LanOverlayView() { }

    public LanOverlayView(
        UiBuilder ui,
        System.Xml.Linq.XDocument? browseLayout,
        System.Xml.Linq.XDocument? joinIpLayout,
        System.Xml.Linq.XDocument? passwordLayout,
        System.Xml.Linq.XDocument? setupLayout,
        System.Xml.Linq.XDocument? selectMapLayout,
        System.Xml.Linq.XDocument? setPasswordLayout,
        NetworkIni ini,
        IReadOnlyList<FreeGameMap> maps,
        Func<string, (S2mMap? Map, byte[]? Preview)> loadMap,
        Func<Guid, InstalledMap?> findMap,
        CommandRegistry commands,
        int contentHash,
        ModSettings? settings,
        NetworkMatchBridge networkMatch,
        IntentEmitter intents,
        int? bodySize)
    {
        this.ini = ini;
        this.maps = maps;
        this.loadMap = loadMap;
        this.findMap = findMap;
        this.commands = commands;
        this.contentHash = contentHash;
        this.settings = settings;
        this.networkMatch = networkMatch;
        this.intents = intents;

        Name = "LanOverlay";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        BrowseDialog = new LanBrowseGameDialog(ui, browseLayout, bodySize);
        SetupDialog = new LobbySetupGameDialog(ui, setupLayout, selectMapLayout, setPasswordLayout, maps, loadMap, bodySize) { Visible = false };
        joinIpDialog = new LanJoinIpDialog(ui, joinIpLayout, bodySize);
        passwordDialog = new LobbyPasswordDialog(ui, passwordLayout, bodySize);
        AddChild(BrowseDialog);
        AddChild(SetupDialog);
        AddChild(joinIpDialog);
        AddChild(passwordDialog);

        BrowseDialog.JoinRequested += (host, port) => StartJoin(host, port, password: null);
        BrowseDialog.JoinIpRequested += () => joinIpDialog.Open(CoreGameSettings.Values.Get<string>(CoreGameSettings.LanLastAddress));
        joinIpDialog.Submitted += (ip, port) =>
        {
            // the address is kept for the next Join with IP
            if (settings is not null && settings.Has(CoreGameSettings.LanLastAddress)) settings.Set(CoreGameSettings.LanLastAddress, $"{ip}:{port}");
            StartJoin(ip.ToString(), port, password: null);
        };
        BrowseDialog.CreateRequested += OnCreateRequested;
        BrowseDialog.RefreshRequested += OnRefreshRequested;
        BrowseDialog.CloseRequested += () => CloseRequested?.Invoke();
        SetupDialog.LeaveRequested += () => LeaveRoomToList(Text("!core.game.lan.left"), isError: false);
        passwordDialog.Submitted += pw =>
        {
            if (pendingJoin is { } j) StartJoin(j.Host, j.Port, pw);
        };
        passwordDialog.Cancelled += () => pendingJoin = null;
    }

    public LanBrowseGameDialog BrowseDialog { get; } = null!;
    public LobbySetupGameDialog SetupDialog { get; } = null!;

    /// <summary>
    /// Join with IP's dialog.
    /// </summary>
    public LanJoinIpDialog? JoinIpDialog => joinIpDialog;

    /// <summary>
    /// The room's session while the room is open.
    /// </summary>
    public NetSession? ActiveSession => activeSession;

    /// <summary>
    /// The room's announcement while a hosted room is open and shown on the network.
    /// </summary>
    public LanAnnouncement? Announcement => announcement;

    public event Action? CloseRequested;

    public override void _Ready()
    {
        // the list searches from the start, unless the overlay opened straight into a room (core.game.lan?host=true)
        if (activeSession is null) OpenList();
    }

    public override void _Process(double delta)
    {
        if (browser is not null)
        {
            browser.Pump();
            if (browser.Version != shownVersion)
            {
                shownVersion = browser.Version;
                BrowseDialog.SyncGames(browser.Games);
                ShowListStatus();
            }
        }

        if (activeSession is null) return;
        activeSession.Pump();
        announcement?.Pump();
        while (activeSession is not null && activeSession.TryTakeNotice(out var notice))
        {
            if (notice.Kind == SessionNoticeKind.Kicked && pendingJoin is not null
                && notice.Text.Contains("!PASSWORD_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                // the host wants a password: ask for it, then join again with it
                var join = pendingJoin;
                LeaveRoomToList(Text("!core.game.lan.password"), isError: false);
                pendingJoin = join;
                passwordDialog?.Open();
                return;
            }
            // a host's own join, made with the room, keeps the line that says where the room is open
            if (skipOwnJoin && notice.Kind == SessionNoticeKind.Joined)
            {
                skipOwnJoin = false;
                continue;
            }
            bool isError = notice.Kind is SessionNoticeKind.Kicked or SessionNoticeKind.ConnectionLost or SessionNoticeKind.Error;
            var text = LobbyDialogHelper.NoticeText(notice.Text);
            SetupDialog.SetStatus(text, isError);
            if (notice.Kind is SessionNoticeKind.Kicked or SessionNoticeKind.ConnectionLost)
            {
                LeaveRoomToList(text, isError: true);
                return;
            }
        }
        if (activeSession is { LoadingRequested: true } && !matchLaunched) LaunchNetworkMatch();
    }

    /// <summary>
    /// The overlay closes: the room's session ends unless the match took it; the sockets close.
    /// </summary>
    public void Shutdown()
    {
        if (!matchLaunched) CloseActiveSession();
        CloseList();
    }

    void OpenList()
    {
        CloseList();
        shownVersion = -1;
        try
        {
            browser = new LanBrowser(ini);
        }
        catch (SocketException e)
        {
            GD.PrintErr($"core.game.lan: the LAN search cannot open UDP port {ini.BroadcastPort}: {e.Message}");
            BrowseDialog.SetStatus(Text("!core.game.lan.nosearch", ini.BroadcastPort), isError: true);
            statusHeld = true;
        }
    }

    void CloseList()
    {
        browser?.Dispose();
        browser = null;
    }

    void OnRefreshRequested()
    {
        statusHeld = false;
        if (browser is null) OpenList();
        browser?.Refresh();
        ShowListStatus();
    }

    // the list's line: searching, or how many games it shows; an error stays until the player acts
    void ShowListStatus()
    {
        if (statusHeld || browser is null) return;
        int n = browser.Games.Count;
        BrowseDialog.SetStatus(n == 0 ? Text("!core.game.lan.searching") : Text("!core.game.lan.found", n));
    }

    void ListError(string text)
    {
        BrowseDialog.SetStatus(text, isError: true);
        statusHeld = true;
    }

    void OnCreateRequested()
    {
        CloseActiveSession();
        statusHeld = false;
        var map = maps.FirstOrDefault(m => m.Name.Contains("MP_", StringComparison.OrdinalIgnoreCase)) ?? (maps.Count > 0 ? maps[0] : null);
        if (map is null)
        {
            ListError(Text("!core.game.lan.nomap"));
            return;
        }
        string name = Callsign;
        bool isPublic = PublicGame;
        TinCatLink? link = null;
        try
        {
            link = ListenOnHostPort(isPublic);
            var opts = new NetSessionOptions { Name = name, ProtocolVersion = NetSession.RemakeProtocolVersion, ContentHash = contentHash };
            int maxPlayers = Math.Clamp(map.Players, 2, SessionDescription.SlotCount);
            var session = NetSession.HostRoom(link, commands, opts, map.Name, LobbySetupGameDialog.MapGuid(loadMap(map.Name).Map), maxPlayers,
                matchSettings: settings is not null ? MatchSettings.From(settings).Record : null);
            link = null;
            AttachSession(session);
            skipOwnJoin = true;
            string status;
            try
            {
                announcement = new LanAnnouncement(session, session.Link is TinCatLink t ? t.Port : ini.GamePort, ini);
                status = Text(isPublic ? "!core.game.lan.hostingpublic" : "!core.game.lan.hosting", PortOf(session));
            }
            catch (SocketException e)
            {
                // the room stays: players join it by address
                GD.PrintErr($"core.game.lan: the room cannot be announced on UDP port {ini.BroadcastPort + 1}: {e.Message}");
                status = Text("!core.game.lan.unseen", PortOf(session), ini.BroadcastPort + 1);
            }
            GD.Print($"core.game.lan: hosting '{name}' on TCP port {PortOf(session)} ({(isPublic ? "public" : "local network only")}), map {map.Name}, {maxPlayers} players");
            CloseList();
            OpenRoom(status);
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or ArgumentException)
        {
            link?.Dispose();
            CloseActiveSession();
            ListError(Text("!core.game.lan.hostfailed", e.Message));
        }
    }

    static int PortOf(NetSession session) => session.Link is TinCatLink t ? t.Port : 0;

    /// <summary>
    /// The host's TinCat server on the host port (<see cref="HostPort"/>); when that port is taken, on a free one [the remake's
    /// own: the original fails the start-up; the LAN record carries the port the players connect to, so the room is found all
    /// the same]. Not <paramref name="isPublic"/>: only the peers of the host's own networks get in (<see cref="LanNetworks"/>).
    /// </summary>
    TinCatLink ListenOnHostPort(bool isPublic)
    {
        var options = isPublic ? null : new Sadk.Net.Transport.TinCatPeerOptions { AcceptRemote = LocalPeerOnly };
        int port = HostPort;
        try
        {
            return TinCatLink.Listen(IPAddress.Any, port, options);
        }
        catch (SocketException e)
        {
            GD.Print($"core.game.lan: TCP port {port} is taken ({e.SocketErrorCode}): hosting on a free port");
            return TinCatLink.Listen(IPAddress.Any, 0, options);
        }
    }

    // a game that is not public: a peer from outside the host's networks is turned away before its logon
    static bool LocalPeerOnly(IPEndPoint remote)
    {
        if (LanNetworks.IsLocal(remote.Address)) return true;
        GD.Print($"core.game.lan: refused {remote}: the game is not public, and the peer is outside the local network");
        return false;
    }

    /// <summary>
    /// The callsign the sessions carry: an unattended run's <c>name</c>, else the setting (<see cref="CoreGameSettings.Callsign"/>);
    /// an empty one plays as <see cref="CoreGameSettings.DefaultCallsign"/>.
    /// </summary>
    public string Callsign
    {
        get
        {
            if (CallsignOverride is { Length: > 0 } o) return o;
            var s = CoreGameSettings.Values.Get<string>(CoreGameSettings.Callsign).Trim();
            return s.Length > 0 ? s : CoreGameSettings.DefaultCallsign;
        }
    }

    /// <summary>
    /// An unattended run's callsign (<c>core.game.lan?name=</c>), not kept.
    /// </summary>
    public string? CallsignOverride { get; set; }

    /// <summary>
    /// The TCP port a hosted game listens on: the setting (<see cref="CoreGameSettings.HostPort"/>) when it is 1..65535, else
    /// <c>network.ini</c>'s <c>gamePort</c>.
    /// </summary>
    int HostPort => CoreGameSettings.Values.Get<int>(CoreGameSettings.HostPort) is var p and >= 1 and <= 65535 ? p : ini.GamePort;

    /// <summary>
    /// Whether a hosted game is public (<see cref="CoreGameSettings.PublicLanGame"/>).
    /// </summary>
    static bool PublicGame => CoreGameSettings.Values.Get<bool>(CoreGameSettings.PublicLanGame);

    /// <summary>
    /// Joins <paramref name="address"/> as Join with IP does (<c>&lt;ip&gt;:&lt;port&gt;</c>); a malformed one is named on the
    /// list's status line.
    /// </summary>
    public void JoinAddress(string address)
    {
        if (LanAddress.TryParse(address, out var ip, out int port)) StartJoin(ip.ToString(), port, password: null);
        else ListError(Text("!Invalid IP address"));
    }

    void StartJoin(string host, int port, string? password)
    {
        CloseActiveSession();
        statusHeld = false;
        string name = Callsign;
        try
        {
            GD.Print($"core.game.lan: joining {host}:{port} as '{name}'");
            var link = TinCatLink.ConnectInBackground(host, port, TimeSpan.FromSeconds(10));
            var opts = new NetSessionOptions
            {
                Name = name,
                ProtocolVersion = NetSession.RemakeProtocolVersion,
                ContentHash = contentHash,
                Password = password,
                FindMap = guid => findMap(guid.Value)?.Name,
            };
            AttachSession(NetSession.Join(link, commands, opts));
            pendingJoin = (host, port);
            CloseList();
            OpenRoom(Text("!core.game.lan.joining", $"{host}:{port}"));
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or ArgumentException)
        {
            LeaveRoomToList(Text("!core.game.lan.joinfailed", e.Message), isError: true);
        }
    }

    void AttachSession(NetSession session)
    {
        DetachSession();
        activeSession = session;
        descriptionHandler = _ =>
        {
            if (!IsInstanceValid(this) || !IsInstanceValid(SetupDialog)) return;
            // the host's description arrived: the join went through
            if (!session.IsHost) pendingJoin = null;
            SetupDialog.Refresh();
        };
        session.DescriptionChanged += descriptionHandler;
    }

    void DetachSession()
    {
        if (activeSession is not null && descriptionHandler is not null) activeSession.DescriptionChanged -= descriptionHandler;
        descriptionHandler = null;
    }

    void OpenRoom(string status)
    {
        BrowseDialog.Visible = false;
        SetupDialog.BindSession(activeSession);
        SetupDialog.Visible = true;
        SetupDialog.SetStatus(status, isError: false);
    }

    void LeaveRoomToList(string status, bool isError)
    {
        CloseActiveSession();
        SetupDialog.BindSession(null);
        SetupDialog.Visible = false;
        BrowseDialog.Visible = true;
        OpenList();
        BrowseDialog.SetStatus(status, isError);
        statusHeld = true;
    }

    /// <summary>
    /// The match starts: the room's handlers come off the session (the match's simulation pumps it from now on), the
    /// announcement ends (<c>BC_Stop</c>, <c>BeginGameStarting</c> S 0040b170), and <c>core.game.match</c> loads the session's map
    /// at once: a LAN session has no referee to wait for (<see cref="LobbyOverlayView"/> waits for its game seed).
    /// </summary>
    void LaunchNetworkMatch()
    {
        if (matchLaunched || activeSession is null || networkMatch is null || intents is null) return;
        if (LobbyOverlayView.SessionMapPath(activeSession.Description, findMap, "core.game.lan") is not { } mapArg)
        {
            LeaveRoomToList(Text(NetSession.MapNotExisting), isError: true);
            return;
        }
        matchLaunched = true;
        var session = activeSession;
        DetachSession();
        announcement?.Dispose();
        announcement = null;
        SetupDialog.BindSession(null);
        activeSession = null;
        GD.Print($"core.game.lan: the match starts on {mapArg}");

        networkMatch.Stage(session);
        CloseRequested?.Invoke();
        intents.Emit("core.game.match", ("map", mapArg), ("loading", true), ("back", "core.mainmenu.main"));
    }

    void CloseActiveSession()
    {
        announcement?.Dispose();
        announcement = null;
        DetachSession();
        activeSession?.Dispose();
        activeSession = null;
        pendingJoin = null;
        skipOwnJoin = false;
    }

    // a text key translated (a notice's text may be a key such as !PASSWORD_MISMATCH, or plain), its {n} filled
    static string Text(string text, params object[] args)
    {
        var s = text.StartsWith('!') ? Locale.Localize(text) : text;
        return args.Length == 0 ? s : string.Format(System.Globalization.CultureInfo.CurrentCulture, s, args);
    }

    public override void _ExitTree() => Shutdown();
}

/// <summary>
/// <c>core.game.lan</c>'s parameters (unattended runs): <c>name</c> a callsign for this opening (not kept; null: the setting's),
/// <c>host</c> creates a room at once, <c>join</c> joins <c>address</c> (<c>&lt;ip&gt;:&lt;port&gt;</c>) at once.
/// </summary>
public sealed record LanParams(string? Name = null, string? Address = null, bool Host = false, bool Join = false);

/// <summary>
/// The open <see cref="LanOverlayView"/>, for the unattended handlers.
/// </summary>
public sealed class LanScreen
{
    public LanOverlayView? View { get; internal set; }
}

/// <summary>
/// Unattended handlers of the LAN overlay: <c>core.game.lan.browse {select, refresh, join, joinip, create}</c> (<c>joinip</c>
/// an <c>&lt;ip&gt;:&lt;port&gt;</c> confirmed in Join with IP) and <c>core.game.lan.room {ready}</c>.
/// </summary>
public sealed class LanHandlers
{
    readonly LanScreen screen;

    public LanHandlers(LanScreen screen) => this.screen = screen;

    [Handler("core.game.lan.browse")]
    void Browse(LanBrowseParams p)
    {
        if (screen.View is not { } v) return;
        if (p.Select >= 0) v.BrowseDialog.SelectRow(p.Select);
        if (p.Refresh) v.BrowseDialog.TriggerRefresh();
        if (p.Join) v.BrowseDialog.TriggerJoin();
        if (p.JoinIp is not null) v.JoinIpDialog?.SubmitAddress(p.JoinIp);
        if (p.Create) v.BrowseDialog.TriggerCreate();
    }

    [Handler("core.game.lan.room")]
    void Room(LanRoomParams p)
    {
        if (screen.View is not { } v || !v.SetupDialog.Visible) return;
        if (p.Ready) v.SetupDialog.TriggerReady();
    }
}

public sealed record LanBrowseParams(int Select = -1, bool Refresh = false, bool Join = false, string? JoinIp = null, bool Create = false);
public sealed record LanRoomParams(bool Ready = false);
