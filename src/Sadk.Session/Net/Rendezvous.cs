using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;

namespace Sadk.Session.Net;

/// <summary>
/// Another side of a lobby game as the lobby's rendezvous names it (<c>PEER</c>): its address outside its NAT, its own network
/// addresses, and the relay made for the pair with its token.
/// </summary>
/// <param name="GameId">the lobby game</param>
/// <param name="Nonce">the joiner's meeting</param>
/// <param name="Outside">the other side's address as the lobby sees it</param>
/// <param name="Locals">its own network addresses (two players behind one NAT reach each other there)</param>
/// <param name="Relay">the relay socket for the pair, null when the lobby gives none</param>
/// <param name="Token">the relay's token</param>
public sealed record RendezvousPeer(int GameId, string Nonce, IPEndPoint Outside, IReadOnlyList<IPEndPoint> Locals, IPEndPoint? Relay, string Token);

/// <summary>
/// The lobby's rendezvous as the remake speaks it (sadk-resurrected lobby docs/rendezvous-protocol.md, docs/remake/multiplayer.md §3),
/// over the link's own socket (<see cref="UdpNode.SendRaw"/>), so the addresses it learns and the holes it punches are the link's:
/// <list type="bullet">
/// <item><description>a host registers its socket for its lobby game every few seconds (<see cref="Host"/>); when a joiner meets it, it
/// sends to the joiner's addresses at once (the punch) and binds the pair's relay, so either way in is open when the joiner
/// connects;</description></item>
/// <item><description>a joiner asks for its own outside address (<see cref="Seen"/>) and meets the host (<see cref="Meet"/>); the
/// ladder (<see cref="LadderLink"/>) then punches and connects.</description></item>
/// </list>
/// Pump it once per frame on the thread that owns it; what arrives on the library's thread waits in a queue.
/// </summary>
public sealed class Rendezvous : IDisposable
{
    /// <summary>
    /// The lobby's rendezvous port (the lobby's <c>config.RENDEZVOUS_PORT</c>).
    /// </summary>
    public const int DefaultPort = 7074;

    const double HostEverySeconds = 5, MeetEverySeconds = 1, PunchEverySeconds = 0.25;
    const int MeetTries = 6, PunchTimes = 12;

    readonly UdpNode node;
    readonly ConcurrentQueue<(IPEndPoint From, string Text)> inbox = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<(RendezvousPeer Peer, int Left, double Next)> punching = new();
    readonly Queue<RendezvousPeer> met = new();
    int? hostGame;
    IReadOnlyList<IPEndPoint> locals = Array.Empty<IPEndPoint>();
    double nextHost, nextMeet, nextEcho;
    int meetGame, meetTries, echoTries;
    string? meetNonce, echoNonce;

    /// <param name="node">the link's socket</param>
    /// <param name="server">the lobby's rendezvous</param>
    public Rendezvous(UdpNode node, IPEndPoint server)
    {
        this.node = node;
        Server = server;
        node.Raw += OnRaw;
    }

    public IPEndPoint Server { get; }

    /// <summary>
    /// This side's address as the lobby sees it, once the lobby answered (<c>SEEN</c> or <c>HOSTED</c>).
    /// </summary>
    public IPEndPoint? Seen { get; private set; }

    /// <summary>
    /// Why the lobby turned a meeting down (<c>login</c>, <c>nohost</c>, or no answer), else null.
    /// </summary>
    public string? Refused { get; private set; }

    /// <summary>
    /// The host's side as a joiner met it, null before.
    /// </summary>
    public RendezvousPeer? Host { get; private set; }

    /// <summary>
    /// A host registers its socket for the lobby game, and keeps registering it while it pumps.
    /// </summary>
    public void Register(int gameId, IReadOnlyList<IPEndPoint> ownAddresses)
    {
        hostGame = gameId;
        locals = ownAddresses;
        nextHost = 0;
    }

    /// <summary>
    /// A joiner meets the host of the lobby game; the answer comes as <see cref="Host"/> or <see cref="Refused"/>.
    /// </summary>
    public void Meet(int gameId, IReadOnlyList<IPEndPoint> ownAddresses)
    {
        meetGame = gameId;
        locals = ownAddresses;
        meetNonce = Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()[..6]);
        meetTries = 0;
        nextMeet = 0;
        Host = null;
        Refused = null;
        Echo();
    }

    /// <summary>
    /// Asks the lobby for this side's outside address (<see cref="Seen"/>).
    /// </summary>
    public void Echo()
    {
        echoNonce = Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()[..6]);
        echoTries = 0;
        nextEcho = 0;
    }

    /// <summary>
    /// The joiners a host met since the last call (each has been punched toward and its relay bound).
    /// </summary>
    public bool TryTakePeer(out RendezvousPeer peer) => met.TryDequeue(out peer!);

    /// <summary>
    /// Sends to the other side's addresses from the link's socket for a while, so this side's NAT lets its datagrams in; with the pair's
    /// relay, binds it too.
    /// </summary>
    public void Punch(RendezvousPeer peer)
    {
        punching.RemoveAll(p => p.Peer.Nonce == peer.Nonce && p.Peer.GameId == peer.GameId);
        punching.Add((peer, PunchTimes, 0));
    }

    public void Pump()
    {
        double now = clock.Elapsed.TotalSeconds;
        while (inbox.TryDequeue(out var m)) Handle(m.From, m.Text);
        if (hostGame is { } game && now >= nextHost)
        {
            nextHost = now + HostEverySeconds;
            node.SendRaw(Server, $"{NodeLayer.RawPrefix}HOST {game} {Format(locals)}");
        }
        if (meetNonce is { } nonce && Host is null && Refused is null && now >= nextMeet)
        {
            if (meetTries++ >= MeetTries) Refused = "the lobby's rendezvous does not answer";
            else
            {
                nextMeet = now + MeetEverySeconds;
                node.SendRaw(Server, $"{NodeLayer.RawPrefix}MEET {meetGame} {nonce} {Format(locals)}");
            }
        }
        if (echoNonce is { } echo && Seen is null && echoTries < MeetTries && now >= nextEcho)
        {
            echoTries++;
            nextEcho = now + MeetEverySeconds;
            node.SendRaw(Server, $"{NodeLayer.RawPrefix}ECHO {echo}");
        }
        for (int i = 0; i < punching.Count; i++)
        {
            var (peer, left, next) = punching[i];
            if (now < next) continue;
            foreach (var to in peer.Locals.Prepend(peer.Outside))
                node.SendRaw(to, $"{NodeLayer.RawPrefix}PUNCH {peer.Nonce}");
            if (peer.Relay is { } relay) node.SendRaw(relay, $"{NodeLayer.RawPrefix}BIND {peer.Token}");
            punching[i] = (peer, left - 1, now + PunchEverySeconds);
        }
        punching.RemoveAll(p => p.Left <= 0);
    }

    void OnRaw(IPEndPoint from, byte[] data)
    {
        if (!from.Equals(Server)) return;   // a peer's punch only opens the way; nothing to read in it
        inbox.Enqueue((from, System.Text.Encoding.ASCII.GetString(data)));
    }

    void Handle(IPEndPoint from, string text)
    {
        var w = text[NodeLayer.RawPrefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length == 0) return;
        switch (w[0])
        {
            case "SEEN" when w.Length == 3 && w[1] == echoNonce && TryEndPoint(w[2], out var seen):
                Seen = seen;
                break;
            case "HOSTED" when w.Length == 3 && TryEndPoint(w[2], out var hosted):
                Seen = hosted;
                break;
            case "REFUSED" when w.Length == 4 && w[2] == meetNonce:
                Refused = w[3];
                break;
            case "PEER" when w.Length == 7 && int.TryParse(w[1], NumberStyles.None, CultureInfo.InvariantCulture, out int game)
                             && TryEndPoint(w[3], out var outside):
                var peer = new RendezvousPeer(game, w[2], outside, ParseList(w[4]), TryEndPoint(w[5], out var relay) ? relay : null, w[6] == "-" ? "" : w[6]);
                // a joiner's meeting with the host, or (at the host) a joiner who met it: punched toward either way
                if (w[2] == meetNonce && game == meetGame) Host = peer;
                else if (game == hostGame) met.Enqueue(peer);
                else break;
                Punch(peer);
                break;
        }
    }

    static string Format(IReadOnlyList<IPEndPoint> list) =>
        list.Count == 0 ? "-" : string.Join(',', list.Take(8).Select(e => $"{e.Address}:{e.Port}"));

    static IReadOnlyList<IPEndPoint> ParseList(string text) =>
        text == "-" ? Array.Empty<IPEndPoint>() : text.Split(',').Select(t => TryEndPoint(t, out var e) ? e : null).OfType<IPEndPoint>().ToList();

    static bool TryEndPoint(string text, out IPEndPoint endPoint) => IPEndPoint.TryParse(text, out endPoint!) && endPoint.Port > 0;

    /// <summary>
    /// The network addresses of this machine with a port: what a side tells the lobby as its own (IPv4, not the loopback).
    /// </summary>
    public static IReadOnlyList<IPEndPoint> OwnAddresses(int port) =>
        LanNetworks.LocalSubnets().Select(n => new IPEndPoint(n.Address, port)).Where(e => !IPAddress.IsLoopback(e.Address)).Take(8).ToList();

    public void Dispose() => node.Raw -= OnRaw;
}

/// <summary>
/// The ways a joiner tries to reach a lobby game's host, in order (docs/remake/multiplayer.md §3).
/// </summary>
[Flags]
public enum LadderRungs
{
    /// <summary>
    /// The address the lobby lists: the host's port mapped by UPnP or forwarded by hand.
    /// </summary>
    Direct = 1,

    /// <summary>
    /// Hole punching through the lobby's rendezvous: the host's own network addresses when both sit behind one NAT, else its outside
    /// address.
    /// </summary>
    Punched = 2,

    /// <summary>
    /// The lobby's relay for the pair.
    /// </summary>
    Relayed = 4,

    All = Direct | Punched | Relayed,
}

/// <summary>
/// A joiner's link to a lobby game's host that climbs the connection ladder (docs/remake/multiplayer.md §3): direct, then punched
/// through the lobby's rendezvous, then through the lobby's relay; the first that connects wins. It is a <see cref="UdpLink"/> to the
/// session: what fails on a rung stays inside, and only when every rung failed does the session hear that the host was reached by no
/// way. The meeting at the rendezvous starts at once, beside the direct try, so the punch is ready when the direct try gives up.
/// </summary>
public sealed class LadderLink : IRejoinLink
{
    /// <summary>
    /// How long one rung tries before the next; a direct try fails fast when nothing answers.
    /// </summary>
    public static double RungSeconds { get; set; } = 4;

    readonly UdpLink link;
    readonly Rendezvous? rendezvous;
    readonly LadderRungs rungs;
    readonly Queue<NetLinkEvent> held = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<string> failures = new();
    readonly List<(LinkPath Path, IPEndPoint To)> plan = new();
    (LinkPath Path, IPEndPoint To)? trying;
    int step;
    double stepEnds;
    bool connected, gaveUp, planned, awaiting;

    LadderLink(UdpLink link, IPEndPoint? direct, Rendezvous? rendezvous, LadderRungs rungs)
    {
        this.link = link;
        this.rendezvous = rendezvous;
        this.rungs = rendezvous is null ? rungs & LadderRungs.Direct : rungs;
        if (direct is not null && (rungs & LadderRungs.Direct) != 0) plan.Add((LinkPath.Direct, direct));
        TryFrom(0);
    }

    /// <summary>
    /// A joiner's link to a lobby game on a new socket.
    /// </summary>
    /// <param name="direct">the address the lobby lists for the game, null for none</param>
    /// <param name="rendezvousServer">the lobby's rendezvous, null to try only the direct way</param>
    /// <param name="gameId">the lobby game</param>
    /// <param name="hello">what the joiner says of itself; the path is the rung's</param>
    /// <param name="options">the socket's settings</param>
    /// <param name="rungs">the rungs to try (a test or <c>--ladder</c> leaves some out)</param>
    public static LadderLink Connect(IPEndPoint? direct, IPEndPoint? rendezvousServer, int gameId, UdpHello? hello = null, UdpNodeOptions? options = null,
        LadderRungs rungs = LadderRungs.All)
    {
        var node = UdpNode.Open(IPAddress.Any, 0, options);
        var own = Rendezvous.OwnAddresses(node.Port);
        var link = UdpLink.ClientOn(node, (hello ?? new UdpHello(LinkPath.Direct)) with { LocalEndPoints = own });
        Rendezvous? rendezvous = null;
        if (rendezvousServer is not null && (rungs & (LadderRungs.Punched | LadderRungs.Relayed)) != 0)
        {
            rendezvous = new Rendezvous(node, rendezvousServer);
            rendezvous.Meet(gameId, own);
        }
        return new LadderLink(link, direct, rendezvous, rungs);
    }

    /// <summary>
    /// The way the link came in, <see cref="LinkPath.Unknown"/> while it climbs.
    /// </summary>
    public LinkPath Path { get; private set; } = LinkPath.Unknown;

    /// <summary>
    /// What each failed rung said, in order.
    /// </summary>
    public IReadOnlyList<string> Failures => failures;

    public UdpLink Link => link;

    // tries the rung at index on; the rendezvous' rungs join the plan once the meeting answered, until then the ladder waits
    void TryFrom(int index)
    {
        step = index;
        while (true)
        {
            if (step < plan.Count)
            {
                awaiting = false;
                trying = plan[step];
                stepEnds = clock.Elapsed.TotalSeconds + RungSeconds;
                link.ConnectTo(plan[step].To, plan[step].Path);
                return;
            }
            if (!planned && rendezvous is not null)
            {
                if (rendezvous.Host is null && rendezvous.Refused is null)
                {
                    awaiting = true;
                    return;
                }
                planned = true;
                if (rendezvous.Host is { } host)
                {
                    if ((rungs & LadderRungs.Punched) != 0)
                    {
                        // behind one NAT the host's own addresses, else its outside one
                        bool sameNat = rendezvous.Seen is { } seen && seen.Address.Equals(host.Outside.Address);
                        foreach (var to in sameNat ? host.Locals.Append(host.Outside) : new[] { host.Outside })
                            plan.Add((LinkPath.Punched, to));
                    }
                    if ((rungs & LadderRungs.Relayed) != 0 && host.Relay is { } relay) plan.Add((LinkPath.Relayed, relay));
                }
                else failures.Add($"rendezvous: {rendezvous.Refused}");
                continue;
            }
            awaiting = false;
            gaveUp = true;
            held.Enqueue(new NetLinkEvent(NetLinkEventKind.Disconnected, NetIds.Host,
                Reason: $"the host was reached by no way ({(failures.Count == 0 ? "nothing to try" : string.Join("; ", failures))})"));
            return;
        }
    }

    void Climb()
    {
        rendezvous?.Pump();
        if (connected || gaveUp) return;
        if (awaiting) TryFrom(step);
        else if (clock.Elapsed.TotalSeconds >= stepEnds)
        {
            failures.Add($"{plan[step].Path} {plan[step].To}: no answer within {RungSeconds:0.#} s");
            TryFrom(step + 1);
        }
    }

    public bool TryReceive(out NetLinkEvent e)
    {
        Climb();
        if (held.TryDequeue(out e)) return true;
        while (link.TryReceive(out e))
        {
            if (connected || gaveUp) return true;
            if (e.Kind == NetLinkEventKind.Connected)
            {
                // the rung under way; one given up for slowness that answered after all counts as well
                connected = true;
                Path = trying?.Path ?? LinkPath.Unknown;
                return true;
            }
            if (e.Kind == NetLinkEventKind.Disconnected)
            {
                if (!awaiting && trying is { } t)
                {
                    failures.Add($"{t.Path} {t.To}: {e.Reason}");
                    TryFrom(step + 1);
                }
                if (held.TryDequeue(out e)) return true;
                continue;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// The match of the ladder's link (<see cref="UdpLink.Match"/>): the ways back it carries name it.
    /// </summary>
    public Guid Match
    {
        get => link.Match;
        set => link.Match = value;
    }

    public IPEndPoint? HostEndPoint => link.HostEndPoint;
    public LinkPath HostPath => link.HostPath;
    public IPEndPoint? OutsideEndPoint => link.OutsideEndPoint;

    /// <summary>
    /// Comes back to a host on the ladder's socket; the ladder has climbed, so its outcome reaches the session as it is.
    /// </summary>
    public void Rejoin(IPEndPoint host, LinkPath path)
    {
        connected = true;
        rendezvous?.Dispose();
        link.Rejoin(host, path);
    }

    public INetLink BecomeHost()
    {
        rendezvous?.Dispose();
        return link.BecomeHost();
    }

    public bool IsHost => false;
    public uint LocalId => link.LocalId;
    public IReadOnlyCollection<uint> Users => link.Users;
    public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data) => link.Send(to, channel, data);
    public void Disconnect(uint user) => link.Disconnect(user);
    public void CloseSession() => link.CloseSession();
    public int LatencyMs(uint user) => link.LatencyMs(user);
    public void Ping() => link.Ping();

    public void Dispose()
    {
        rendezvous?.Dispose();
        link.Dispose();
    }
}
