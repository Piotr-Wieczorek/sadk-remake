using System.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Session;

/// <summary>
/// The match transport over UDP (<see cref="UdpLink"/>, docs/remake/multiplayer.md §2) on <c>127.0.0.1</c>: the star's
/// routing with the sender bound to its connection, the channels, lockstep sessions over a clean and a lossy network
/// (<see cref="NodeLayer"/>), the join gates, and a peer that vanishes without a word.
/// </summary>
public sealed class UdpLockstepTests
{
    static readonly SimulationCatalog TestCatalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    sealed class Peer(string name, UdpLink link, NetSession session) : IDisposable
    {
        public readonly string Name = name;
        public readonly UdpLink Link = link;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public bool Stopped;

        public void Dispose()
        {
            Session.Shutdown();
            Link.Dispose();
        }
    }

    static IPEndPoint Loopback(int port) => new(IPAddress.Loopback, port);

    static List<NetLinkEvent> Drain(INetLink link, Func<List<NetLinkEvent>, bool> done, int timeoutMs = 15_000)
    {
        var got = new List<NetLinkEvent>();
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done(got))
        {
            while (link.TryReceive(out var e)) got.Add(e);
            if (!done(got)) Thread.Sleep(2);
        }
        return got;
    }

    /// <summary>
    /// The reports of <paramref name="link"/> until <paramref name="done"/> holds; fails naming <paramref name="what"/> and what
    /// arrived.
    /// </summary>
    static List<NetLinkEvent> Await(INetLink link, string what, Func<List<NetLinkEvent>, bool> done)
    {
        var got = Drain(link, done);
        Assert.True(done(got), $"{what}: got {string.Join(", ", got.Select(e => $"{e.Kind} {e.From:x} {e.Channel} {e.Data?.Length}"))}");
        return got;
    }

    static List<NetLinkEvent> Await(INetLink link, string what, NetLinkEventKind kind, int count = 1) =>
        Await(link, what, g => g.Count(e => e.Kind == kind) >= count);

    [Fact]
    public void LinkGreetsRoutesAndBindsTheSender()
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0);
        using var a = UdpLink.Connect(Loopback(host.Port), new UdpHello(LinkPath.Lan, LocalEndPoints: new[] { new IPEndPoint(IPAddress.Parse("10.1.2.3"), 4567) }));
        using var b = UdpLink.Connect(Loopback(host.Port));
        Await(a, "a greeted", NetLinkEventKind.Connected);
        Await(b, "b greeted", NetLinkEventKind.Connected);
        // a's and b's connections; a client of another test that still retries a port the system gave this host meanwhile may come and
        // go beside them
        Await(host, "the host's two connections", g => new[] { a.LocalId, b.LocalId }.All(id => g.Any(e => e.Kind == NetLinkEventKind.Connected && e.From == id)));
        Assert.NotEqual(a.LocalId, b.LocalId);
        Assert.Contains(a.LocalId, host.Users);
        Assert.Contains(b.LocalId, host.Users);
        Assert.Equal(a.Port, a.OutsideEndPoint!.Port);

        var info = host.PeerOf(a.LocalId)!;
        Assert.Equal(LinkPath.Lan, info.Path);
        Assert.Equal(new IPEndPoint(IPAddress.Parse("10.1.2.3"), 4567), Assert.Single(info.LocalEndPoints));

        // a client's message to everyone reaches the host and the other client, with the sender bound to the connection
        a.Send(NetIds.All, NetChannel.Immediate, new byte[] { 1, 2, 3 });
        var atHost = Await(host, "a's message at the host", NetLinkEventKind.Received);
        var atB = Await(b, "a's message relayed to b", NetLinkEventKind.Received);
        Assert.Equal(a.LocalId, Assert.Single(atHost, e => e.Kind == NetLinkEventKind.Received).From);
        var relayed = Assert.Single(atB, e => e.Kind == NetLinkEventKind.Received);
        Assert.Equal(a.LocalId, relayed.From);
        Assert.Equal(new byte[] { 1, 2, 3 }, relayed.Data);
        Assert.DoesNotContain(Drain(a, g => false, 100), e => e.Kind == NetLinkEventKind.Received);

        // to one client through the host; the file channel keeps its own lane
        b.Send(a.LocalId, NetChannel.File, new byte[] { 9 });
        var file = Assert.Single(Await(a, "b's file message at a", NetLinkEventKind.Received), e => e.Kind == NetLinkEventKind.Received);
        Assert.Equal((b.LocalId, NetChannel.File), (file.From, file.Channel));

        // the order of the session's channels among each other is the order they were sent in
        for (int i = 0; i < 50; i++)
            host.Send(a.LocalId, i % 2 == 0 ? NetChannel.MergedPackage : NetChannel.Immediate, new[] { (byte)i });
        var ordered = Await(a, "fifty ordered messages", NetLinkEventKind.Received, 50);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => (byte)i), ordered.Where(e => e.Kind == NetLinkEventKind.Received).Select(e => e.Data![0]));

        // a large message is split and joined again
        var big = Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7)).ToArray();
        host.Send(b.LocalId, NetChannel.File, big);
        var bigAtB = Assert.Single(Await(b, "the large message", NetLinkEventKind.Received), e => e.Kind == NetLinkEventKind.Received);
        Assert.Equal(big, bigAtB.Data);

        // the host drops a client: both ends report it
        host.Disconnect(b.LocalId);
        Assert.Contains(Await(host, "b's end at the host", NetLinkEventKind.Disconnected), e => e.Kind == NetLinkEventKind.Disconnected && e.From != a.LocalId);
        Await(b, "b's own end", NetLinkEventKind.Disconnected);
        Assert.Equal(NetIds.None, b.LocalId);
    }

    [Fact]
    public void ClosedRoomTakesOnlyRejoinsAndFilterRefusesStrangers()
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0);
        host.CloseSession();
        using var stranger = UdpLink.Connect(Loopback(host.Port));
        Await(stranger, "a stranger refused", NetLinkEventKind.Disconnected);
        using var back = UdpLink.Connect(Loopback(host.Port), new UdpHello(LinkPath.Lan, Rejoin: true));
        Await(back, "a returning player greeted", NetLinkEventKind.Connected);

        using var refusing = UdpLink.Listen(IPAddress.Loopback, 0, acceptRemote: _ => false);
        using var refused = UdpLink.Connect(Loopback(refusing.Port));
        Await(refused, "a peer the filter refuses", NetLinkEventKind.Disconnected);
    }

    static MatchSetup TestSetup(int humans)
    {
        var slots = new MatchSlot[MatchSetup.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i < humans ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot();
        return new MatchSetup { Players = Enumerable.Range(0, humans).ToArray(), Slots = slots };
    }

    static void PumpUntil(IReadOnlyList<Peer> peers, Func<bool> done, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var p in peers) p.Session.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the UDP session did not reach the expected state in time");
    }

    static Peer[] StartTestMatch(int humans, NetSessionOptions options, UdpNodeOptions? network = null, LoadedMap? map = null, SimulationCatalog? catalog = null, MatchSetup? setup = null)
    {
        catalog ??= TestCatalog;
        var hostLink = UdpLink.Listen(IPAddress.Loopback, 0, network);
        var peers = new List<Peer>
        {
            new("host", hostLink, NetSession.Host(hostLink, catalog.Commands, options with { Name = "host" }, setup ?? TestSetup(humans), Array.Empty<(string, string)>())),
        };
        for (int i = 1; i < humans; i++)
        {
            var link = UdpLink.Connect(Loopback(hostLink.Port), options: network);
            peers.Add(new Peer($"join{i}", link, NetSession.Join(link, catalog.Commands, options with { Name = $"join{i}", Guid = NetGuid.New() })));
        }
        var all = peers.ToArray();
        PumpUntil(all, () => all.Skip(1).All(p => p.Session.LocalSlot >= 0) && all[0].Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == humans);
        Assert.True(all[0].Session.StartLoading());
        PumpUntil(all, () => all.All(p => p.Session.LoadingRequested));
        foreach (var p in all)
        {
            p.World = map is null
                ? new World(catalog, p.Session.LocalSetup, new WorldInputs { MatchSettings = p.Session.MatchSettings })
                : new World(catalog, p.Session.LocalSetup, new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = p.Session.MatchSettings });
            double interval = map is null ? SimKit.Options().TickInterval : p.World.System<VillageSystem>().GameConfig.GameSpeed;
            p.Host = new SimHost(p.World, p.Session, SimKit.Options(interval) with { LocalPlayer = p.Session.LocalPlayer });
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
        }
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return all;
    }

    /// <summary>
    /// Steps the peers until each reached <paramref name="targetTick"/>; fails when no peer ran a tick for
    /// <paramref name="stallMs"/>.
    /// </summary>
    static void Run(Peer[] peers, int targetTick, Action<Peer, int>? beforeStep = null, int stallMs = 20_000)
    {
        // the limit follows the machine: the run counts as stuck only when no peer ran a tick for stallMs, so a slow (capped)
        // processor runs the match to its end; a run that keeps going without end stops at the ceiling
        var ceiling = DateTime.UtcNow.AddMilliseconds(Math.Max(stallMs, RunCeilingMs));
        var lastTick = DateTime.UtcNow;
        long ticks = peers.Sum(p => (long)p.World!.Tick);
        while (DateTime.UtcNow < ceiling && (DateTime.UtcNow - lastTick).TotalMilliseconds < stallMs)
        {
            bool allDone = true;
            foreach (var p in peers)
            {
                if (p.Stopped || p.World!.Tick >= targetTick) continue;
                allDone = false;
                beforeStep?.Invoke(p, p.World.Tick);
                p.Host!.Step(1);
            }
            if (allDone) return;
            long now = peers.Sum(p => (long)p.World!.Tick);
            if (now != ticks) (ticks, lastTick) = (now, DateTime.UtcNow);
            if (peers.All(p => p.Stopped || p.World!.Tick >= targetTick || !string.IsNullOrEmpty(p.Session.Waiting)))
                Thread.Sleep(1);
        }
        Assert.Fail($"UDP peers did not reach tick {targetTick} ({((DateTime.UtcNow - lastTick).TotalMilliseconds >= stallMs ? $"no tick for {stallMs / 1000} s" : "the ceiling")}): " +
                    $"{string.Join(", ", peers.Select(p => $"{p.Name}@{p.World?.Tick} ({p.Session.Waiting})"))}");
    }

    // the longest a run may take while its peers keep ticking
    const int RunCeilingMs = 15 * 60_000;

    static void AssertInSync(Peer[] peers)
    {
        foreach (var p in peers.Skip(1))
        {
            Assert.Equal(peers[0].Host!.Log.Checksums, p.Host!.Log.Checksums);
            Assert.Equal(peers[0].World!.ComputeStateHash(), p.World!.ComputeStateHash());
        }
        Assert.All(peers, p => Assert.True(p.Session.InSync, p.Session.ChecksumReport));
    }

    [Fact]
    public void ThreePlayersStayInSyncAndAdaptTheNetTickLength()
    {
        var peers = StartTestMatch(3, new NetSessionOptions { PingSeconds = 0.05 });
        try
        {
            var sent = new HashSet<(string, int)>();
            Run(peers, 150, (p, tick) =>
            {
                // a refused step comes back with the same tick: each note once
                if (tick is 10 or 60 or 61 && sent.Add((p.Name, tick))) Assert.True(p.Host!.Submit(new Note(Array.IndexOf(peers, p) * 1000 + tick)).Queued);
                if (tick == 30) Thread.Sleep(60);
            });
            // the pings come by the clock, the ticks as fast as the machine runs them: on until enough pings were answered
            for (int target = 230; target <= 4000 && peers.Any(p => p.World!.Session.NetTickLength != 1); target += 80) Run(peers, target);
            AssertInSync(peers);
            Assert.Equal(9, peers[0].World!.System<Recorder>().Journal.Count(j => j.StartsWith("note", StringComparison.Ordinal)));
            Assert.All(peers, p => Assert.Equal(1, p.World!.Session.NetTickLength));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void FifteenPercentLossChangesNothingButTheSpeed()
    {
        var network = new UdpNodeOptions { LossPercent = 15, LossSeed = 4711 };
        var peers = StartTestMatch(2, new NetSessionOptions { PingSeconds = null }, network);
        try
        {
            var sent = new HashSet<(string, int)>();
            Run(peers, 600, (p, tick) =>
            {
                if (tick % 37 == 0 && sent.Add((p.Name, tick))) Assert.True(p.Host!.Submit(new Note(Array.IndexOf(peers, p) * 10_000 + tick)).Queued);
            }, stallMs: 30_000);
            AssertInSync(peers);
            var (seen, dropped) = peers[0].Link.Node.Loss!.Counts;
            Assert.True(dropped > 0 && seen > dropped, $"{dropped} of {seen} dropped");
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Fact]
    public void JoinGatesRefuseOverUdp()
    {
        using var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
        var hostSession = NetSession.Host(hostLink, TestCatalog.Commands, new NetSessionOptions { Name = "host", ContentHash = 7, Password = "secret", PingSeconds = null }, TestSetup(2), Array.Empty<(string, string)>());
        var held = new List<(UdpLink, NetSession)>();
        try
        {
            string TryJoin(NetSessionOptions opts, bool keep = false)
            {
                var link = UdpLink.Connect(Loopback(hostLink.Port));
                var client = NetSession.Join(link, TestCatalog.Commands, opts);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && client.State != NetSessionState.None && client.LocalSlot < 0)
                {
                    hostSession.Pump();
                    client.Pump();
                    Thread.Sleep(2);
                }
                string outcome = client.State == NetSessionState.None ? client.Failure! : "joined";
                if (keep && outcome == "joined") held.Add((link, client));
                else
                {
                    client.Shutdown();
                    link.Dispose();
                }
                return outcome;
            }

            Assert.Equal("!PASSWORD_MISMATCH", TryJoin(new NetSessionOptions { Name = "j", ContentHash = 7, Password = "nope", PingSeconds = null }));
            Assert.Equal("!CHECKSUM MISMATCH", TryJoin(new NetSessionOptions { Name = "j", ContentHash = 8, Password = "secret", PingSeconds = null }));
            Assert.Equal("joined", TryJoin(new NetSessionOptions { Name = "j", ContentHash = 7, Password = "secret", PingSeconds = null }, keep: true));
            Assert.Equal("!GAME FULL", TryJoin(new NetSessionOptions { Name = "k", ContentHash = 7, Password = "secret", PingSeconds = null }));
        }
        finally
        {
            foreach (var (l, s) in held) { s.Shutdown(); l.Dispose(); }
            hostSession.Shutdown();
        }
    }

    [Fact]
    public void APeerThatVanishesIsFoundByTheTimeout()
    {
        var network = new UdpNodeOptions { DisconnectTimeoutMs = 800, PingIntervalMs = 100 };
        // the original's rule: the vanished player leaves at once (the remake's wait for its return is in RejoinTests)
        var peers = StartTestMatch(2, new NetSessionOptions { PingSeconds = null, ReconnectSeconds = 0 }, network);
        try
        {
            Run(peers, 40);
            // the client's process ends without a word: its socket goes, no disconnect is sent
            peers[1].Stopped = true;
            peers[1].Link.Node.Manager.Stop(false);
            Run(new[] { peers[0] }, 120);
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Left);
            Assert.Equal(SlotState.Left, peers[0].Session.Description.Slots[1].State);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void RealMapOverALossyNetworkStaysInSync()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_4P_icicles");
        var catalog = MatchKit.Catalog();
        var setup = MatchKit.Setup(map, (i, s) => i == 1 ? s with { Kind = SlotKind.RemoteHuman } : s);
        var options = new NetSessionOptions { PingSeconds = 0.5, ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry)) };
        var peers = StartTestMatch(2, options, new UdpNodeOptions { LossPercent = 10, LossSeed = 99 }, map, catalog, setup);
        try
        {
            Run(peers, 3000, stallMs: 30_000);
            AssertInSync(peers);
            Assert.Equal(peers[0].World!.ComputeStateHash(), peers[1].World!.ComputeStateHash());
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }
}
