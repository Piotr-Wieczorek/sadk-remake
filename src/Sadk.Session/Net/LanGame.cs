using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Sadk.Net.Lan;

namespace Sadk.Session.Net;

/// <summary>
/// A host's LAN announcement of its room: the transport's <c>BC_*</c> methods as the original's LAN host (role 2) would run
/// them over a <see cref="NetSession"/> (lan-and-transport.md §3.1–§3.3). Nothing in the original starts them (no screen offers
/// a LAN game); the remake's LAN games between remakes do, with the original's announcement record and transport:
/// <list type="bullet">
/// <item><description><c>BC_Start</c> S 0041aa90 (host): the own record (<see cref="InfoOf"/>) and the UDP socket on
/// <c>broadcastPort + 1</c>, which answers each query unicast (<see cref="TinCatLanAnnouncer"/>, <c>TinCatBCast_ServerPoll</c>
/// T 1000c1c0); the host never announces unasked.</description></item>
/// <item><description><c>BC_Update</c> S 0041adb0: the record rebuilt whenever the host broadcasts the session's game
/// information (<c>BroadcastGameInfo</c> S 004090e0 calls it for role 2), i.e. on <see cref="NetSession.DescriptionChanged"/>.
/// The original also closes and reopens the socket at every update; the remake keeps it open (no difference on the wire but
/// the moment without a socket).</description></item>
/// <item><description><c>BC_Stop</c> S 0041b580: the socket closed when the match starts loading (<c>BeginGameStarting</c>
/// S 0040b170 for role 2), or with the announcement.</description></item>
/// </list>
/// Threads: the caller's (the one that pumps the session).
/// </summary>
public sealed class LanAnnouncement : IDisposable
{
    readonly NetSession session;
    readonly int gamePort;
    TinCatLanAnnouncer? announcer;

    /// <summary>
    /// Starts the announcement of <paramref name="session"/>'s room (<c>BC_Start</c>, host), whose players connect to
    /// <paramref name="gamePort"/>; the UDP socket binds <paramref name="listenPort"/> (null: <c>broadcastPort + 1</c> of
    /// <paramref name="ini"/>; 0: a free port, for tests). Throws <see cref="SocketException"/> when the port cannot be bound.
    /// </summary>
    public LanAnnouncement(NetSession session, int gamePort, NetworkIni ini, IPAddress? bindAddress = null, int? listenPort = null)
    {
        if (!session.IsHost) throw new ArgumentException("only a host announces its room", nameof(session));
        this.session = session;
        this.gamePort = gamePort;
        Info = InfoOf(session.Description, gamePort);
        announcer = new TinCatLanAnnouncer(Info, bindAddress, listenPort ?? ini.BroadcastPort + 1);
        ListenPort = announcer.ListenPort;
        session.DescriptionChanged += OnDescriptionChanged;
    }

    /// <summary>
    /// The record the host answers with now.
    /// </summary>
    public LanGameInfo Info { get; private set; }

    /// <summary>
    /// The UDP port the announcement answers on.
    /// </summary>
    public int ListenPort { get; }

    /// <summary>
    /// Whether the socket is open (until the match starts loading or the announcement is disposed).
    /// </summary>
    public bool Active => announcer is not null;

    /// <summary>
    /// The host's own record (<c>BC_Start</c> S 0041aa90, <c>BC_Update</c> S 0041adb0; lan-and-transport.md §2.3): server id −1,
    /// the session's game and map names, the connected humans (<c>CountConnectedHumans</c> S 004133c0: human slots whose player id
    /// is not <c>0xEFFFFFEE</c>, over the six slots), the session's <c>maxPlayers</c> (<c>GetMaxPlayers</c> S 00412fc0), the address
    /// −1 (no address: each octet −1), the game port, and in the trailing string, which the original leaves empty, what the room needs of
    /// a player (<see cref="NeedsOf"/>).
    /// </summary>
    public static LanGameInfo InfoOf(SessionDescription d, int gamePort) => new()
    {
        ServerId = -1,
        GameName = d.GameName,
        MapName = d.MapName,
        ConnectedHumans = d.Slots.Count(s => s.Kind == SlotKindNet.Human && s.PlayerId != NetIds.None),
        MaxPlayers = d.MaxPlayers,
        HostAddress = null,
        GamePort = gamePort,
        // the original's trailing string, empty there: what the remake's room needs (RoomNeeds)
        Trailing = d.Needs?.ToText(RoomNeeds.EntryLength) ?? "",
    };

    /// <summary>
    /// What a listed game needs of a player; null for a host that does not say.
    /// </summary>
    public static RoomNeeds? NeedsOf(LanGameInfo game) => RoomNeeds.Parse(game.Trailing, game.MapName);

    /// <summary>
    /// Once per frame: the queries answered (<c>TinCatBCast_ServerPoll</c>, once per <c>TinCat_CTRL::Process</c>); the socket
    /// closed once the session started the match (<c>BC_Stop</c> from <c>BeginGameStarting</c>).
    /// </summary>
    public void Pump()
    {
        if (announcer is null) return;
        if (session.State >= NetSessionState.GameStarting || session.LoadingRequested)
        {
            Stop();
            return;
        }
        announcer.Poll();
    }

    void OnDescriptionChanged(SessionDescription d)
    {
        if (announcer is null) return;
        Info = InfoOf(d, gamePort);
        announcer.Update(Info);
    }

    /// <summary>
    /// <c>BC_Stop</c> S 0041b580: the socket closed; the session goes on.
    /// </summary>
    public void Stop()
    {
        session.DescriptionChanged -= OnDescriptionChanged;
        announcer?.Dispose();
        announcer = null;
    }

    public void Dispose() => Stop();
}

/// <summary>
/// A client's list of the LAN's games: the transport's <c>BC_Start</c> S 0041aa90 (client: the socket on <c>broadcastPort</c>
/// and the first request) and <c>BC_Update</c> S 0041adb0 (client: the next request once <c>broadcastTimeout</c> passed) over
/// <see cref="TinCatLanBrowser"/> (lan-and-transport.md §3.2, §3.3). A refresh cycle lasts <c>broadcastTimeout</c> ms; a host
/// that did not answer during it is dropped at its end; a new cycle starts when one ends [the remake's own: no caller of the
/// original reaches the client branch of <c>BC_Update</c>, whose own timing would leave a gap between the cycles in which no
/// reply is read]. Beside the original's limited broadcast the query goes to the directed broadcast of each network the
/// machine is in (<see cref="DirectedBroadcasts"/>) [the remake's own]. Threads: the caller's.
/// </summary>
public sealed class LanBrowser : IDisposable
{
    readonly TinCatLanBrowser browser;
    int version;

    /// <summary>
    /// Opens the list and sends the first request. The UDP socket binds <paramref name="listenPort"/> (null:
    /// <c>broadcastPort</c> of <paramref name="ini"/>; 0: a free port, for tests) and queries <paramref name="queryAddress"/>
    /// (null: 255.255.255.255 and the directed broadcasts) on <paramref name="queryPort"/> (null: <c>broadcastPort + 1</c>).
    /// Throws <see cref="SocketException"/> when the port cannot be bound.
    /// </summary>
    public LanBrowser(NetworkIni ini, IPAddress? bindAddress = null, int? listenPort = null, IPAddress? queryAddress = null, int? queryPort = null)
    {
        browser = new TinCatLanBrowser(
            bindAddress,
            listenPort ?? ini.BroadcastPort,
            queryAddress,
            queryPort ?? ini.BroadcastPort + 1,
            ini.BroadcastTimeoutMs,
            extraQueryAddresses: queryAddress is null ? DirectedBroadcasts() : null);
        browser.ServerAdded += _ => version++;
        browser.ServerUpdated += _ => version++;
        browser.ServerRemoved += _ => version++;
        browser.RequestList();
    }

    /// <summary>
    /// The games known now, in the order they were found.
    /// </summary>
    public IReadOnlyList<LanGameInfo> Games => browser.Games;

    /// <summary>
    /// Counts the changes of <see cref="Games"/>: a game found, updated or dropped.
    /// </summary>
    public int Version => version;

    /// <summary>
    /// The UDP port the list listens on.
    /// </summary>
    public int ListenPort => browser.ListenPort;

    /// <summary>
    /// Once per frame: the replies read, a finished cycle swept, the next started.
    /// </summary>
    public void Pump()
    {
        browser.Poll();
        if (!browser.RequestInProgress) browser.RequestList();
    }

    /// <summary>
    /// The query sent again at once (<see cref="TinCatLanBrowser.Requery"/>): a host that opened during the cycle answers now.
    /// </summary>
    public void Refresh() => browser.Requery();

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

    public void Dispose() => browser.Dispose();
}

/// <summary>
/// The address a player types to join a game with its IP (the LAN list's "Join with IP"): <c>&lt;ip&gt;:&lt;port&gt;</c>, an IPv4
/// address in dotted form (TinCat's transport is IPv4 only, lan-and-transport.md §3.3, §3.4) and the host's TCP port.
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
    public static string Format(LanGameInfo info) => $"{info.HostAddress}:{info.GamePort}";
}

/// <summary>
/// The networks this computer is in: the IPv4 address and mask of every interface that is up (loopback aside). A peer is of the
/// local network when its address lies in one of them, or is a loopback address. A LAN host that is not public takes only such
/// peers (<c>core.game.multiplayer.public</c> off) [the remake's own: the original's TinCat server accepts any connection].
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
