using System.IO.Compression;
using System.Net;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A world a resync brings (docs/remake/multiplayer.md §5): the host's save and where the host's driver stood when it saved; the
/// player's driver loads it (<see cref="SimHost.Resume"/>) and says so with <see cref="NetSession.ResyncDone"/>.
/// </summary>
public sealed record ResyncLoad(int Round, byte[] Save, NetTickState At);

/// <summary>
/// The manager's reconnect state (+0x00, network-session.md §3.9; the names are the binary's log texts).
/// </summary>
public enum ReconnectState : byte
{
    None = 0,
    /// <summary><c>eReconnectStateInitialisedAndWaitingOnExecutingOldPackages</c>: the host is gone; the packages that came run out.</summary>
    ExecutingOldPackages = 1,
    /// <summary><c>eReconnectStateHostWaitingOnClientsToJoin</c>: this player hosts now and waits for the others.</summary>
    HostWaitingOnClients = 2,
    /// <summary><c>eReconnectStateClientWaiting</c>: this player is back with a host and waits for it to go on.</summary>
    ClientWaiting = 3,
    /// <summary><c>eReconnectStateStartLocalServer</c>: the packages ran out; back to a host, or this player becomes it.</summary>
    StartLocalServer = 4,
}

/// <remarks>
/// Keeping a match alive (docs/remake/multiplayer.md §5): the resync of a player whose world differs from the host's, a player who
/// comes back after its connection ended, and the original's host change (network-session.md §3.9: a new host by the players'
/// order, the others rejoin it, it waits <c>timeHostWaitForClients</c>, then removes the missing with 0x2002B and sends 0x3000f).
/// <para>
/// One move carries the remake's additions: the host sends its world as a save at a tick where it holds (<see cref="ResyncSaveWanted"/>),
/// with its tick counters, its checksum and the merged packages still to run; the player loads it and goes on from the host's
/// tick, sending its packages from the first one the host lacks, so no package of a player arrives twice. A resync of a player
/// that came back is the same move.
/// </para>
/// </remarks>
public sealed partial class NetSession
{
    /// <summary>
    /// Resyncs after a desync in one match by default (decision 4 of docs/remake/multiplayer.md §8,
    /// <see cref="NetSessionOptions.Resyncs"/>): after the last the match goes on as the original's does, with the letter and without
    /// one.
    /// </summary>
    public const int MaxResyncs = 3;

    /// <summary>
    /// The hang reason while the match waits for a resync.
    /// </summary>
    public const string ResyncHangKey = "!core.game.net.resync";

    /// <summary>
    /// The hang reason while the match waits for a player to come back, or for a new host.
    /// </summary>
    public const string ReconnectHangKey = "!core.game.net.reconnect";

    /// <summary>
    /// The reason a host turns a returning player away with (S 0040e560, case 0x3000e).
    /// </summary>
    public const string CouldNotReconnect = "!COULD NOT RECONNECT";

    // the first byte of a resync on the file channel (assetshare's messages begin with 0x41..0x45)
    const byte ResyncFrame = 0x52;

    sealed class ResyncPeer(int round, uint id, int slot)
    {
        public readonly int Round = round;
        public readonly uint Id = id;
        public readonly int Slot = slot;
        public bool Ready, Sent;
    }

    // host: the players being resynced, by net id; this peer's checksums; the slots whose
    // connection ended and since when; the players who said they leave
    readonly Dictionary<uint, ResyncPeer> resyncing = new();
    // host: the slot of each net id a block in the collected packages came under (a player who comes back has a new one)
    readonly Dictionary<uint, int> blockSlots = new();
    readonly Dictionary<int, NetTickCheck> ownChecksums = new();
    readonly SortedDictionary<int, double> droppedSince = new();
    readonly HashSet<NetGuid> leaving = new();
    int resyncRounds, resyncCleanFrom = int.MinValue, resyncsLoaded;
    bool resyncHold, resyncsSpent;
    NetTickState? resyncHeldAt;

    // a player: the round the host holds it for, the resync that came, the first package it sends after one
    int resyncWait = -1;
    ResyncLoad? pendingLoad;
    ResyncState? pendingState;
    int sendFrom = int.MinValue;

    // the reconnect (§3.9)
    ReconnectState reconnectState;
    NetTickState? frozenAt;
    double reconnectTimer, nextTry, tryEnds;
    int triesLeft;
    bool toOldHost, connecting;
    IPEndPoint? oldHost;
    LinkPath oldHostPath;
    readonly List<(IPEndPoint To, LinkPath Path)> targets = new();
    int targetIndex;
    readonly Dictionary<NetGuid, PeerAddress> peerAddresses = new();

    // the host change's order (Succession), taken when the match starts; the walk's players and where it stands; the old host's
    // slot; the slot of the host this player follows (HostMoves); a host by the walk: the slots it tries and until when; where this
    // player reached each host it had
    List<int>? succession;
    readonly List<int> walk = new();
    int walkAt, oldHostSlot = -1, follow = -1;
    readonly List<int> probeSlots = new();
    double probeUntil, nextProbe;
    readonly Dictionary<NetGuid, (IPEndPoint To, LinkPath Path)> hostEndPoints = new();

    // Expected, Left: the host's view of the lockstep at its world, the checks it expects and the players gone for good
    sealed record ResyncState(int Round, NetTickState At, int BaseTick, int NetTickLength, int SendFrom, NetTickCheck Checksum, IReadOnlyList<byte[]> Packages,
        int Expected, IReadOnlyList<NetGuid> Left);

    /// <summary>
    /// Resyncs in this match: those this peer started as the host and those it loaded as a player (a player that became the host
    /// after the host was gone may have both).
    /// </summary>
    public int Resyncs { get { lock (sync) return resyncRounds + resyncsLoaded; } }

    /// <summary>
    /// The reconnect state (network-session.md §3.9).
    /// </summary>
    public ReconnectState Reconnecting { get { lock (sync) return reconnectState; } }

    /// <summary>
    /// Where the players can be reached, as the host last said it (<see cref="PeerAddressesEvent"/>).
    /// </summary>
    public IReadOnlyCollection<PeerAddress> PeerAddresses { get { lock (sync) return peerAddresses.Values.ToArray(); } }

    /// <summary>
    /// How the player of <paramref name="owner"/> came in to the host (docs/remake/multiplayer.md §3: the rung of the connection
    /// ladder): the host knows it of every player from its link, a player from the host's peer list (<see cref="PeerAddressesEvent"/>,
    /// sent in the room when a player joins and at the match's start). <see cref="LinkPath.Unknown"/> for the host itself, for a
    /// slot without a player, before the peer list came and on a link without rungs (the in-process loopback). The room's rows and
    /// the match's network info show it.
    /// </summary>
    public LinkPath WayInOf(NetGuid owner)
    {
        lock (sync)
        {
            if (!owner.IsValid) return LinkPath.Unknown;
            if (IsHost)
            {
                if (link is not UdpLink udp) return LinkPath.Unknown;
                foreach (var s in description.Slots)
                    if (s.Owner == owner && s.Kind == SlotKindNet.Human && s.PlayerId != NetIds.Host && s.PlayerId != NetIds.None)
                        return udp.PeerOf(s.PlayerId)?.Path ?? LinkPath.Unknown;
                return LinkPath.Unknown;
            }
            return peerAddresses.TryGetValue(owner, out var a) ? a.Path : LinkPath.Unknown;
        }
    }

    // ---- the host's resync ----

    /// <summary>
    /// The host's world is wanted as a save, at this tick (where the host holds): the driver saves its world between two ticks
    /// (<see cref="SimHost.Save"/>) and hands it to <see cref="ProvideResyncSave"/>. Null while nobody waits for one.
    /// </summary>
    public NetTickState? ResyncSaveWanted
    {
        get
        {
            lock (sync)
                // a host whose own world is about to change (a world it took as a player, not loaded yet) is not captured
                return resyncHold && matchLoad is null && pendingLoad is null && resyncHeldAt is { } at && resyncing.Values.Any(p => p.Ready && !p.Sent) ? at : null;
        }
    }

    /// <summary>
    /// The host's world as a save at <paramref name="at"/> (<see cref="ResyncSaveWanted"/>): it goes to every player that waits for
    /// it, with the host's tick counters, its checksum of the net tick, the merged packages still to run there and its view of the
    /// lockstep (the checks it expects, the players gone for good), which the player takes with the world. For a package the
    /// host lacks of such a player below the host's net tick, the host puts in one with its own checksum, and the player sends from
    /// the first one at or after the host's net tick that the host lacks. The host goes on once every player of the resync has its
    /// save.
    /// </summary>
    public void ProvideResyncSave(NetTickState at, byte[] save)
    {
        lock (sync)
        {
            if (!resyncHold || matchLoad is not null || resyncHeldAt != at) return;
            SendResync(at, at.Tick, save);
        }
    }

    // the host's world (standing at tick worldTick) to every player of the resync that waits for it, the match held at net tick at
    void SendResync(NetTickState at, int worldTick, byte[] save)
    {
        byte[] packed = Pack(save);
        int h = at.NetTick;
        var packages = new List<byte[]>();
        for (int t = h - 2; t <= h + 1; t++)
            if (toExecute.Find(t) is { BlockCount: >= 1 } p) packages.Add(p.ToBytes());
        foreach (var peer in resyncing.Values.Where(p => p.Ready && !p.Sent).ToList())
        {
            var slot = description.Slots[peer.Slot];
            // the gate still asks for the player's package of each net tick from the one before the host's (from the base tick after a
            // reset): one the host lacks below its net tick it puts in with its own checksum, and the player sends from the first one at
            // or after it that the host lacks. What the host holds is read from its packages, not from the player's newest one, so a
            // gap (a player that ran on from a world of its own before this one came) is filled and never waited for. At the match's
            // first net tick the host has no checksum of its own (it keeps a net tick's from that net tick's close on): the block goes
            // in empty, as the player would never send it.
            for (int t = Math.Max(h - 1, baseTick); t < h; t++)
            {
                if (collected.Find(t)?.HasPlayer(peer.Id) == true) continue;
                var block = new TickPackage(t);
                if (ownChecksums.TryGetValue(t, out var sum))
                    block.AddEvent(codec.Encode(new UserChecksumEvent(t, sum, slot.Owner) { SenderId = peer.Id, SenderSlot = peer.Slot }));
                collected.FindOrCreate(t).AppendBlock(block.ToBytes(), peer.Id);
                blockSlots[peer.Id] = peer.Slot;
            }
            int from = h;
            while (collected.Find(from)?.HasPlayer(peer.Id) == true) from++;
            // the player's packages the host holds from its net tick on came from the player's world before this one: their checksums
            // say nothing
            resyncCleanFrom = Math.Max(resyncCleanFrom, from);
            var w = new SimBinaryWriter();
            w.Byte(ResyncFrame);
            w.Int32(peer.Round);
            w.Int32(worldTick);
            w.Int32(at.NetTick);
            w.Int32(at.SubTick);
            w.Int32(at.TicksPerNetTick);
            w.Int32(baseTick);
            w.Int32(netTickLength);
            w.Int32(from);
            ownChecksums.GetValueOrDefault(h).Write(w);
            w.VarUInt((ulong)packages.Count);
            foreach (var p in packages) w.Block(p);
            w.Int32(save.Length);
            w.Block(packed);
            w.Int32(connectedHumans);
            w.VarUInt((ulong)leftPlayers.Count);
            foreach (var g in leftPlayers) NetWire.Guid(w, g);
            link.Send(peer.Id, NetChannel.File, w.ToArray());
            peer.Sent = true;
            Notice(SessionNoticeKind.ResyncStarted, $"{slot.Name}: the host's world at tick {worldTick} sent ({packed.Length} bytes packed of {save.Length}), its packages from net tick {from} on", peer.Slot);
        }
        if (resyncing.Values.All(p => p.Sent))
        {
            resyncHold = false;
            resyncHeldAt = null;
        }
    }

    /// <summary>
    /// After a boundary on the host: the checksums differ at a net tick after the last resync's leftovers, so the players whose
    /// checksum differs from the host's are held and resynced (the host's world wins), up to <see cref="MaxResyncs"/> times.
    /// </summary>
    void StartDesyncResync()
    {
        if (resyncHold || resyncing.Count > 0 || reconnectState != ReconnectState.None) return;
        var latest = checksums.Latest;
        int own = -1;
        for (int i = 0; i < latest.Count; i++)
            if (latest[i].Guid == options.Guid) own = i;
        if (own < 0 || latest[own].Tick < resyncCleanFrom) return;
        var mine = latest[own];
        var differ = latest.Where(e => e.Guid != options.Guid && e.Tick == mine.Tick && e.Checksum != mine.Checksum).ToList();
        if (differ.Count == 0) return;
        if (resyncRounds - matchLoads >= options.Resyncs)
        {
            if (!resyncsSpent && options.Resyncs > 0) Notice(SessionNoticeKind.Error, $"the match keeps diverging after {options.Resyncs} resyncs: it goes on without one, as the original's does");
            resyncsSpent = true;
            return;
        }
        int round = resyncRounds + 1;
        var names = new List<string>();
        foreach (var e in differ)
        {
            int slot = description.FindSlotByGuid(e.Guid);
            if (slot < 0) continue;
            uint id = description.Slots[slot].PlayerId;
            if (id == NetIds.None || id == NetIds.Host) continue;
            resyncing[id] = new ResyncPeer(round, id, slot);
            SendEvent(new IntEvent(NetEventIds.ResyncHold, round), id);
            names.Add(description.Slots[slot].Name);
        }
        if (names.Count == 0) return;
        resyncRounds = round;
        // the players that parted get the host's world: what parted is the host's again
        parted.Clear();
        resyncHold = true;
        resyncHeldAt = null;
        Notice(SessionNoticeKind.ResyncStarted, $"resync {round} of {options.Resyncs}: {string.Join(", ", names)} differ from the host at net tick {mine.Tick}; the match waits while they load the host's world",
            message: SessionMessage.SyncStatus(ResyncHangKey));
    }

    static byte[] Pack(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(raw);
        return output.ToArray();
    }

    // a length the host writes is capped before it is allocated (AssetWire.Unpack)
    static byte[] Unpack(byte[] packed, int length) => AssetWire.Unpack(packed, length);

    // ---- the player's side of a resync ----

    /// <summary>
    /// The host's world to load (a resync), null while none waits: the driver builds the world from <see cref="ResyncLoad.Save"/>,
    /// drives it with <see cref="SimHost.Resume"/> from <see cref="ResyncLoad.At"/>, then calls <see cref="ResyncDone"/>.
    /// </summary>
    public ResyncLoad? ResyncWanted { get { lock (sync) return pendingLoad; } }

    /// <summary>
    /// The player's driver loaded the host's world of the round: the session goes on from the host's net tick with the host's
    /// packages, the host's checksum of that net tick opens its outgoing package, the checksum log starts again, and the host is
    /// told.
    /// </summary>
    public void ResyncDone(int round)
    {
        lock (sync)
        {
            if (pendingState is not { } s || s.Round != round) return;
            int h = s.At.NetTick;
            netTick = h;
            baseTick = s.BaseTick;
            netTickLength = s.NetTickLength;
            toExecute.EraseOlderThan(h - 2);
            foreach (var p in s.Packages) toExecute.AddReceived(p, NetIds.Host);
            sendFrom = s.SendFrom;
            StartOutgoing(h, s.Checksum);
            checksums.Clear();
            parted.Clear();
            inSync = false;
            resyncWait = -1;
            pendingLoad = null;
            pendingState = null;
            resyncsLoaded++;
            if (IsHost)
            {
                // a player that became the next host before the old host's world loaded (its driver stood still through its tries):
                // the world is the match's now, and the lockstep starts again from its net tick as at the host change, the old host's
                // packages and the first package it wanted of this player gone with it; a player that comes back is compared with the
                // world's point, and the hold for a returning player is taken again at the world's boundary
                ownChecksums[h] = s.Checksum;
                frozenAt = s.At;
                resyncHeldAt = null;
                CommonReset();
                Notice(SessionNoticeKind.ResyncDone, $"the old host's world loaded on the new host: tick {s.At.Tick}, net tick {h}");
                return;
            }
            // the host's view of the lockstep comes with its world: what this player held of its own (a host that gave way, a player
            // that followed it, its count of checks expected and the players it removed) is the host's again
            connectedHumans = s.Expected;
            leftPlayers.Clear();
            leftPlayers.UnionWith(s.Left);
            // a player back with a host goes on from the host's world (a new host that still waits for the others sends no package
            // before its 0x3000f, so the player waits at its gate); one that lost the host before the world loaded stands at the
            // world's tick while it comes back again
            if (reconnectState == ReconnectState.ClientWaiting) reconnectState = ReconnectState.None;
            else if (reconnectState == ReconnectState.StartLocalServer) frozenAt = s.At;
            SendEvent(new IntEvent(NetEventIds.ResyncLoaded, round), NetIds.Host);
            Notice(SessionNoticeKind.ResyncDone, $"the host's world loaded: tick {s.At.Tick}, net tick {h}; packages from net tick {s.SendFrom} on");
        }
    }

    void ReceiveResync(byte[] data)
    {
        try
        {
            var r = new SimBinaryReader(data);
            r.Byte();
            int round = r.Int32();
            var at = new NetTickState(r.Int32(), r.Int32(), r.Int32(), r.Int32());
            int baseAt = r.Int32(), length = r.Int32(), from = r.Int32();
            var checksum = NetTickCheck.Read(r);
            int count = r.Count(8);
            var packages = new List<byte[]>(count);
            for (int i = 0; i < count; i++)
            {
                var block = r.Block();
                packages.Add(block.Bytes(block.Remaining));
            }
            int raw = r.Int32();
            var packed = r.Block();
            byte[] save = Unpack(packed.Bytes(packed.Remaining), raw);
            int expected = r.Int32();
            int lefts = r.Count(16);
            var left = new List<NetGuid>(lefts);
            for (int i = 0; i < lefts; i++) left.Add(NetWire.Guid(r));
            pendingState = new ResyncState(round, at, baseAt, length, from, checksum, packages, expected, left);
            pendingLoad = new ResyncLoad(round, save, at);
            resyncWait = round;
            Notice(SessionNoticeKind.ResyncStarted, $"the host's world arrived: tick {at.Tick}, net tick {at.NetTick} ({data.Length} bytes)");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException)
        {
            Notice(SessionNoticeKind.Error, $"a resync from the host does not read: {e.Message}");
        }
    }

    // ---- what arrives ----

    void HandleResyncEvent(IntEvent e)
    {
        switch (e.Type)
        {
            case NetEventIds.ResyncHold when !IsHost && e.SenderId == NetIds.Host:
                // stop: the packages sent so far are with the host before this answer
                resyncWait = e.Value;
                SendEvent(new IntEvent(NetEventIds.ResyncReady, e.Value), NetIds.Host);
                if (reconnectState != ReconnectState.None)
                    Notice(SessionNoticeKind.ResyncStarted, "this player came back: it waits for the host's world");
                else
                    Notice(SessionNoticeKind.ResyncStarted, $"the host resyncs this player (round {e.Value}): its world differs from the host's",
                        message: SessionMessage.SyncStatus(ResyncHangKey));
                break;
            case NetEventIds.ResyncReady when IsHost:
                if (resyncing.TryGetValue(e.SenderId, out var ready) && ready.Round == e.Value) ready.Ready = true;
                break;
            case NetEventIds.ResyncLoaded when IsHost:
                if (resyncing.Remove(e.SenderId, out var done))
                {
                    var name = description.Slots[done.Slot].Name;
                    Notice(SessionNoticeKind.ResyncDone, $"{name} loaded the host's world", done.Slot);
                }
                break;
        }
    }

    // ---- a player's connection ends on the host: the slot waits (decision 3) ----

    /// <summary>
    /// A connection of a player in a running match ended without its leave: the slot keeps the player for
    /// <see cref="NetSessionOptions.ReconnectSeconds"/> while the match waits (the remake's; the original's player leaves at once).
    /// </summary>
    bool DropForNow(int slot)
    {
        if (state != NetSessionState.GameRunning || options.ReconnectSeconds <= 0) return false;
        var s = description.Slots[slot];
        if (s.Kind != SlotKindNet.Human || leaving.Contains(s.Owner) || leftPlayers.Contains(s.Owner)) return false;
        s.State = SlotState.Dropped;
        s.PlayerId = NetIds.None;
        droppedSince[slot] = clock();
        foreach (var r in resyncing.Values.Where(r => r.Slot == slot).ToList()) resyncing.Remove(r.Id);
        // a resync with nobody left ends; a load goes on for the host alone, and a player who comes back gets the loaded world
        if (resyncHold && resyncing.Count == 0 && matchLoad is null) resyncHold = false;
        BroadcastGameInfo();
        Notice(SessionNoticeKind.PlayerDropped, $"{s.Name}: the connection ended; the match waits up to {options.ReconnectSeconds:0} s for the player", slot,
            SessionMessage.PlayerNotice(s.Name, "!core.game.net.dropped"));
        return true;
    }

    /// <summary>
    /// A dropped player who did not come back in time leaves as by 0x3000b (<see cref="HandlePlayerLeft"/>'s rule).
    /// </summary>
    void PumpDropped(double now)
    {
        foreach (var (slot, since) in droppedSince.ToList())
        {
            if (now - since < options.ReconnectSeconds) continue;
            droppedSince.Remove(slot);
            var s = description.Slots[slot];
            Notice(SessionNoticeKind.Left, $"{s.Name} did not come back within {options.ReconnectSeconds:0} s", slot);
            RemoveForGood(slot);
            BroadcastGameInfo();
        }
    }

    // a human slot's player leaves the running match for good: the left list, the checksums, the notice, 0x3000b to everyone (which
    // queues 0x2002B on the host), the slot left
    void RemoveForGood(int slot)
    {
        var s = description.Slots[slot];
        int index = description.SlotPlayerIndex(slot);
        if (s.Owner.IsValid)
        {
            if (leftPlayers.Add(s.Owner)) connectedHumans = Math.Max(0, connectedHumans - 1);
            checksums.RemoveByGuid(s.Owner);
        }
        if (!s.LeftNoticeShown)
        {
            Notice(SessionNoticeKind.Left, $"{s.Name} <!Player left game>", slot, SessionMessage.PlayerNotice(s.Name, SessionMessage.PlayerLeftKey));
            s.LeftNoticeShown = true;
        }
        if (IsHost && s.Owner.IsValid) BroadcastEvent(new UserLeftEvent(index, s.PlayerId, s.Owner) { SenderId = s.PlayerId, SenderSlot = slot });
        s.State = SlotState.Left;
        s.PlayerId = NetIds.None;
    }

    // ---- 0x3000e on a host ----

    /// <summary>
    /// 0x3000e (S 0040e560): a player comes back. No slot of the GUID, or a secret that is not the slot's
    /// (<see cref="RejoinProven"/>; [original-bug] S 0040e560: the original takes the GUID, which every game information carries,
    /// as the proof): kicked with <c>!COULD NOT RECONNECT</c>. Otherwise the slot takes the sender's net id; a new host whose own frozen point the player shares lets it go on as the original does, any other
    /// gets the host's world (the remake's; the original kicks a player of another net tick).
    /// </summary>
    void HandleRejoin(RejoinEvent rejoin)
    {
        int slot = -1;
        for (int i = 0; i < description.Slots.Length; i++)
            if (description.Slots[i].Kind == SlotKindNet.Human && description.Slots[i].Owner == rejoin.Guid && rejoin.Guid.IsValid) slot = i;
        if (slot < 0 || leftPlayers.Contains(rejoin.Guid) || state != NetSessionState.GameRunning || !RejoinProven(rejoin))
        {
            var kick = new KickUserEvent(CouldNotReconnect) { SenderSlot = 0 };
            SendEvent(kick, rejoin.SenderId);
            link.Disconnect(rejoin.SenderId);
            Notice(SessionNoticeKind.Refused, $"a player came back without a slot here: {CouldNotReconnect}");
            return;
        }
        var s = description.Slots[slot];
        // the old connection may still be open here when the player noticed its end first
        if (s.PlayerId != NetIds.None && s.PlayerId != NetIds.Host && s.PlayerId != rejoin.SenderId) link.Disconnect(s.PlayerId);
        s.PlayerId = rejoin.SenderId;
        s.State = SlotState.Occupied;
        // the host's packages still hold the player's blocks of before, and they are its blocks under its new net id (the gate asks
        // for the slot's player's block; under the old id the host would wait for blocks it holds while the player waits for the
        // host's packages)
        RebindBlocks(slot, rejoin.SenderId);
        droppedSince.Remove(slot);
        // a resync of the old connection ended with it (a link that does not report that end first would leave it waiting)
        foreach (var r in resyncing.Values.Where(r => r.Slot == slot && r.Id != rejoin.SenderId).ToList()) resyncing.Remove(r.Id);
        // a new host whose own world is about to change (it took one as a player, not loaded yet) resyncs everyone once it loaded
        bool same = reconnectState == ReconnectState.HostWaitingOnClients && pendingState is null && frozenAt is { } f && f.NetTick == rejoin.NetTick
                    && f.Tick == rejoin.Tick && ownChecksums.TryGetValue(rejoin.NetTick, out var sum) && sum == rejoin.Checksum;
        if (!same)
        {
            resyncing[rejoin.SenderId] = new ResyncPeer(0, rejoin.SenderId, slot) { Ready = true };
            resyncHold = true;
            resyncHeldAt = null;
            // the player waits for the host's world: a new host's 0x3000f (after it on the same lane) would let it run on from a world of
            // its own until the world comes
            SendEvent(new IntEvent(NetEventIds.ResyncHold, 0), rejoin.SenderId);
        }
        BroadcastGameInfo();
        SendPeerAddresses();
        Notice(SessionNoticeKind.Reconnected, $"{s.Name} is back (net tick {rejoin.NetTick}, tick {rejoin.Tick}){(same ? "" : ": it gets the host's world")}", slot,
            SessionMessage.PlayerNotice(s.Name, "!core.game.net.back"));
    }

    /// <summary>
    /// The host's packages know a block by the net id of the connection it came on, and the gate asks each slot's player for its
    /// block under the slot's net id (<c>CanAdvanceTick</c> S 004088b0, <c>TickPackage::HasPlayer</c>). A player who comes back
    /// has a new connection and a new net id; its blocks under the ids it had are bound to the new one, so the package of a net
    /// tick it sent before its connection ended counts as sent (and it sends from the first one the host lacks,
    /// <see cref="SendResync"/>). The original has no such case: its player leaves when its connection ends, and its host change
    /// starts the packages anew (<see cref="CommonReset"/>).
    /// </summary>
    void RebindBlocks(int slot, uint id)
    {
        foreach (var (old, owner) in blockSlots.ToList())
        {
            if (owner != slot || old == id) continue;
            collected.Rebind(old, id);
            blockSlots.Remove(old);
            blockSlots[id] = slot;
        }
    }

    /// <summary>
    /// State 1's gate refused (the packages that came ran out): the frozen point; state 4's action runs in the next frame.
    /// </summary>
    void Freeze(NetTickState tick)
    {
        frozenAt = tick;
        reconnectState = ReconnectState.StartLocalServer;
        Notice(SessionNoticeKind.Reconnecting, $"the packages ran out at net tick {netTick}, tick {tick.Tick}");
    }

    /// <summary>
    /// What the link reports to a player that comes back: a try reached a host, or failed; a host it was back with is gone again.
    /// </summary>
    void ReconnectLinkEvent(bool connected, string reason)
    {
        double now = clock();
        switch (reconnectState)
        {
            case ReconnectState.StartLocalServer when connecting:
                if (connected) RejoinConnected();
                else RejoinFailedTry(reason, now);
                break;
            case ReconnectState.ClientWaiting when !connected:
                // back with a host and lost it again: the same host's tries once more. Its hold for its world ends with the connection
                // (as BeginReconnect's): a world that has not come will not, and the host this player comes back to, or this player as
                // the next one, holds anew; one that came is the driver's to load (it may be loading it), and its tick is the frozen point
                if (pendingState is null) resyncWait = -1;
                oldHostSlot = DescribedHostSlot();
                NoteHostAddress();
                reconnectState = ReconnectState.StartLocalServer;
                // a host that gave way named the one to follow (HostMoves): straight there
                if (follow >= 0)
                {
                    started = false;
                    break;
                }
                RejoinFailedTry(reason, now);
                triesLeft = Math.Max(triesLeft, 1);
                break;
        }
    }

    // ---- the match's identity ----

    /// <summary>
    /// The identity of this session's match (<see cref="SessionDescription.MatchId"/>), empty before the host's description came.
    /// </summary>
    public NetGuid MatchId { get { lock (sync) return description.MatchId; } }

    /// <summary>
    /// A new match's identity: valid (each of its four words non-zero, <see cref="NetGuid.IsValid"/>), drawn from the system's
    /// generator; the session's own, never the simulation's.
    /// </summary>
    static NetGuid NewMatchId()
    {
        var id = NetGuid.New();
        while (!id.IsValid) id = NetGuid.New();
        return id;
    }

    /// <summary>
    /// The link's ways back are this match's (docs/remake/multiplayer.md §5): a player's link names the match in its returns and
    /// takes no host of another, a host's link takes back and answers only the returns and tries that name it
    /// (<see cref="IRejoinLink.Match"/>, <see cref="IHostLink.Match"/>). Set whenever the description or the link changes.
    /// </summary>
    void BindLink()
    {
        var id = description.MatchId.Value;
        if (link is IRejoinLink rejoin && rejoin.Match != id) rejoin.Match = id;
        if (link is IHostLink host && host.Match != id) host.Match = id;
    }

    // ---- the peer list ----

    /// <summary>
    /// The host tells everyone where each player can be reached (the way it came in, its address as the host sees it, its own
    /// addresses), so the players find the next host when this one is gone.
    /// </summary>
    void SendPeerAddresses()
    {
        if (!IsHost || link is not UdpLink udp) return;
        var list = new List<PeerAddress>();
        foreach (var s in description.Slots)
        {
            if (s.Kind != SlotKindNet.Human || !s.Owner.IsValid || s.PlayerId == NetIds.None || s.PlayerId == NetIds.Host) continue;
            if (udp.PeerOf(s.PlayerId) is { } info) list.Add(new PeerAddress(s.Owner, info.Path, info.Remote, info.LocalEndPoints));
        }
        if (list.Count == 0) return;
        var e = new PeerAddressesEvent(list) { SenderSlot = 0 };
        StampSender(e);
        link.Send(NetIds.All, NetChannel.Immediate, codec.Encode(e));
    }

    // ---- a player's connection to the host ends ----

    /// <summary>
    /// <c>BeginReconnect</c> S 00408f60: a player whose host connection ended in a running match keeps its match; the packages it has
    /// run out first (state 1), then it comes back (§3.9). Without a link that can (<see cref="IRejoinLink"/>), or with
    /// <see cref="NetSessionOptions.ReconnectSeconds"/> 0, the session ends as before.
    /// </summary>
    bool BeginReconnect(string reason)
    {
        if (state != NetSessionState.GameRunning || options.ReconnectSeconds <= 0 || link is not IRejoinLink rejoin || reconnectState != ReconnectState.None) return false;
        oldHost = rejoin.HostEndPoint;
        oldHostPath = rejoin.HostPath;
        reconnectState = ReconnectState.ExecutingOldPackages;
        frozenAt = null;
        started = connecting = false;
        targets.Clear();
        walk.Clear();
        walkAt = 0;
        resyncWait = -1;
        oldHostSlot = DescribedHostSlot();
        NoteHostAddress();
        Notice(SessionNoticeKind.Reconnecting, $"the connection to the host ended ({reason}): the packages that came run, then this player comes back",
            message: SessionMessage.SyncStatus("!core.game.net.reconnecting"));
        return true;
    }

    /// <summary>
    /// The reconnect's frame (<c>Process_MainLoop</c> S 00410f70): state 4 comes back to the old host first (the remake's: a host that
    /// is still there keeps the slot), then to the next host by the players' order, or becomes it; state 2 waits for the others.
    /// </summary>
    void PumpReconnect(double now)
    {
        switch (reconnectState)
        {
            case ReconnectState.StartLocalServer:
                if (!started)
                {
                    started = true;
                    if (follow >= 0) FollowHost(now);
                    else StartRejoin(now, oldHost is { } old ? new[] { (old, oldHostPath) } : Array.Empty<(IPEndPoint, LinkPath)>(), toOld: true);
                }
                else if (connecting && now >= tryEnds) RejoinFailedTry("no answer", now);
                else if (!connecting && now >= nextTry) TryNext(now);
                break;
            case ReconnectState.HostWaitingOnClients:
                reconnectTimer -= now - lastPump;
                if (AllJoined() || reconnectTimer <= 0) EndHostWait();
                break;
        }
        if (IsHost) PumpProbes(now);
        lastPump = now;
    }

    double lastPump;
    bool started;

    void StartRejoin(double now, IReadOnlyList<(IPEndPoint, LinkPath)> to, bool toOld)
    {
        targets.Clear();
        targets.AddRange(to);
        targetIndex = 0;
        toOldHost = toOld;
        // timesClientRetries tries for the next host; the remake's tries back to the old host are fewer, so a host that is gone
        // costs little before the next one is chosen
        triesLeft = Math.Max(1, toOld ? options.OldHostTries : options.Reconnector.ClientRetries) * Math.Max(1, targets.Count);
        connecting = false;
        // timeClientWaits before the first try
        nextTry = now + options.Reconnector.ClientWaits;
        if (targets.Count == 0) RejoinFailed(now);
    }

    void TryNext(double now)
    {
        if (triesLeft-- <= 0)
        {
            RejoinFailed(now);
            return;
        }
        var (to, path) = targets[targetIndex++ % targets.Count];
        connecting = true;
        // a try's answer comes within the library's connect attempts
        tryEnds = now + options.ConnectSeconds;
        ((IRejoinLink)link).Rejoin(to, path);
        Notice(SessionNoticeKind.Reconnecting, $"coming back to {(toOldHost ? "the host" : "the next host")} at {to} ({path})");
    }

    // the try's outcome, from the link
    void RejoinConnected()
    {
        connecting = false;
        int own = LocalSlotIndex;
        int tick = frozenAt?.Tick ?? -1;
        var sum = ownChecksums.GetValueOrDefault(netTick);
        SendEvent(new RejoinEvent(options.Guid, netTick, tick, sum, rejoinSecret), NetIds.Host);
        SendEvent(new IntEvent(NetEventIds.GameLoaded, 1), NetIds.Host);
        if (!toOldHost)
        {
            // ReconnectAndRejoin S 004093a0 step 4: the old host's slot left, the own slot this net id, every other dropped
            for (int i = 0; i < description.Slots.Length; i++)
            {
                var s = description.Slots[i];
                if (s.PlayerId == NetIds.Host) { s.State = SlotState.Left; s.PlayerId = NetIds.None; }
                else if (i == own) s.PlayerId = LocalId;
                else if (s.Kind == SlotKindNet.Human && s.State != SlotState.Left) { s.State = SlotState.Dropped; s.PlayerId = NetIds.None; }
            }
            CommonReset();
        }
        reconnectState = ReconnectState.ClientWaiting;
        reconnectTimer = clock();
        Notice(SessionNoticeKind.Reconnected, $"back with {(toOldHost ? "the host" : "the next host")}: net tick {netTick}, tick {tick}");
    }

    // a try failed: timeClientWaitsFailed before the next
    void RejoinFailedTry(string reason, double now)
    {
        connecting = false;
        nextTry = now + options.Reconnector.ClientWaitsFailed;
        Notice(SessionNoticeKind.Reconnecting, $"the try failed: {reason}");
    }

    /// <summary>
    /// No try reached the host: from the old host to the walk (docs/remake/multiplayer.md §5, rule 2), and in the walk past the player
    /// it tried to the next one before this player, or this player hosts. The original's next host is the one first player of the
    /// host's peer list, and when that one is not reached either its player hosts alone (<c>Reconnector_DropRemotePlayers</c>
    /// S 004109b0): every player that missed it for a moment became a host of its own. The remake's passes it over and goes on along
    /// the order, which every machine holds alike.
    /// </summary>
    void RejoinFailed(double now)
    {
        connecting = false;
        if (toOldHost)
        {
            StartWalk(now);
            return;
        }
        if (walkAt < walk.Count)
        {
            var passed = description.Slots[walk[walkAt]];
            Notice(SessionNoticeKind.Reconnecting, $"{passed.Name} was not reached: passed over", walk[walkAt]);
            walkAt++;
            WalkOn(now);
            return;
        }
        // the host this player followed or gave way to is not there: the order afresh
        StartWalk(now);
    }

    /// <summary>
    /// The order of a host change (docs/remake/multiplayer.md §5, rule 1): the human slots in slot order, the players the peer list
    /// shows as come through the relay after the others. Taken once per match, when it starts running, from what every machine holds
    /// alike (the slots, which never move, and the room's peer list); a player's own place is the one the list gives it, and no
    /// player's state at the moment (dropped, just back) moves it. The original's next host is the first of the host's peer list,
    /// the player that connected first (§3.9), on which only the players that reached the host agree.
    /// </summary>
    IReadOnlyList<int> Succession()
    {
        if (succession is not null) return succession;
        var humans = Enumerable.Range(0, description.Slots.Length)
            .Where(i => description.Slots[i] is { Kind: SlotKindNet.Human } s && s.Owner.IsValid).ToList();
        bool Relayed(int i) => WayInOf(description.Slots[i].Owner) == LinkPath.Relayed;
        return succession = humans.Where(i => !Relayed(i)).Concat(humans.Where(Relayed)).ToList();
    }

    /// <summary>
    /// Takes the order of a host change for this match (<see cref="Succession"/>), when the match starts running.
    /// </summary>
    void TakeSuccession()
    {
        succession = null;
        Succession();
    }

    // the walk (rule 2): the players before this one in the order, those gone for good and the old host (tried already) left out
    void StartWalk(double now)
    {
        walk.Clear();
        int own = LocalSlotIndex;
        foreach (int i in Succession())
        {
            if (i == own) break;
            if (i == oldHostSlot || leftPlayers.Contains(description.Slots[i].Owner)) continue;
            walk.Add(i);
        }
        walkAt = 0;
        WalkOn(now);
    }

    // the walk's next player that can be tried, or this player hosts
    void WalkOn(double now)
    {
        for (; walkAt < walk.Count; walkAt++)
        {
            var next = description.Slots[walk[walkAt]];
            var to = AddressesOf(next.Owner);
            if (to.Count == 0) continue;
            Notice(SessionNoticeKind.HostChanged, $"the host is gone: {next.Name} hosts next", walk[walkAt], SessionMessage.PlayerNotice(next.Name, "!core.game.net.newhost"));
            StartRejoin(now, to, toOld: false);
            return;
        }
        BecomeHost(now);
    }

    // HostMoves: straight to the host this player's host gave way to, without trying the one that gave way
    void FollowHost(double now)
    {
        int slot = follow;
        follow = -1;
        walk.Clear();
        walkAt = 0;
        var to = description.Slots[slot];
        Notice(SessionNoticeKind.HostChanged, $"the host gave way: this player follows {to.Name}", slot, SessionMessage.PlayerNotice(to.Name, "!core.game.net.newhost"));
        StartRejoin(now, AddressesOf(to.Owner), toOld: false);
    }

    /// <summary>
    /// <see cref="NetEventIds.HostMoves"/> from this player's host: it gave way to the host of <paramref name="slot"/>, and when its
    /// connection ends this player comes back to that one at once (rule 3).
    /// </summary>
    void HandleHostMoves(int slot)
    {
        if (slot < 0 || slot >= description.Slots.Length || slot == LocalSlotIndex || !description.Slots[slot].Owner.IsValid) return;
        follow = slot;
        started = false;
        Notice(SessionNoticeKind.HostChanged, $"the host gives way to {description.Slots[slot].Name}: this player follows", slot);
    }

    // the slot the description names as the host's
    int DescribedHostSlot()
    {
        for (int i = 0; i < description.Slots.Length; i++)
            if (description.Slots[i].PlayerId == NetIds.Host) return i;
        return -1;
    }

    // where this player reaches its host: the walk and a new host's probes try that host there too
    void NoteHostAddress()
    {
        if (link is IRejoinLink rejoin && rejoin.HostEndPoint is { } at && DescribedHostSlot() is >= 0 and var slot && description.Slots[slot].Owner.IsValid)
            hostEndPoints[description.Slots[slot].Owner] = (at, rejoin.HostPath);
    }

    /// <summary>
    /// Rule 3 (docs/remake/multiplayer.md §5): a host by the walk tries the old host and every player before it in the order from its
    /// own socket (<see cref="IHostLink.Probe"/>), every <c>timeClientWaitsFailed</c> seconds for <see cref="NetSessionOptions.ReconnectSeconds"/>
    /// after it became the host; then it goes on as the host of the players it has, and says so.
    /// </summary>
    void PumpProbes(double now)
    {
        if (probeSlots.Count == 0) return;
        if (now >= probeUntil)
        {
            probeSlots.Clear();
            Notice(SessionNoticeKind.HostChanged, "the players before this one in the order were not reached: the match goes on here without them");
            return;
        }
        if (now < nextProbe || link is not IHostLink host) return;
        nextProbe = now + Math.Max(0.1, options.Reconnector.ClientWaitsFailed);
        foreach (int slot in probeSlots)
            foreach (var (to, path) in AddressesOf(description.Slots[slot].Owner)) host.Probe(to, path);
    }

    // a probe was answered: the host of that slot is there
    void HostFound(string at)
    {
        if (!IsHost || probeSlots.Count == 0) return;
        foreach (int slot in probeSlots)
            foreach (var (to, path) in AddressesOf(description.Slots[slot].Owner))
                if (to.ToString() == at)
                {
                    GiveWay(slot, to, path);
                    return;
                }
    }

    /// <summary>
    /// Rule 3's end: an earlier host of the match answered, so this host gives way (the old host never does: it never learned of a
    /// change; of two others the later in the order does, the same test on both). Its players are told to follow
    /// (<see cref="NetEventIds.HostMoves"/>), its link becomes a player's on the same socket, and it comes back to that host as a
    /// player whose world the host's replaces; what it held as a host (a resync, a load, its dropped players) goes with it.
    /// </summary>
    void GiveWay(int slot, IPEndPoint at, LinkPath path)
    {
        var target = description.Slots[slot];
        Notice(SessionNoticeKind.HostChanged, $"{target.Name} hosts the match too and comes first: this player gives way and comes back to it", slot,
            SessionMessage.PlayerNotice(target.Name, "!core.game.net.newhost"));
        BroadcastEvent(new IntEvent(NetEventIds.HostMoves, slot));
        link = ((IHostLink)link).BecomeClient();
        BindLink();
        Role = NetRole.Client;
        int own = LocalSlotIndex;
        if (own >= 0) description.Slots[own].PlayerId = NetIds.None;
        resyncHold = false;
        resyncHeldAt = null;
        resyncing.Clear();
        matchLoad = null;
        droppedSince.Clear();
        probeSlots.Clear();
        resyncWait = -1;
        frozenAt = null;
        oldHostSlot = -1;
        walk.Clear();
        walkAt = 0;
        follow = -1;
        reconnectState = ReconnectState.StartLocalServer;
        started = true;
        var to = new List<(IPEndPoint, LinkPath)> { (at, path) };
        foreach (var t in AddressesOf(target.Owner))
            if (!to.Contains(t)) to.Add(t);
        StartRejoin(clock(), to, toOld: false);
    }

    // a player's addresses in the order to try: where this player reached it as a host first, then the peer list's, its own ones
    // first when it sits behind this player's outside address
    IReadOnlyList<(IPEndPoint, LinkPath)> AddressesOf(NetGuid guid)
    {
        var list = new List<(IPEndPoint, LinkPath)>();
        if (hostEndPoints.TryGetValue(guid, out var hosted)) list.Add(hosted);
        if (peerAddresses.TryGetValue(guid, out var a))
        {
            var mine = (link as IRejoinLink)?.OutsideEndPoint;
            bool sameNat = mine is not null && a.Outside is not null && mine.Address.Equals(a.Outside.Address);
            if (sameNat || a.Path == LinkPath.Lan) list.AddRange(a.Locals.Select(l => (l, LinkPath.Lan)));
            if (a.Outside is { } outside && a.Path != LinkPath.Relayed) list.Add((outside, a.Path == LinkPath.Lan ? LinkPath.Lan : LinkPath.Direct));
            if (!sameNat && a.Path != LinkPath.Lan) list.AddRange(a.Locals.Select(l => (l, LinkPath.Lan)));
        }
        return list.Distinct().ToList();
    }

    /// <summary>
    /// <c>Reconnector_RestartAsServer_DoAction</c> S 0040b700: the socket becomes the host's, the old host's slot and the slots left
    /// stay left, the own slot is the host's, every other human slot is dropped until its player comes back (the remake's: with its
    /// 60 s from now, <see cref="NetSessionOptions.ReconnectSeconds"/>); the common reset; one checksum expected; the wait of
    /// <c>timeHostWaitForClients</c>; and the remake's rule 3, the old host and the players before this one in the order tried
    /// (<see cref="PumpProbes"/>).
    /// </summary>
    void BecomeHost(double now)
    {
        if (link is not IRejoinLink rejoin)
        {
            Shutdown(true, "no new host");
            return;
        }
        int own = LocalSlotIndex;
        var hostLink = rejoin.BecomeHost();
        link = hostLink;
        BindLink();
        hostLink.CloseSession();
        Role = NetRole.Host;
        hostSlot = own;
        for (int i = 0; i < description.Slots.Length; i++)
        {
            var s = description.Slots[i];
            if (s.PlayerId == NetIds.Host && i != own || s.State == SlotState.Left)
            {
                s.State = SlotState.Left;
                s.PlayerId = NetIds.None;
            }
            else if (i == own)
            {
                s.PlayerId = NetIds.Host;
                s.State = SlotState.Occupied;
            }
            else if (s.Kind == SlotKindNet.Human)
            {
                s.State = SlotState.Dropped;
                s.PlayerId = NetIds.None;
                if (s.Owner.IsValid && !leftPlayers.Contains(s.Owner)) droppedSince[i] = now;
            }
        }
        CommonReset();
        connectedHumans = 1;
        reconnectTimer = options.Reconnector.HostWaitForClients;
        reconnectState = ReconnectState.HostWaitingOnClients;
        probeSlots.Clear();
        if (oldHostSlot >= 0 && oldHostSlot != own) probeSlots.Add(oldHostSlot);
        foreach (int i in Succession())
        {
            if (i == own) break;
            if (i != oldHostSlot && !leftPlayers.Contains(description.Slots[i].Owner)) probeSlots.Add(i);
        }
        probeUntil = now + options.ReconnectSeconds;
        nextProbe = now;
        Notice(SessionNoticeKind.HostChanged, $"the host is gone: this player hosts the match now and waits up to {options.Reconnector.HostWaitForClients:0} s for the others",
            own, SessionMessage.PlayerNotice(description.Slots[own].Name, "!core.game.net.newhost"));
    }

    /// <summary>
    /// The common reset of both ways back (S 004093a0, S 0040b700): the outgoing package starts again with the checksum of the net
    /// tick (commands in it are lost), both package lists empty, an empty collected package for the net tick before, the base tick
    /// the net tick, not in sync, the checksum log empty. The remake keeps the net tick length and the driver's sub-tick: every
    /// peer froze at the same point, so they agree without the original's reset of both to 4 and 0.
    /// </summary>
    void CommonReset()
    {
        collected.Clear();
        toExecute.Clear();
        blockSlots.Clear();
        collected.FindOrCreate(netTick - 1);
        baseTick = netTick;
        sendFrom = int.MinValue;
        StartOutgoing(netTick, ownChecksums.TryGetValue(netTick, out var sum) ? sum : null);
        inSync = false;
        checksums.Clear();
        parted.Clear();
        lastPing = clock();
    }

    // state 2: every human slot filled again or left
    bool AllJoined()
    {
        foreach (var s in description.Slots)
            if (s.Kind == SlotKindNet.Human && s.State != SlotState.Left && !(s.Owner.IsValid && s.State == SlotState.Occupied && s.PlayerId != NetIds.None)) return false;
        return true;
    }

    /// <summary>
    /// The end of state 2: 0x3000f (<c>BroadcastGameInfo(true)</c> S 004090e0) to everyone, the match goes on. The old host's slot
    /// and the slots left are removed with 0x2002B; a player that is missing stays dropped, its 60 s counted from the change, and the
    /// match waits for it as for any dropped player (the remake's: the original removes every human slot not filled here, so a
    /// player that was slow in its tries, or a host that gave way, docs/remake/multiplayer.md §5 rule 3, was removed after 30 s).
    /// The checks expected are those of the humans playing and dropped.
    /// </summary>
    void EndHostWait()
    {
        for (int i = 0; i < description.Slots.Length; i++)
        {
            var s = description.Slots[i];
            if (s.Kind != SlotKindNet.Human || s.Owner.IsValid && s.State == SlotState.Occupied && s.PlayerId != NetIds.None) continue;
            if (s.State == SlotState.Dropped && s.Owner.IsValid && !leftPlayers.Contains(s.Owner)) continue;
            int index = description.SlotPlayerIndex(i);
            if (s.Owner.IsValid && leftPlayers.Add(s.Owner)) checksums.RemoveByGuid(s.Owner);
            s.State = SlotState.Left;
            s.PlayerId = NetIds.None;
            if (index >= 0) QueuePlayerLeft(index);
        }
        connectedHumans = ExpectedHumans();
        var copy = WireDescription();
        description.SettingsCrc = copy.SettingsCrc;
        descriptionDirty = true;
        BroadcastEvent(new GameInformationEvent(NetEventIds.HostReconnectRestart, copy) { SenderSlot = 0 });
        SendPeerAddresses();
    }

    /// <summary>
    /// 0x3000f on every peer (S 0040e560): the human slots of the event not filled whose player was not noticed leaving are noticed
    /// now; the session is the event's; the expected checksums the connected humans; the reconnect is over.
    /// </summary>
    void HandleHostRestart(SessionDescription d)
    {
        for (int i = 0; i < description.Slots.Length; i++)
        {
            var s = d.Slots[i];
            if (s.Kind != SlotKindNet.Human || s.Owner.IsValid && s.State == SlotState.Occupied && s.PlayerId != NetIds.None) continue;
            // a dropped player is waited for (the remake's)
            if (s.State == SlotState.Dropped) continue;
            // the host's left players are this player's (whether or not their notice was shown)
            if (s.Owner.IsValid && leftPlayers.Add(s.Owner)) checksums.RemoveByGuid(s.Owner);
            if (description.Slots[i].LeftNoticeShown || s.LeftNoticeShown) { s.LeftNoticeShown = true; continue; }
            Notice(SessionNoticeKind.Left, $"{s.Name} <!Player left game>", i, SessionMessage.PlayerNotice(s.Name, SessionMessage.PlayerLeftKey));
            s.LeftNoticeShown = true;
        }
        description = d;
        descriptionDirty = true;
        connectedHumans = ExpectedHumans();
        reconnectState = ReconnectState.None;
        frozenAt = null;
        targets.Clear();
        Notice(SessionNoticeKind.HostChanged, "the new host goes on with the match");
    }

    // the humans whose checks a net tick waits for: those playing and those dropped who may come back (a dropped player of an
    // ordinary drop stays counted as well)
    int ExpectedHumans() => description.Slots.Count(s => s.Kind == SlotKindNet.Human && s.Owner.IsValid && !leftPlayers.Contains(s.Owner)
        && (s.State == SlotState.Dropped || s.State == SlotState.Occupied && s.PlayerId != NetIds.None));
}
