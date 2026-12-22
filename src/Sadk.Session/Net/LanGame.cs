using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Sadk.Session.Net;

/// <summary>
/// A host's record on the LAN (docs/remake/multiplayer.md §2, the remake's own; the original's TinCat records are not spoken
/// since the remake plays only with remakes): the room's name, its map with the map's GUID, the humans in it and its player
/// count, the game port, the protocol, whether a password is asked, and what the room needs of a player
/// (<see cref="RoomNeeds"/> as text). <see cref="HostAddress"/> is the address the record came from, not part of the record.
/// </summary>
public sealed record LanRoomInfo
{
    /// <summary>The record's first bytes.</summary>
    public static ReadOnlySpan<byte> Magic => "SADKLAN"u8;

    /// <summary>The record's layout version.</summary>
    public const byte Version = 1;

    public string GameName { get; init; } = "";
    public string MapName { get; init; } = "";
    public NetGuid MapGuid { get; init; }
    public int ConnectedHumans { get; init; }
    public int MaxPlayers { get; init; }
    public int GamePort { get; init; }
    public int ProtocolVersion { get; init; } = NetSession.RemakeProtocolVersion;
    public bool HasPassword { get; init; }

    /// <summary>
    /// What the room needs of a player (<see cref="RoomNeeds.ToText"/>), empty for a host that does not say.
    /// </summary>
    public string Needs { get; init; } = "";

    /// <summary>
    /// The address the record came from (the host's), null in a record not received.
    /// </summary>
    public IPAddress? HostAddress { get; init; }

    /// <summary>
    /// The record of a room: the session's description and the port its players connect to.
    /// </summary>
    public static LanRoomInfo Of(SessionDescription d, int gamePort) => new()
    {
        GameName = d.GameName,
        MapName = d.MapName,
        MapGuid = d.MapGuid,
        ConnectedHumans = d.Slots.Count(s => s.Kind == SlotKindNet.Human && s.PlayerId != NetIds.None),
        MaxPlayers = d.MaxPlayers,
        GamePort = gamePort,
        HasPassword = d.PasswordMd5.Any(b => b != 0),
        Needs = d.Needs?.ToText(RoomNeeds.EntryLength) ?? "",
    };

    /// <summary>
    /// What the room needs of a player; null for a host that does not say.
    /// </summary>
    public RoomNeeds? RoomNeeds => Net.RoomNeeds.Parse(Needs, MapName);

    /// <summary>
    /// The record's bytes: the magic, the version, the protocol, the texts as UTF-8 with a 16-bit length, the GUID, the counts,
    /// the port, the password flag.
    /// </summary>
    public byte[] ToBytes()
    {
        var b = new List<byte>(128);
        b.AddRange(Magic);
        b.Add(Version);
        Int(b, ProtocolVersion);
        Text(b, GameName);
        Text(b, MapName);
        b.AddRange(MapGuid.Value.ToByteArray());
        b.Add((byte)Math.Clamp(ConnectedHumans, 0, 255));
        b.Add((byte)Math.Clamp(MaxPlayers, 0, 255));
        b.Add((byte)GamePort);
        b.Add((byte)(GamePort >> 8));
        b.Add(HasPassword ? (byte)1 : (byte)0);
        Text(b, Needs);
        return b.ToArray();
    }

    static void Int(List<byte> b, int v)
    {
        Span<byte> s = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(s, v);
        b.AddRange(s.ToArray());
    }

    static void Text(List<byte> b, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int n = Math.Min(bytes.Length, ushort.MaxValue);
        b.Add((byte)n);
        b.Add((byte)(n >> 8));
        b.AddRange(bytes.AsSpan(0, n).ToArray());
    }

    /// <summary>
    /// A record from a datagram, null for anything else (another program's datagram, a later layout, a cut one).
    /// </summary>
    public static LanRoomInfo? Parse(ReadOnlySpan<byte> data, IPAddress? from = null)
    {
        try
        {
            if (!data.StartsWith(Magic) || data.Length < Magic.Length + 1 || data[Magic.Length] != Version) return null;
            int at = Magic.Length + 1;
            int protocol = BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
            at += 4;
            string name = ReadText(data, ref at), map = ReadText(data, ref at);
            var guid = new NetGuid(new Guid(data.Slice(at, 16)));
            at += 16;
            int humans = data[at++], max = data[at++];
            int port = data[at] | data[at + 1] << 8;
            at += 2;
            bool password = data[at++] != 0;
            string needs = ReadText(data, ref at);
            return new LanRoomInfo
            {
                ProtocolVersion = protocol, GameName = name, MapName = map, MapGuid = guid, ConnectedHumans = humans,
                MaxPlayers = max, GamePort = port, HasPassword = password, Needs = needs, HostAddress = from,
            };
        }
        catch (ArgumentOutOfRangeException) { return null; }
        catch (IndexOutOfRangeException) { return null; }
    }

    static string ReadText(ReadOnlySpan<byte> data, ref int at)
    {
        int n = data[at] | data[at + 1] << 8;
        var s = Encoding.UTF8.GetString(data.Slice(at + 2, n));
        at += 2 + n;
        return s;
    }
}

/// <summary>
/// A host's announcement of its room on the LAN (docs/remake/multiplayer.md §2): the room's record
/// (<see cref="LanRoomInfo"/>) sent from the game's own socket to the LAN list's port, to the limited broadcast and to the
/// directed broadcast of each network the machine is in, once a second and at once when the room changes
/// (<see cref="NetSession.DescriptionChanged"/>), until the match starts loading. A list takes the address the record came
/// from as the host's, and the record names the game's port. A room on a link other than the engine's UDP link (a mod's in its
/// place, docs/remake/multiplayer.md §2 "Links") is announced from a UDP socket of the announcement's own, with the port that link
/// listens on (<see cref="IListeningLink"/>). Threads: the caller's (the one that pumps the session).
/// </summary>
public sealed class LanAnnouncement : IDisposable
{
    /// <summary>
    /// Seconds between two announcements (the remake's own design value).
    /// </summary>
    public static double IntervalSeconds { get; set; } = 1.0;

    readonly NetSession session;
    readonly UdpNode node;
    // the socket of the announcement's own (a room on another link than the UDP link's), closed with it
    readonly UdpNode? own;
    readonly int gamePort, listPort;
    readonly IReadOnlyList<IPAddress> targets;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    double last = double.NegativeInfinity;
    bool active = true, changed = true;

    /// <summary>
    /// Starts the announcement of <paramref name="session"/>'s room: the socket of its <see cref="UdpLink"/>, or of the
    /// announcement's own for a room on another link that names its port (<see cref="IListeningLink"/>), sends the record to the
    /// LAN list's port (null: <c>broadcastPort</c> of <paramref name="ini"/>) at the broadcast addresses (<paramref name="targets"/>
    /// instead, for tests: 127.0.0.1).
    /// </summary>
    /// <exception cref="ArgumentException">the session does not host, or its link names no port a player could connect to</exception>
    public LanAnnouncement(NetSession session, NetworkIni ini, int? listPort = null, IReadOnlyList<IPAddress>? targets = null)
    {
        if (!session.IsHost) throw new ArgumentException("only a host announces its room", nameof(session));
        this.session = session;
        switch (session.Link)
        {
            case UdpLink link:
                node = link.Node;
                gamePort = link.Port;
                break;
            case IListeningLink listening:
                node = own = UdpNode.Open(IPAddress.Any, 0);
                gamePort = listening.Port;
                break;
            default:
                throw new ArgumentException($"a LAN room's link ({session.Link.GetType().Name}) names no port to announce: it is no {nameof(IListeningLink)}", nameof(session));
        }
        this.listPort = listPort ?? ini.BroadcastPort;
        this.targets = targets ?? LanBrowser.DirectedBroadcasts();
        broadcast = targets is null;
        Info = LanRoomInfo.Of(session.Description, gamePort);
        session.DescriptionChanged += OnDescriptionChanged;
    }

    readonly bool broadcast;

    /// <summary>
    /// The record sent now.
    /// </summary>
    public LanRoomInfo Info { get; private set; }

    /// <summary>
    /// The port the LAN list listens on.
    /// </summary>
    public int ListPort => listPort;

    /// <summary>
    /// Whether the room is still announced (until the match starts loading or the announcement is disposed).
    /// </summary>
    public bool Active => active;

    /// <summary>
    /// Once per frame: the record sent when it changed or a second passed; the announcement ends once the session started the
    /// match.
    /// </summary>
    public void Pump()
    {
        if (!active) return;
        if (session.State >= NetSessionState.GameStarting || session.LoadingRequested)
        {
            Stop();
            return;
        }
        double now = clock.Elapsed.TotalSeconds;
        if (!changed && now - last < IntervalSeconds) return;
        changed = false;
        last = now;
        var bytes = Info.ToBytes();
        if (broadcast) node.Broadcast(listPort, bytes);
        foreach (var t in targets) node.SendUnconnected(new IPEndPoint(t, listPort), bytes);
    }

    void OnDescriptionChanged(SessionDescription d)
    {
        Info = LanRoomInfo.Of(d, gamePort);
        changed = true;
    }

    /// <summary>
    /// The announcement ends; the session goes on.
    /// </summary>
    public void Stop()
    {
        active = false;
        session.DescriptionChanged -= OnDescriptionChanged;
        own?.Dispose();
    }

    public void Dispose() => Stop();
}

/// <summary>
/// The LAN list: a UDP socket on the list's port (<c>network.ini</c>'s <c>broadcastPort</c>, shared with other games on the
/// machine) that takes the hosts' records (<see cref="LanAnnouncement"/>). A game stays listed while its host announces it;
/// one not heard of for <see cref="ForgetSeconds"/> is dropped. Only rooms of the remake's protocol are listed. Threads: the
/// records arrive on the socket's thread; <see cref="Pump"/> takes them on the caller's.
/// </summary>
public sealed class LanBrowser : IDisposable
{
    readonly UdpNode node;
    readonly object sync = new();
    readonly List<(LanRoomInfo Info, double Seen)> games = new();
    readonly Queue<LanRoomInfo> arrived = new();
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    int version;

    /// <summary>
    /// Seconds without a record after which a game is dropped (three announcements missed).
    /// </summary>
    public static double ForgetSeconds { get; set; } = 3.0;

    /// <summary>
    /// Opens the list on <paramref name="listenPort"/> (null: <c>broadcastPort</c> of <paramref name="ini"/>; 0: a free port,
    /// for tests). Throws <see cref="SocketException"/> when the port cannot be bound.
    /// </summary>
    public LanBrowser(NetworkIni ini, IPAddress? bindAddress = null, int? listenPort = null)
    {
        node = UdpNode.Open(bindAddress ?? IPAddress.Any, listenPort ?? ini.BroadcastPort, new UdpNodeOptions { ReuseAddress = true });
        node.Unconnected += OnDatagram;
    }

    void OnDatagram(IPEndPoint from, byte[] data, UnconnectedKind kind)
    {
        if (LanRoomInfo.Parse(data, from.Address) is not { } info || info.ProtocolVersion != NetSession.RemakeProtocolVersion) return;
        lock (sync) arrived.Enqueue(info);
    }

    /// <summary>
    /// The games known now, in the order they were found.
    /// </summary>
    public IReadOnlyList<LanRoomInfo> Games { get { lock (sync) return games.Select(g => g.Info).ToArray(); } }

    /// <summary>
    /// Counts the changes of <see cref="Games"/>: a game found, changed or dropped.
    /// </summary>
    public int Version { get { lock (sync) return version; } }

    /// <summary>
    /// The UDP port the list listens on.
    /// </summary>
    public int ListenPort => node.Port;

    /// <summary>
    /// Once per frame: the records that arrived taken in, the games no longer announced dropped.
    /// </summary>
    public void Pump()
    {
        double now = clock.Elapsed.TotalSeconds;
        lock (sync)
        {
            while (arrived.TryDequeue(out var info))
            {
                int i = games.FindIndex(g => Equals(g.Info.HostAddress, info.HostAddress) && g.Info.GamePort == info.GamePort);
                if (i < 0) { games.Add((info, now)); version++; }
                else
                {
                    if (games[i].Info != info) version++;
                    games[i] = (info, now);
                }
            }
            if (games.RemoveAll(g => now - g.Seen > ForgetSeconds) > 0) version++;
        }
    }

    /// <summary>
    /// The list emptied: every host that still announces its room is back within a second.
    /// </summary>
    public void Refresh()
    {
        lock (sync)
        {
            if (games.Count == 0) return;
            games.Clear();
            version++;
        }
    }

    /// <summary>
    /// The directed broadcast address of every IPv4 network of an interface that is up (not loopback): the address with every
    /// host bit set. Empty when the interfaces cannot be read.
    /// </summary>
    public static IReadOnlyList<IPAddress> DirectedBroadcasts()
    {
        var result = new List<IPAddress>();
        foreach (var (address, mask) in LanNetworks.LocalSubnets())
            if (DirectedBroadcast(address, mask) is { } b && !result.Contains(b)) result.Add(b);
        return result;
    }

    /// <summary>
    /// <paramref name="address"/> with the host bits of <paramref name="mask"/> set; null for a /32 or /31 network or a
    /// mask that is no IPv4 mask.
    /// </summary>
    public static IPAddress? DirectedBroadcast(IPAddress address, IPAddress mask)
    {
        var a = address.GetAddressBytes();
        var m = mask.GetAddressBytes();
        if (a.Length != 4 || m.Length != 4) return null;
        uint mm = (uint)(m[0] << 24 | m[1] << 16 | m[2] << 8 | m[3]);
        if (mm is 0 or 0xFFFFFFFF or 0xFFFFFFFE) return null;
        var b = new byte[4];
        for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
        return new IPAddress(b);
    }

    public void Dispose() => node.Dispose();
}

/// <summary>
/// The address a player types to join a game with its IP (the LAN list's "Join with IP"): <c>&lt;ip&gt;:&lt;port&gt;</c>, an IPv4
/// address in dotted form (the remake's network is IPv4 only) and the host's UDP game port.
/// </summary>
public static class LanAddress
{
    /// <summary>
    /// <paramref name="text"/> as <c>&lt;ip&gt;:&lt;port&gt;</c> (spaces around it ignored): four decimal parts 0..255 and a port
    /// 1..65535; false for anything else (a host name, a missing port, an IPv6 address).
    /// </summary>
    public static bool TryParse(string? text, out IPAddress address, out int port)
    {
        address = IPAddress.None;
        port = 0;
        var t = (text ?? "").Trim();
        int colon = t.IndexOf(':');
        if (colon <= 0 || t.LastIndexOf(':') != colon) return false;
        string ip = t[..colon], portText = t[(colon + 1)..];
        if (portText.Length is 0 or > 5 || !portText.All(char.IsAsciiDigit)) return false;
        int p = int.Parse(portText, System.Globalization.CultureInfo.InvariantCulture);
        if (p is < 1 or > 65535) return false;
        // IPAddress.TryParse would take "10", "10.1" or "0x0a.1.2.3" as well
        var parts = ip.Split('.');
        if (parts.Length != 4 || parts.Any(s => s.Length is 0 or > 3 || !s.All(char.IsAsciiDigit) || int.Parse(s, System.Globalization.CultureInfo.InvariantCulture) > 255))
            return false;
        address = IPAddress.Parse(ip);
        port = p;
        return true;
    }

    /// <summary>
    /// <paramref name="info"/>'s address in the same form: <c>&lt;ip&gt;:&lt;port&gt;</c>.
    /// </summary>
    public static string Format(LanRoomInfo info) => $"{info.HostAddress}:{info.GamePort}";
}

/// <summary>
/// The networks this computer is in: the IPv4 address and mask of every interface that is up (loopback aside). A peer is of the
/// local network when its address lies in one of them, or is a loopback address. A LAN host that is not public takes only such
/// peers (<c>core.game.multiplayer.public</c> off).
/// </summary>
public static class LanNetworks
{
    /// <summary>
    /// Address and mask of every IPv4 network of an interface that is up (not the loopback); empty when the interfaces cannot
    /// be read.
    /// </summary>
    public static IReadOnlyList<(IPAddress Address, IPAddress Mask)> LocalSubnets()
    {
        var result = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask is { } mask) result.Add((u.Address, mask));
            }
        }
        catch (NetworkInformationException) { }
        catch (PlatformNotSupportedException) { }
        return result;
    }

    /// <summary>
    /// Whether <paramref name="remote"/> is of the local network: a loopback address, or one in a network of
    /// <paramref name="subnets"/> (null: <see cref="LocalSubnets"/> now).
    /// </summary>
    public static bool IsLocal(IPAddress remote, IReadOnlyList<(IPAddress Address, IPAddress Mask)>? subnets = null)
    {
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (IPAddress.IsLoopback(remote)) return true;
        if (remote.AddressFamily != AddressFamily.InterNetwork) return false;
        var r = remote.GetAddressBytes();
        foreach (var (address, mask) in subnets ?? LocalSubnets())
        {
            var a = address.GetAddressBytes();
            var m = mask.GetAddressBytes();
            if (a.Length != 4 || m.Length != 4) continue;
            bool same = true;
            for (int i = 0; i < 4 && same; i++) same = (r[i] & m[i]) == (a[i] & m[i]);
            if (same) return true;
        }
        return false;
    }
}
