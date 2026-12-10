using System.Net;
using Sadk.Net.S2Tftp;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Session.Net;

/// <summary>
/// A match transport (<see cref="INetLink"/>) speaking the original <c>tincat3.dll</c> TCP wire protocol
/// (<see cref="TinCatPeer"/>, module <c>0x27D9</c>, <c>docs/sim/lan-and-transport.md</c> §3.4–§3.10) between remakes: the
/// transport of the game's LAN and online lobby matches.
/// <para>
/// Carries the three NComm channels (<c>1000</c> immediate, <c>1001</c> client tick package, <c>1002</c> merged tick
/// package), plus <see cref="TinCatReconnector"/> (module <c>0x61</c> / <c>0x5E7B</c>) and <see cref="S2TftpManager"/>
/// (module <c>0x27D9</c> / <c>1003</c>).
/// </para>
/// </summary>
public sealed class TinCatLink : INetLink
{
    readonly TinCatPeer peer;
    readonly TinCatReconnector reconnector;
    readonly S2TftpManager fileTransfer;

    TinCatLink(TinCatPeer peer, int localPort, Func<string, byte[]?>? fileProvider, int connectionType)
    {
        this.peer = peer;
        reconnector = new TinCatReconnector(peer, localPort);
        fileTransfer = new S2TftpManager(peer, fileProvider, connectionType);
    }

    /// <summary>
    /// Opens a TinCat host listening on <paramref name="address"/>:<paramref name="port"/> (port 0 picks a free port).
    /// </summary>
    public static TinCatLink Listen(
        IPAddress address,
        int port,
        TinCatPeerOptions? options = null,
        Func<string, byte[]?>? fileProvider = null,
        int connectionType = 4)
    {
        var peer = TinCatPeer.Listen(address, port, options);
        return new TinCatLink(peer, peer.Port, fileProvider, connectionType);
    }

    /// <summary>
    /// Connects as a TinCat client to <paramref name="host"/>:<paramref name="port"/>;
    /// <see cref="NetLinkEventKind.Connected"/> is emitted once <c>LOGONACCEPTED</c> arrives and <see cref="LocalId"/> is set.
    /// </summary>
    public static TinCatLink Connect(
        string host,
        int port,
        TimeSpan timeout,
        TinCatPeerOptions? options = null,
        int localPort = TinCatConstants.DefaultGamePort,
        int connectionType = 4)
    {
        var peer = TinCatPeer.Connect(host, port, timeout, options, waitForLogon: false);
        return new TinCatLink(peer, localPort, fileProvider: null, connectionType);
    }

    /// <summary>
    /// Connects as a TinCat client without blocking the caller (<see cref="TinCatPeer.ConnectInBackground"/>): the link
    /// reports <see cref="NetLinkEventKind.Connected"/> once <c>LOGONACCEPTED</c> arrives, or
    /// <see cref="NetLinkEventKind.Disconnected"/> with the reason when the connection does not come about within
    /// <paramref name="timeout"/>. The game's join uses it, so the frame does not wait for a host that does not answer.
    /// </summary>
    public static TinCatLink ConnectInBackground(
        string host,
        int port,
        TimeSpan timeout,
        TinCatPeerOptions? options = null,
        int localPort = TinCatConstants.DefaultGamePort,
        int connectionType = 4)
    {
        var peer = TinCatPeer.ConnectInBackground(host, port, timeout, options);
        return new TinCatLink(peer, localPort, fileProvider: null, connectionType);
    }

    /// <summary>
    /// The reconnector and file transfer messages dropped because they did not read.
    /// </summary>
    public int Dropped { get; private set; }

    /// <summary>Underlying TinCat TCP star peer.</summary>
    public TinCatPeer Peer => peer;

    /// <summary>Attached <c>TinCatModules::Reconnector</c> peer-list &amp; host-election handler.</summary>
    public TinCatReconnector Reconnector => reconnector;

    /// <summary>Attached S2TFTP file-transfer manager (message 1003).</summary>
    public S2TftpManager FileTransfer => fileTransfer;

    /// <summary>Listening port on host, or remote port on client.</summary>
    public int Port => peer.Port;

    /// <inheritdoc />
    public bool IsHost => peer.IsServer;

    /// <inheritdoc />
    public uint LocalId => peer.LocalId;

    /// <inheritdoc />
    public IReadOnlyCollection<uint> Users =>
        peer.IsServer
            ? peer.ConnectedClients.Prepend(NetIds.Host).ToArray()
            : peer.LocalId == NetIds.None ? Array.Empty<uint>() : new[] { peer.LocalId };

    /// <inheritdoc />
    public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || to == LocalId) return;
        peer.SendData(to, TinCatConstants.ModuleMatch, (ushort)channel, data);
    }

    /// <inheritdoc />
    public bool TryReceive(out NetLinkEvent report)
    {
        while (peer.TryReceive(out var ev))
        {
            switch (ev.Kind)
            {
                case TinCatEventKind.LoggedIn:
                    reconnector.HandleAddedConnection(ev.From);
                    report = new NetLinkEvent(NetLinkEventKind.Connected, IsHost ? ev.From : NetIds.Host);
                    return true;

                case TinCatEventKind.ConnectionLost:
                    // Followed by ConnectionClosed; cancel S2TFTP now and wait for ConnectionClosed to report disconnect once.
                    fileTransfer.CancelPeer(IsHost ? ev.From : NetIds.Host);
                    continue;

                case TinCatEventKind.LoggedOut:
                case TinCatEventKind.ConnectionClosed:
                case TinCatEventKind.ConnectionNotEstablished:
                    fileTransfer.CancelPeer(IsHost ? ev.From : NetIds.Host);
                    reconnector.HandleRemovedConnection(ev.From);
                    report = new NetLinkEvent(NetLinkEventKind.Disconnected, IsHost ? ev.From : NetIds.Host, Reason: ev.Reason);
                    return true;

                case TinCatEventKind.DataReceived:
                    var body = ev.Body ?? Array.Empty<byte>();
                    // a module's message that does not read is dropped: what a peer sends never stops the frame
                    // that pumps the session (the simulation's, in a match)
                    try
                    {
                        if (reconnector.HandleReceivedData(ev.From, ev.ModuleId, ev.MessageType, body))
                            continue;
                        if (fileTransfer.HandleReceivedData(ev.From, ev.ModuleId, ev.MessageType, body))
                            continue;
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidDataException or IndexOutOfRangeException or OverflowException or IOException)
                    {
                        Dropped++;
                        continue;
                    }
                    if (ev.ModuleId == TinCatConstants.ModuleMatch &&
                        ev.MessageType is TinCatConstants.MatchImmediate or TinCatConstants.MatchClientPackage or TinCatConstants.MatchMergedPackage)
                    {
                        report = new NetLinkEvent(NetLinkEventKind.Received, ev.From, (NetChannel)ev.MessageType, body);
                        return true;
                    }
                    continue;

                case TinCatEventKind.PingReceived:
                    continue;
            }
        }
        report = default;
        return false;
    }

    /// <summary>
    /// Stops accepting new connections on the host while keeping existing peers (<c>CloseSession</c> S 0041a520).
    /// </summary>
    public void CloseSession() => peer.CloseSession();

    /// <inheritdoc />
    public void Disconnect(uint user) => peer.Disconnect(user);

    /// <inheritdoc />
    public void Ping() => peer.SendPing(IsHost ? TinCatConstants.AllUsersId : TinCatConstants.ServerId);

    /// <inheritdoc />
    public int LatencyMs(uint user) => peer.GetMaxPingMs(user);

    /// <inheritdoc />
    public void Dispose() => peer.Dispose();
}
