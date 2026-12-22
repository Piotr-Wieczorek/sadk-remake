using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <remarks>
/// The match: the lockstep of network-session.md §3.7 as the tick driver's transport, the comparison of the net ticks' checks
/// (docs/remake/multiplayer.md §6), the net tick length (0x3000d) and the stall.
/// </remarks>
public sealed partial class NetSession
{
    /// <summary>
    /// The original id of <c>GE_PlayerLeftGame</c>, the command the host queues for a leaver (game-commands.md §3.4).
    /// </summary>
    public const uint PlayerLeftCommand = 0x2002B;

    readonly TickPackageList collected = new();
    readonly TickPackageList toExecute = new();
    readonly ChecksumLog checksums = new();
    // the parts of the check (by index) whose hash differed at their last turn: a part's hash goes with one net tick of each round
    // of the parts, so the match stays out of sync until the part's next turn agrees (or a resync)
    readonly SortedSet<int> parted = new();
    readonly Dictionary<(StateHashKind Kind, int Tick), IReadOnlyList<(string Id, uint Hash)>> localHashes = new();
    readonly Dictionary<(StateHashKind Kind, int Tick), Dictionary<uint, IReadOnlyList<(string Id, uint Hash)>>> remoteHashes = new();
    readonly List<DesyncReport> desyncReports = new();
    TickPackage outgoing = new(0);
    int netTick = -1, baseTick = -1, netTickLength, connectedHumans;
    bool inSync, worldReady;
    NetTickCheck startChecksum;
    double lastPing, stallSince = -1;
    StallInfo? stall;
    string lastReport = "";

    /// <summary>
    /// The world's per-system state hashes (<see cref="World.ComputeStateHashes"/>), taken on the simulation thread at a net
    /// tick boundary when the checks stop agreeing. Set by whoever builds the world; null: no system report.
    /// </summary>
    public Func<IReadOnlyList<(string Id, uint Hash)>>? StateHashes { get; set; }

    /// <summary>
    /// The names of the parts of the net ticks' checks (<see cref="World.CheckParts"/>), so a difference in a part's hash is reported
    /// by the part's name. Set by whoever builds the world, with <see cref="StateHashes"/>; null: parts by their numbers.
    /// </summary>
    public IReadOnlyList<string>? CheckParts { get { lock (sync) return checkParts; } set { lock (sync) checkParts = value; } }

    IReadOnlyList<string>? checkParts;

    /// <summary>
    /// What differed in the checks of the last desync, short: the random generator, the unique id counter, or the name of the part
    /// whose hash differed (<see cref="NetTickCheck.FirstDifference"/>); null while none was seen. The message the player sees names it.
    /// </summary>
    public string? DesyncPart { get { lock (sync) return desyncPart; } }

    string? desyncPart;

    /// <summary>
    /// The systems found differing from another peer's, one report per peer and desync.
    /// </summary>
    public IReadOnlyList<DesyncReport> DesyncReports { get { lock (sync) return desyncReports.ToArray(); } }

    /// <summary>
    /// The checksums of the last compared net tick agree (manager +0x4c).
    /// </summary>
    public bool InSync { get { lock (sync) return inSync; } }

    /// <summary>
    /// The checksum log's last report (empty while in sync).
    /// </summary>
    public string ChecksumReport { get { lock (sync) return lastReport; } }

    /// <summary>
    /// The net tick length as the session last executed it (manager +0x38).
    /// </summary>
    public int NetTickLength { get { lock (sync) return netTickLength; } }

    /// <summary>
    /// The human players whose checksums each net tick expects (+0x28).
    /// </summary>
    public int ExpectedChecksums { get { lock (sync) return connectedHumans; } }

    /// <summary>
    /// Why the gate refuses the next tick now, else null.
    /// </summary>
    public StallInfo? Stall { get { lock (sync) return stall is null ? null : stall with { Seconds = clock() - stallSince }; } }

    // ---- ICommandTransport ----

    /// <summary>
    /// The world is built (<c>nMenu::Game::OnEnter</c> S 005eed00): <c>BeginGameStarting</c>, and the loaded notice
    /// (0x30004 with 1) to the host. The check of the world as built opens net tick 0 when the match starts.
    /// </summary>
    public void Start(NetTickState tick, NetTickCheck checksum)
    {
        lock (sync)
        {
            startChecksum = checksum;
            worldReady = true;
            if (!BeginGameStarting()) return;
            SendEvent(new IntEvent(NetEventIds.GameLoaded, 1), NetIds.Host);
        }
    }

    public void Pump(NetTickState tick) => Pump();

    /// <summary>
    /// <c>QueueGameCommand</c> S 00408b10 in a network role: into the outgoing package of the running net tick (the driver
    /// has dropped it already while the session hangs).
    /// </summary>
    public SubmitResult Submit(int sender, IGameCommand command)
    {
        lock (sync)
        {
            if (state != NetSessionState.GameRunning || leaveCompleted) return SubmitResult.Dropped("the match is not running");
            AddOutgoing(new CommandEvent(command));
            return SubmitResult.Ok;
        }
    }

    // network commands never run between ticks
    public void TakeGapCommands(NetTickState tick, ICollection<ScheduledCommand> into) { }

    /// <summary>
    /// <c>CanAdvanceTick</c> S 004088b0: only the logic tick that closes a net tick is gated, and only in a running match.
    /// It closes net tick <c>N</c> when the package of <c>N−2</c> to execute exists with a block (from <c>N ≥ base+2</c>); the
    /// host also needs the block of every slot with an occupant in its collected package of <c>N−1</c> (from
    /// <c>N ≥ base+1</c>).
    /// </summary>
    public bool CanAdvance(NetTickState tick)
    {
        lock (sync)
        {
            if (state != NetSessionState.GameRunning || leaveCompleted)
            {
                Stalled(state < NetSessionState.GameRunning ? "!Waiting for start" : "the session ended", Array.Empty<int>(), tick.NetTick);
                return false;
            }
            // the remake's holds (docs/remake/multiplayer.md §5) and the reconnect's states 2, 3 and 4 (§3.9: no tick until 0x3000f)
            if (Hold(tick) is { } hold)
            {
                Stalled(hold.Reason, hold.Slots, tick.NetTick);
                return false;
            }
            if (!tick.NextTickClosesNetTick) { Advancing(); return true; }
            int n = tick.NetTick;
            if (IsHost && baseTick + 1 <= n && reconnectState != ReconnectState.ExecutingOldPackages)
            {
                var package = collected.Find(n - 1);
                if (package is null)
                {
                    Stalled("!NetworkBasics/MessageHangingServerWaitingOnAllClients", Array.Empty<int>(), n);
                    return false;
                }
                List<int>? missing = null;
                for (int i = 0; i < description.Slots.Length; i++)
                {
                    uint id = description.Slots[i].PlayerId;
                    if (id != NetIds.None && !package.HasPlayer(id)) (missing ??= new()).Add(i);
                }
                if (missing is not null)
                {
                    Stalled("!NetworkBasics/MessageHangingHostWaitingForUser", missing, n);
                    return false;
                }
            }
            if (baseTick + 2 <= n && toExecute.Find(n - 2) is not { BlockCount: >= 1 })
            {
                // GetHangReason S 0040d260; in state 1 the packages ran out: state 4 next
                Stalled(n - baseTick < 5 ? "!Waiting for start" : "!Waiting on packets", Array.Empty<int>(), n);
                if (reconnectState == ReconnectState.ExecutingOldPackages) Freeze(tick);
                return false;
            }
            Advancing();
            return true;
        }
    }

    // why the session holds the match beside the lockstep's own gate
    (string Reason, IReadOnlyList<int> Slots)? Hold(NetTickState tick)
    {
        if (resyncHold)
        {
            resyncHeldAt ??= tick;
            return (ResyncHangKey, resyncing.Values.Select(p => p.Slot).ToArray());
        }
        if (resyncWait >= 0 || pendingLoad is not null) return (ResyncHangKey, Array.Empty<int>());
        if (reconnectState is ReconnectState.HostWaitingOnClients or ReconnectState.ClientWaiting or ReconnectState.StartLocalServer)
            return (ReconnectHangKey, Array.Empty<int>());
        if (IsHost && droppedSince.Count > 0) return (ReconnectHangKey, droppedSince.Keys.ToArray());
        return null;
    }

    void Stalled(string reason, IReadOnlyList<int> slots, int n)
    {
        if (stallSince < 0) stallSince = clock();
        stall = new StallInfo(reason, slots, slots.Select(i => description.Slots[i].Name).ToArray(), n, 0);
    }

    void Advancing()
    {
        stallSince = -1;
        stall = null;
    }

    /// <summary>
    /// The boundary's first step (<c>AdvanceNetTick</c> S 00411990): the package of <c>N−2</c> runs (<c>ExecuteEventPackage</c>
    /// S 00410530): its commands go to the driver with the sender's player index (<c>NComm_Event_GetSenderPlayerIndex</c>
    /// S 00412490), its session events run here (checksums into the log, a leaver, a net tick length that comes out as the
    /// engine's <see cref="SetNetTickLength"/>). The first event that does not read stops the package, as in the original.
    /// </summary>
    public void TakeBoundaryCommands(NetTickState tick, ICollection<ScheduledCommand> into)
    {
        lock (sync)
        {
            var package = toExecute.Find(tick.NetTick - 2);
            if (package is null) return;
            var r = package.OpenEvents();
            while (!r.AtEnd)
            {
                NetEvent e;
                // an event that does not read, whatever the reader throws, stops the package as in the original (its
                // factory fails, ExecuteEventPackage S 00410530 stops); the bytes are a peer's, the simulation goes on
                try { e = codec.Read(r); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Notice(SessionNoticeKind.Error, $"Error Executing Event at net tick {tick.NetTick - 2}: {ex.Message}");
                    break;
                }
                if (e is CommandEvent c) into.Add(new ScheduledCommand(description.SlotPlayerIndex(c.SenderSlot), c.Command));
                else HandleEvent(e, into);
            }
        }
    }

    /// <summary>
    /// The rest of the boundary (<c>AdvanceNetTick</c> S 00411990): the host sends its collected package of <c>N−1</c> to
    /// everyone (1002) and takes it to execute; a client sends its outgoing package of <c>N</c> to the host (1001), the
    /// host adds its own to its collected one; the next outgoing package starts with the check; packages and checks
    /// older than five net ticks go; the latest checks are compared (<c>ChecksumLog::VerifyLatest</c> S 00415a60).
    /// </summary>
    public void EndNetTick(NetTickState tick, NetTickCheck checksum)
    {
        lock (sync)
        {
            int closed = tick.NetTick - 1;
            if (IsHost)
            {
                if (collected.Find(closed - 1) is { } merged)
                {
                    var bytes = merged.ToBytes();
                    link.Send(NetIds.All, NetChannel.MergedPackage, bytes);
                    toExecute.FindOrCreate(closed - 1).AppendBlock(bytes, NetIds.Host);
                }
                collected.FindOrCreate(closed).AppendBlock(outgoing.ToBytes(), NetIds.Host);
            }
            // a player held for a resync or whose host is gone sends nothing (§3.9: nothing sent in state 1); after a resync, its
            // packages from the first one the host lacks
            else if (resyncWait < 0 && reconnectState == ReconnectState.None && outgoing.Tick >= sendFrom)
                link.Send(NetIds.Host, NetChannel.ClientPackage, outgoing.ToBytes());
            netTick = tick.NetTick;
            ownChecksums[netTick] = checksum;
            ownChecksums.Remove(netTick - 8);
            SendEventUserChecksum(netTick, checksum);
            if (netTick - 5 > 0)
            {
                collected.EraseOlderThan(netTick - 5);
                toExecute.EraseOlderThan(netTick - 5);
                checksums.PruneBefore(netTick - 5);
            }
            bool was = inSync;
            bool agree = checksums.VerifyLatest(connectedHumans, out lastReport, checkParts);
            TrackParted();
            inSync = agree && parted.Count == 0;
            if (agree && !inSync)
                lastReport = $"!NetworkBasics/ErrorChecksumSumDiffers ({string.Join(", ", parted.Select(p => NetTickCheck.PartName(p, checkParts)))} differed at its last turn)";
            bool share = false;
            if (was && !inSync)
            {
                desyncPart = FirstDifference();
                Notice(SessionNoticeKind.Desync, $"!DESYNC DETECTED at net tick {netTick}: {lastReport}", message: SessionMessage.SyncStatus("!DESYNC DETECTED", desyncPart));
                share = true;
            }
            else if (!was && inSync && netTick > 4) Notice(SessionNoticeKind.Resync, $"!RESYNC DETECTED at net tick {netTick}", message: SessionMessage.SyncStatus("!RESYNC DETECTED"));
            if (netTick - baseTick == 5 && !inSync)
            {
                desyncPart = FirstDifference() ?? desyncPart;
                Notice(SessionNoticeKind.NoSyncStart, $"!NO SYNC START: {lastReport}", message: SessionMessage.SyncStatus("!NO SYNC START", desyncPart));
                share = true;
            }
            // the remake's addition (§9): the peers detect at the same boundary, so their state hashes compare here
            if (share && StateHashes is { } hashes && !localHashes.ContainsKey((StateHashKind.Desync, netTick)))
                ShareHashes(StateHashKind.Desync, netTick, hashes());
            // the remake's (docs/remake/multiplayer.md §5): the host's world goes to the players whose checksum differs
            if (IsHost && !inSync) StartDesyncResync();
        }
    }

    /// <summary>
    /// The part in turn at the last compared net tick: parted when the peers' hashes of it differ, no longer parted when they agree.
    /// Only a net tick every expected peer's check arrived for, of one part, counts; one before the last resync's leftovers does not.
    /// </summary>
    void TrackParted()
    {
        var latest = checksums.Latest;
        if (latest.Count == 0 || latest.Count != connectedHumans) return;
        var first = latest[0];
        if (first.Tick < resyncCleanFrom) return;
        foreach (var e in latest)
            if (e.Tick != first.Tick || e.Checksum.Part != first.Checksum.Part) return;
        if (latest.All(e => e.Checksum.Hash == first.Checksum.Hash)) parted.Remove(first.Checksum.Part);
        else parted.Add(first.Checksum.Part);
    }

    // what differs first between this peer's check of the last compared net tick and another peer's, short; null when none differs
    string? FirstDifference()
    {
        var latest = checksums.Latest;
        if (latest.Count == 0) return null;
        // this peer's own check where it is in the list, else the first
        var reference = latest[0];
        foreach (var e in latest)
            if (e.Guid == options.Guid) reference = e;
        foreach (var e in latest)
            if (e.Tick == reference.Tick && e.Checksum.FirstDifference(reference.Checksum, checkParts) is { } what) return what;
        return null;
    }

    public bool Local => false;

    /// <summary>
    /// What the gate waits for (<c>GetHangReason</c> S 0040d260), else null.
    /// </summary>
    public string? Waiting { get { lock (sync) return stall?.ToString(); } }

    /// <summary>
    /// The session's own reason to hang: it ended (a kick, a lost connection, the leave).
    /// </summary>
    public string? Hang
    {
        get
        {
            lock (sync)
            {
                if (hangReason is not null) return hangReason;
                if (worldReady && state == NetSessionState.GameStarting) return "!Waiting for start";
                if (reconnectState is not (ReconnectState.None or ReconnectState.ExecutingOldPackages)) return ReconnectHangKey;
                if (resyncWait >= 0 || pendingLoad is not null) return ResyncHangKey;
                return null;
            }
        }
    }

    // ---- packages ----

    /// <summary>
    /// <c>SendEventUserChecksum(tick)</c> S 004089c0: a fresh outgoing package for the net tick; its first event is the
    /// local player's check when the session runs and the player owns a slot with an index.
    /// </summary>
    void SendEventUserChecksum(int tick, NetTickCheck? checksum) => StartOutgoing(tick, checksum);

    void StartOutgoing(int tick, NetTickCheck? checksum)
    {
        outgoing = new TickPackage(tick);
        int slot = LocalSlotIndex;
        if (checksum is null || state < NetSessionState.SessionStarted || slot < 0 || description.SlotPlayerIndex(slot) < 0) return;
        AddOutgoing(new UserChecksumEvent(tick, checksum.Value, options.Guid));
    }

    // Under the session lock. Keep the package unchanged if encoding fails.
    readonly SimBinaryWriter outgoingEvent = new();

    void AddOutgoing(NetEvent e)
    {
        StampSender(e);
        outgoingEvent.Clear();
        codec.Write(outgoingEvent, e);
        outgoing.AddEvent(outgoingEvent.Written);
    }

    /// <summary>
    /// <c>AddClientGameEventsToServerGameEvents</c> S 0040e0d0: a client's package goes into the collected package of its
    /// header's tick when the client owns a slot ("Trying to add packages from user not in game" else), with only the events the
    /// client may send for that slot (<see cref="AdmitBlock"/>).
    /// </summary>
    void AddClientPackage(uint from, byte[] data)
    {
        int slot = description.FindSlotByNetId(from);
        if (slot < 0)
        {
            Notice(SessionNoticeKind.Error, $"Trying to add packages from user not in game ({from:x8})");
            return;
        }
        data = AdmitBlock(slot, data);
        // whose blocks came under the net id: a player who comes back has its blocks under its new one (RebindBlocks)
        if (collected.AddReceived(data, from)) blockSlots[from] = slot;
    }

    /// <summary>
    /// The host queues a net tick length (0x3000d) into its outgoing package: every peer applies it at the same boundary.
    /// </summary>
    public bool RequestNetTickLength(int length)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.GameRunning) return false;
            AddOutgoing(new IntEvent(NetEventIds.ChangeNetTickLength, length));
            return true;
        }
    }

    /// <summary>
    /// The running match's part of <c>Process_MainLoop</c> S 00410f70: the host's ping and net tick length check every ping
    /// period, and the stall timeout.
    /// </summary>
    void PumpRunning(double now)
    {
        if (IsHost && options.PingSeconds is { } period && now - lastPing >= period)
        {
            lastPing = now;
            link.Ping();
            AdaptNetTickLength();
        }
        // a player who comes back and a new host's wait have their own times
        if (options.StallTimeoutSeconds is { } timeout && stallSince >= 0 && now - stallSince > timeout && stall is { } s && s.Reason != ReconnectHangKey)
        {
            stallSince = -1;
            if (IsHost)
            {
                foreach (int i in s.Slots)
                {
                    var slot = description.Slots[i];
                    if (slot.PlayerId == NetIds.None || slot.PlayerId == NetIds.Host) continue;
                    Notice(SessionNoticeKind.StallTimeout, $"{slot.Name} sent nothing for {timeout} s: dropped", i);
                    link.Disconnect(slot.PlayerId);
                }
            }
            else
            {
                Notice(SessionNoticeKind.StallTimeout, $"the host sent nothing for {timeout} s");
                if (BeginReconnect($"the host sent nothing for {timeout} s")) return;
                hangReason = "the host does not answer";
                state = NetSessionState.None;
                errorLatch = true;
                link.Dispose();
            }
        }
    }

    /// <summary>
    /// The host's net tick length from the pings (logic-core.md §3.2): without a client 1; else from the largest round trip
    /// <c>L</c> (capped at 1000 ms; none: no change), <c>f = L × 0.5</c> scaled by the poorest connection type (modem 1.7,
    /// ISDN 1.4, DSL 1.1), <c>clamp(ceil(k × f × 0.01), 1, 10)</c>, queued when it differs.
    /// </summary>
    void AdaptNetTickLength()
    {
        var users = link.Users;
        if (users.Count < 2)
        {
            AddOutgoing(new IntEvent(NetEventIds.ChangeNetTickLength, 1));
            return;
        }
        int latency = 0;
        foreach (uint u in users)
            if (u != NetIds.Host) latency = Math.Max(latency, Math.Min(1000, link.LatencyMs(u)));
        int value = NetTickLengthFor(latency, ConnectionLevel(), options.LatencyFactor);
        if (value > 0 && value != netTickLength) AddOutgoing(new IntEvent(NetEventIds.ChangeNetTickLength, value));
    }

    int ConnectionLevel()
    {
        int q = 3;
        foreach (var s in description.Slots)
            if (s.Kind == SlotKindNet.Human && s.Connected && s.PlayerId != NetIds.Host) q = Math.Min(q, s.ConnectionType);
        return q;
    }

    /// <summary>
    /// The adaptation's formula (S 00410f70): 0 for no latency sample (no change).
    /// </summary>
    public static int NetTickLengthFor(int latencyMs, int connectionLevel, double factor = 1.0)
    {
        if (latencyMs <= 0) return 0;
        double f = Math.Min(latencyMs, 1000) * 0.5;
        f *= connectionLevel switch { <= 1 => 1.7, 2 => 1.4, 3 => 1.1, _ => 1.0 };
        return Math.Clamp((int)Math.Ceiling(factor * f * 0.01), 1, 10);
    }

    // ---- state hashes ----

    /// <summary>
    /// Shares this peer's state hashes at a tick with every other peer (a headless run's end): the answers come back in
    /// <see cref="CompareHashes"/>.
    /// </summary>
    public void ShareStateHashes(int tick, IReadOnlyList<(string Id, uint Hash)> hashes)
    {
        lock (sync) ShareHashes(StateHashKind.Checkpoint, tick, hashes);
    }

    void ShareHashes(StateHashKind kind, int tick, IReadOnlyList<(string Id, uint Hash)> hashes)
    {
        localHashes[(kind, tick)] = hashes;
        var e = new StateHashesEvent(kind, tick, hashes);
        StampSender(e);
        link.Send(NetIds.All, NetChannel.Immediate, codec.Encode(e));
        if (kind == StateHashKind.Desync) CompleteDesyncReports();
    }

    void HandleStateHashes(StateHashesEvent e)
    {
        if (!remoteHashes.TryGetValue((e.Kind, e.Tick), out var peers)) remoteHashes[(e.Kind, e.Tick)] = peers = new();
        peers[e.SenderId] = e.Hashes;
        if (e.Kind == StateHashKind.Desync) CompleteDesyncReports();
    }

    void CompleteDesyncReports()
    {
        foreach (var ((kind, tick), peers) in remoteHashes)
        {
            if (kind != StateHashKind.Desync || !localHashes.TryGetValue((kind, tick), out var local)) continue;
            foreach (var (peer, remote) in peers.ToList())
            {
                var report = new DesyncReport(tick, peer, PeerName(peer), lastReport, Differences(local, remote, peer));
                desyncReports.Add(report);
                // the player's letter names the systems that diverged, unless the check's own letter named that one already
                var systems = string.Join(", ", report.Diverged.Select(d => d.System));
                var message = systems.Length > 0 && systems != desyncPart ? SessionMessage.SyncStatus("!DESYNC DETECTED", systems) : null;
                Notice(SessionNoticeKind.DesyncSystems, report.ToString(), description.FindSlotByNetId(peer), message);
                peers.Remove(peer);
            }
        }
    }

    /// <summary>
    /// The other peers' state hashes at a tick shared with <see cref="ShareStateHashes"/>, compared with this peer's: per
    /// peer the differing systems (empty: equal). Peers that have not answered yet are missing.
    /// </summary>
    public IReadOnlyList<DesyncReport> CompareHashes(int tick)
    {
        lock (sync)
        {
            if (!localHashes.TryGetValue((StateHashKind.Checkpoint, tick), out var local) ||
                !remoteHashes.TryGetValue((StateHashKind.Checkpoint, tick), out var peers)) return Array.Empty<DesyncReport>();
            return peers.Select(p => new DesyncReport(tick, p.Key, PeerName(p.Key), "", Differences(local, p.Value, p.Key))).ToArray();
        }
    }

    string PeerName(uint netId)
    {
        int slot = description.FindSlotByNetId(netId);
        return slot >= 0 ? $"{description.Slots[slot].Name} (player {description.SlotPlayerIndex(slot)})" : $"net id {netId:x8}";
    }

    SystemDifference[] Differences(IReadOnlyList<(string Id, uint Hash)> local, IReadOnlyList<(string Id, uint Hash)> remote, uint peer)
    {
        // the systems that differed in the worlds as built: per-machine values, marked
        var built = new HashSet<string>();
        if (localHashes.TryGetValue((StateHashKind.Build, 0), out var localBuild) &&
            remoteHashes.TryGetValue((StateHashKind.Build, 0), out var builds) && builds.TryGetValue(peer, out var remoteBuild))
            built.UnionWith(Compare(localBuild, remoteBuild).Select(d => d.System));
        return Compare(local, remote).Select(d => d with { SinceBuild = built.Contains(d.System) }).ToArray();
    }

    static List<SystemDifference> Compare(IReadOnlyList<(string Id, uint Hash)> local, IReadOnlyList<(string Id, uint Hash)> remote)
    {
        var theirs = remote.ToDictionary(h => h.Id, h => h.Hash);
        var result = new List<SystemDifference>();
        foreach (var (id, hash) in local)
        {
            if (!theirs.Remove(id, out var other)) result.Add(new SystemDifference(id, hash, null));
            else if (other != hash) result.Add(new SystemDifference(id, hash, other));
        }
        foreach (var (id, hash) in theirs) result.Add(new SystemDifference(id, null, hash));
        return result;
    }
}
