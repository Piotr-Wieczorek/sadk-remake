using System.Net;
using Godot;
using Sadk.Net.Lobby;
using Sadk.Engine;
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
/// The rooms are the remake's (<see cref="LobbyRooms"/>): a host opens one on the remake's protocol with the mod set's content
/// hash and the profile's match settings, as a LAN host does; the game list shows only remake rooms; a join speaks the remake's
/// protocol.
/// </para>
/// <para>
/// A room on a map with mods of its own is entered as the LAN's is (<see cref="LanOverlay"/>, <see cref="RoomEntry"/>): the overlay is
/// opened again with the map (<c>room=host&amp;map=…</c>, <c>room=join&amp;game=…&amp;map=…</c>) once the map's mod set is loaded. The login
/// outlives the switch: the lobby's connection is handed to the overlay that opens after it (<see cref="RoomCarry.Lobby"/>); it is of the
/// engine's own types and keeps no handler, so nothing of the old set stays loaded. A lobby that cut the connection meanwhile asks for
/// the login again.
/// </para>
/// <para>
/// [TODO] lobby-screens.md: the account and avatar screens (character selection) and the 3D village (<c>WorldScreen</c>)
/// with the village connection; the room is opened from the game list instead. [TODO] MATCH_START.md: the referee's
/// connection in and after the match (<c>0xDC0 FinishGame</c>, <c>0xDD4 GiveUpGame</c>, <c>0xDAC ClaimChest</c>): the
/// staged client is held by the match but not pumped.
/// </para>
/// </summary>
[Overlay("core.game.lobby", Modal = true)]
public sealed class LobbyOverlay : Overlay<LobbyParams>, IMapMode
{
    /// <summary>
    /// The overlay's intent.
    /// </summary>
    public const string Intent = "core.game.lobby";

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

    public MapUse? MapOf(Sadk.Engine.Intents.Intent args) =>
        IntentParams.Create<LobbyParams>(args) is { Room.Length: > 0, Map: { Length: > 0 } map } p
            ? RoomEntry.UseOf(map, p.Room == "join" ? RoomNeeds.Parse(p.Needs, map) : null)
            : null;

    protected override void Reopen(LobbyParams p) => view?.EnterRoom(p);

    protected override object? Open(LobbyParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        int? bodySize = FreeGameOverlay.BodyFontSize(rc);

        var config = ResolveServerConfig(rc, p);
        var maps = FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch);
        var commands = ctx.Simulation?.Commands ?? new CommandRegistry();
        var entry = RoomEntry.Of(ctx);
        var carry = entry.Take(Intent);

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
            (guid, hash) => MatchMaps.FindByGuid(rc.Vfs, guid, hash),
            commands,
            entry,
            carry,
            ctx.Settings,
            networkMatch,
            Intents,
            bodySize,
            rc.Registry);

        view.SetupDialog.Registry = rc.Registry;
        view.SetupDialog.AttachSavePicker(ui, rc.Document(Hud.LoadSavePanel.LayoutFile));
        view.SetupDialog.Palette = PlayerPalette.Of(rc);
        view.SetupDialog.Emblems = TeamEmblems.Of(rc);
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

        if (view.ResumeLogin()) view.EnterRoom(p);
        else if (p.AutoConnect && !string.IsNullOrEmpty(view.LoginDialog.Username))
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
    readonly Func<Guid, string, InstalledMap?> findMap = (_, _) => null;
    readonly CommandRegistry commands = new();
    readonly RoomEntry entry = null!;
    readonly ModSettings? settings;
    // the set's registry: the slot column's choices of a registry kind's entries and the host's check of them
    readonly Sadk.Engine.Registry.Registry? registry;
    readonly NetworkMatchBridge? networkMatch;
    readonly IntentEmitter? intents;
    readonly TinCatLobbyClient lobby;

    NetSession? activeSession;
    // the room's handler on the active session's description, taken off before the session goes into the match
    Action<SessionDescription>? descriptionHandler;
    TinCatRefereeClient? referee;
    bool matchLaunchPending;
    bool matchLaunched;
    bool pendingSaveLogin;
    string pendingUsername = "";
    string pendingCdKey = "";
    // the overlay was asked for again with another map or without one: what it leaves behind if the set is switched for it
    bool switching;
    RoomStatus? listStatus;
    RoomSettings? reopens;
    string? joinPassword;
    // a room to open once the lobby has taken the last one off its list
    FreeGameMap? hostNext;
    // the save the host chose for the room hostNext opens (LobbySetupGameDialog.PendingSaveFor), chosen again once it is open
    string? saveNext;
    (LobbyGameInfo Game, string? Password)? joinedAt;
    string seenNeeds = "";

    // assetshare (docs/remake/multiplayer.md §4): the host's server of its room; a player's fetch before it joins, for which room, and
    // how many fetches in a row did not let it in
    AssetServer? assets;
    RoomFetch? fetching;
    (RoomNeeds Needs, LobbyGameInfo Game, string? Password) fetchFor;

    // the connection ladder (docs/remake/multiplayer.md §3): the host's socket and its registration at the lobby's rendezvous
    UdpLink? hostLink;
    Rendezvous? hostRendezvous;
    int fetchRounds;
    bool checkRoom;

    public LobbyOverlayView() => lobby = new();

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
        Func<Guid, string, InstalledMap?> findMap,
        CommandRegistry commands,
        RoomEntry entry,
        RoomCarry? carry,
        ModSettings? settings,
        NetworkMatchBridge networkMatch,
        IntentEmitter intents,
        int? bodySize,
        Sadk.Engine.Registry.Registry? registry = null)
    {
        this.registry = registry;
        this.config = config;
        this.maps = maps;
        this.loadMap = loadMap;
        this.findMap = findMap;
        this.commands = commands;
        this.entry = entry;
        lobby = carry?.Lobby ?? new();
        reopens = carry?.Room;
        joinPassword = carry?.JoinPassword;
        listStatus = carry?.Status;
        this.settings = settings;
        this.networkMatch = networkMatch;
        this.intents = intents;

        Name = "LobbyOverlay";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        LoginDialog = new LobbyLoginDialog(ui, loginLayout, bodySize);
        BrowseDialog = new LobbyBrowseGameDialog(ui, browseLayout, passwordLayout, bodySize) { Visible = false };
        SetupDialog = new LobbySetupGameDialog(ui, setupLayout, selectMapLayout, setPasswordLayout, maps, loadMap, bodySize, entry,
            settings is not null ? FreeGameOverlay.SlotColumnOf(settings, registry) : null) { Visible = false };
        AddChild(LoginDialog);
        AddChild(BrowseDialog);
        AddChild(SetupDialog);

        LoginDialog.LoginRequested += OnLoginRequested;
        LoginDialog.CloseRequested += CloseByPlayer;

        BrowseDialog.Check = game => LobbyRooms.NeedsOf(game) is { } needs ? entry.Join(needs) : null;
        BrowseDialog.JoinRequested += OnJoinRequested;
        BrowseDialog.CreateRequested += OnCreateRequested;
        BrowseDialog.CloseRequested += CloseByPlayer;

        SetupDialog.LeaveRequested += OnLeaveRoom;
        SetupDialog.HostRoomChanged += PushHostRoomUpdate;
        SetupDialog.MapRequested += RequestRoom;

        lobby.LoggedIn += OnLobbyLoggedIn;
        lobby.LoginFailed += OnLobbyLoginFailed;
        lobby.GameAddedOrUpdated += OnLobbyGameChanged;
        lobby.GameRemoved += OnLobbyGameRemoved;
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

    void CloseByPlayer()
    {
        switching = false;
        CloseRequested?.Invoke();
    }

    void OnLobbyGameChanged(LobbyGameInfo game) => SyncGameList();
    void OnLobbyGameRemoved(uint id) => SyncGameList();

    /// <summary>
    /// The lobby's connection leaves this view without a handler, for the one that opens after the mod set was switched.
    /// </summary>
    void ReleaseLobby()
    {
        lobby.LoggedIn -= OnLobbyLoggedIn;
        lobby.LoginFailed -= OnLobbyLoginFailed;
        lobby.GameAddedOrUpdated -= OnLobbyGameChanged;
        lobby.GameRemoved -= OnLobbyGameRemoved;
        lobby.GameCreated -= OnGameCreated;
        lobby.GameCreateFailed -= OnGameCreateFailed;
        lobby.ConnectionDataReceived -= OnConnectionDataReceived;
        lobby.Disconnected -= OnLobbyDisconnected;
    }

    /// <summary>
    /// With a connection that is logged in already (handed over by the overlay before the switch) the list is shown at once. False for a
    /// new connection.
    /// </summary>
    public bool ResumeLogin()
    {
        if (lobby.State != LobbyClientState.LoggedIn) return false;
        LoginDialog.Visible = false;
        BrowseDialog.Visible = true;
        SyncGameList();
        GD.Print($"core.game.lobby: still logged in as '{lobby.Username}'");
        if (listStatus is { } status) Say(status);
        listStatus = null;
        return true;
    }

    // a line in the list, and a box for what the line may be too short for
    void Say(RoomStatus status)
    {
        BrowseDialog.SetStatus(status.Text, status.IsError);
        if (status.Box) intents?.Emit(EngineIds.Message, ("title", "!engine.map.title"), ("text", status.Text));
    }

    void Refuse(string text) => Say(new(text, IsError: true, Box: true));

    // the overlay again on a map (or on none), which the gate lets in: here if the loaded set is the map's, else in a new one
    void Again(params (string, object)[] parameters)
    {
        switching = true;
        intents?.Emit(LobbyOverlay.Intent, parameters);
    }

    /// <summary>
    /// The room the overlay was opened again for, whose map's mods are loaded now: opened (or the host's open one set to the map), or
    /// joined.
    /// </summary>
    public void EnterRoom(LobbyParams p)
    {
        switching = false;
        if (lobby.State != LobbyClientState.LoggedIn) return;
        if (p.Room == "host" && p.Map is { Length: > 0 } path)
        {
            if (maps.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Name, path, StringComparison.OrdinalIgnoreCase)) is not { } map) return;
            OpenRoomOn(map);
            // the save the host chose before the mod set changed (LobbySetupGameDialog.PendingSaveFor): now, or once the room is open
            if (p.Save is { Length: > 0 } save)
            {
                if (activeSession is { IsHost: true }) SetupDialog.ChooseSave(save);
                else saveNext = save;
            }
        }
        else if (p.Room == "join")
        {
            var password = joinPassword;
            joinPassword = null;
            if (lobby.FindGame((uint)p.Game) is { } game) StartJoin(game, password);
            else Say(new(Locale.Fetch("!core.game.room.gone"), IsError: true));
        }
    }

    /// <summary>
    /// The host wants a room on the map, or the open room to go on there: at once when the map's mods are the loaded ones, else once they
    /// are.
    /// </summary>
    void RequestRoom(FreeGameMap map)
    {
        var verdict = entry.Host(map.Path);
        if (verdict.Step == RoomStep.Go) OpenRoomOn(map);
        else if (verdict.Step == RoomStep.Enter)
        {
            // a save the host chose on this map is chosen again once the room is open in the map's mod set
            if (SetupDialog.PendingSaveFor(map.Path) is { } save) Again(("room", "host"), ("map", map.Path), ("save", save));
            else Again(("room", "host"), ("map", map.Path));
        }
        else if (SetupDialog.Visible) SetupDialog.SetStatus(verdict.Text, isError: true);
        else Refuse(verdict.Text);
    }

    void OpenRoomOn(FreeGameMap map)
    {
        if (activeSession is { IsHost: true })
        {
            SetupDialog.SetMap(map);
            PushHostRoomUpdate();
        }
        else hostNext = map;
    }

    // the host's rendezvous (docs/remake/multiplayer.md §3): registered for the room's lobby game once the lobby gave it an id; a joiner
    // that does not reach the host directly meets it there, and the host punches toward it and binds the pair's relay
    void PumpRendezvous()
    {
        if (hostRendezvous is null && hostLink is not null && activeSession is { IsHost: true }
            && lobby.HostedGameId is not (TinCatLobbyClient.NoHostedGameId or TinCatLobbyClient.PendingHostedGameId) && RendezvousServer() is { } server)
        {
            hostRendezvous = new Rendezvous(hostLink.Node, server);
            hostRendezvous.Register((int)lobby.HostedGameId, Rendezvous.OwnAddresses(hostLink.Port));
            GD.Print($"core.game.lobby: the room registered at the lobby's rendezvous {server} as game {lobby.HostedGameId}");
        }
        if (hostRendezvous is null) return;
        hostRendezvous.Pump();
        while (hostRendezvous.TryTakePeer(out var peer))
            GD.Print($"core.game.lobby: {peer.Outside} meets the room through the rendezvous{(peer.Relay is { } r ? $" (relay {r})" : "")}: punching toward it");
    }

    // the lobby's rendezvous: the lobby server's host on the rendezvous port; null when the name does not resolve
    IPEndPoint? RendezvousServer()
    {
        try { return config.Host.Length > 0 ? new IPEndPoint(NetAddress.Resolve(config.Host), Rendezvous.DefaultPort) : null; }
        catch (System.Net.Sockets.SocketException) { return null; }
    }

    /// <summary>
    /// The lobby's rooms run on the engine's UDP link and the lobby's connection ladder (docs/remake/multiplayer.md §2 "Links", §3):
    /// the rendezvous, the hole punch and the relay speak from the UDP link's own socket, which no other link lends them. A mod's link in
    /// place of <c>engine.udp</c> carries the LAN's rooms and headless runs; for a lobby room it is said in the log, not passed over.
    /// </summary>
    static void SayTheLobbyRunsOnUdp()
    {
        if (NetLinks.Registry.Current.Find(NetLinks.Udp) is { } entry)
            GD.PushWarning($"core.game.lobby: the lobby's rooms run on the engine's UDP link and the lobby's connection ladder; the link " +
                           $"{NetLinks.Udp} of the mod {entry.Owner} carries the LAN's rooms and headless runs, not a lobby room");
    }

    // a lobby room's socket: the host port of the options (core.game.multiplayer.port), a free one when it is taken
    static UdpLink ListenOnHostPort()
    {
        SayTheLobbyRunsOnUdp();
        int port = CoreGameSettings.Values.Get<int>(CoreGameSettings.HostPort) is var p and >= 1 and <= 65535 ? p : new NetworkIni().GamePort;
        try { return UdpLink.Listen(IPAddress.Any, port); }
        catch (System.Net.Sockets.SocketException e)
        {
            GD.Print($"core.game.lobby: UDP port {port} is taken ({e.SocketErrorCode}): hosting on a free port");
            return UdpLink.Listen(IPAddress.Any, 0);
        }
    }

    void RequestJoin(RoomVerdict verdict, RoomNeeds needs, LobbyGameInfo game, string? password)
    {
        joinPassword = password;
        BrowseDialog.SetStatus(verdict.Text);
        Again(("room", "join"), ("game", (int)game.ServerId), ("map", verdict.Map), ("needs", needs.ToText()));
    }

    // what is missing comes from the room's host (docs/remake/multiplayer.md §4) over a connection of its own, then the room is looked at
    // again
    void StartFetch(RoomVerdict verdict, RoomNeeds needs, LobbyGameInfo game, string? password)
    {
        fetching?.Dispose();
        fetching = null;
        if (++fetchRounds > 3)
        {
            fetchRounds = 0;
            Refuse(Locale.Fetch("!core.game.room.fetchloop"));
            return;
        }
        try
        {
            SayTheLobbyRunsOnUdp();
            fetching = new RoomFetch(LadderLink.Connect(new IPEndPoint(NetAddress.Resolve(game.Ip), (int)game.Port), RendezvousServer(), (int)game.ServerId),
                verdict.Wanted, RoomFetch.DefaultPartFolder);
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or FormatException)
        {
            Refuse($"Join failed: {e.Message}");
            return;
        }
        fetchFor = (needs, game, password);
        GD.Print($"core.game.lobby: fetching from '{game.Name}' ({game.Ip}:{game.Port}): {string.Join(", ", verdict.Wanted)}");
        BrowseDialog.SetStatus(verdict.Text);
    }

    void PumpFetch()
    {
        if (fetching is not { } fetch) return;
        fetch.Pump();
        if (!fetch.Done)
        {
            if (fetch.Progress is { Total: > 0 } p) BrowseDialog.SetStatus(Locale.Format("!core.game.room.fetching", p.Name, (int)(100 * p.Got / p.Total)));
            return;
        }
        fetching = null;
        var error = entry.Keep(fetch);
        fetch.Dispose();
        GD.Print($"core.game.lobby: the fetch ended{(error is null ? "" : ": " + error)}");
        if (error is not null)
        {
            fetchRounds = 0;
            Refuse(error);
            return;
        }
        var (needs, game, password) = fetchFor;
        JoinWith(needs, game, password);
    }

    // joins when this computer has what the room needs, fetches what is missing, loads the map's mods first, or says what is missing
    void JoinWith(RoomNeeds needs, LobbyGameInfo game, string? password)
    {
        var verdict = entry.Join(needs);
        switch (verdict.Step)
        {
            case RoomStep.Go: StartJoin(game, password); break;
            case RoomStep.Enter: RequestJoin(verdict, needs, game, password); break;
            case RoomStep.Fetch: StartFetch(verdict, needs, game, password); break;
            default: Refuse(verdict.Text); break;
        }
    }

    /// <summary>
    /// A player in the room after its map changed: one who lacks something for the new map leaves and is told what; one whose mods or word
    /// are still missing leaves and joins again with them.
    /// </summary>
    void CheckRoom()
    {
        checkRoom = false;
        if (activeSession is not { IsHost: false } s || s.Description.Needs is not { } needs || joinedAt is not { } at) return;
        var text = needs.ToText();
        if (text == seenNeeds) return;
        seenNeeds = text;
        var verdict = entry.Join(needs);
        if (verdict.Step != RoomStep.Go) LeaveFor(verdict, needs, at.Game, at.Password);
    }

    // out of the room, or turned away from it: the reason is said, or what is missing comes from the host, or the map's mods are loaded,
    // and the join goes out again
    void LeaveFor(RoomVerdict verdict, RoomNeeds needs, LobbyGameInfo game, string? password)
    {
        bool goesOn = verdict.Step is RoomStep.Enter or RoomStep.Fetch;
        LeaveRoomToBrowser(verdict.Text, isError: !goesOn, goesOn: goesOn, box: !goesOn);
        if (verdict.Step == RoomStep.Enter) RequestJoin(verdict, needs, game, password);
        else if (verdict.Step == RoomStep.Fetch) StartFetch(verdict, needs, game, password);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        lobby.Pump();
        referee?.Pump();
        PumpFetch();
        PumpRendezvous();
        if (hostNext is { } map && lobby.HostedGameId == TinCatLobbyClient.NoHostedGameId)
        {
            hostNext = null;
            HostRoom(map);
            if (saveNext is { } save && activeSession is { IsHost: true }) SetupDialog.ChooseSave(save);
            saveNext = null;
        }

        if (activeSession is not null)
        {
            activeSession.Pump();
            assets?.Pump();
            while (activeSession.TryTakeNotice(out var notice))
            {
                if (notice.Kind == SessionNoticeKind.Joined && hostLink is not null) GD.Print($"core.game.lobby: the room's players came in as {HostReach.Paths(hostLink)}");
                if (notice.Kind == SessionNoticeKind.Kicked && notice.Text.Contains(RoomEntry.Reopens, StringComparison.Ordinal))
                {
                    LeaveRoomToBrowser(Locale.Fetch(RoomEntry.Reopens), isError: false, box: true);
                    return;
                }
                if (notice.Kind == SessionNoticeKind.Kicked && joinedAt is { } at
                    && (activeSession.RefusedNeeds ?? (notice.Text.Contains(NetSession.MapNotExisting, StringComparison.Ordinal) ? activeSession.Description.Needs : null)) is { } needs)
                {
                    var verdict = entry.Join(needs);
                    LeaveFor(verdict.Text.Length > 0 ? verdict : verdict with { Text = LobbyDialogHelper.NoticeText(notice.Text) }, needs, at.Game, at.Password);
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

            if (checkRoom) CheckRoom();
            if (activeSession is { LoadingRequested: true } && !matchLaunchPending)
                BeginMatchStart();
        }

        PumpRefereeLogin();
    }

    /// <summary>
    /// The overlay closes: the room's session ends unless the match took it, and the lobby's connection with it. When it closes because
    /// the mod set is switched for the map it asked for, the connection goes on into the next one (<see cref="RoomCarry"/>).
    /// </summary>
    public void Shutdown()
    {
        fetching?.Dispose();
        fetching = null;
        if (switching && !matchLaunched && lobby.State == LobbyClientState.LoggedIn)
        {
            switching = false;
            RoomSettings? room = null;
            if (activeSession is { IsHost: true } hosted)
            {
                var d = hosted.Description;
                room = new(d.StartResources, d.WinCondition, d.FogOfWar, SetupDialog.Password);
                DetachSession();
                activeSession = null;
                hosted.CloseRoom(RoomEntry.Reopens);
            }
            CloseActiveSession();
            ReleaseLobby();
            entry.Leave(LobbyOverlay.Intent, new RoomCarry { Lobby = lobby, Room = room, JoinPassword = joinPassword, Status = listStatus });
            handedOver = true;
        }
        if (handedOver) return;
        if (!matchLaunched)
            CloseActiveSession();
        lobby.Dispose();
    }

    // the connection is another view's now
    bool handedOver;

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
        SyncGameList();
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

    /// <summary>
    /// The browser's rows: the lobby's games that are remake rooms (<see cref="LobbyRooms.RemakeRooms"/>).
    /// </summary>
    void SyncGameList() => BrowseDialog.SyncGames(LobbyRooms.RemakeRooms(lobby.Games));

    void OnJoinRequested(LobbyGameInfo game, string? password)
    {
        if (LobbyRooms.NeedsOf(game) is not { } needs) { StartJoin(game, password); return; }
        JoinWith(needs, game, password);
    }

    void StartJoin(LobbyGameInfo game, string? password)
    {
        CloseActiveSession();
        if (string.IsNullOrWhiteSpace(game.Ip) || game.Port == 0)
        {
            BrowseDialog.SetStatus("Hosted game has no reachable address.", isError: true);
            return;
        }
        try
        {
            GD.Print($"core.game.lobby: joining '{game.Name}' ({game.Ip}:{game.Port}), content hash 0x{entry.ContentHash:x8}");
            // the connection ladder (docs/remake/multiplayer.md §3): the listed address, then punched through the lobby's rendezvous, then its relay
            SayTheLobbyRunsOnUdp();
            var link = LadderLink.Connect(new IPEndPoint(NetAddress.Resolve(game.Ip), (int)game.Port), RendezvousServer(), (int)game.ServerId);
            var opts = LobbyRooms.JoinOptions(lobby.Username, lobby.PermId, entry.ContentHash, password, (guid, hash) => findMap(guid.Value, hash)?.Name) with { Tribe = SetupDialog.DefaultNation };
            AttachSession(NetSession.Join(link, commands, opts));
            joinedAt = (game, password);
            OpenRoomView($"Connecting to '{game.Name}' ({game.Ip}:{game.Port})...");
        }
        catch (Exception ex)
        {
            LeaveRoomToBrowser($"Join failed: {ex.Message}", isError: true);
        }
    }

    void OnCreateRequested()
    {
        CloseActiveSession();
        if (entry.FirstMap(maps) is { } map) RequestRoom(map);
        else BrowseDialog.SetStatus(Locale.Fetch("!core.game.lan.nomap"), isError: true);
    }

    void HostRoom(FreeGameMap map)
    {
        var kept = reopens;
        reopens = null;
        try
        {
            var link = ListenOnHostPort();
            var opts = LobbyRooms.HostOptions(lobby.Username, lobby.PermId, entry.ContentHash) with
            {
                Password = kept?.Password, Tribe = SetupDialog.DefaultNation,
                AcceptSlotValue = settings is not null ? SlotColumn.Accepts(settings, registry) : null, SlotSetting = settings is not null ? settings.Find : null,
                AcceptAiLevel = registry is not null ? AiDifficulties.LevelCheck(registry) : null,
                AcceptComputerValue = registry is not null ? AiDifficulties.ProfileCheck(registry) : null,
            };
            GD.Print($"core.game.lobby: hosting a room on port {link.Port}, map {map.Name}, content hash 0x{entry.ContentHash:x8}");
            int maxP = RoomRows.Seats(map.Players);
            var guid = LobbySetupGameDialog.MapGuid(loadMap(map.Path).Map);
            var session = NetSession.HostRoom(link, commands, opts, map.Name, guid, maxP,
                kept?.StartResources ?? 2, kept?.WinCondition ?? 1, kept?.FogOfWar ?? 0,
                matchSettings: settings is not null ? MatchSettings.From(settings).Record : null, needs: entry.NeedsOf(map.Path, map.Name, guid));
            // the network match's autosave after the same ticks on every game, from the host's setting (docs/remake/multiplayer.md §9)
            session.SetAutosaveSeconds(CoreGameSettings.AutosaveSeconds);
            AttachSession(session);
            // assetshare: who lacks the room's map or a mod of its set gets it from here
            assets = entry.Serve(session);
            // the connection ladder's first rung: the router forwards the port; the rendezvous follows once the lobby gave the game its id
            hostLink = link;
            HostReach.MapPort(session, link.Port, "core.game.lobby");

            string gameName = $"{lobby.Username}{Locale.Localize("!LOBBY_GAME")}";
            lobby.CreateGameServer(
                name: gameName,
                description: LobbyRooms.Description(session.Description),
                mapName: map.Name,
                gamePort: (uint)link.Port,
                maxPlayers: (ushort)maxP,
                humanPlayers: 1,
                aiPlayers: 0,
                gameMode: 1,
                hardcore: false);
            OpenRoomView($"Hosting on port {link.Port} — registering with lobby...");
            if (kept is { Password.Length: > 0 }) SetupDialog.ShowPassword(kept.Password);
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
            SetupDialog.Refresh();
            if (session.IsHost) PushHostRoomUpdate();
            else
            {
                checkRoom = true;
                fetchRounds = 0;
            }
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
        var humans = LobbyRooms.HumanNames(d);
        ushort aiCount = (ushort)d.Slots.Count(sl => sl.Kind == SlotKindNet.Ai);
        ushort closedCount = (ushort)d.Slots.Take(d.MaxPlayers).Count(sl => sl.Kind == SlotKindNet.Closed);
        ushort openCapacity = (ushort)Math.Max(1, d.MaxPlayers - closedCount);
        string gameName = $"{lobby.Username} {Locale.Localize("!LOBBY_GAME")}";
        lobby.UpdateGameServer(
            name: gameName,
            description: LobbyRooms.Description(d),
            mapName: d.MapName,
            maxPlayers: openCapacity,
            humanPlayers: (ushort)humans.Length,
            aiPlayers: aiCount,
            gameMode: (byte)Math.Clamp((int)d.WinCondition, 0, 255),
            hardcore: d.RankedGame != 0,
            passwordProtected: SetupDialog.HasPassword);
    }

    void OnLeaveRoom() => LeaveRoomToBrowser("Left game room.", isError: false);

    /// <param name="status">what the list says</param>
    /// <param name="isError">the player could not take part</param>
    /// <param name="goesOn">the room is joined again at once: the loaded set is not given back before</param>
    /// <param name="box">the reason is shown in a box too</param>
    void LeaveRoomToBrowser(string status, bool isError, bool goesOn = false, bool box = false)
    {
        CloseActiveSession();
        SetupDialog.BindSession(null);
        SetupDialog.Visible = false;
        BrowseDialog.Visible = true;
        SyncGameList();
        if (!goesOn && entry.HoldsMapSet)
        {
            // the room's map brought mods: the player's own set comes back, and the list with it
            listStatus = new(status, isError, box);
            Again();
            return;
        }
        Say(new(status, isError, box));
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
    internal static string? SessionMapPath(SessionDescription d, Func<Guid, string, InstalledMap?> findMap, string log)
    {
        if (findMap(d.MapGuid.Value, d.Needs?.MapHash ?? "") is not { } found)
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
        assets = null;
        hostRendezvous?.Dispose();
        hostRendezvous = null;
        hostLink = null;

        networkMatch.Stage(session, refClient);
        CloseRequested?.Invoke();
        intents.Emit("core.game.match", ("map", mapArg), ("loading", true), ("back", "core.mainmenu.main"));
    }

    void CloseActiveSession()
    {
        assets = null;
        hostRendezvous?.Dispose();
        hostRendezvous = null;
        hostLink = null;
        matchLaunchPending = false;
        hostNext = null;
        saveNext = null;
        joinedAt = null;
        seenNeeds = "";
        checkRoom = false;
        refereeArmed = refereeLoginDue = false;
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

/// <summary>
/// Intent parameters for <c>core.game.lobby</c>. <c>room</c> (<c>host</c> or <c>join</c>) with <c>map</c> is the overlay's own way into a room
/// whose map's mods are loaded first; <c>game</c> is the joined room's id in the lobby, <c>needs</c> what it needs
/// (<see cref="RoomNeeds.ToText"/>), whose host's mods the set takes (docs/remake/mods.md §9.2).
/// </summary>
public sealed record LobbyParams(
    string? Host = null,
    int Port = 0,
    string? User = null,
    string? Password = null,
    string? CdKey = null,
    bool AutoConnect = false,
    string? Room = null,
    string? Map = null,
    int Game = 0,
    string? Needs = null,
    string? Save = null);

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
        if (p.Map is { Length: > 0 } map) v.SetupDialog.TriggerMap(map);
        if (p.Leave) v.SetupDialog.TriggerLeave();
        if (p.Ready) v.SetupDialog.TriggerReady();
    }
}

public sealed record LobbyLoginParams(string? Server = null, string? User = null, string? Password = null, string? CdKey = null, bool Submit = true, bool CreateAccount = false);
public sealed record LobbyBrowseParams(int Select = -1, bool Join = false, bool Create = false);
public sealed record LobbyRoomParams(bool Ready = false, bool Leave = false, string? Map = null);
