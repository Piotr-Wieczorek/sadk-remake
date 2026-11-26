namespace Sadk.Session.Net;

/// <summary>
/// The original's reserved net ids (network-session.md §2.1).
/// </summary>
public static class NetIds
{
    /// <summary>
    /// The host: its own local net id and the destination "to host" (<c>0xEFFFFFCC</c>, <c>TinCatNetwork::StartUp</c> S 0041e610).
    /// </summary>
    public const uint Host = 0xEFFFFFCC;

    /// <summary>
    /// Every connected user, a destination only (<c>0xEFFFFFDD</c>, S 0041dbb0).
    /// </summary>
    public const uint All = 0xEFFFFFDD;

    /// <summary>
    /// Nobody, not connected (<c>0xEFFFFFEE</c>, S 00418f50).
    /// </summary>
    public const uint None = 0xEFFFFFEE;
}

/// <summary>
/// The three logical channels of the session (network-session.md §3.2, §9): the original's TinCat data message types. Each
/// keeps its own order; a link never mixes their streams.
/// </summary>
public enum NetChannel : ushort
{
    /// <summary>
    /// Message 1000: one event outside the lockstep, run in the next frame (the immediate queue, manager +0x80).
    /// </summary>
    Immediate = 1000,

    /// <summary>
    /// Message 1001: a client's tick package, to the host.
    /// </summary>
    ClientPackage = 1001,

    /// <summary>
    /// Message 1002: the host's merged tick package, to every client.
    /// </summary>
    MergedPackage = 1002,
}

/// <summary>
/// What a link reports.
/// </summary>
public enum NetLinkEventKind : byte
{
    /// <summary>
    /// A message arrived on a channel.
    /// </summary>
    Received,

    /// <summary>
    /// The host: a user connected. A client: its connection stands and <see cref="INetLink.LocalId"/> is set.
    /// </summary>
    Connected,

    /// <summary>
    /// The host: a user's connection ended (the original's <c>cb_LoggedOut</c> S 0041b990, <c>cb_ConnectionLost</c>
    /// S 0041bb20, <c>cb_ConnectionClosed</c> S 0041bcc0). A client: its connection to the host ended.
    /// </summary>
    Disconnected,
}

/// <summary>
/// One report of a link: a message (<see cref="From"/>, <see cref="Channel"/>, <see cref="Data"/>) or a connection change
/// (<see cref="From"/> is the user, <see cref="Reason"/> says why it ended).
/// </summary>
public readonly record struct NetLinkEvent(NetLinkEventKind Kind, uint From, NetChannel Channel = default, byte[]? Data = null, string? Reason = null);

/// <summary>
/// The network under the session (the original's <c>INetworkHandler</c>, network-session.md §3.1): a star, the host in the
/// middle, the clients connected to it. It moves byte messages on the three channels of <see cref="NetChannel"/> and
/// reports connections; it knows nothing of events, packages or slots, so the session runs unchanged over another link
/// (the in-process <see cref="LoopbackHub"/>, plain sockets <see cref="TcpLink"/>, and later a TinCat-framed link for crossplay
/// with the original).
/// <para>
/// Every member may be called from any thread: the session sends from the simulation thread at a net tick boundary and from
/// the main thread in its frame. Received messages and connection changes queue up until <see cref="TryReceive"/> takes them
/// (the session does in its frame, as the original's <c>Process</c> S 00419e10 delivers them in <c>Process_MainLoop</c>).
/// </para>
/// </summary>
public interface INetLink : IDisposable
{
    /// <summary>
    /// This end is the host (the TinCat server).
    /// </summary>
    bool IsHost { get; }

    /// <summary>
    /// This end's net id: <see cref="NetIds.Host"/> on the host, the id the host gave on a client, <see cref="NetIds.None"/>
    /// before a client is connected and after its connection ended.
    /// </summary>
    uint LocalId { get; }

    /// <summary>
    /// The connected users with the host itself (the transport's user list, slot +0x44 S 00408430); a client knows only
    /// itself.
    /// </summary>
    IReadOnlyCollection<uint> Users { get; }

    /// <summary>
    /// Sends a message: <c>to</c> is <see cref="NetIds.Host"/>, <see cref="NetIds.All"/> (every user but the sender; a client's
    /// goes through the host, as TinCat routes it) or one user's id. A message to the local id is not sent (the session handles
    /// it locally). An empty message sends nothing.
    /// </summary>
    void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data);

    /// <summary>
    /// The next report, in the order of arrival.
    /// </summary>
    bool TryReceive(out NetLinkEvent report);

    /// <summary>
    /// The host drops a user's connection (the transport's <c>Disconnect</c> S 0041a2e0); a client closes its own
    /// (<c>user</c> is ignored).
    /// </summary>
    void Disconnect(uint user);

    /// <summary>
    /// The host pings every user (<c>FlushPending</c> S 00418f80, <c>TinCat_CTRL::Send_Ping</c>); the answers come back as
    /// samples of <see cref="LatencyMs"/>.
    /// </summary>
    void Ping();

    /// <summary>
    /// The last round trip to a user in milliseconds, 0 without a sample.
    /// </summary>
    int LatencyMs(uint user);

    /// <summary>
    /// The host takes no more connections; the existing ones stay (the transport's <c>CloseSession</c> S 0041a520, called by
    /// <c>BroadcastStartLoading</c> S 0040fe50). A link without logins of its own does nothing.
    /// </summary>
    void CloseSession() { }
}
