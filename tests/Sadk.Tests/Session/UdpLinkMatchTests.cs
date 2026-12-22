using System.Buffers.Binary;
using System.Net;
using LiteNetLib;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// The UDP link's ways back name their match (docs/remake/multiplayer.md §5 "The way back"; <see cref="IRejoinLink.Match"/>,
/// <see cref="IHostLink.Match"/>): a new host's try is answered only by a host of its match, a player's return is taken only by one,
/// and an answer that names another match or none, or one that comes after the host gave way, reports nothing. A plain join in the
/// room names nothing and is taken as before. Each link here runs on 127.0.0.1; a host of an earlier protocol, which takes every
/// connection and greets without a match, is a bare LiteNetLib manager.
/// </summary>
public sealed class UdpLinkMatchTests
{
    static readonly UdpNodeOptions Fast = new() { DisconnectTimeoutMs = 800, PingIntervalMs = 100, MaxConnectAttempts = 4, ReconnectDelayMs = 100 };

    static readonly Guid Ours = Guid.Parse("11111111-2222-3333-4444-555555555555");
    static readonly Guid Theirs = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");

    static UdpLink Host(Guid match)
    {
        var link = UdpLink.Listen(IPAddress.Loopback, 0, Fast);
        link.Match = match;
        return link;
    }

    static IPEndPoint At(int port) => new(IPAddress.Loopback, port);

    // the reports of a link within the time, the hosts' own queues drained beside it (a host link reports its connections)
    static List<NetLinkEvent> Reports(INetLink link, double seconds, params INetLink[] others)
    {
        var got = new List<NetLinkEvent>();
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            while (link.TryReceive(out var e)) got.Add(e);
            foreach (var o in others) while (o.TryReceive(out _)) { }
            Thread.Sleep(5);
        }
        return got;
    }

    // the first report of a kind within the time, null when none came
    static NetLinkEvent? First(INetLink link, NetLinkEventKind kind, double seconds, params INetLink[] others)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            while (link.TryReceive(out var e)) if (e.Kind == kind) return e;
            foreach (var o in others) while (o.TryReceive(out _)) { }
            Thread.Sleep(5);
        }
        return null;
    }

    [Fact]
    public void ATryIsAnsweredOnlyByAHostOfItsMatch()
    {
        using var same = Host(Ours);
        using var other = Host(Theirs);
        using var prober = Host(Ours);
        prober.Probe(At(other.Port), LinkPath.Lan);
        prober.Probe(At(same.Port), LinkPath.Lan);
        var found = Reports(prober, 2.0, same, other).Where(e => e.Kind == NetLinkEventKind.HostFound).Select(e => e.Reason).ToList();
        Assert.Equal(new[] { At(same.Port).ToString() }, found);
    }

    [Fact]
    public void AReturnIsTakenOnlyByAHostOfItsMatch()
    {
        using var other = Host(Theirs);
        using var refused = UdpLink.ClientOn(UdpNode.Open(IPAddress.Loopback, 0, Fast), new UdpHello(LinkPath.Lan));
        refused.Match = Ours;
        refused.Rejoin(At(other.Port), LinkPath.Lan);
        var ended = First(refused, NetLinkEventKind.Disconnected, 3.0, other);
        Assert.NotNull(ended);
        Assert.Equal(NetIds.None, refused.LocalId);

        using var same = Host(Ours);
        using var back = UdpLink.ClientOn(UdpNode.Open(IPAddress.Loopback, 0, Fast), new UdpHello(LinkPath.Lan));
        back.Match = Ours;
        back.Rejoin(At(same.Port), LinkPath.Lan);
        Assert.NotNull(First(back, NetLinkEventKind.Connected, 3.0, same));
        Assert.NotEqual(NetIds.None, back.LocalId);
    }

    [Fact]
    public void AJoinInTheRoomNamesNoMatchAndIsTaken()
    {
        using var host = Host(Ours);
        using var joiner = UdpLink.Connect(At(host.Port), new UdpHello(LinkPath.Lan), Fast);
        Assert.NotNull(First(joiner, NetLinkEventKind.Connected, 3.0, host));
    }

    [Fact]
    public void AHostOfAnEarlierProtocolAnswersNoTryAndTakesNoReturn()
    {
        using var old = new GreetingHost(greetingMatch: null);
        using var prober = Host(Ours);
        prober.Probe(At(old.Port), LinkPath.Lan);
        Assert.Null(First(prober, NetLinkEventKind.HostFound, 1.5));
        Assert.True(old.Greeted > 0, "the old host took the try and greeted it");

        using var client = UdpLink.ClientOn(UdpNode.Open(IPAddress.Loopback, 0, Fast), new UdpHello(LinkPath.Lan));
        client.Match = Ours;
        client.Rejoin(At(old.Port), LinkPath.Lan);
        var ended = First(client, NetLinkEventKind.Disconnected, 3.0);
        Assert.NotNull(ended);
        Assert.Contains("another match", ended.Value.Reason);
        Assert.Equal(NetIds.None, client.LocalId);
    }

    [Fact]
    public void AGreetingOfAnotherMatchAnswersNoTry()
    {
        using var forged = new GreetingHost(greetingMatch: Theirs);
        using var prober = Host(Ours);
        prober.Probe(At(forged.Port), LinkPath.Lan);
        Assert.Null(First(prober, NetLinkEventKind.HostFound, 1.5));
        Assert.True(forged.Greeted > 0, "the host took the try and greeted it");
    }

    [Fact]
    public void AnAnswerAfterTheHostGaveWayReportsNothing()
    {
        using var late = new GreetingHost(greetingMatch: Ours, greetLater: true);
        var prober = Host(Ours);
        prober.Probe(At(late.Port), LinkPath.Lan);
        Assert.True(SpinWait.SpinUntil(() => late.Connections > 0, 3000), "the try did not reach the host");
        // the host gives way before the answer comes; the answer then reaches the player's link on the same socket
        using var client = prober.BecomeClient();
        late.GreetNow();
        var reports = Reports(client, 1.0).Concat(Reports(prober, 0.1)).ToList();
        Assert.DoesNotContain(reports, e => e.Kind is NetLinkEventKind.HostFound or NetLinkEventKind.Connected);
        Assert.Equal(NetIds.None, client.LocalId);
    }

    /// <summary>
    /// A host that takes every connection request, as a host of an earlier protocol did, and greets with the greeting of the UDP link:
    /// without a match (<c>greetingMatch</c> null, the greeting of protocol 7) or naming one. <c>greetLater</c>: the greeting waits
    /// for <see cref="GreetNow"/>.
    /// </summary>
    sealed class GreetingHost : IDisposable
    {
        readonly EventBasedNetListener listener = new();
        readonly NetManager manager;
        readonly List<NetPeer> waiting = new();
        readonly Guid? greetingMatch;
        int greeted, connections;

        public GreetingHost(Guid? greetingMatch, bool greetLater = false)
        {
            this.greetingMatch = greetingMatch;
            manager = new NetManager(listener) { UnsyncedEvents = true, ChannelsCount = 3, IPv6Enabled = false, UpdateTime = 5, DisconnectTimeout = 800 };
            listener.ConnectionRequestEvent += r => r.Accept();
            listener.PeerConnectedEvent += p =>
            {
                Interlocked.Increment(ref connections);
                if (greetLater) lock (waiting) waiting.Add(p);
                else Greet(p);
            };
            Assert.True(manager.Start(IPAddress.Loopback, IPAddress.IPv6None, 0));
        }

        public int Port => manager.LocalPort;
        public int Greeted => Volatile.Read(ref greeted);
        public int Connections => Volatile.Read(ref connections);

        public void GreetNow()
        {
            lock (waiting)
            {
                foreach (var p in waiting) Greet(p);
                waiting.Clear();
            }
        }

        void Greet(NetPeer peer)
        {
            var frame = new byte[11 + (greetingMatch is null ? 0 : 16)];
            frame[0] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), 7);
            IPAddress.Loopback.GetAddressBytes().CopyTo(frame, 5);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(9), (ushort)peer.Port);
            greetingMatch?.TryWriteBytes(frame.AsSpan(11));
            peer.Send(frame, 0, DeliveryMethod.ReliableOrdered);
            manager.TriggerUpdate();
            Interlocked.Increment(ref greeted);
        }

        public void Dispose() => manager.Stop(true);
    }

    /// <summary>
    /// The match's identity on the session's wire (protocol 8, the description's remake part): the host that opens a room or a
    /// session from a setup draws it, every player holds the host's, the session binds its link to it, and every room draws its
    /// own.
    /// </summary>
    [Fact]
    public void EveryPlayerHoldsTheHostsMatchAndEveryRoomDrawsItsOwn()
    {
        var commands = new Sadk.Engine.Simulation.CommandRegistry();
        var hub = new LoopbackHub();
        using var room = NetSession.HostRoom(hub.Host(), commands, new NetSessionOptions { Name = "Host", PingSeconds = null }, "map", NetGuid.Empty, 2);
        using var guest = NetSession.Join(hub.Join(), commands, new NetSessionOptions { Name = "Ada", PingSeconds = null });
        for (int i = 0; i < 400 && guest.LocalSlot < 0; i++) { room.Pump(); guest.Pump(); }
        Assert.True(room.MatchId.IsValid);
        Assert.Equal(room.MatchId, guest.MatchId);
        Assert.Equal(room.MatchId, guest.Description.MatchId);

        using var other = NetSession.HostRoom(new LoopbackHub().Host(), commands, new NetSessionOptions { Name = "Other", PingSeconds = null }, "map", NetGuid.Empty, 2);
        Assert.True(other.MatchId.IsValid);
        Assert.NotEqual(room.MatchId, other.MatchId);

        // the UDP link the session runs on names the session's match
        using var udp = UdpLink.Listen(IPAddress.Loopback, 0);
        using var onUdp = NetSession.HostRoom(udp, commands, new NetSessionOptions { Name = "Udp", PingSeconds = null }, "map", NetGuid.Empty, 2);
        Assert.Equal(onUdp.MatchId.Value, udp.Match);
    }
}
