using System.Net;
using System.Net.Sockets;
using Godot;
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
/// <c>core.game.lan {name?, address?, host?, join?}</c>: the games of the local network, opened from the main menu's multiplayer
/// panel (<c>BtLan</c>). The original's LAN roles (1 client, 2 host; lan-and-transport.md §3.1) have the whole code path below the
/// menu, but no screen starts them; this overlay does, over the same session as the online lobby's games:
/// <list type="bullet">
/// <item><description>The list (<see cref="LanBrowseGameDialog"/>): the remake's own LAN announcement
/// (<see cref="LanBrowser"/>, docs/remake/multiplayer.md §2) on <c>network.ini</c>'s <c>broadcastPort</c>
/// (<see cref="NetworkIni"/>). The player's callsign, the host port and whether a hosted game is public are settings of the
/// options' Multiplayer tab (<see cref="CoreGameSettings.Callsign"/>, <see cref="CoreGameSettings.HostPort"/>,
/// <see cref="CoreGameSettings.PublicLanGame"/>).</description></item>
/// <item><description>Create: the host's UDP link (<see cref="UdpLink"/>) on the host port (a free port when it is taken, e.g. by a
/// second game on the machine, which the record announces as ever); a game that is not public takes only the peers of the
/// host's own networks (<see cref="LanNetworks"/>), a public one anyone who reaches the port; the room as the online lobby's
/// create opens it (<see cref="NetSession.HostRoom"/>), and the room announced from the game's socket
/// (<see cref="LanAnnouncement"/>, until the match starts loading).</description></item>
/// <item><description>Join: the UDP link to the selected row's address and port, or with Join with IP to an
/// <c>&lt;ip&gt;:&lt;port&gt;</c> the player types (<see cref="LanJoinIpDialog"/>), then the room; a host's password is asked when the
/// host refuses the join with <c>!PASSWORD_MISMATCH</c>.</description></item>
/// <item><description>The room (<see cref="LobbySetupGameDialog"/>) and the match as after the online lobby, without the lobby
/// server and the referee: the session's game seed stays 0 (the referee's <c>RegisterGameResult</c> is its only writer,
/// <c>SetGameSeedIfState2</c> S 004082e0, and a LAN session has no game id), so the match has no lobby chests
/// (<c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0), as a role 2 session of the original would have none.</description></item>
/// </list>
/// The sessions speak the remake's protocol (<see cref="NetSession.RemakeProtocolVersion"/>, the content hash as the join's
/// second gate): only remakes offer LAN games.
/// <para>
/// A room on a map with mods of its own (docs/remake/map-editor.md §6.3): the content hash covers the match set, so the map's set is
/// loaded before the room is opened or joined. The overlay is opened again with the map (<c>host=true&amp;map=…</c>,
/// <c>join=true&amp;address=…&amp;map=…</c>) and, as an <see cref="IMapMode"/>, let in by the gate once the set is loaded and the map's code is
/// allowed. What a room needs comes with its list entry, its description and a refusal (<see cref="RoomNeeds"/>); <see cref="RoomEntry"/>
/// says it in words. Back in the list the player's own set is loaded again.
/// </para>
/// </summary>
[Overlay("core.game.lan", Modal = true)]
public sealed class LanOverlay : Overlay<LanParams>, IMapMode
{
    /// <summary>
    /// The overlay's intent.
    /// </summary>
    public const string Intent = "core.game.lan";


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

    public MapUse? MapOf(Sadk.Engine.Intents.Intent args) =>
        IntentParams.Create<LanParams>(args) is { Map: { Length: > 0 } map } p && (p.Host || p.Join)
            ? RoomEntry.UseOf(map, p.Join ? RoomNeeds.Parse(p.Needs, map) : null)
            : null;

    protected override void Reopen(LanParams p) => Enter(p);

    void Enter(LanParams p)
    {
        if (view is null) return;
        if (p.Host && p.Map is { Length: > 0 } map)
        {
            view.OpenRoomOn(map);
            // the save the host chose before the mod set changed (LobbySetupGameDialog.PendingSaveFor)
            if (p.Save is { Length: > 0 } save) view.SetupDialog.ChooseSave(save);
        }
        else if (p.Host) view.BrowseDialog.TriggerCreate();
        else if (p.Join && p.Address is { } address) view.JoinAddress(address);
    }

    protected override object? Open(LanParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        int? bodySize = FreeGameOverlay.BodyFontSize(rc);
        var maps = FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch);
        var commands = ctx.Simulation?.Commands ?? new CommandRegistry();
        var entry = RoomEntry.Of(ctx);
        var ini = rc.Vfs.Find(NetworkIni.FileName) is { } file ? NetworkIni.Parse(rc.Vfs.ReadAllBytes(file)) : new NetworkIni();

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
            (guid, hash) => MatchMaps.FindByGuid(rc.Vfs, guid, hash),
            commands,
            entry,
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

        if (p.Name is { Length: > 0 } name) view.CallsignOverride = name;
        view.TakeOver(entry.Take(Intent));
        Enter(p);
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
    readonly Func<Guid, string, InstalledMap?> findMap = (_, _) => null;
    readonly CommandRegistry commands = new();
    readonly RoomEntry entry = null!;
    readonly ModSettings? settings;
    // the set's registry: the slot column's choices of a registry kind's entries and the host's check of them
    readonly Sadk.Engine.Registry.Registry? registry;
    readonly NetworkMatchBridge? networkMatch;
    readonly IntentEmitter? intents;
    readonly LobbyPasswordDialog? passwordDialog;
    readonly LanJoinIpDialog? joinIpDialog;

    LanBrowser? browser;
    int shownVersion = -1;
    bool statusHeld;

    // assetshare (docs/remake/multiplayer.md §4): the host's server of its room; a player's fetch before it joins, for which room, and
    // how many fetches in a row did not let it in
    AssetServer? assets;
    RoomFetch? fetching;
    (RoomNeeds Needs, string Host, int Port, string? Password) fetchFor;
    int fetchRounds;
    NetSession? activeSession;
    Action<SessionDescription>? descriptionHandler;
    LanAnnouncement? announcement;
    (string Host, int Port)? pendingJoin;
    (string Host, int Port, string? Password)? joinedAt;
    bool matchLaunched, skipOwnJoin;
    // the overlay was asked for again with another map or without one: what it leaves behind if the set is switched for it
    bool switching;
    RoomStatus? listStatus;
    RoomSettings? reopens;
    string? joinPassword;
    // the room's needs as last looked at, and that they are to be looked at again
    string seenNeeds = "";
    bool checkRoom;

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
        Func<Guid, string, InstalledMap?> findMap,
        CommandRegistry commands,
        RoomEntry entry,
        ModSettings? settings,
        NetworkMatchBridge networkMatch,
        IntentEmitter intents,
        int? bodySize,
        Sadk.Engine.Registry.Registry? registry = null)
    {
        this.registry = registry;
        this.ini = ini;
        this.maps = maps;
        this.loadMap = loadMap;
        this.findMap = findMap;
        this.commands = commands;
        this.entry = entry;
        this.settings = settings;
        this.networkMatch = networkMatch;
        this.intents = intents;

        Name = "LanOverlay";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        BrowseDialog = new LanBrowseGameDialog(ui, browseLayout, bodySize);
        SetupDialog = new LobbySetupGameDialog(ui, setupLayout, selectMapLayout, setPasswordLayout, maps, loadMap, bodySize, entry,
            settings is not null ? FreeGameOverlay.SlotColumnOf(settings, registry) : null) { Visible = false };
        joinIpDialog = new LanJoinIpDialog(ui, joinIpLayout, bodySize);
        passwordDialog = new LobbyPasswordDialog(ui, passwordLayout, bodySize);
        AddChild(BrowseDialog);
        AddChild(SetupDialog);
        AddChild(joinIpDialog);
        AddChild(passwordDialog);

        BrowseDialog.Check = game => game.RoomNeeds is { } needs ? entry.Join(needs) : null;
        BrowseDialog.JoinRequested += JoinListed;
        BrowseDialog.JoinIpRequested += () => joinIpDialog.Open(CoreGameSettings.Values.Get<string>(CoreGameSettings.LanLastAddress));
        joinIpDialog.Submitted += (ip, port) =>
        {
            // the address is kept for the next Join with IP
            if (settings is not null && settings.Has(CoreGameSettings.LanLastAddress)) settings.Set(CoreGameSettings.LanLastAddress, $"{ip}:{port}");
            StartJoin(ip.ToString(), port, password: null);
        };
        BrowseDialog.CreateRequested += OnCreateRequested;
        BrowseDialog.RefreshRequested += OnRefreshRequested;
        BrowseDialog.CloseRequested += () =>
        {
            switching = false;
            CloseRequested?.Invoke();
        };
        SetupDialog.MapRequested += RequestRoom;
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
        if (listStatus is { } say) Say(say);
        listStatus = null;
    }

    /// <summary>
    /// What the overlay left that was open before the mod set was switched.
    /// </summary>
    public void TakeOver(RoomCarry? carry)
    {
        reopens = carry?.Room;
        joinPassword = carry?.JoinPassword;
        listStatus = carry?.Status;
        carry?.Dispose();
    }

    // a line in the list, and a box for what the line may be too short for
    void Say(RoomStatus status)
    {
        BrowseDialog.SetStatus(status.Text, status.IsError);
        statusHeld = true;
        if (status.Box) intents?.Emit(EngineIds.Message, ("title", "!engine.map.title"), ("text", status.Text));
    }

    void Refuse(string text) => Say(new(text, IsError: true, Box: true));

    // the overlay again on a map (or on none), which the gate lets in: here if the loaded set is the map's, else in a new one
    void Again(params (string, object)[] parameters)
    {
        switching = true;
        var all = parameters.ToList();
        if (CallsignOverride is { Length: > 0 } name) all.Add(("name", name));
        intents?.Emit(LanOverlay.Intent, all.ToArray());
    }

    /// <summary>
    /// The host wants a room on the map, or the open room to go on there: at once when the map's mods are the loaded ones, else once they
    /// are.
    /// </summary>
    void RequestRoom(FreeGameMap map)
    {
        var verdict = entry.Host(map.Path);
        if (verdict.Step == RoomStep.Go) { OpenRoomOn(map.Path); return; }
        if (verdict.Step == RoomStep.Enter)
        {
            // a save the host chose on this map is chosen again once the room is open in the map's mod set
            if (SetupDialog.PendingSaveFor(map.Path) is { } save) Again(("host", true), ("map", map.Path), ("save", save));
            else Again(("host", true), ("map", map.Path));
            return;
        }
        if (SetupDialog.Visible) SetupDialog.SetStatus(verdict.Text, isError: true);
        else Refuse(verdict.Text);
    }

    /// <summary>
    /// The host's room on a map whose mods are loaded: opened, or the open one set to it.
    /// </summary>
    public void OpenRoomOn(string path)
    {
        switching = false;
        if (maps.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Name, path, StringComparison.OrdinalIgnoreCase)) is not { } map)
        {
            ListError(Text("!core.game.lan.nomap"));
            return;
        }
        if (activeSession is { IsHost: true }) SetupDialog.SetMap(map);
        else HostRoom(map);
    }

    void JoinListed(LanRoomInfo game)
    {
        var host = game.HostAddress!.ToString();
        if (game.RoomNeeds is { } needs) JoinWith(needs, host, game.GamePort, password: null);
        else StartJoin(host, game.GamePort, password: null);
    }

    // joins when this computer has what the room needs, loads the map's mods first, or says what is missing
    void JoinWith(RoomNeeds needs, string host, int port, string? password)
    {
        var verdict = entry.Join(needs);
        switch (verdict.Step)
        {
            case RoomStep.Go: StartJoin(host, port, password); break;
            case RoomStep.Enter: RequestJoin(verdict, needs, host, port, password); break;
            case RoomStep.Fetch: StartFetch(verdict, needs, host, port, password); break;
            default: Refuse(verdict.Text); break;
        }
    }

    void RequestJoin(RoomVerdict verdict, RoomNeeds needs, string host, int port, string? password)
    {
        joinPassword = password;
        BrowseDialog.SetStatus(verdict.Text);
        statusHeld = true;
        Again(("join", true), ("address", $"{host}:{port}"), ("map", verdict.Map), ("needs", needs.ToText()));
    }

    // what is missing comes from the host (docs/remake/multiplayer.md §4) over a connection of its own, then the room is looked at again
    void StartFetch(RoomVerdict verdict, RoomNeeds needs, string host, int port, string? password)
    {
        fetching?.Dispose();
        fetching = null;
        if (++fetchRounds > 3)
        {
            fetchRounds = 0;
            Refuse(Text("!core.game.room.fetchloop"));
            return;
        }
        try
        {
            // over the link the room is joined on: the LAN's by name, the engine's UDP link or a mod's in its place
            var address = IPAddress.Parse(host);
            var link = NetLinks.For(NetLinks.Udp)!.Connect(new NetLinkConnect(new IPEndPoint(address, port), LanNetworks.IsLocal(address) ? LinkPath.Lan : LinkPath.Direct));
            fetching = new RoomFetch(link, verdict.Wanted, RoomFetch.DefaultPartFolder);
        }
        catch (Exception e) when (e is SocketException or FormatException or IOException or InvalidOperationException or ArgumentException)
        {
            Refuse(Text("!core.game.lan.joinfailed", e.Message));
            return;
        }
        fetchFor = (needs, host, port, password);
        GD.Print($"core.game.lan: fetching from {host}:{port}: {string.Join(", ", verdict.Wanted)}");
        Say(new(verdict.Text));
    }

    void PumpFetch()
    {
        if (fetching is not { } fetch) return;
        fetch.Pump();
        if (!fetch.Done)
        {
            if (fetch.Progress is { Total: > 0 } p) BrowseDialog.SetStatus(Text("!core.game.room.fetching", p.Name, (int)(100 * p.Got / p.Total)));
            return;
        }
        fetching = null;
        var error = entry.Keep(fetch);
        fetch.Dispose();
        GD.Print($"core.game.lan: the fetch ended{(error is null ? "" : ": " + error)}");
        if (error is not null)
        {
            fetchRounds = 0;
            Refuse(error);
            return;
        }
        var (needs, host, port, password) = fetchFor;
        JoinWith(needs, host, port, password);
    }

    /// <summary>
    /// A player in the room after its map changed: one who lacks something for the new map leaves and is told what; one whose mods or word
    /// are still missing leaves and joins again with them.
    /// </summary>
    void CheckRoom()
    {
        checkRoom = false;
        if (activeSession is not { IsHost: false } s || s.Description.Needs is not { } needs) return;
        var text = needs.ToText();
        if (text == seenNeeds) return;
        seenNeeds = text;
        var verdict = entry.Join(needs);
        if (verdict.Step == RoomStep.Go || joinedAt is not { } at) return;
        bool goesOn = verdict.Step is RoomStep.Enter or RoomStep.Fetch;
        LeaveRoomToList(verdict.Text, isError: !goesOn, goesOn: goesOn, box: !goesOn);
        if (verdict.Step == RoomStep.Enter) RequestJoin(verdict, needs, at.Host, at.Port, at.Password);
        else if (verdict.Step == RoomStep.Fetch) StartFetch(verdict, needs, at.Host, at.Port, at.Password);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        PumpFetch();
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
        assets?.Pump();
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
            if (notice.Kind == SessionNoticeKind.Kicked && notice.Text.Contains(RoomEntry.Reopens, StringComparison.Ordinal))
            {
                LeaveRoomToList(Locale.Fetch(RoomEntry.Reopens), isError: false, box: true);
                return;
            }
            if (notice.Kind == SessionNoticeKind.Kicked && joinedAt is { } at
                && (activeSession.RefusedNeeds ?? (notice.Text.Contains(NetSession.MapNotExisting, StringComparison.Ordinal) ? activeSession.Description.Needs : null)) is { } needs)
            {
                // refused for another mod set or without the map: what differs is said, or what is missing comes from the host, or the
                // map's mods are loaded, and the join goes out again
                var verdict = entry.Join(needs);
                bool goesOn = verdict.Step is RoomStep.Enter or RoomStep.Fetch;
                LeaveRoomToList(verdict.Text.Length > 0 ? verdict.Text : LobbyDialogHelper.NoticeText(notice.Text), isError: !goesOn, goesOn: goesOn, box: !goesOn);
                if (verdict.Step == RoomStep.Enter) RequestJoin(verdict, needs, at.Host, at.Port, at.Password);
                else if (verdict.Step == RoomStep.Fetch) StartFetch(verdict, needs, at.Host, at.Port, at.Password);
                return;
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
        if (checkRoom) CheckRoom();
        if (activeSession is { LoadingRequested: true } && !matchLaunched) LaunchNetworkMatch();
    }

    /// <summary>
    /// The overlay closes: the room's session ends unless the match took it; the sockets close. When it closes because the mod set is
    /// switched for the map it asked for, the next one finds what goes on (<see cref="RoomCarry"/>).
    /// </summary>
    public void Shutdown()
    {
        if (switching && !matchLaunched)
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
            entry.Leave(LanOverlay.Intent, new RoomCarry { Room = room, JoinPassword = joinPassword, Status = listStatus });
        }
        if (!matchLaunched) CloseActiveSession();
        fetching?.Dispose();
        fetching = null;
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
        if (entry.FirstMap(maps) is { } map) RequestRoom(map);
        else ListError(Text("!core.game.lan.nomap"));
    }

    void HostRoom(FreeGameMap map)
    {
        var kept = reopens;
        reopens = null;
        string name = Callsign;
        bool isPublic = PublicGame;
        INetLink? link = null;
        try
        {
            link = ListenOnHostPort(isPublic);
            var opts = new NetSessionOptions { Name = name, ProtocolVersion = NetSession.RemakeProtocolVersion, ContentHash = entry.ContentHash, Password = kept?.Password, Reconnector = ini.Reconnector, Tribe = SetupDialog.DefaultNation,
                AcceptSlotValue = settings is not null ? SlotColumn.Accepts(settings, registry) : null, SlotSetting = settings is not null ? settings.Find : null,
                AcceptAiLevel = registry is not null ? AiDifficulties.LevelCheck(registry) : null,
                AcceptComputerValue = registry is not null ? AiDifficulties.ProfileCheck(registry) : null };
            int maxPlayers = RoomRows.Seats(map.Players);
            var guid = LobbySetupGameDialog.MapGuid(loadMap(map.Path).Map);
            var session = NetSession.HostRoom(link, commands, opts, map.Name, guid, maxPlayers,
                kept?.StartResources ?? 2, kept?.WinCondition ?? 1, kept?.FogOfWar ?? 0,
                matchSettings: settings is not null ? MatchSettings.From(settings).Record : null, needs: entry.NeedsOf(map.Path, map.Name, guid));
            // the network match's autosave after the same ticks on every game, from the host's setting (docs/remake/multiplayer.md §9)
            session.SetAutosaveSeconds(CoreGameSettings.AutosaveSeconds);
            link = null;
            AttachSession(session);
            skipOwnJoin = true;
            // assetshare: who lacks the room's map or a mod of its set gets it from here
            assets = entry.Serve(session);
            // a game open to the public: the router forwards the port (UPnP), so players from outside reach it by its address
            if (isPublic) HostReach.MapPort(session, PortOf(session), "core.game.lan");
            announcement = new LanAnnouncement(session, ini);
            string status = Text(isPublic ? "!core.game.lan.hostingpublic" : "!core.game.lan.hosting", PortOf(session));
            GD.Print($"core.game.lan: hosting '{name}' on UDP port {PortOf(session)} ({(isPublic ? "public" : "local network only")}), map {map.Name}, {maxPlayers} players");
            CloseList();
            OpenRoom(status);
            if (kept is { Password.Length: > 0 }) SetupDialog.ShowPassword(kept.Password);
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or ArgumentException)
        {
            link?.Dispose();
            CloseActiveSession();
            ListError(Text("!core.game.lan.hostfailed", e.Message));
        }
    }

    static int PortOf(NetSession session) => session.Link is IListeningLink l ? l.Port : 0;

    /// <summary>
    /// The host's UDP link on the host port (<see cref="HostPort"/>); when that port is taken, on a free one (the LAN record
    /// carries the port the players connect to, so the room is found all the same). Not <paramref name="isPublic"/>: only the
    /// peers of the host's own networks get in (<see cref="LanNetworks"/>).
    /// </summary>
    INetLink ListenOnHostPort(bool isPublic)
    {
        Func<IPEndPoint, bool>? accept = isPublic ? null : LocalPeerOnly;
        int port = HostPort;
        // the LAN's link by name: the engine's UDP link, or a mod's in its place (docs/remake/multiplayer.md §2 "Links")
        var kind = NetLinks.For(NetLinks.Udp)!;
        try
        {
            return kind.Listen(new NetLinkListen(IPAddress.Any, port, accept));
        }
        catch (SocketException e)
        {
            GD.Print($"core.game.lan: UDP port {port} is taken ({e.SocketErrorCode}): hosting on a free port");
            return kind.Listen(new NetLinkListen(IPAddress.Any, 0, accept));
        }
    }

    // a game that is not public: a peer from outside the host's networks is turned away before it is greeted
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
    /// The UDP port a hosted game listens on: the setting (<see cref="CoreGameSettings.HostPort"/>) when it is 1..65535, else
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
        switching = false;
        var password = joinPassword;
        joinPassword = null;
        if (LanAddress.TryParse(address, out var ip, out int port)) StartJoin(ip.ToString(), port, password);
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
            var address = IPAddress.Parse(host);
            var link = NetLinks.For(NetLinks.Udp)!.Connect(new NetLinkConnect(new IPEndPoint(address, port), LanNetworks.IsLocal(address) ? LinkPath.Lan : LinkPath.Direct));
            var opts = new NetSessionOptions
            {
                Name = name,
                ProtocolVersion = NetSession.RemakeProtocolVersion,
                ContentHash = entry.ContentHash,
                Password = password,
                FindMap = (guid, hash) => findMap(guid.Value, hash)?.Name,
                Reconnector = ini.Reconnector,
                Tribe = SetupDialog.DefaultNation,
            };
            AttachSession(NetSession.Join(link, commands, opts));
            pendingJoin = (host, port);
            joinedAt = (host, port, password);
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
            if (!session.IsHost)
            {
                pendingJoin = null;
                checkRoom = true;
                fetchRounds = 0;
            }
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

    /// <param name="status">what the list says</param>
    /// <param name="isError">the player could not take part</param>
    /// <param name="goesOn">the room is joined again at once: the loaded set is not given back before</param>
    /// <param name="box">the reason is shown in a box too</param>
    void LeaveRoomToList(string status, bool isError, bool goesOn = false, bool box = false)
    {
        CloseActiveSession();
        SetupDialog.BindSession(null);
        SetupDialog.Visible = false;
        BrowseDialog.Visible = true;
        if (!goesOn && entry.HoldsMapSet)
        {
            // the room's map brought mods: the player's own set comes back, and the list with it
            listStatus = new(status, isError, box);
            Again();
            return;
        }
        OpenList();
        Say(new(status, isError, box));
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
        assets = null;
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
        assets = null;
        DetachSession();
        activeSession?.Dispose();
        activeSession = null;
        pendingJoin = null;
        joinedAt = null;
        seenNeeds = "";
        checkRoom = false;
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
/// <c>host</c> creates a room at once, <c>join</c> joins <c>address</c> (<c>&lt;ip&gt;:&lt;port&gt;</c>) at once. <c>map</c> is the room's map
/// (a package's path or name): its mods are loaded and its code allowed first; with <c>join</c>, <c>needs</c> is what the room needs
/// (<see cref="RoomNeeds.ToText"/>), whose host's mods the set takes (docs/remake/mods.md §9.2).
/// </summary>
public sealed record LanParams(string? Name = null, string? Address = null, bool Host = false, bool Join = false, string? Map = null, string? Needs = null,
    string? Save = null);

/// <summary>
/// The open <see cref="LanOverlayView"/>, for the unattended handlers.
/// </summary>
public sealed class LanScreen
{
    public LanOverlayView? View { get; internal set; }
}

/// <summary>
/// Unattended handlers of the LAN overlay: <c>core.game.lan.browse {select, refresh, join, joinip, create}</c> (<c>joinip</c>
/// an <c>&lt;ip&gt;:&lt;port&gt;</c> confirmed in Join with IP) and <c>core.game.lan.room {ready, leave, map}</c> (<c>map</c> chosen by
/// the host).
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
        if (p.Map is { Length: > 0 } map) v.SetupDialog.TriggerMap(map);
        if (p.Save is { Length: > 0 } save) v.SetupDialog.TriggerSave(save);
        if (p.Picker) v.SetupDialog.TogglePicker();
        if (p.Type >= 0) v.SetupDialog.TriggerType(p.Row, p.Type);
        if (p.Level >= 0) v.SetupDialog.TriggerDifficulty(p.Row, p.Level);
        if (p.Setting >= 0) v.SetupDialog.TriggerSlotSetting(p.Row, p.Setting, p.Entry, p.Text);
        if (p.More) v.SetupDialog.TriggerSlotRest(p.Row);
        if (p.Leave) v.SetupDialog.TriggerLeave();
        if (p.Ready) v.SetupDialog.TriggerReady();
    }
}

public sealed record LanBrowseParams(int Select = -1, bool Refresh = false, bool Join = false, string? JoinIp = null, bool Create = false);
/// <summary>
/// The LAN room's unattended steps: <c>ready</c>, <c>leave</c>, the host's <c>map</c>, the host's <c>save</c> (a name in the saves
/// folder, docs/remake/multiplayer.md §9), <c>picker</c> (the Load save button: the save picker opened or closed), a row's type
/// combo entry <c>type</c> (row <c>row</c>), a computer row's difficulty entry <c>level</c> (<c>AiDifficulties</c>), a row's slot
/// column control <c>setting</c> (its index) with a combo's <c>entry</c> or an edit field's <c>text</c>, and <c>more</c> the press of
/// the row's opener of the column's rest.
/// </summary>
public sealed record LanRoomParams(bool Ready = false, bool Leave = false, string? Map = null, string? Save = null, bool Picker = false,
    int Row = 0, int Setting = -1, int Entry = -1, string? Text = null, int Type = -1, bool More = false, int Level = -1);
