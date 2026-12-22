using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Layers;

namespace Sadk.Session.Net;

/// <summary>
/// How a UDP node runs: the remake's own design values (docs/remake/multiplayer.md §2), none of them the original's.
/// </summary>
public sealed record UdpNodeOptions
{
    /// <summary>
    /// Milliseconds without a datagram from a peer (keep-alives included) before its connection counts as lost.
    /// </summary>
    public int DisconnectTimeoutMs { get; init; } = 8000;

    /// <summary>
    /// Milliseconds between the library's keep-alive pings (they measure the round trip, <see cref="INetLink.LatencyMs"/>).
    /// </summary>
    public int PingIntervalMs { get; init; } = 1000;

    /// <summary>
    /// Connection attempts before a connect fails (one per <see cref="ReconnectDelayMs"/>).
    /// </summary>
    public int MaxConnectAttempts { get; init; } = 10;

    /// <summary>
    /// Milliseconds between two connection attempts.
    /// </summary>
    public int ReconnectDelayMs { get; init; } = 500;

    /// <summary>
    /// Percent of the datagrams that arrive which the node drops (0..100): the tests' and headless runs' impaired network
    /// (<see cref="NodeLayer"/>). The library's own simulation works only in its debug builds.
    /// </summary>
    public int LossPercent { get; init; }

    /// <summary>
    /// The seed of the loss's generator (a run's losses can be made again); 0: a random one.
    /// </summary>
    public int LossSeed { get; init; }

    /// <summary>
    /// Several nodes may bind one port (the LAN list of two games on one machine; <c>SO_REUSEADDR</c>).
    /// </summary>
    public bool ReuseAddress { get; init; }
}

/// <summary>
/// What kind of datagram arrived outside a connection.
/// </summary>
public enum UnconnectedKind : byte
{
    /// <summary>Sent to this node's address (<see cref="UdpNode.SendUnconnected"/>).</summary>
    Direct,
    /// <summary>Sent to a broadcast address (<see cref="UdpNode.Broadcast"/>).</summary>
    Broadcast,
}

/// <summary>
/// One UDP socket of the remake's network (docs/remake/multiplayer.md §2): a LiteNetLib <c>NetManager</c> with its
/// connections, and the datagrams outside them that the LAN announcement, the hole punch and the lobby's echo use from the
/// same socket, so the address a peer learns is the one the match then runs on. A <see cref="UdpLink"/> runs the session's
/// star over it; a client's node can be handed to a host's link when the host migrates (§5).
/// <para>
/// Threads: the library's own. Datagrams outside a connection are raised by <see cref="Unconnected"/> on its receive thread;
/// a handler takes what it needs and returns. Every member may be called from any thread.
/// </para>
/// </summary>
public sealed class UdpNode : IDisposable
{
    /// <summary>
    /// The key a connection request carries before its own data: other UDP traffic on the port is refused at once.
    /// </summary>
    public const string ConnectionKey = "sadk-remake/udp/1";

    readonly EventBasedNetListener listener = new();
    readonly object sync = new();
    INodeOwner? owner;
    volatile bool disposed;

    UdpNode(UdpNodeOptions options)
    {
        Options = options;
        Layer = new NodeLayer(options.LossPercent, options.LossSeed);
        Layer.Raw += (from, data) => Raw?.Invoke(from, data);
        Manager = new NetManager(listener, Layer)
        {
            UnsyncedEvents = true,
            // the delivery event has its own switch (else it waits for a PollEvents nobody calls): a counted frame's acknowledgement
            UnsyncedDeliveryEvent = true,
            UnconnectedMessagesEnabled = true,
            BroadcastReceiveEnabled = true,
            AutoRecycle = true,
            ChannelsCount = UdpLink.ChannelCount,
            DisconnectTimeout = options.DisconnectTimeoutMs,
            PingInterval = options.PingIntervalMs,
            MaxConnectAttempts = options.MaxConnectAttempts,
            ReconnectDelay = options.ReconnectDelayMs,
            ReuseAddress = options.ReuseAddress,
            UpdateTime = 5,
            // the remake's network is IPv4: no second socket on IPv6
            IPv6Enabled = false,
        };
        listener.ConnectionRequestEvent += r => Owner?.OnRequest(r);
        listener.PeerConnectedEvent += p => Owner?.OnConnected(p);
        listener.PeerDisconnectedEvent += (p, info) => Owner?.OnDisconnected(p, info);
        listener.NetworkReceiveEvent += (p, reader, channel, method) => Owner?.OnReceive(p, reader, channel);
        // a counted frame's acknowledgement goes to its receipt, whoever owns the node now (a host that gave way counts on)
        listener.DeliveryEvent += (_, receipt) => (receipt as IDeliveryReceipt)?.Delivered();
        listener.NetworkReceiveUnconnectedEvent += OnUnconnected;
    }

    /// <summary>
    /// Opens a node on <paramref name="address"/>:<paramref name="port"/> (port 0: a free one, see <see cref="Port"/>).
    /// Throws <see cref="SocketException"/> when the port cannot be bound.
    /// </summary>
    public static UdpNode Open(IPAddress address, int port, UdpNodeOptions? options = null)
    {
        var node = new UdpNode(options ?? new UdpNodeOptions());
        if (address.AddressFamily != AddressFamily.InterNetwork) throw new ArgumentException("the remake's network is IPv4", nameof(address));
        if (!node.Manager.Start(address, IPAddress.IPv6None, port))
            throw new SocketException((int)SocketError.AddressAlreadyInUse);
        return node;
    }

    /// <summary>
    /// The library's manager (its statistics, its peers). The link owns its connections.
    /// </summary>
    public NetManager Manager { get; }

    public UdpNodeOptions Options { get; }

    /// <summary>
    /// The node's packet layer: the simulated loss, and the rendezvous' plain datagrams.
    /// </summary>
    public NodeLayer Layer { get; }

    /// <summary>
    /// The layer when it drops datagrams (<see cref="UdpNodeOptions.LossPercent"/>), else null.
    /// </summary>
    public NodeLayer? Loss => Options.LossPercent > 0 || Layer.Percent > 0 ? Layer : null;

    /// <summary>
    /// The port the node is bound to.
    /// </summary>
    public int Port => Manager.LocalPort;

    /// <summary>
    /// Whether the node is open.
    /// </summary>
    public bool IsOpen => !disposed && Manager.IsRunning;

    internal INodeOwner? Owner
    {
        get { lock (sync) return owner; }
        set { lock (sync) owner = value; }
    }

    /// <summary>
    /// A datagram outside a connection arrived: the sender, the bytes, broadcast or not. Raised on the library's receive
    /// thread.
    /// </summary>
    public event Action<IPEndPoint, byte[], UnconnectedKind>? Unconnected;

    void OnUnconnected(IPEndPoint from, NetPacketReader reader, UnconnectedMessageType type)
    {
        var data = reader.GetRemainingBytes();
        Unconnected?.Invoke(from, data, type == UnconnectedMessageType.Broadcast ? UnconnectedKind.Broadcast : UnconnectedKind.Direct);
    }

    /// <summary>
    /// Sends one datagram outside a connection from this node's socket. False when it could not be sent.
    /// </summary>
    public bool SendUnconnected(IPEndPoint to, ReadOnlySpan<byte> data) => !disposed && Manager.SendUnconnectedMessage(data, to);

    /// <summary>
    /// Sends one datagram to the limited broadcast address (255.255.255.255) on <paramref name="port"/>.
    /// </summary>
    public bool Broadcast(int port, byte[] data) => !disposed && Manager.SendBroadcast(data, port);

    /// <summary>
    /// A plain datagram of the lobby's rendezvous arrived (<see cref="NodeLayer.RawPrefix"/>, sadk-resurrected lobby
    /// docs/rendezvous-protocol.md); raised on the library's thread.
    /// </summary>
    public event Action<IPEndPoint, byte[]>? Raw;

    /// <summary>
    /// Sends a plain rendezvous datagram from the node's socket: the text as it is, without the library's header, so the lobby's
    /// rendezvous, a relay and a peer's NAT see the same socket the link uses.
    /// </summary>
    public bool SendRaw(IPEndPoint to, string text)
    {
        if (disposed || !text.StartsWith(NodeLayer.RawPrefix, StringComparison.Ordinal)) return false;
        return Manager.SendUnconnectedMessage(System.Text.Encoding.ASCII.GetBytes(text), to);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Owner = null;
        Manager.Stop(true);
    }
}

/// <summary>
/// What a frame sent with LiteNetLib's delivery event carries: told when the peer acknowledged the frame.
/// </summary>
internal interface IDeliveryReceipt
{
    void Delivered();
}

/// <summary>
/// Who handles a node's connections (<see cref="UdpLink"/>).
/// </summary>
internal interface INodeOwner
{
    void OnRequest(ConnectionRequest request);
    void OnConnected(NetPeer peer);
    void OnDisconnected(NetPeer peer, DisconnectInfo info);
    void OnReceive(NetPeer peer, NetPacketReader reader, byte channel);
}

/// <summary>
/// The packet layer under a node's library (LiteNetLib's <c>PacketLayerBase</c>):
/// <list type="bullet">
/// <item><description>the lobby's rendezvous speaks plain ASCII datagrams that begin with <see cref="RawPrefix"/> (sadk-resurrected lobby
/// docs/rendezvous-protocol.md, docs/remake/multiplayer.md §3): an inbound one goes to <see cref="Raw"/> and not to the library, and
/// an unconnected message of the library that carries one leaves without the library's one-byte header, so hole punching and the relay
/// use the link's own socket;</description></item>
/// <item><description>a test or a measurement drops a share of the datagrams that arrive, by a seeded random sequence (the library's own
/// simulated loss exists only in its debug build).</description></item>
/// </list>
/// </summary>
public sealed class NodeLayer : PacketLayerBase
{
    /// <summary>
    /// The beginning of every rendezvous datagram.
    /// </summary>
    public const string RawPrefix = "SADKU1 ";

    static readonly byte[] Prefix = System.Text.Encoding.ASCII.GetBytes(RawPrefix);

    readonly Random random;
    volatile int percent;
    long seen, dropped;

    public NodeLayer(int percent, int seed) : base(0)
    {
        this.percent = Math.Clamp(percent, 0, 100);
        random = seed == 0 ? new Random() : new Random(seed);
    }

    /// <summary>
    /// The share of arriving datagrams dropped, in percent; a test sets 100 for a while to cut the link.
    /// </summary>
    public int Percent
    {
        get => percent;
        set => percent = Math.Clamp(value, 0, 100);
    }

    /// <summary>
    /// A rendezvous datagram arrived; raised on the library's thread.
    /// </summary>
    public event Action<IPEndPoint, byte[]>? Raw;

    /// <summary>
    /// Nothing arrives and nothing leaves (a test's cut cable).
    /// </summary>
    public bool Deaf { get; set; }

    /// <summary>
    /// Datagrams that arrived and those dropped.
    /// </summary>
    public (long Seen, long Dropped) Counts => (Interlocked.Read(ref seen), Interlocked.Read(ref dropped));

    public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length)
    {
        Interlocked.Increment(ref seen);
        if (Deaf)
        {
            Interlocked.Increment(ref dropped);
            length = 0;
            return;
        }
        if (percent > 0)
        {
            bool drop;
            lock (random) drop = random.Next(100) < percent;
            if (drop)
            {
                Interlocked.Increment(ref dropped);
                length = 0;
                return;
            }
        }
        if (length >= Prefix.Length && data.AsSpan(0, Prefix.Length).SequenceEqual(Prefix))
        {
            Raw?.Invoke(endPoint, data.AsSpan(0, length).ToArray());
            length = 0;
        }
    }

    public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
    {
        if (Deaf)
        {
            length = 0;
            return;
        }
        // an unconnected message has a header of one byte; the rest is the rendezvous text as it goes on the wire
        if (length > Prefix.Length && data.AsSpan(offset + 1, Prefix.Length).SequenceEqual(Prefix))
        {
            offset += 1;
            length -= 1;
        }
    }
}
