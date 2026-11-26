using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Sadk.Net.TinCat;

namespace Sadk.Net.Lan;

/// <summary>
/// TinCat UDP LAN broadcast announcer (host side: <c>BC_Start</c> S 0041aa90, <c>BC_Update</c> S 0041adb0,
/// <c>TinCatBCast_ServerPoll</c> T 1000c1c0; <c>docs/sim/lan-and-transport.md</c> §3.2–§3.3) [known].
/// <para>
/// Binds UDP <c>broadcastPort + 1</c> (default 6583) with <c>SO_REUSEADDR</c> and <c>SO_BROADCAST</c>. Answers
/// valid 32-byte <c>"S2TNG-BC"</c> queries unicast to the query's source address and source port; never sends unasked.
/// </para>
/// </summary>
public sealed class TinCatLanAnnouncer : IDisposable
{
    readonly Socket socket;
    readonly ushort channel;
    readonly string key;
    readonly byte[] recvBuffer = new byte[TinCatConstants.LanHeaderSize + TinCatConstants.LanReplyPayloadSize + 64];
    byte[] replyDatagram = Array.Empty<byte>();
    bool disposed;

    /// <summary>
    /// Opens a LAN announcer bound to <paramref name="bindAddress"/>:<paramref name="listenPort"/>
    /// (pass <see cref="TinCatConstants.DefaultBroadcastPort"/> + 1 = 6583 for the original's port, or 0 for an ephemeral test port).
    /// </summary>
    public TinCatLanAnnouncer(
        LanGameInfo initialInfo,
        IPAddress? bindAddress = null,
        int listenPort = TinCatConstants.DefaultBroadcastPort + 1,
        ushort channel = TinCatConstants.ModuleMatch,
        string key = TinCatConstants.LanQueryKey)
    {
        this.channel = channel;
        this.key = key;

        socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.EnableBroadcast = true;
        socket.Blocking = false;
        socket.Bind(new IPEndPoint(bindAddress ?? IPAddress.Any, listenPort));
        ListenPort = ((IPEndPoint)socket.LocalEndPoint!).Port;

        Update(initialInfo);
    }

    /// <summary>UDP port this announcer is bound to.</summary>
    public int ListenPort { get; }

    /// <summary>
    /// Rebuilds the cached reply datagram from updated session info (<c>BC_Update</c> S 0041adb0).
    /// </summary>
    public void Update(LanGameInfo info)
    {
        var serialised = info.Serialize();
        var replyPayload = TinCatBroadcastWire.BuildReplyPayload(key, info.GameName, info.GamePort, serialised);
        replyDatagram = TinCatBroadcastWire.BuildDatagram(channel, replyPayload);
    }

    /// <summary>
    /// Polls for incoming queries and replies unicast to each matching sender (<c>TinCatBCast_ServerPoll</c> T 1000c1c0).
    /// Returns the number of queries answered in this call.
    /// </summary>
    public int Poll(int maxDatagrams = 16)
    {
        if (disposed) return 0;
        int answered = 0;
        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);

        for (int i = 0; i < maxDatagrams; i++)
        {
            if (socket.Available <= 0) break;
            int received;
            try { received = socket.ReceiveFrom(recvBuffer, ref remote); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock) { break; }
            // Windows: an ICMP port-unreachable for an earlier send surfaces on the next receive; the socket goes on
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
            catch (ObjectDisposedException) { break; }

            if (!TinCatBroadcastWire.TryParseDatagram(recvBuffer.AsSpan(0, received), channel, out var payload))
                continue;
            if (!TinCatBroadcastWire.IsMatchingQuery(payload, key))
                continue;

            try
            {
                socket.SendTo(replyDatagram, remote);
                answered++;
            }
            catch (SocketException) { }
        }
        return answered;
    }

    /// <summary>Closes the UDP socket (<c>BC_Stop</c> S 0041b580).</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { socket.Close(); } catch { }
        socket.Dispose();
    }
}

/// <summary>
/// TinCat UDP LAN broadcast browser (client side: <c>BC_Start</c> S 0041aa90, <c>BCast_Client_UpdateList</c>
/// T 10008720, <c>TinCatBCast::ClientPoll</c> T 1000c250; <c>docs/sim/lan-and-transport.md</c> §3.2–§3.3) [known].
/// <para>
/// Binds UDP <c>broadcastPort</c> (default 6582), broadcasts a 32-byte <c>"S2TNG-BC"</c> query to
/// <c>targetAddress:(broadcastPort + 1)</c>, collects unicast replies identified by <c>(hostIp, gamePort)</c>,
/// and drops hosts that did not answer once <c>listTimeoutMs</c> elapses.
/// </para>
/// </summary>
public sealed class TinCatLanBrowser : IDisposable
{
    sealed class Entry(int serverId, LanGameInfo info, long lastSeenMs)
    {
        public readonly int ServerId = serverId;
        public LanGameInfo Info = info;
        public long LastSeenMs = lastSeenMs;
    }

    readonly Socket socket;
    readonly IPEndPoint[] queryDestinations;
    readonly ushort channel;
    readonly string key;
    readonly int timeoutMs;
    readonly byte[] queryDatagram;
    readonly byte[] recvBuffer = new byte[TinCatConstants.LanHeaderSize + TinCatConstants.LanReplyPayloadSize + 64];
    readonly List<Entry> entries = new();
    readonly Stopwatch watch = Stopwatch.StartNew();

    int nextServerId;
    long? requestStartMs;
    bool disposed;

    /// <summary>
    /// Opens a LAN browser bound to <paramref name="bindAddress"/>:<paramref name="listenPort"/> (default 6582; pass 0 for ephemeral),
    /// querying <paramref name="queryAddress"/>:<paramref name="queryPort"/> (default <c>255.255.255.255:6583</c>), and
    /// <paramref name="extraQueryAddresses"/> on the same port as well (the remake's: the directed broadcasts of the machine's
    /// other networks, which the limited broadcast of the original does not reach; replies are told apart by host and port as
    /// ever, so a host that answers twice is one entry).
    /// </summary>
    public TinCatLanBrowser(
        IPAddress? bindAddress = null,
        int listenPort = TinCatConstants.DefaultBroadcastPort,
        IPAddress? queryAddress = null,
        int queryPort = TinCatConstants.DefaultBroadcastPort + 1,
        int listTimeoutMs = TinCatConstants.DefaultBroadcastTimeoutMs,
        ushort channel = TinCatConstants.ModuleMatch,
        string key = TinCatConstants.LanQueryKey,
        IEnumerable<IPAddress>? extraQueryAddresses = null)
    {
        this.channel = channel;
        this.key = key;
        timeoutMs = listTimeoutMs;
        var first = queryAddress ?? IPAddress.Broadcast;
        queryDestinations = (extraQueryAddresses ?? Array.Empty<IPAddress>()).Where(a => !a.Equals(first)).Distinct()
            .Prepend(first).Select(a => new IPEndPoint(a, queryPort)).ToArray();
        queryDatagram = TinCatBroadcastWire.BuildDatagram(channel, TinCatBroadcastWire.BuildQueryPayload(key));

        socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.EnableBroadcast = true;
        socket.Blocking = false;
        socket.Bind(new IPEndPoint(bindAddress ?? IPAddress.Any, listenPort));
        ListenPort = ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    /// <summary>UDP port this browser is bound to.</summary>
    public int ListenPort { get; }

    /// <summary>True while a refresh cycle is active.</summary>
    public bool RequestInProgress => requestStartMs.HasValue;

    /// <summary>Currently known LAN games.</summary>
    public IReadOnlyList<LanGameInfo> Games => entries.Select(e => e.Info).ToArray();

    /// <summary>Raised when a new LAN host appears (<c>cb_BCast_ServerAdded</c> S 0041dd70).</summary>
    public event Action<LanGameInfo>? ServerAdded;

    /// <summary>Raised when an existing LAN host's info updates (<c>cb_BCast_ServerUpdated</c> S 0041c070).</summary>
    public event Action<LanGameInfo>? ServerUpdated;

    /// <summary>Raised with the local server id when a host stops answering (<c>cb_BCast_ServerRemoved</c> S 0041ce80).</summary>
    public event Action<int>? ServerRemoved;

    /// <summary>Raised when a refresh cycle finishes (<c>cb_BCast_ListUpdated</c> S 0041c340).</summary>
    public event Action? ListUpdated;

    /// <summary>Looks up a discovered game by its local server id (<c>BC_GetGameInfo</c> S 0041b680).</summary>
    public bool TryGetGame(int serverId, out LanGameInfo info)
    {
        foreach (var e in entries)
        {
            if (e.ServerId == serverId)
            {
                info = e.Info;
                return true;
            }
        }
        info = null!;
        return false;
    }

    /// <summary>
    /// Broadcasts a query and starts a refresh cycle (<c>BCast_Client_UpdateList</c> T 10008720).
    /// Does nothing and returns true if a cycle is already running.
    /// </summary>
    public bool RequestList()
    {
        if (disposed) return false;
        if (requestStartMs.HasValue) return true;
        if (!SendQuery()) return false;
        // the start as it is (TinCat's GetTickCount() of exactly 0 would leave the request "not running", §3.3; here the null
        // says that): a reply in the same millisecond is of this cycle and stays at its end
        requestStartMs = watch.ElapsedMilliseconds;
        return true;
    }

    /// <summary>
    /// Broadcasts the query again within the running refresh cycle, or starts one (<see cref="RequestList"/>) when none runs
    /// [the remake's own: TinCat's <c>BCast_Client_UpdateList</c> does nothing while a cycle runs; a host that opened during it
    /// then shows at once instead of with the next cycle].
    /// </summary>
    public bool Requery() => disposed ? false : requestStartMs.HasValue ? SendQuery() : RequestList();

    // the query to every destination; true when one send went out
    bool SendQuery()
    {
        bool sent = false;
        foreach (var to in queryDestinations)
        {
            try
            {
                socket.SendTo(queryDatagram, to);
                sent = true;
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { return false; }
        }
        return sent;
    }

    /// <summary>
    /// Polls replies and checks the refresh cycle timeout (<c>TinCatBCast::ClientPoll</c> T 1000c250).
    /// </summary>
    public void Poll(int maxDatagrams = 16)
    {
        if (disposed || requestStartMs is not { } startedAt) return;
        long nowMs = watch.ElapsedMilliseconds;

        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
        for (int i = 0; i < maxDatagrams; i++)
        {
            if (socket.Available <= 0) break;
            int received;
            try { received = socket.ReceiveFrom(recvBuffer, ref remote); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock) { break; }
            // Windows: an ICMP port-unreachable for an earlier send surfaces on the next receive; the socket goes on
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
            catch (ObjectDisposedException) { break; }

            if (remote is not IPEndPoint ipEp) continue;
            if (!TinCatBroadcastWire.TryParseDatagram(recvBuffer.AsSpan(0, received), channel, out var payload))
                continue;
            if (!TinCatBroadcastWire.TryParseReplyPayload(payload, key, ipEp.Address, out var parsed))
                continue;

            UpsertEntry(parsed, watch.ElapsedMilliseconds);
        }

        if (nowMs - startedAt >= timeoutMs)
        {
            // Sweep entries not seen during this cycle
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].LastSeenMs < startedAt)
                {
                    int removedId = entries[i].ServerId;
                    entries.RemoveAt(i);
                    ServerRemoved?.Invoke(removedId);
                }
            }
            requestStartMs = null;
            ListUpdated?.Invoke();
        }
    }

    void UpsertEntry(LanGameInfo parsed, long nowMs)
    {
        // Identity is (HostAddress, GamePort) (S 0041c070)
        for (int i = 0; i < entries.Count; i++)
        {
            var existing = entries[i];
            if (Equals(existing.Info.HostAddress, parsed.HostAddress) && existing.Info.GamePort == parsed.GamePort)
            {
                existing.Info = parsed with { ServerId = existing.ServerId };
                existing.LastSeenMs = nowMs;
                ServerUpdated?.Invoke(existing.Info);
                return;
            }
        }

        int id = nextServerId++;
        var added = parsed with { ServerId = id };
        entries.Add(new Entry(id, added, nowMs));
        ServerAdded?.Invoke(added);
    }

    /// <summary>Closes the UDP socket.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { socket.Close(); } catch { }
        socket.Dispose();
    }
}
