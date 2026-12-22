using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// The session's role (the original's <c>StartUpNetwork(mode)</c> S 0040a9a0, manager +0x3c8, network-session.md §3.3).
/// The original's LAN and lobby variants (1/3 client, 2/4 host) differ only in where the host announces the game; the
/// remake has no lobby yet, so it knows the two roles.
/// </summary>
public enum NetRole : byte
{
    Client = 1,
    Host = 2,
}

/// <summary>
/// The manager's state (+0x1c, network-session.md §3.4); the names are the binary's log texts, <c>GameRunning</c> inferred.
/// </summary>
public enum NetSessionState : byte
{
    None = 0,
    NetworkStarted = 1,
    SessionStarted = 2,
    GameStarting = 3,
    GameRunning = 4,
}

/// <summary>
/// What a session reports to its owner (the original's message sink, <c>S 0040e3d0</c> join/leave notices, <c>S 0040e370</c>
/// the kick notice, and the desync letters of <c>AdvanceNetTick</c> S 00411990).
/// </summary>
public enum SessionNoticeKind : byte
{
    Joined,
    Left,
    /// <summary>This peer was kicked or refused (the text is the reason, e.g. <c>!PASSWORD_MISMATCH</c>).</summary>
    Kicked,
    /// <summary>The host refused a joiner (the text is the reason).</summary>
    Refused,
    StartLoading,
    Started,
    /// <summary><c>!DESYNC DETECTED</c>: the net ticks' checks stopped agreeing (the text is the checksum log's report, naming what differs).</summary>
    Desync,
    /// <summary><c>!RESYNC DETECTED</c>.</summary>
    Resync,
    /// <summary><c>!NO SYNC START</c>: not in sync five net ticks after the start.</summary>
    NoSyncStart,
    /// <summary>The remake's: the systems whose state differs from another peer's (<see cref="NetSession.DesyncReports"/>).</summary>
    DesyncSystems,
    /// <summary>A stall ran past the timeout.</summary>
    StallTimeout,
    ConnectionLost,
    Error,
    /// <summary>The remake's: a resync began (docs/remake/multiplayer.md §5).</summary>
    ResyncStarted,
    /// <summary>The remake's: a player loaded the host's world.</summary>
    ResyncDone,
    /// <summary>The remake's: a player's connection ended; the match waits for the player (host).</summary>
    PlayerDropped,
    /// <summary>The connection to the host ended; this player comes back (network-session.md §3.9).</summary>
    Reconnecting,
    /// <summary>A player is back (host), or this player is back with a host.</summary>
    Reconnected,
    /// <summary>The host is gone: another player hosts (network-session.md §3.9).</summary>
    HostChanged,
}

/// <summary>
/// One notice of the session: its kind, the log's text and the slot it concerns.
/// </summary>
public readonly record struct SessionNotice(SessionNoticeKind Kind, string Text, int Slot = -1)
{
    /// <summary>
    /// What the original's session manager hands its message sink for this notice, null for a notice the original only
    /// logs or does not have (the remake's stall, error, loading and desync-system notices, a refused joiner).
    /// </summary>
    public SessionMessage? Message { get; init; }
}

/// <summary>
/// The three calls of the original session manager's message sink (<c>NComm::IMessageCallbacks</c> at manager +0x3c4): the
/// game screen in a match (<c>nMenu::Game::OnEnter</c> S 005eed00 registers its face Game+0x1c4), the lobby's world screen in
/// the room.
/// </summary>
public enum SessionMessageChannel : byte
{
    /// <summary>Slot 0, <c>SendUINotification</c> S 0040e3d0: a player joined or left.</summary>
    Notification,
    /// <summary>Slot 1, <c>NotifyObservers_Slot1</c> S 0040e3a0: the checksum letters of <c>AdvanceNetTick</c> S 00411990.</summary>
    SyncStatus,
    /// <summary>Slot 2, <c>NotifyObservers_Slot2</c> S 0040e370: this peer was kicked (0x30010).</summary>
    Kick,
}

/// <summary>
/// A text for the message sink as the original builds it with a stringstream, kept as keys so each peer shows it in its own
/// language: <see cref="Format"/> is a composite format whose <c>{0}</c> is the translation of <see cref="Key"/>
/// (<c>Loc_TranslateString</c>) and whose <c>{1}</c>.. are the <see cref="Args"/>, each translated too when
/// <see cref="TranslateArgs"/> is set.
/// </summary>
public sealed record SessionMessage(SessionMessageChannel Channel, string Key, string Format, IReadOnlyList<string> Args, bool TranslateArgs = false)
{
    /// <summary>The key of a join notice (S 0040e560 cases 0x30001 and 0x30003).</summary>
    public const string PlayerJoinedKey = "!Player joined game";

    /// <summary>The key of a leave notice (S 0040e560 cases 0x30003, 0x3000a, 0x3000f; <c>HandlePlayerLeft</c> S 00410720).</summary>
    public const string PlayerLeftKey = "!Player left game";

    /// <summary>The key of the kick notice (S 0040e560 case 0x30010).</summary>
    public const string KickedKey = "!You were kicked!";

    /// <summary>
    /// <c>&lt;name&gt; &lt;tr(key)&gt;</c>, slot 0 (<see cref="PlayerJoinedKey"/>, <see cref="PlayerLeftKey"/>).
    /// </summary>
    public static SessionMessage PlayerNotice(string name, string key) => new(SessionMessageChannel.Notification, key, "{1} {0}", new[] { name });

    /// <summary>
    /// <c>tr(key)</c>, slot 1: <c>!DESYNC DETECTED</c>, <c>!RESYNC DETECTED</c>, <c>!NO SYNC START</c>. The original's letter is the key
    /// alone (its checksum log's report goes only to its log); the remake's names what differed after it when it is known
    /// (<paramref name="part"/>: the random generator, the unique id counter or a part of the world, <see cref="NetSession.DesyncPart"/>),
    /// as a diagnostic in plain words: <c>tr(key) (part)</c>.
    /// </summary>
    public static SessionMessage SyncStatus(string key, string? part = null) => part is null
        ? new(SessionMessageChannel.SyncStatus, key, "{0}", Array.Empty<string>())
        : new(SessionMessageChannel.SyncStatus, key, "{0} ({1})", new[] { part });

    /// <summary>
    /// <c>tr(!You were kicked!) - tr(reason)</c>, slot 2.
    /// </summary>
    public static SessionMessage Kicked(string reason) => new(SessionMessageChannel.Kick, KickedKey, "{0} - {1}", new[] { reason }, TranslateArgs: true);
}

/// <summary>
/// One system whose state hash differs between this peer and another.
/// </summary>
/// <param name="System">the system's id (<c>world</c> for the world's own values: the tick, the random generator, the session values,
/// the ids and what the match's mods and settings add; <see cref="World.HeadPart"/>)</param>
/// <param name="Local">this peer's hash, null when it has no such system</param>
/// <param name="Remote">the other peer's</param>
/// <param name="SinceBuild">the system differed already in the worlds as built (per-machine values)</param>
public readonly record struct SystemDifference(string System, uint? Local, uint? Remote, bool SinceBuild = false);

/// <summary>
/// What the remake adds to the original's desync detection (docs/remake/multiplayer.md §6): the systems whose state hashes
/// (<see cref="World.ComputeStateHashes"/>) differ from another peer's at the net tick where the checks stopped agreeing.
/// </summary>
public sealed record DesyncReport(int NetTick, uint Peer, string PeerName, string Checksums, IReadOnlyList<SystemDifference> Systems)
{
    public override string ToString() =>
        $"net tick {NetTick}, {PeerName}: " + (Systems.Count == 0 ? "no system differs" : string.Join(", ", Systems.Select(s => $"{s.System} (local {Hex(s.Local)}, remote {Hex(s.Remote)}{(s.SinceBuild ? ", differs since the build" : "")})")));

    /// <summary>
    /// The systems that differ and did not differ in the worlds as built.
    /// </summary>
    public IEnumerable<SystemDifference> Diverged => Systems.Where(s => !s.SinceBuild);

    static string Hex(uint? v) => v is { } x ? x.ToString("x8") : "none";
}

/// <summary>
/// Why the gate refuses the next tick: the original's hang reasons (<c>GetHangReason</c> S 0040d260) and the players the
/// session waits for.
/// </summary>
/// <param name="Reason">the original's text key</param>
/// <param name="Slots">the session slots whose block is missing (host)</param>
/// <param name="Names">their players' names</param>
/// <param name="NetTick">the net tick the gate holds closed</param>
/// <param name="Seconds">real seconds the gate has been refusing</param>
public sealed record StallInfo(string Reason, IReadOnlyList<int> Slots, IReadOnlyList<string> Names, int NetTick, double Seconds)
{
    public override string ToString() => Names.Count == 0 ? $"{Reason} (net tick {NetTick})" : $"{Reason}: waiting for {string.Join(", ", Names)} (net tick {NetTick})";
}

/// <summary>
/// How a session runs. The defaults are the original's (<c>network.ini</c>, network-session.md §6) where it has them.
/// </summary>
public sealed record NetSessionOptions
{
    /// <summary>
    /// The player's name (<c>NComm_GetLocalPlayerName</c> S 0041f4e0: <c>default</c> when empty).
    /// </summary>
    public string Name { get; init; } = "default";

    /// <summary>
    /// The player's lasting identity (made once per process in the original).
    /// </summary>
    public NetGuid Guid { get; init; } = NetGuid.New();

    /// <summary>
    /// The first join gate: the protocol version (the original's field is its build version, 34688 = 0x8780, global
    /// S 008793c0). The remake's sessions speak <see cref="NetSession.RemakeProtocolVersion"/>.
    /// </summary>
    public int ProtocolVersion { get; init; } = NetSession.RemakeProtocolVersion;

    /// <summary>
    /// The second join gate: the hash of what can change simulation results and the lockstep build,
    /// <see cref="NetSession.ContentHash(MatchIdentity)"/> (in the original's field, its build checksum over its scripts and
    /// settings, S 0041f240).
    /// </summary>
    public int ContentHash { get; init; }

    /// <summary>
    /// The third join gate: the host's password, or the one a joiner types (MD5, no salt; none: 16 zero bytes).
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// The connection type of the user profile (+0x94): 0 none, 1 modem, 2 ISDN, 3 DSL/cable, 4 LAN.
    /// </summary>
    public int ConnectionType { get; init; } = 4;

    /// <summary>
    /// The net tick length a network match starts with (<c>StartUpNetwork</c> S 0040a9a0: 4).
    /// </summary>
    public int NetTickLength { get; init; } = 4;

    /// <summary>
    /// Real seconds between the host's pings and net tick length checks (<c>pingFrequencyGame</c>, shipped 2.5); null: no
    /// pings and no adaptation.
    /// </summary>
    public double? PingSeconds { get; init; } = 2.5;

    /// <summary>
    /// The adaptation's factor (manager float +0x388, 1.0).
    /// </summary>
    public double LatencyFactor { get; init; } = 1.0;

    /// <summary>
    /// Real seconds the gate may refuse before the session gives up on the missing peers: the host drops the clients whose
    /// blocks are missing, a client its connection to the host. Null: wait for ever, as the original does (it relies on
    /// the connection being reported lost).
    /// </summary>
    public double? StallTimeoutSeconds { get; init; }

    /// <summary>
    /// Real seconds a leaver waits for the host's confirmation (manager +0x3b0, 3.0).
    /// </summary>
    public double LeaveTimeoutSeconds { get; init; } = 3.0;

    /// <summary>
    /// The real clock in seconds (tests); null: a stopwatch. Wall time never reaches the simulation.
    /// </summary>
    public Func<double>? Clock { get; init; }

    /// <summary>
    /// The player's lobby avatar id (0 outside the lobby; <c>EventUserInformation +0x58</c>).
    /// </summary>
    public int AvatarId { get; init; }

    /// <summary>
    /// The player's initial nation (<c>EventUserInformation +0x4c</c>): a tribe entry's id (<see cref="SessionSlot.Tribe"/>), -1 none.
    /// </summary>
    public int Tribe { get; init; } = -1;

    /// <summary>
    /// A client's lookup of the session's map among its installed maps (<c>GameFile_FindMapByGuidAnyType</c> S 005ac2f0):
    /// the name of the map whose header carries the GUID, null when none does (<see cref="MatchMaps.FindByGuid(Sadk.Engine.Assets.VirtualFileSystem, Guid, string)"/> over the
    /// game's file system). The remake's: the second argument is the first digits of the room's map's content hash
    /// (<see cref="RoomNeeds.MapHash"/>, empty without one), so of two maps of one GUID the room's is found, a received one among them. A client runs it on every game information (0x30003, network-session.md §3.6 step 3): the
    /// session's map name becomes the name found, and without one the client kicks itself with <c>!MAP NOT EXISTING</c>.
    /// Null: the session has no maps to look in and keeps the host's map name (tests of the session alone).
    /// </summary>
    public Func<NetGuid, string, string?>? FindMap { get; init; }

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §5, decision 3): seconds a host keeps the slot of a player whose connection ended in
    /// a running match, while the match waits for the player to come back; then the player leaves as by 0x3000b. A player whose
    /// host connection ended comes back on its own. 0: the original's rules (the player leaves at once; a client whose host is gone
    /// ends its session, the original's reconnector being TinCat's).
    /// </summary>
    public double ReconnectSeconds { get; init; } = 60;

    /// <summary>
    /// <c>network.ini [Reconnector]</c>: the waits of the way back (network-session.md §3.9, §6).
    /// </summary>
    public ReconnectorTimes Reconnector { get; init; } = new();

    /// <summary>
    /// The remake's: tries back to the old host before the next host is chosen (a host whose connection to one player ended keeps the
    /// player's slot; one that is gone costs these tries).
    /// </summary>
    public int OldHostTries { get; init; } = 2;

    /// <summary>
    /// How long one try to reach a host may take before it counts as failed (the library's connect attempts,
    /// <see cref="UdpNodeOptions.MaxConnectAttempts"/> × <see cref="UdpNodeOptions.ReconnectDelayMs"/>).
    /// </summary>
    public double ConnectSeconds { get; init; } = 5;

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §5, decision 4): how often in one match the host resyncs the players whose check
    /// differs from its own (<see cref="NetSession.MaxResyncs"/>); its driver hands its world as a save
    /// (<see cref="NetSession.ResyncSaveWanted"/>), the players' drivers load it (<see cref="NetSession.ResyncWanted"/>). 0: the
    /// original's rule, the letter alone.
    /// </summary>
    public int Resyncs { get; init; } = NetSession.MaxResyncs;

    /// <summary>
    /// The session message types (<see cref="SessionMessages"/>); null: the entries of <see cref="SessionMessages.Registry"/> in the
    /// current scope when the session is made (the loaded mod set's).
    /// </summary>
    public IEnumerable<Sadk.Engine.Mods.RegistryEntry<SessionMessageType>>? Messages { get; init; }

    /// <summary>
    /// The host's check of a slot value a player sends for its own slot (<see cref="NetSession.SendSlotValues"/>): false leaves the
    /// value out. Null: every value with a name is taken. The match's per-slot settings name what a slot may carry.
    /// </summary>
    public Func<string, string, bool>? AcceptSlotValue { get; init; }

    /// <summary>
    /// The host's check of a computer seat's level it sets (<see cref="NetSession.SetSlotAiLevel"/>): false refuses it, as a team
    /// or a start position the room lacks is refused. Null: any level. core.game's: a level its set-ups offer
    /// (<c>AiDifficulties.LevelCheck</c>).
    /// </summary>
    public Func<int, bool>? AcceptAiLevel { get; init; }

    /// <summary>
    /// The host's check of a value it sets on a computer seat (<see cref="NetSession.SetSlotValues"/>): one refused value refuses
    /// the whole change. Null: every value. core.game's: a chosen AI profile its set-ups offer, none of the campaign's or of a
    /// profile no mod defines (<c>AiDifficulties.ProfileCheck</c>).
    /// </summary>
    public Func<string, string, bool>? AcceptComputerValue { get; init; }

    /// <summary>
    /// The match's slot setting declarations by full name (the mod set's, <c>ModSettings.Find</c>): a slot keeps only the values
    /// whose setting applies to its kind (<see cref="Sadk.Engine.Settings.SettingDescriptor.AppliesTo"/>, a computer's setting a
    /// computer's slot alone). The host drops the others from its description before it goes out, so a slot that stops being a
    /// computer's, a human's included, carries none; a peer's set-up (<see cref="NetSession.BuildRoomSetup"/>,
    /// <see cref="NetSession.LocalSetup"/>) holds none for the kind it gives the seat. Null: every value stays.
    /// </summary>
    public Func<string, Sadk.Engine.Settings.SettingDescriptor?>? SlotSetting { get; init; }
}

/// <summary>
/// The session layer: the original's <c>NComm_Manager</c> (network-session.md §2–§4) over a transport-independent
/// <see cref="INetLink"/>. It holds the session description the host owns and replicates whole, runs the join with its
/// three gates (protocol version, content hash, password), the match start, and in the match the lockstep of §3.7 as the
/// tick driver's <see cref="ICommandTransport"/>: commands travel in tick packages, run two net ticks after they were
/// queued at the closing logic tick of a net tick before the systems, in the order the host merged them; the check of
/// every net tick (<see cref="NetTickCheck"/>, docs/remake/multiplayer.md §6) goes with the package and is compared where the
/// original compares its checksum, and where it differs the peers exchange their per-system state hashes so the report names
/// the systems.
/// <para>
/// Threads: the main thread calls <see cref="Pump()"/> and the room calls; the thread that runs the ticks (the simulation
/// thread of a match, docs/remake/sim-boundary.md §4.3) the transport's calls: <see cref="Pump(NetTickState)"/> at every
/// turn of its loop, <see cref="Submit"/>, <see cref="CanAdvance"/>, <see cref="TakeBoundaryCommands"/> and
/// <see cref="EndNetTick"/>. One lock guards the state; the link's own threads only queue what arrives, and a pump takes
/// it, as the original's <c>Process_MainLoop</c> S 00410f70 does once per frame. The events are raised outside the lock, on
/// the thread that pumps or on <see cref="EventThread"/> alone.
/// </para>
/// </summary>
public sealed partial class NetSession : ICommandTransport, IDisposable
{
    /// <summary>
    /// The remake's protocol version (the first join gate), in the remake's <c>0x5adc</c> range of ids: the session's wire
    /// is the remake's (the remake block of the game information, the state hashes, every command in the remake's form). The
    /// original's build version (<c>NComm_GetBuildVersion</c> S 0041f230, 34688) differs, so an original client is refused
    /// at the first gate with <c>!VERSION MISMATCH</c>: the remake plays only with remakes. Revision 3: the rejoin secret
    /// (<see cref="RejoinEvent.Secret"/>, <see cref="RejoinKeysEvent"/>); 4: the room's save and the autosave interval; 5: the
    /// net tick's check in place of the original's checksum (<see cref="NetTickCheck"/>, docs/remake/multiplayer.md §6); 6: the
    /// mods' session messages (<see cref="SessionMessageEvent"/>), the slot's values, nation and count, and one wire form of
    /// commands (the base game's in the remake's form as a mod's, <see cref="CommandEvent"/>); 7: the host change's order, walk and
    /// way back (<see cref="NetEventIds.HostMoves"/>, a new host's probes; a player missing after the new host's wait stays dropped;
    /// the resync's world carries the host's view of the lockstep, the checks it expects and the players gone for good); 8: the
    /// match's identity (<see cref="SessionDescription.MatchId"/> in the description's remake part, named by the UDP link's ways
    /// back and greetings, <see cref="IRejoinLink.Match"/>), so a host of another match at an address answers no player and no new
    /// host of this one.
    /// </summary>
    public const int RemakeProtocolVersion = 0x5adc0008;

    readonly object sync = new();
    INetLink link;
    readonly NetCodec codec;
    readonly NetSessionOptions options;
    readonly Func<double> clock;
    readonly ConcurrentQueue<SessionNotice> notices = new();
    readonly List<SessionNotice> history = new();
    readonly HashSet<NetGuid> leftPlayers = new();
    readonly byte[] passwordMd5;
    SessionDescription description = new();
    NetSessionState state;
    bool errorLatch, joined, loadingRequested, leaveRequested, leaveCompleted, descriptionDirty;
    double leaveDeadline;
    string? hangReason;
    string sessionUsersText = "";

    NetSession(INetLink link, NetCodec codec, NetSessionOptions options, NetRole role)
    {
        this.link = link;
        files = new SessionFiles(this);
        this.codec = codec;
        this.options = options;
        Role = role;
        if (options.Clock is { } c) clock = c;
        else
        {
            var watch = Stopwatch.StartNew();
            clock = () => watch.Elapsed.TotalSeconds;
        }
        passwordMd5 = PasswordHash(options.Password);
        rejoinKeys[options.Guid] = RejoinKeysEvent.KeyOf(rejoinSecret);
        StartUpNetwork();
    }

    /// <summary>
    /// Opens a session as its host (<c>StartUpNetwork</c> S 0040a9a0 with a host role, then <c>ConnectAndJoin</c>
    /// S 0040ad60): the slots come from the host's match setup (its local human is the host's slot, its other humans open
    /// slots for joiners, its computers AI slots), the match settings are the host's. <paramref name="mapGuid"/> is the
    /// GUID the setup's map carries in its header, by which the clients find the map (<see cref="NetSessionOptions.FindMap"/>); <paramref name="needs"/> is
    /// what a refused joiner is told.
    /// </summary>
    public static NetSession Host(INetLink link, CommandRegistry commands, NetSessionOptions options, MatchSetup setup, IReadOnlyList<(string Name, string Value)> matchSettings, NetGuid mapGuid = default,
        RoomNeeds? needs = null)
    {
        if (!link.IsHost) throw new ArgumentException("the host needs the host's end of the link", nameof(link));
        var session = new NetSession(link, CodecOf(commands, options), options, NetRole.Host);
        session.HostSession(setup, matchSettings, mapGuid, needs);
        return session;
    }

    /// <summary>
    /// Joins a session as a client: the join request goes out as soon as the link reports its connection (in
    /// <see cref="Pump()"/>); the host answers with the session description or a kick with the reason.
    /// </summary>
    public static NetSession Join(INetLink link, CommandRegistry commands, NetSessionOptions options)
    {
        if (link.IsHost) throw new ArgumentException("a client needs a client's end of the link", nameof(link));
        return new NetSession(link, CodecOf(commands, options), options, NetRole.Client);
    }

    /// <summary>
    /// The role: a client that becomes the host after the host is gone (network-session.md §3.9) changes it.
    /// </summary>
    public NetRole Role { get; private set; }
    public bool IsHost => Role == NetRole.Host;
    public INetLink Link => link;
    public NetSessionOptions Options => options;

    /// <summary>
    /// Last received <c>NE_Text_UserInSessionList</c> (0x30008; manager +0x344).
    /// </summary>
    public string SessionUsersText { get { lock (sync) return sessionUsersText; } }

    /// <summary>
    /// Raised on the thread that calls <see cref="Pump()"/> whenever <see cref="Description"/> changed.
    /// </summary>
    public event Action<SessionDescription>? DescriptionChanged;

    public NetSessionState State { get { lock (sync) return state; } }

    /// <summary>
    /// The session description as this peer has it now (a copy).
    /// </summary>
    public SessionDescription Description { get { lock (sync) return description.Copy(); } }

    /// <summary>
    /// <c>IsInGame</c> S 00408440: joined and the match is running.
    /// </summary>
    public bool IsInGame { get { lock (sync) return InGame; } }

    bool InGame => joined && state >= NetSessionState.GameRunning;

    /// <summary>
    /// The host started the loading (<c>StartLoading</c> 0x30012 arrived, +0x3cc): build the world from
    /// <see cref="LocalSetup"/> and <see cref="MatchSettings"/>, then hand this session to its <see cref="SimHost"/>.
    /// </summary>
    public bool LoadingRequested { get { lock (sync) return loadingRequested && (description.Save is null || startSave is not null); } }

    /// <summary>
    /// The local player left and the host confirmed it (or the wait ran out).
    /// </summary>
    public bool LeaveCompleted { get { lock (sync) return leaveCompleted; } }

    /// <summary>
    /// Why the session cannot go on (a kick, a lost connection), else null.
    /// </summary>
    public string? Failure { get { lock (sync) return hangReason; } }

    /// <summary>
    /// The local player's session slot, -1 before one is assigned.
    /// </summary>
    public int LocalSlot { get { lock (sync) return LocalSlotIndex; } }

    int LocalSlotIndex => description.FindSlotByGuid(options.Guid, connectedOnly: false);

    uint LocalId => link.LocalId;

    /// <summary>
    /// The local player's index in the match.
    /// </summary>
    public int LocalPlayer { get { lock (sync) return description.SlotPlayerIndex(LocalSlotIndex); } }

    /// <summary>
    /// The notices so far, oldest first.
    /// </summary>
    public IReadOnlyList<SessionNotice> Notices { get { lock (sync) return history.ToArray(); } }

    /// <summary>
    /// Takes the next notice not taken yet.
    /// </summary>
    public bool TryTakeNotice(out SessionNotice notice) => notices.TryDequeue(out notice);

    void Notice(SessionNoticeKind kind, string text, int slot = -1, SessionMessage? message = null)
    {
        var n = new SessionNotice(kind, text, slot) { Message = message };
        notices.Enqueue(n);
        lock (sync) history.Add(n);
    }

    /// <summary>
    /// The second join gate's value: a hash of everything that can change simulation results — the registry's checksum, the
    /// simulation mods and their versions, the systems, the rules' layers, the named implementations, the startup settings,
    /// the engine version, the names of the match settings (their values come from the host), and, when there are any, the
    /// content hashes of the mods that are not built in and the Harmony patches on simulation code
    /// (<see cref="MatchIdentity.ContentHashes"/>, <see cref="MatchIdentity.Patches"/>), and the lockstep build
    /// (<see cref="LockstepBuild.Id"/>): two builds of one version whose simulation code differs do not join.
    /// </summary>
    public static int ContentHash(MatchIdentity identity) => ContentHash(identity, LockstepBuild.Id);

    /// <summary>
    /// <see cref="ContentHash(MatchIdentity)"/> for a given lockstep build: a SHA-256 over the identity's bytes with the
    /// match settings' values left out, followed by the build id's UTF-8 bytes.
    /// </summary>
    public static int ContentHash(MatchIdentity identity, string build)
    {
        var blank = identity with { MatchSettings = identity.MatchSettings?.Select(s => (s.Name, "")).ToList() };
        var w = new SimBinaryWriter();
        blank.Write(w);
        var hash = SHA256.HashData([.. w.Written, .. System.Text.Encoding.UTF8.GetBytes(build)]);
        return BitConverter.ToInt32(hash, 0);
    }

    /// <summary>
    /// <c>SetPasswordHash</c> S 00413c60: the MD5 of the password's bytes (no salt, no terminator); no password: 16 zero
    /// bytes.
    /// </summary>
    public static byte[] PasswordHash(string? password) =>
        string.IsNullOrEmpty(password) ? new byte[16] : MD5.HashData(NetWire.Text.GetBytes(password));

    /// <summary>
    /// <c>StartUpNetwork</c> S 0040a9a0 for a network role: state <c>NetworkStarted</c>, the net tick length, empty package
    /// lists, the outgoing package of net tick 0.
    /// </summary>
    void StartUpNetwork()
    {
        state = NetSessionState.NetworkStarted;
        netTickLength = options.NetTickLength;
        collected.Clear();
        toExecute.Clear();
        netTick = baseTick = -1;
        StartOutgoing(0, null);
    }

    /// <summary>
    /// Once per frame (<c>Process_MainLoop</c> S 00410f70): what the link brought, the leave timeout, the host's start of
    /// the match, the pings and net tick length checks, the stall timeout.
    /// </summary>
    public void Pump()
    {
        lock (sync)
        {
            while (link.TryReceive(out var report))
            {
                switch (report.Kind)
                {
                    case NetLinkEventKind.Connected:
                        if (!IsHost && state == NetSessionState.NetworkStarted) ConnectAndJoin();
                        else if (!IsHost && reconnectState != ReconnectState.None) ReconnectLinkEvent(true, "");
                        break;
                    case NetLinkEventKind.Disconnected:
                        ConnectionEnded(report.From, report.Reason ?? "connection lost");
                        break;
                    case NetLinkEventKind.Received:
                        Received(report.From, report.Channel, report.Data!);
                        break;
                    case NetLinkEventKind.HostFound:
                        HostFound(report.Reason ?? "");
                        break;
                }
            }
            BindLink();
            double now = clock();
            if (leaveRequested && !leaveCompleted && now >= leaveDeadline) leaveCompleted = true;
            if (IsHost && state == NetSessionState.GameStarting && description.AreAllSlotsLoaded()) BroadcastStartGame();
            if (state == NetSessionState.GameRunning)
            {
                PumpRunning(now);
                if (IsHost) PumpDropped(now);
                PumpReconnect(now);
            }
        }
        FlushChat();
        FlushMessages();
        FlushDescription();
    }

    int eventThread;

    /// <summary>
    /// The thread the session's events are raised on (<see cref="DescriptionChanged"/>, <see cref="ChatReceived"/>), by its
    /// managed id; null (the default): whichever thread pumps the session. A match whose simulation thread pumps the session
    /// (<see cref="SimHost.StartThread"/>; docs/remake/sim-boundary.md §4.3) names the main thread here, and what arrived
    /// waits for that thread's next <see cref="Pump()"/> or <see cref="RaiseEvents"/>.
    /// </summary>
    public int? EventThread
    {
        get => Volatile.Read(ref eventThread) is not 0 and var id ? id : null;
        set => Volatile.Write(ref eventThread, value ?? 0);
    }

    bool OnEventThread => Volatile.Read(ref eventThread) is var id && (id == 0 || id == Environment.CurrentManagedThreadId);

    /// <summary>
    /// Raises the events of what arrived since they were raised last (<see cref="EventThread"/>): for the main thread's frame
    /// while another thread pumps the session.
    /// </summary>
    public void RaiseEvents()
    {
        FlushChat();
        FlushMessages();
        FlushDescription();
    }

    void FlushDescription()
    {
        if (!OnEventThread) return;
        SessionDescription? snapshot = null;
        lock (sync)
        {
            if (!descriptionDirty) return;
            descriptionDirty = false;
            snapshot = description.Copy();
        }
        DescriptionChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Hands the chat lines that arrived to <see cref="ChatReceived"/>, outside the lock.
    /// </summary>
    void FlushChat()
    {
        if (!OnEventThread) return;
        ChatMessage[] lines;
        lock (sync)
        {
            if (pendingChat.Count == 0) return;
            lines = pendingChat.ToArray();
            pendingChat.Clear();
        }
        foreach (var line in lines) ChatReceived?.Invoke(line);
    }

    void Received(uint from, NetChannel channel, byte[] data)
    {
        switch (channel)
        {
            case NetChannel.Immediate:
                NetEvent e;
                try { e = codec.Decode(data); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Notice(SessionNoticeKind.Error, $"an event from {from:x8} does not read: {ex.Message}");
                    return;
                }
                // the original trusts the sender id and slot in the body; the remake takes both from the link's peer (§9) and
                // checks the event against who may send it
                if (Admit(e, from)) HandleEvent(e, null);
                break;
            case NetChannel.ClientPackage:
                if (IsHost) AddClientPackage(from, data);
                break;
            case NetChannel.MergedPackage:
                // AddReceivedHostTickPackage S 004082a0: into the package to execute of the header's tick
                if (!IsHost && from == NetIds.Host) toExecute.AddReceived(data, from);
                break;
            case NetChannel.File:
                // the remake's: a resync's world (docs/remake/multiplayer.md §5) for the session, assetshare (§4) for whoever reads Files
                if (data.Length > 0 && data[0] == ResyncFrame)
                {
                    if (!IsHost && from == NetIds.Host) ReceiveResync(data);
                    break;
                }
                if (data.Length > 0 && data[0] == StartSaveFrame)
                {
                    if (!IsHost && from == NetIds.Host) ReceiveStartSave(data);
                    break;
                }
                files.Arrived.Enqueue((from, data));
                break;
        }
    }

    readonly SessionFiles files;

    /// <summary>
    /// The session's file channel (<see cref="NetChannel.File"/>, docs/remake/multiplayer.md §4): what arrived on it waits here for
    /// the reader (a host's <see cref="AssetServer"/>); it is sent on the session's link. Safe from any thread.
    /// </summary>
    public IFileEndpoint Files => files;

    sealed class SessionFiles(NetSession session) : IFileEndpoint
    {
        public readonly ConcurrentQueue<(uint, byte[])> Arrived = new();

        public void Send(uint to, ReadOnlySpan<byte> data) => session.link.Send(to, NetChannel.File, data);

        public bool TryTake(out uint from, out byte[] data)
        {
            if (Arrived.TryDequeue(out var f)) { (from, data) = f; return true; }
            (from, data) = (0, Array.Empty<byte>());
            return false;
        }

        public bool Reaches(uint user) => session.link.Users.Contains(user);
    }

    /// <summary>
    /// <c>SendEvent</c> S 00408b60: to the local id it is handled here at once, else sent on the immediate channel.
    /// </summary>
    void SendEvent(NetEvent e, uint to)
    {
        StampSender(e);
        if (to == LocalId || IsHost && to == NetIds.Host)
        {
            HandleEvent(e, null);
            return;
        }
        link.Send(to, NetChannel.Immediate, codec.Encode(e));
    }

    /// <summary>
    /// <c>BroadcastEvent</c> S 0040fd80: to every user, then handled here.
    /// </summary>
    void BroadcastEvent(NetEvent e)
    {
        if (state == NetSessionState.None) return;
        StampSender(e);
        link.Send(NetIds.All, NetChannel.Immediate, codec.Encode(e));
        HandleEvent(e, null);
    }

    readonly List<ChatMessage> pendingChat = new();

    void StampSender(NetEvent e)
    {
        if (e.SenderId == NetIds.None) e.SenderId = IsHost ? NetIds.Host : LocalId;
        if (e.SenderSlot == -1) e.SenderSlot = LocalSlotIndex;
    }

    /// <summary>
    /// <c>NComm_Manager::HandleEvent</c> S 0040e560 for the session events; <c>into</c> takes the commands of a package that
    /// runs at a net tick boundary (null for the immediate queue). What a peer sends comes here only after its check against who
    /// may send it (<see cref="SenderOf"/>: <see cref="Admit"/> on the immediate channel, <see cref="AdmitBlock"/> for a client's
    /// package on the host); the session's own events and the host's merged packages come as they are.
    /// </summary>
    void HandleEvent(NetEvent e, ICollection<ScheduledCommand>? into)
    {
        switch (e)
        {
            case UserInformationEvent join when e.Type == NetEventIds.UserInformation:
                if (IsHost) HandleJoin(join);
                break;
            case PlayerInformationEvent playerInfo when e.Type == NetEventIds.PlayerInformation:
                if (IsHost) HandlePlayerInformation(playerInfo);
                break;
            case GameInformationEvent info:
                HandleGameInformation(info);
                break;
            case IntEvent { Type: NetEventIds.GameLoaded } loaded:
                if (IsHost) HandleGameLoaded(loaded);
                break;
            case IntEvent { Type: NetEventIds.PlayerReady } ready:
                if (IsHost) HandlePlayerReady(ready);
                break;
            case TextEvent { Type: NetEventIds.ChatToAll or NetEventIds.ChatToAllied } text:
                HandleChat(text);
                break;
            case TextEvent { Type: NetEventIds.UserInSessionList } userList:
                sessionUsersText = userList.Text;
                break;
            case UserChecksumEvent sum:
                if (!leftPlayers.Contains(sum.Guid)) checksums.Add(new ChecksumEntry(sum.Tick, sum.Guid, sum.SenderId, sum.Checksum));
                break;
            case UserLeaveEvent leave:
                if (IsHost) HandleLeave(leave);
                break;
            case UserLeftEvent left:
                HandleLeft(left);
                break;
            case IntEvent { Type: NetEventIds.ChangeNetTickLength } length:
                if (into is not null)
                {
                    netTickLength = length.Value;
                    into.Add(new ScheduledCommand(-1, new SetNetTickLength(length.Value)));
                }
                break;
            case KickUserEvent kick:
                HandleKick(kick);
                break;
            case StateHashesEvent hashes:
                HandleStateHashes(hashes);
                break;
            case IntEvent { Type: NetEventIds.ResyncHold or NetEventIds.ResyncReady or NetEventIds.ResyncLoaded } resync:
                HandleResyncEvent(resync);
                break;
            case IntEvent { Type: NetEventIds.HostMoves } moves:
                if (!IsHost && e.SenderId == NetIds.Host) HandleHostMoves(moves.Value);
                break;
            case RejoinEvent rejoin:
                if (IsHost) HandleRejoin(rejoin);
                break;
            case PeerAddressesEvent addresses:
                if (!IsHost && e.SenderId == NetIds.Host)
                    foreach (var a in addresses.Peers) peerAddresses[a.Guid] = a;
                break;
            case RejoinKeysEvent keys:
                HandleRejoinKeys(keys);
                break;
            case SlotValuesEvent values:
                if (IsHost) HandleSlotValues(values);
                break;
            case SessionMessageEvent message:
                if (into is null) HandleMessage(message);
                break;
            default:
                // 0x3000c: consumed without an action, as the original's
                break;
        }
    }

    /// <summary>
    /// <c>Shutdown(keepErrorLatch)</c> S 0040b410: the link closes, state <c>None</c>. The link closes also when the session ended
    /// before (a kick, a lost host), so the host frees a refused player's slot at once and not after its timeout.
    /// </summary>
    public void Shutdown(bool keepErrorLatch = false, string? reason = null)
    {
        Action[] after;
        lock (sync)
        {
            if (state != NetSessionState.None)
            {
                state = NetSessionState.None;
                errorLatch = keepErrorLatch;
                hangReason ??= reason ?? "the session ended";
            }
            shutDown = true;
            after = onShutdown.ToArray();
            onShutdown.Clear();
        }
        link.Dispose();
        foreach (var action in after) action();
    }

    readonly List<Action> onShutdown = new();
    bool shutDown;

    /// <summary>
    /// Runs <paramref name="action"/> once when the session shuts down (its link closes), at once when it has: what lives as long as the
    /// session, such as the port a host had its router forward (<see cref="IPortMapper"/>). Safe from any thread.
    /// </summary>
    public void OnShutdown(Action action)
    {
        bool now;
        lock (sync)
        {
            now = shutDown;
            if (!now) onShutdown.Add(action);
        }
        if (now) action();
    }

    public void Dispose() => Shutdown();
}
