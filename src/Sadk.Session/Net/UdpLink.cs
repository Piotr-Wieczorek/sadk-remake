using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Sadk.Session.Net;

/// <summary>
/// How a client reached the host (docs/remake/multiplayer.md §3): the rung of the connection ladder that connected, as
/// the client says it in its connection request and the room shows it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum LinkPath : byte
{
    Unknown = 0,
    /// <summary>The host's address as typed or found on the LAN, inside the host's own networks.</summary>
    Lan = 1,
    /// <summary>The host's outside address (a port it mapped with UPnP, or one forwarded by hand).</summary>
    Direct = 2,
    /// <summary>A path both sides opened by sending to each other at once (the hole punch through the lobby).</summary>
    Punched = 3,
    /// <summary>Through the lobby server's relay.</summary>
    Relayed = 4,
}

/// <summary>
/// What a client says of itself when it connects: the rung it came by, whether it comes back to a slot it had (a
/// reconnect, taken after the room closed), and the addresses it can be reached at in its own networks (for a host
/// migration, §5).
/// </summary>
public sealed record UdpHello(LinkPath Path = LinkPath.Unknown, bool Rejoin = false, IReadOnlyList<IPEndPoint>? LocalEndPoints = null);

/// <summary>
/// A client of a host's link as the host knows it: its net id, the address the host sees it at (outside its NAT, or the
/// relay's), how it came, and the addresses it named in its own networks.
/// </summary>
public sealed record UdpPeerInfo(uint Id, IPEndPoint Remote, LinkPath Path, IReadOnlyList<IPEndPoint> LocalEndPoints, int RoundTripMs);

/// <summary>
/// The match transport over UDP (docs/remake/multiplayer.md §2): the session's star (<see cref="INetLink"/>) on a
/// <see cref="UdpNode"/>. The host is in the middle and relays a client's message to everyone or to another client, binding
/// the sender to the connection it came on. The session's three channels share one reliable-ordered channel of the library,
/// so they keep the one order a stream gave them; <see cref="NetChannel.File"/> has a reliable-ordered channel of its own (a
/// transfer never holds the lockstep back), <see cref="NetChannel.Redundant"/> an unreliable one. A frame is a kind byte, the
/// session channel, the sender's and the receiver's net ids, then the message.
/// </summary>
public sealed class UdpLink : IRejoinLink, IHostLink, IListeningLink, INodeOwner
{
    internal const byte ChannelCount = 3;
    const byte SessionLane = 0, FileLane = 1, RedundantLane = 2;
    const byte DataFrame = 0, HelloFrame = 1;
    const int HeaderBytes = 1 + 2 + 4 + 4;

    readonly ConcurrentQueue<NetLinkEvent> inbox = new();
    readonly object sync = new();
    readonly Dictionary<uint, Client> clients = new();
    readonly UdpNode node;
    readonly bool ownsNode;
    readonly UdpHello hello;
    NetPeer? server;
    uint nextId = 1;
    volatile uint localId;
    volatile bool disposed, closed;
    IPEndPoint? outside;

    sealed class Client(NetPeer peer, uint id, UdpHello hello)
    {
        public readonly NetPeer Peer = peer;
        public readonly uint Id = id;
        public readonly UdpHello Hello = hello;
    }

    readonly Func<IPEndPoint, bool>? acceptRemote;

    UdpLink(UdpNode node, bool isHost, bool ownsNode, UdpHello? hello, Func<IPEndPoint, bool>? acceptRemote = null)
    {
        this.node = node;
        this.acceptRemote = acceptRemote;
        this.ownsNode = ownsNode;
        this.hello = hello ?? new UdpHello();
        IsHost = isHost;
        localId = isHost ? NetIds.Host : NetIds.None;
        node.Owner = this;
    }

    /// <summary>
    /// A host on a new node at <c>address:port</c> (port 0: a free one, see <see cref="Port"/>). It takes a client only when
    /// <paramref name="acceptRemote"/> says yes to its address (null: anyone; a LAN game that is not public takes only its own
    /// networks, <see cref="LanNetworks.IsLocal"/>).
    /// </summary>
    public static UdpLink Listen(IPAddress address, int port, UdpNodeOptions? options = null, Func<IPEndPoint, bool>? acceptRemote = null) =>
        new(UdpNode.Open(address, port, options), isHost: true, ownsNode: true, null, acceptRemote);

    /// <summary>
    /// A host on an open node (a client's node whose host is gone, when it becomes the successor); the link owns the node.
    /// <paramref name="hello"/>: what the node's client said of itself, said again when the host gives way (<see cref="BecomeClient"/>).
    /// </summary>
    public static UdpLink HostOn(UdpNode node, Func<IPEndPoint, bool>? acceptRemote = null, UdpHello? hello = null) =>
        new(node, isHost: true, ownsNode: true, hello, acceptRemote);

    /// <summary>
    /// A client on a new node on a free port, connecting to <paramref name="host"/> at once; <see cref="LocalId"/> is set
    /// when the host's greeting arrives (<see cref="NetLinkEventKind.Connected"/>), and a connection that does not come about
    /// is reported as <see cref="NetLinkEventKind.Disconnected"/>.
    /// </summary>
    public static UdpLink Connect(IPEndPoint host, UdpHello? hello = null, UdpNodeOptions? options = null)
    {
        var link = new UdpLink(UdpNode.Open(IPAddress.Any, 0, options), isHost: false, ownsNode: true, hello);
        link.ConnectTo(host);
        return link;
    }

    /// <summary>
    /// A client on an open node that does not connect yet (<see cref="ConnectTo(IPEndPoint, LinkPath?)"/>): the connection ladder first punches
    /// from the same socket. The link owns the node.
    /// </summary>
    public static UdpLink ClientOn(UdpNode node, UdpHello? hello = null) => new(node, isHost: false, ownsNode: true, hello);

    /// <summary>
    /// The socket under the link.
    /// </summary>
    public UdpNode Node => node;

    /// <summary>
    /// The port the link's socket is bound to.
    /// </summary>
    public int Port => node.Port;

    /// <summary>
    /// A client: its address as the host sees it (outside its NAT), from the host's greeting; null before it.
    /// </summary>
    public IPEndPoint? OutsideEndPoint { get { lock (sync) return outside; } }

    public bool IsHost { get; }

    public uint LocalId => localId;

    public IReadOnlyCollection<uint> Users
    {
        get
        {
            if (!IsHost) return localId == NetIds.None ? Array.Empty<uint>() : new[] { localId };
            lock (sync) return clients.Keys.Prepend(NetIds.Host).ToArray();
        }
    }

    /// <summary>
    /// The host's clients as it knows them, in the order of their ids.
    /// </summary>
    public IReadOnlyList<UdpPeerInfo> Peers
    {
        get
        {
            lock (sync)
                return clients.Values.OrderBy(c => c.Id)
                    .Select(c => new UdpPeerInfo(c.Id, c.Peer, c.Hello.Path, c.Hello.LocalEndPoints ?? Array.Empty<IPEndPoint>(), c.Peer.RoundTripTime))
                    .ToArray();
        }
    }

    /// <summary>
    /// One client as the host knows it, null for an id it does not have.
    /// </summary>
    public UdpPeerInfo? PeerOf(uint id) => Peers.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// A client starts its connection to <paramref name="host"/> (a rung of the ladder). A connection already standing or
    /// on its way is dropped first. <paramref name="path"/>: the way the host is told it came in, the hello's without one.
    /// </summary>
    public void ConnectTo(IPEndPoint host, LinkPath? path = null) => ConnectTo(host, path, hello.Rejoin);

    /// <summary>
    /// The host this client reached last, or tries now (<see cref="ConnectTo(IPEndPoint, LinkPath?)"/>).
    /// </summary>
    public IPEndPoint? HostEndPoint { get { lock (sync) return target; } }

    /// <summary>
    /// The way the client says it came to that host.
    /// </summary>
    public LinkPath HostPath { get { lock (sync) return targetPath; } }

    IPEndPoint? target;
    LinkPath targetPath;

    public void Rejoin(IPEndPoint host, LinkPath path) => ConnectTo(host, path, rejoin: true);

    public INetLink BecomeHost() => HostOn(Detach(), hello: hello);

    public IRejoinLink BecomeClient()
    {
        if (!IsHost) throw new InvalidOperationException("only a host gives way");
        Client[] gone;
        NetPeer[] probing;
        lock (sync)
        {
            gone = clients.Values.ToArray();
            clients.Clear();
            probing = probes.Keys.ToArray();
            probes.Clear();
        }
        // the players hear first whom to follow, then that this host is no more
        foreach (var c in gone) DisconnectWhenSent(c.Peer);
        foreach (var p in probing) node.Manager.DisconnectPeerForce(p);
        disposed = true;
        if (node.Owner == this) node.Owner = null;
        return ClientOn(node, hello);
    }

    // a host's probes by their peer: the address tried
    readonly Dictionary<NetPeer, IPEndPoint> probes = new();

    public void Probe(IPEndPoint host, LinkPath path)
    {
        if (!IsHost || disposed) return;
        lock (sync)
            if (probes.ContainsValue(host)) return;
        var peer = node.Manager.Connect(host, ConnectData(path, rejoin: true));
        if (peer is null) return;
        lock (sync) probes[peer] = host;
        node.Manager.TriggerUpdate();
    }

    // what a connection request says: the key, the way it came, whether it comes back to a slot, the addresses in its own networks
    NetDataWriter ConnectData(LinkPath path, bool rejoin)
    {
        var w = new NetDataWriter();
        w.Put(UdpNode.ConnectionKey);
        w.Put((byte)path);
        w.Put(rejoin);
        var locals = hello.LocalEndPoints ?? Array.Empty<IPEndPoint>();
        w.Put((byte)Math.Min(locals.Count, 8));
        foreach (var ep in locals.Take(8))
        {
            w.Put(ep.Address.MapToIPv4().GetAddressBytes());
            w.Put((ushort)ep.Port);
        }
        return w;
    }

    void ConnectTo(IPEndPoint host, LinkPath? path, bool rejoin)
    {
        if (IsHost) throw new InvalidOperationException("a host does not connect");
        lock (sync)
        {
            target = host;
            targetPath = path ?? hello.Path;
        }
        NetPeer? old;
        lock (sync)
        {
            old = server;
            server = null;
            outside = null;
        }
        if (old is not null) node.Manager.DisconnectPeerForce(old);
        localId = NetIds.None;
        var peer = node.Manager.Connect(host, ConnectData(path ?? hello.Path, rejoin));
        lock (sync) server = peer;
    }

    // ---- sending ----

    public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data)
    {
        if (disposed || data.IsEmpty || to == localId) return;
        if (!IsHost)
        {
            NetPeer? s;
            lock (sync) s = server;
            if (s is not null && localId != NetIds.None) Write(s, channel, localId, to, data);
            return;
        }
        Route(NetIds.Host, to, channel, data, except: null);
    }

    void Route(uint from, uint to, NetChannel channel, ReadOnlySpan<byte> data, Client? except)
    {
        Client[] targets;
        lock (sync)
        {
            if (to == NetIds.All) targets = clients.Values.Where(c => c.Id != from && c != except).ToArray();
            else if (clients.TryGetValue(to, out var c)) targets = new[] { c };
            else targets = Array.Empty<Client>();
        }
        foreach (var c in targets) Write(c.Peer, channel, from, to, data);
    }

    void Write(NetPeer peer, NetChannel channel, uint from, uint to, ReadOnlySpan<byte> data)
    {
        var frame = new byte[HeaderBytes + data.Length];
        frame[0] = DataFrame;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), (ushort)channel);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(3), from);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7), to);
        data.CopyTo(frame.AsSpan(HeaderBytes));
        var (lane, method) = LaneOf(channel);
        // a redundant copy that does not fit one datagram is left out: the reliable original covers it
        if (method == DeliveryMethod.Unreliable && frame.Length > peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable)) return;
        try
        {
            peer.Send(frame, lane, method);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ObjectDisposedException) { return; }
        node.Manager.TriggerUpdate();
    }

    static (byte Lane, DeliveryMethod Method) LaneOf(NetChannel channel) => channel switch
    {
        NetChannel.File => (FileLane, DeliveryMethod.ReliableOrdered),
        NetChannel.Redundant => (RedundantLane, DeliveryMethod.Unreliable),
        _ => (SessionLane, DeliveryMethod.ReliableOrdered),
    };

    public bool TryReceive(out NetLinkEvent report) => inbox.TryDequeue(out report);

    public void Disconnect(uint user)
    {
        if (!IsHost)
        {
            Dispose();
            return;
        }
        Client? c;
        lock (sync) clients.TryGetValue(user, out c);
        if (c is not null) DisconnectWhenSent(c.Peer);
    }

    /// <summary>
    /// Drops a connection once what was sent on it arrived (a kick's reason goes before the connection ends, as a stream
    /// delivers it), or after a second at most. The wait runs on a thread of its own, not the thread pool's: a busy pool
    /// (a match's loads, a test run) would hold the kick back for seconds, and with it the host's own report of it. Kicks
    /// are rare, so a short-lived thread each costs nothing.
    /// </summary>
    void DisconnectWhenSent(NetPeer peer)
    {
        new Thread(() =>
        {
            for (int i = 0; i < 100 && peer.ConnectionState == ConnectionState.Connected && peer.GetPacketsCountInReliableQueue(SessionLane, true) > 0; i++)
                Thread.Sleep(10);
            node.Manager.DisconnectPeer(peer);
        })
        { IsBackground = true, Name = "UdpLink kick" }.Start();
    }

    // the library pings on its own (UdpNodeOptions.PingIntervalMs)
    public void Ping() { }

    public int LatencyMs(uint user)
    {
        lock (sync)
        {
            // a round trip under a millisecond (the loopback, a fast LAN) counts as one: a sample, not none
            if (!IsHost) return server is { } s ? Math.Max(1, s.RoundTripTime) : 0;
            return clients.TryGetValue(user, out var c) ? Math.Max(1, c.Peer.RoundTripTime) : 0;
        }
    }

    /// <summary>
    /// The host takes no new players: a connection request is refused unless it comes back to a slot (<see cref="UdpHello.Rejoin"/>;
    /// the session then checks that the slot is the player's).
    /// </summary>
    public void CloseSession() => closed = true;

    // ---- the node's events (the library's thread) ----

    void INodeOwner.OnRequest(ConnectionRequest request)
    {
        if (!IsHost || disposed) { request.Reject(); return; }
        UdpHello h;
        try
        {
            var r = request.Data;
            if (r.GetString(64) != UdpNode.ConnectionKey) { request.Reject(); return; }
            var path = (LinkPath)r.GetByte();
            bool rejoin = r.GetBool();
            int count = r.GetByte();
            var locals = new List<IPEndPoint>(count);
            for (int i = 0; i < count; i++)
            {
                var ip = new byte[4];
                r.GetBytes(ip, 4);
                locals.Add(new IPEndPoint(new IPAddress(ip), r.GetUShort()));
            }
            h = new UdpHello(path, rejoin, locals);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            request.Reject();
            return;
        }
        if (closed && !h.Rejoin) { request.Reject(); return; }
        if (acceptRemote is { } accept && !accept(request.RemoteEndPoint)) { request.Reject(); return; }
        // the library raises the connection inside Accept, on this thread: what the client said waits for it by its address
        lock (sync) awaiting[new IPEndPoint(request.RemoteEndPoint.Address, request.RemoteEndPoint.Port)] = h;
        if (request.Accept() is null)
            lock (sync) awaiting.Remove(request.RemoteEndPoint);
    }

    readonly Dictionary<IPEndPoint, UdpHello> awaiting = new();

    void INodeOwner.OnConnected(NetPeer peer)
    {
        if (!IsHost) return;
        Client c;
        lock (sync)
        {
            var key = new IPEndPoint(peer.Address, peer.Port);
            if (!awaiting.Remove(key, out var h)) return;
            c = new Client(peer, nextId++, h);
            peer.Tag = c;
            clients[c.Id] = c;
        }
        // the greeting first on the ordered lane: the client's id and its address as the host sees it
        var frame = new byte[1 + 4 + 4 + 2];
        frame[0] = HelloFrame;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), c.Id);
        peer.Address.MapToIPv4().GetAddressBytes().CopyTo(frame, 5);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(9), (ushort)peer.Port);
        peer.Send(frame, SessionLane, DeliveryMethod.ReliableOrdered);
        node.Manager.TriggerUpdate();
        inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Connected, c.Id));
    }

    void INodeOwner.OnDisconnected(NetPeer peer, DisconnectInfo info)
    {
        string reason = info.Reason switch
        {
            DisconnectReason.Timeout => "connection lost (timeout)",
            DisconnectReason.ConnectionFailed => "the host could not be reached",
            DisconnectReason.ConnectionRejected => "the host refused the connection",
            DisconnectReason.RemoteConnectionClose => "connection closed",
            DisconnectReason.DisconnectPeerCalled => "disconnected",
            _ => $"connection ended ({info.Reason})",
        };
        if (IsHost)
        {
            Client? gone = null;
            lock (sync)
            {
                // a probe that was not answered reports nothing
                if (probes.Remove(peer)) return;
                awaiting.Remove(new IPEndPoint(peer.Address, peer.Port));
                if (peer.Tag is Client c && clients.TryGetValue(c.Id, out var known) && known.Peer == peer)
                {
                    clients.Remove(c.Id);
                    gone = c;
                }
            }
            if (gone is not null && !disposed) inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Disconnected, gone.Id, Reason: reason));
            return;
        }
        lock (sync)
        {
            if (server != peer) return;
            server = null;
        }
        localId = NetIds.None;
        if (!disposed) inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Disconnected, NetIds.Host, Reason: reason));
    }

    void INodeOwner.OnReceive(NetPeer peer, NetPacketReader reader, byte lane)
    {
        var frame = reader.GetRemainingBytesSpan();
        if (frame.IsEmpty) return;
        if (frame[0] == HelloFrame)
        {
            if (IsHost)
            {
                // a probe's answer: a host that takes players back is there
                IPEndPoint? found;
                lock (sync)
                    if (!probes.Remove(peer, out found)) return;
                node.Manager.DisconnectPeer(peer);
                if (!disposed) inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.HostFound, NetIds.None, Reason: found.ToString()));
                return;
            }
            if (frame.Length < 11) return;
            lock (sync)
            {
                if (server != peer) return;
                outside = new IPEndPoint(new IPAddress(frame.Slice(5, 4)), BinaryPrimitives.ReadUInt16LittleEndian(frame[9..]));
            }
            localId = BinaryPrimitives.ReadUInt32LittleEndian(frame[1..]);
            inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Connected, NetIds.Host));
            return;
        }
        if (frame[0] != DataFrame || frame.Length < HeaderBytes) return;
        var channel = (NetChannel)BinaryPrimitives.ReadUInt16LittleEndian(frame[1..]);
        uint to = BinaryPrimitives.ReadUInt32LittleEndian(frame[7..]);
        var data = frame[HeaderBytes..];
        if (data.IsEmpty) return;
        if (!IsHost)
        {
            lock (sync) if (server != peer) return;
            inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Received, BinaryPrimitives.ReadUInt32LittleEndian(frame[3..]), channel, data.ToArray()));
            return;
        }
        // a client's frame: the sender is the connection's, whatever the frame says
        if (peer.Tag is not Client from) return;
        lock (sync) if (!clients.TryGetValue(from.Id, out var known) || known != from) return;
        if (to != NetIds.Host)
        {
            Route(from.Id, to, channel, data, except: from);
            if (to != NetIds.All) return;
        }
        inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Received, from.Id, channel, data.ToArray()));
    }

    /// <summary>
    /// Hands the socket over (a client whose host is gone becomes the successor on the same socket, §5): the link stops
    /// handling it and no longer closes it.
    /// </summary>
    public UdpNode Detach()
    {
        disposed = true;
        lock (sync)
        {
            if (server is { } s) node.Manager.DisconnectPeerForce(s);
            foreach (var c in clients.Values) node.Manager.DisconnectPeerForce(c.Peer);
            clients.Clear();
            server = null;
        }
        if (node.Owner == this) node.Owner = null;
        return node;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (node.Owner == this) node.Owner = null;
        if (ownsNode) node.Dispose();
    }
}
