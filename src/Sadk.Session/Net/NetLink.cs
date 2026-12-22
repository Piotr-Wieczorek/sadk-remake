namespace Sadk.Session.Net;

/// <summary>
/// The original's reserved net ids (network-session.md §2.1).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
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
/// The logical channels of a link. The first three are the session's (network-session.md §3.2, §9; the original's TinCat
/// data message types): each keeps its order, and a link keeps the one order of the three among each other, as a stream did.
/// The remake adds <see cref="File"/> and <see cref="Redundant"/> (docs/remake/multiplayer.md §2), which go beside them in
/// an order of their own.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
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

    /// <summary>
    /// The remake's: files and world transfers (assetshare, a resync's save), reliable and ordered among themselves but apart
    /// from the session's channels, so a transfer never holds the lockstep back (docs/remake/multiplayer.md §2, §4, §5).
    /// </summary>
    File = 1003,

    /// <summary>
    /// The remake's: copies that may be lost (input redundancy, §2): never needed, only faster than a resend.
    /// </summary>
    Redundant = 1004,
}

/// <summary>
/// What a link reports.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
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

    /// <summary>
    /// The remake's: a host's probe was answered (<see cref="IHostLink.Probe"/>): a host that takes players back is at the address
    /// in <see cref="NetLinkEvent.Reason"/> (its <see cref="System.Net.IPEndPoint.ToString"/>).
    /// </summary>
    HostFound,
}

/// <summary>
/// One report of a link: a message (<see cref="From"/>, <see cref="Channel"/>, <see cref="Data"/>) or a connection change
/// (<see cref="From"/> is the user, <see cref="Reason"/> says why it ended).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct NetLinkEvent(NetLinkEventKind Kind, uint From, NetChannel Channel = default, byte[]? Data = null, string? Reason = null);

/// <summary>
/// The network under the session (the original's <c>INetworkHandler</c>, network-session.md §3.1): a star, the host in the
/// middle, the clients connected to it. It moves byte messages on the three channels of <see cref="NetChannel"/> and
/// reports connections; it knows nothing of events, packages or slots, so the session runs unchanged over another link
/// (the in-process <see cref="LoopbackHub"/>, the match transport over UDP <see cref="UdpLink"/>, plain TCP sockets
/// <see cref="TcpLink"/> for tests and tools).
/// <para>
/// Every member may be called from any thread: the session sends from the simulation thread at a net tick boundary and from
/// the main thread in its frame. Received messages and connection changes queue up until <see cref="TryReceive"/> takes them
/// (the session does in its frame, as the original's <c>Process</c> S 00419e10 delivers them in <c>Process_MainLoop</c>).
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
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

/// <summary>
/// A link that listens on a port (<see cref="UdpLink"/>, <see cref="TcpLink"/>, a mod's): the port the players connect to, which a
/// LAN room announces and a public one maps at the router.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IListeningLink : INetLink
{
    /// <summary>
    /// The port this host's link listens on.
    /// </summary>
    int Port { get; }
}

/// <summary>
/// A client's link that comes back to a host, or becomes the host, on its own socket (docs/remake/multiplayer.md §5; the original's
/// transport restarts as a client or as the host, network-session.md §3.9): a hole punched toward this socket and the address the
/// other players know stay its own.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IRejoinLink : INetLink
{
    /// <summary>
    /// The match this link's ways back belong to (<see cref="SessionDescription.MatchId"/>; the session sets it once the host's
    /// description came, and on every link it makes of this one): a connection that comes back to a slot (<see cref="Rejoin"/>)
    /// names it, and a host whose greeting names another match is no host of this one: the try ends as a host that refused it.
    /// A link made by <see cref="IHostLink.BecomeClient"/> or <see cref="BecomeHost"/> keeps it. <see cref="Guid.Empty"/>: not bound,
    /// as a link before its session knows the match.
    /// </summary>
    Guid Match { get; set; }

    /// <summary>
    /// The host the link reached last, null before it reached one.
    /// </summary>
    System.Net.IPEndPoint? HostEndPoint { get; }

    /// <summary>
    /// The way the link reached that host.
    /// </summary>
    LinkPath HostPath { get; }

    /// <summary>
    /// This peer's address as its host saw it, null before.
    /// </summary>
    System.Net.IPEndPoint? OutsideEndPoint { get; }

    /// <summary>
    /// Starts a connection to <paramref name="host"/> that comes back to a slot (a closed room takes it); a connection standing or on
    /// its way is dropped first. The outcome is the link's <see cref="NetLinkEventKind.Connected"/> or
    /// <see cref="NetLinkEventKind.Disconnected"/>.
    /// </summary>
    void Rejoin(System.Net.IPEndPoint host, LinkPath path);

    /// <summary>
    /// The socket becomes a host's: the returned link listens on it, and this one ends without closing it.
    /// </summary>
    INetLink BecomeHost();
}

/// <summary>
/// The remake's: a host's link that can find another host of its match and give way to it (docs/remake/multiplayer.md §5 "The way
/// back"). A host by a host change tries the players before it in the order without letting its own players go, and becomes a
/// player again on the same socket when one answers.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IHostLink : INetLink
{
    /// <summary>
    /// The match this host serves (<see cref="SessionDescription.MatchId"/>, set by the session): it takes back only a connection
    /// that comes back to a slot of this match (a player's <see cref="IRejoinLink.Rejoin"/>, another host's <see cref="Probe"/>) and
    /// refuses one that names another, and its greeting names it. A link made by <see cref="BecomeClient"/> or
    /// <see cref="IRejoinLink.BecomeHost"/> keeps it.
    /// </summary>
    Guid Match { get; set; }

    /// <summary>
    /// Tries whether a host of this link's <see cref="Match"/> that takes players back is at <paramref name="host"/>, from the host's
    /// own socket: a connection that comes back to a slot of the match, closed again once it is answered
    /// (<see cref="NetLinkEventKind.HostFound"/>). A try that is not answered, an answer that names another match or none, one that
    /// does not read, and one that comes after this link stopped trying (it gave way, <see cref="BecomeClient"/>) report nothing. A
    /// try to an address already being tried is left as it is.
    /// </summary>
    void Probe(System.Net.IPEndPoint host, LinkPath path);

    /// <summary>
    /// The host gives way: its players' connections end once what was sent on them arrived, its probes end, and the socket
    /// becomes a player's whose connections come back to a slot (<see cref="IRejoinLink.Rejoin"/>); this link ends without
    /// closing it.
    /// </summary>
    IRejoinLink BecomeClient();
}
