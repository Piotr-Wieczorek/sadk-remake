using System.Buffers.Binary;
using System.Net;
using Sadk.Net.TinCat;

namespace Sadk.Net.Transport;

/// <summary>
/// One peer entry in <c>TinCatModules::Reconnector</c> (<c>ReconnectorPeer</c>, 28 bytes on the wire;
/// T 10010710, T 10010780, <c>docs/sim/lan-and-transport.md</c> §2.5, §3.10) [known].
/// </summary>
/// <param name="State">1 = normal peer, 2 = preferred next server.</param>
/// <param name="PeerId">Peer's TinCat connection id.</param>
/// <param name="Ip0">IPv4 octet 0 as observed by the host.</param>
/// <param name="Ip1">IPv4 octet 1.</param>
/// <param name="Ip2">IPv4 octet 2.</param>
/// <param name="Ip3">IPv4 octet 3.</param>
/// <param name="Port">Peer's announced <c>gamePort</c>.</param>
public readonly record struct ReconnectorPeer(
    uint State,
    uint PeerId,
    uint Ip0,
    uint Ip1,
    uint Ip2,
    uint Ip3,
    uint Port)
{
    /// <summary>Wire size of one peer record in bytes (7 little-endian <see cref="uint"/> values).</summary>
    public const int WireSize = 28;

    /// <summary>The peer's IPv4 address.</summary>
    public IPAddress Address => new(new[] { (byte)Ip0, (byte)Ip1, (byte)Ip2, (byte)Ip3 });

    /// <summary>Writes the 28-byte peer record.</summary>
    public void WriteTo(Span<byte> dest)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0..4], State);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[4..8], PeerId);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[8..12], Ip0);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[12..16], Ip1);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[16..20], Ip2);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[20..24], Ip3);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[24..28], Port);
    }

    /// <summary>Reads a 28-byte peer record.</summary>
    public static ReconnectorPeer ReadFrom(ReadOnlySpan<byte> src) => new(
        State: BinaryPrimitives.ReadUInt32LittleEndian(src[0..4]),
        PeerId: BinaryPrimitives.ReadUInt32LittleEndian(src[4..8]),
        Ip0: BinaryPrimitives.ReadUInt32LittleEndian(src[8..12]),
        Ip1: BinaryPrimitives.ReadUInt32LittleEndian(src[12..16]),
        Ip2: BinaryPrimitives.ReadUInt32LittleEndian(src[16..20]),
        Ip3: BinaryPrimitives.ReadUInt32LittleEndian(src[20..24]),
        Port: BinaryPrimitives.ReadUInt32LittleEndian(src[24..28]));
}

/// <summary>
/// Verdict produced by <c>Reconnector_ElectNewHost</c> (T 10010930; <c>NComm::TinCatReconnector</c> +0x0c,
/// S 004259b0, S 00425aa0) when a client loses its connection to the host [known].
/// </summary>
public enum ReconnectorState : byte
{
    /// <summary>Idle: no host migration in progress.</summary>
    Idle = 0,

    /// <summary>This peer was elected as the new host (<c>cb_BecameServer</c> S 004259b0).</summary>
    BecameServer = 1,

    /// <summary>Another peer was elected; reconnect to <see cref="TinCatReconnector.TargetAddress"/>:<see cref="TinCatReconnector.TargetPort"/> (<c>cb_ReconnectTo</c> S 00425aa0).</summary>
    ReconnectTo = 2,
}

/// <summary>
/// Wire message subtypes of <c>TinCatModules::Reconnector</c> (module <c>0x61</c>, type <c>0x5E7B</c>;
/// <c>docs/sim/lan-and-transport.md</c> §3.10) [known].
/// </summary>
public enum ReconnectorSubtype : ushort
{
    /// <summary>Host to all: clear the peer list (2 bytes total).</summary>
    ClearList = 1,

    /// <summary>Host to all: append one 28-byte <see cref="ReconnectorPeer"/> (30 bytes total).</summary>
    AddPeer = 2,

    /// <summary>Host to all: end of peer list (2 bytes total).</summary>
    EndList = 3,

    /// <summary>Client to host: announce the client's local <c>gamePort</c> (6 bytes total).</summary>
    AnnouncePort = 4,

    /// <summary>Store or delete a user-data blob: <c>u32 dataId, u32 length, bytes</c>.</summary>
    UserData = 5,
}

/// <summary>
/// <c>TinCatModules::Reconnector</c> implementation (T 10010550..T 10010d10, <c>docs/sim/lan-and-transport.md</c> §3.10):
/// maintains the host-observed client peer list so that when the host drops, all surviving clients deterministically
/// elect the same successor (first peer with state 2, else first peer in connection order) [known].
/// </summary>
public sealed class TinCatReconnector
{
    readonly TinCatPeer transport;
    readonly int localPort;
    /// <summary>
    /// The most peers a client keeps from the host's list (the remake's bound; a session has at most six players).
    /// </summary>
    public const int MaxPeers = 64;

    /// <summary>
    /// The most user-data blobs kept (the remake's bound).
    /// </summary>
    public const int MaxUserData = 64;

    readonly List<ReconnectorPeer> peers = new();
    readonly Dictionary<uint, byte[]> userData = new();
    bool isHost;
    uint ownConnectionId = TinCatConstants.NoId;

    /// <summary>
    /// Creates a reconnector attached to <paramref name="transport"/>, announcing <paramref name="localPort"/>
    /// (<c>TinCatModules::Reconnector::Init</c> T 100109b0).
    /// </summary>
    public TinCatReconnector(TinCatPeer transport, int localPort = TinCatConstants.DefaultGamePort)
    {
        this.transport = transport;
        this.localPort = localPort;
        isHost = transport.IsServer;
    }

    /// <summary>Current election verdict.</summary>
    public ReconnectorState State { get; private set; }

    /// <summary>Target host address when <see cref="State"/> is <see cref="ReconnectorState.ReconnectTo"/>.</summary>
    public IPAddress? TargetAddress { get; private set; }

    /// <summary>Target host port when <see cref="State"/> is <see cref="ReconnectorState.ReconnectTo"/>.</summary>
    public int TargetPort { get; private set; }

    /// <summary>Current ordered peer list (clients only; the host itself is not listed).</summary>
    public IReadOnlyList<ReconnectorPeer> Peers => peers;

    /// <summary>Raised when this client is elected as the new host (<c>cb_BecameServer</c> S 004259b0).</summary>
    public event Action? BecameServer;

    /// <summary>Raised when another client is elected as the new host (<c>cb_ReconnectTo</c> S 00425aa0).</summary>
    public event Action<IPAddress, int>? ReconnectTo;

    /// <summary>
    /// Handles a newly logged-on connection (<c>HandleAddedConnection</c> T 10010ae0) [known].
    /// </summary>
    public bool HandleAddedConnection(uint connectionId)
    {
        if (transport.IsServer)
        {
            isHost = true;
            var ip = transport.GetPeerIPv4(connectionId);
            if (ip is null || ip.Length != 4) return false;
            var entry = new ReconnectorPeer(1, connectionId, ip[0], ip[1], ip[2], ip[3], (uint)localPort);
            peers.Add(entry);
            BroadcastPeerList();
            foreach (var (dataId, blob) in userData)
                SendUserData(connectionId, dataId, blob);
            return true;
        }

        ownConnectionId = connectionId;
        SendLocalPort((uint)localPort);
        return true;
    }

    /// <summary>
    /// Handles a removed/lost connection (<c>HandleRemovedConnection</c> T 10010b80) [known].
    /// On the host, removes the peer and republishes the list; on a client, runs host election.
    /// </summary>
    public bool HandleRemovedConnection(uint connectionId)
    {
        if (isHost)
        {
            peers.RemoveAll(p => p.PeerId == connectionId);
            BroadcastPeerList();
            return true;
        }
        return ElectNewHost();
    }

    /// <summary>
    /// Handles an incoming application message if it belongs to module <c>0x61</c>, type <c>0x5E7B</c>
    /// (<c>HandleReceivedData</c> T 10010a30) [known].
    /// </summary>
    /// <returns>True if the message was a reconnector message and was processed.</returns>
    public bool HandleReceivedData(uint from, ushort moduleId, ushort messageType, ReadOnlySpan<byte> body)
    {
        if (moduleId != TinCatConstants.ModuleReconnector || messageType != TinCatConstants.ReconnectorMessageType)
            return false;
        if (body.Length < 2) return true;

        var subtype = (ReconnectorSubtype)BinaryPrimitives.ReadUInt16LittleEndian(body[0..2]);
        // hardening (network-session.md §9; the original takes every subtype from any sender): the list and the shared
        // data come from the host only, a client's port only reaches the host, and the stores are bounded
        bool fromHost = !isHost && from == TinCatConstants.ServerId;
        switch (subtype)
        {
            case ReconnectorSubtype.ClearList:
                if (fromHost) peers.Clear();
                break;

            case ReconnectorSubtype.AddPeer:
                if (fromHost && peers.Count < MaxPeers && body.Length >= 2 + ReconnectorPeer.WireSize)
                    peers.Add(ReconnectorPeer.ReadFrom(body.Slice(2, ReconnectorPeer.WireSize)));
                break;

            case ReconnectorSubtype.EndList:
                break;

            case ReconnectorSubtype.AnnouncePort:
                if (isHost && body.Length >= 6)
                {
                    uint port = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(2, 4));
                    for (int i = 0; i < peers.Count; i++)
                    {
                        if (peers[i].PeerId == from)
                        {
                            peers[i] = peers[i] with { Port = port };
                            break;
                        }
                    }
                    BroadcastPeerList();
                }
                break;

            case ReconnectorSubtype.UserData:
                if (fromHost && body.Length >= 10)
                {
                    uint dataId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(2, 4));
                    uint len = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(6, 4));
                    if (len == 0) userData.Remove(dataId);
                    else if (len <= (uint)(body.Length - 10) && (userData.ContainsKey(dataId) || userData.Count < MaxUserData))
                        userData[dataId] = body.Slice(10, (int)len).ToArray();
                }
                break;
        }
        return true;
    }

    /// <summary>
    /// Marks a peer as preferred next server (<c>SetPreferredNextServer</c> T 10010be0, state = 2).
    /// </summary>
    public bool SetPreferredNextServer(uint peerId)
    {
        bool changed = false;
        for (int i = 0; i < peers.Count; i++)
        {
            uint targetState = peers[i].PeerId == peerId ? 2u : 1u;
            if (peers[i].State != targetState)
            {
                peers[i] = peers[i] with { State = targetState };
                changed = true;
            }
        }
        if (changed && isHost) BroadcastPeerList();
        return changed;
    }

    /// <summary>
    /// Stores or deletes a shared user-data blob (<c>SetUserData</c>).
    /// </summary>
    public void SetUserData(uint dataId, byte[]? data)
    {
        if (data is null || data.Length == 0) userData.Remove(dataId);
        else userData[dataId] = data.ToArray();
        SendUserData(TinCatConstants.AllUsersId, dataId, data);
    }

    /// <summary>Gets a stored user-data blob, or <see langword="null"/> if absent.</summary>
    public byte[]? GetUserData(uint dataId) => userData.TryGetValue(dataId, out var blob) ? blob.ToArray() : null;

    /// <summary>
    /// Runs <c>Reconnector_ElectNewHost</c> (T 10010930): picks the first peer with state 2, else the first peer
    /// in list order [known].
    /// </summary>
    public bool ElectNewHost()
    {
        if (peers.Count == 0) return false;
        ReconnectorPeer elected = peers[0];
        foreach (var p in peers)
        {
            if (p.State == 2)
            {
                elected = p;
                break;
            }
        }

        if (elected.PeerId == ownConnectionId)
        {
            State = ReconnectorState.BecameServer;
            TargetAddress = null;
            TargetPort = 0;
            BecameServer?.Invoke();
        }
        else
        {
            State = ReconnectorState.ReconnectTo;
            TargetAddress = elected.Address;
            TargetPort = (int)elected.Port;
            ReconnectTo?.Invoke(TargetAddress, TargetPort);
        }
        return true;
    }

    /// <summary>
    /// Publishes the full peer list to all clients (<c>Reconnector_BroadcastPeerList</c> T 10010890):
    /// subtype 1 (clear), one subtype 2 per peer in order, subtype 3 (end) [known].
    /// </summary>
    void BroadcastPeerList()
    {
        Span<byte> two = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(two, (ushort)ReconnectorSubtype.ClearList);
        transport.SendData(TinCatConstants.AllUsersId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, two);

        Span<byte> peerMsg = stackalloc byte[2 + ReconnectorPeer.WireSize];
        BinaryPrimitives.WriteUInt16LittleEndian(peerMsg, (ushort)ReconnectorSubtype.AddPeer);
        foreach (var p in peers)
        {
            p.WriteTo(peerMsg[2..]);
            transport.SendData(TinCatConstants.AllUsersId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, peerMsg);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(two, (ushort)ReconnectorSubtype.EndList);
        transport.SendData(TinCatConstants.AllUsersId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, two);
    }

    void SendLocalPort(uint port)
    {
        Span<byte> msg = stackalloc byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(msg[0..2], (ushort)ReconnectorSubtype.AnnouncePort);
        BinaryPrimitives.WriteUInt32LittleEndian(msg[2..6], port);
        transport.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, msg);
    }

    void SendUserData(uint destination, uint dataId, byte[]? data)
    {
        int len = data?.Length ?? 0;
        var msg = new byte[10 + len];
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(0, 2), (ushort)ReconnectorSubtype.UserData);
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(2, 4), dataId);
        BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(6, 4), (uint)len);
        if (data is not null && len > 0) data.CopyTo(msg, 10);
        transport.SendData(destination, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, msg);
    }
}
