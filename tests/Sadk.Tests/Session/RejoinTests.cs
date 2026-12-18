using System.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// Keeping a match alive (docs/remake/multiplayer.md §5) on a real map over the UDP link on 127.0.0.1: a player whose world differs
/// gets the host's, a player whose connection ends comes back and gets it, and when the host is gone the first player hosts and the
/// others come back to it (network-session.md §3.9). Each driver here does what the game's and the headless runner's do: the host
/// hands its world as a save when asked, a player loads one when it comes.
/// </summary>
public sealed class RejoinTests
{
    sealed class Peer(string name, NetSession session) : IDisposable
    {
        public readonly string Name = name;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public bool Gone;

        public void Dispose() => Session.Shutdown();
    }

    static readonly UdpNodeOptions Network = new() { DisconnectTimeoutMs = 800, PingIntervalMs = 100, MaxConnectAttempts = 4, ReconnectDelayMs = 100 };

    static NetSessionOptions Options(SimulationCatalog catalog) => new()
    {
        PingSeconds = null,
        ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry)),
        ConnectSeconds = 0.6,
        Reconnector = new ReconnectorTimes { ClientWaits = 0.1, ClientWaitsFailed = 0.2, ClientRetries = 5, HostWaitForClients = 5 },
    };

    static Peer[] Start(int humans, SimulationCatalog catalog, LoadedMap map)
    {
        var setup = MatchKit.Setup(map, (i, s) => i > 0 && i < humans ? s with { Kind = SlotKind.RemoteHuman } : s);
        var options = Options(catalog);
        var hostLink = UdpLink.Listen(IPAddress.Loopback, 0, Network);
        var peers = new List<Peer> { new("host", NetSession.Host(hostLink, catalog.Commands, options with { Name = "host" }, setup, Array.Empty<(string, string)>())) };
        for (int i = 1; i < humans; i++)
        {
            // one after the other, so the first joiner has the first free slot
            var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port), options: Network);
            var peer = new Peer($"p{i}", NetSession.Join(link, catalog.Commands, options with { Name = $"p{i}", Guid = NetGuid.New() }));
            peers.Add(peer);
            PumpUntil(peers, () => peer.Session.LocalSlot >= 0);
        }
        var all = peers.ToArray();
        Assert.True(all[0].Session.StartLoading());
        PumpUntil(all, () => all.All(p => p.Session.LoadingRequested));
        foreach (var p in all)
        {
            p.World = new World(catalog, p.Session.LocalSetup, new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = p.Session.MatchSettings });
            p.Host = new SimHost(p.World, p.Session, HostOptions(p));
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
        }
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return all;
    }

    static SimHostOptions HostOptions(Peer p) =>
        SimKit.Options(p.World!.System<VillageSystem>().GameConfig.GameSpeed) with { LocalPlayer = p.Session.LocalPlayer, Fences = true };

    static void PumpUntil(IReadOnlyList<Peer> peers, Func<bool> done, int timeoutMs = 10_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var p in peers) p.Session.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the session did not reach the expected state in time");
    }

    // one step of a driver: the host's world as a save when it is wanted, the host's world loaded when it came, then a tick
    static void Step(Peer p, SimulationCatalog catalog)
    {
        if (p.Session.ResyncSaveWanted is { } at && p.Host!.Net == at) p.Session.ProvideResyncSave(at, p.Host.Save());
        if (p.Session.ResyncWanted is { } load)
        {
            var save = SaveGame.Parse(load.Save, MatchKit.Registry);
            // this player's seats, as its world as built had them
            save.Seats = p.Session.LocalSetup.Slots.Select(s => s.Kind).ToArray();
            p.World = World.Load(catalog, MatchKit.Registry, save);
            p.Host = SimHost.Resume(p.World, p.Session, HostOptions(p), load.At);
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
            p.Session.ResyncDone(load.Round);
        }
        p.Host!.Step(1);
    }

    static void Run(Peer[] peers, SimulationCatalog catalog, int target, Action<Peer, int>? before = null, int timeoutMs = 120_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            var live = peers.Where(p => !p.Gone).ToArray();
            if (live.All(p => p.World!.Tick >= target)) return;
            foreach (var p in live)
            {
                if (p.World!.Tick >= target)
                {
                    p.Session.Pump();
                    continue;
                }
                before?.Invoke(p, p.World.Tick);
                if (!p.Gone) Step(p, catalog);
            }
            Thread.Sleep(1);
        }
        Assert.Fail($"the peers did not reach tick {target}: {string.Join(", ", peers.Where(p => !p.Gone).Select(p => $"{p.Name}@{p.World?.Tick} ({p.Session.Waiting ?? p.Session.Failure})"))}");
    }

    static void AssertEqual(IEnumerable<Peer> peers)
    {
        var live = peers.Where(p => !p.Gone).ToArray();
        foreach (var p in live.Skip(1))
        {
            Assert.Equal(live[0].World!.Tick, p.World!.Tick);
            Assert.Equal(live[0].World!.ComputeStateHash(), p.World.ComputeStateHash());
            Assert.Equal(live[0].World!.ComputeStateHash(), p.World.ComputeStateHash());
        }
        Assert.All(live, p => Assert.True(p.Session.InSync, $"{p.Name}: {p.Session.ChecksumReport}"));
    }

    static UdpNode NodeOf(NetSession session) => ((UdpLink)session.Link).Node;

    [Heavy]
    [Fact]
    public void APlayerWhoseWorldDiffersGetsTheHostsAndTheMatchGoesOnInSync()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(2, catalog, MatchKit.Map("MP_2P_steinfjord"));
        try
        {
            bool done = false;
            Run(peers, catalog, 600, (p, tick) =>
            {
                if (p != peers[1] || tick < 200 || done) return;
                done = true;
                // a change only this side makes, outside the lockstep
                var depot = p.World!.System<VillageSystem>().DepotBuildings.First(b => b.Owner == p.Session.LocalPlayer);
                depot.OutputStock.AddEntry(depot.OutputStock.Entries.First().Key, 1);
            });
            Assert.Equal(1, peers[0].Session.Resyncs);
            Assert.Equal(1, peers[1].Session.Resyncs);
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Desync);
            Assert.Contains(peers[1].Session.Notices, n => n.Kind == SessionNoticeKind.Resync);
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void APlayerWhoseConnectionEndsComesBackAndGetsTheHostsWorld()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(2, catalog, MatchKit.Map("MP_2P_steinfjord"));
        try
        {
            var cut = System.Diagnostics.Stopwatch.StartNew();
            bool cutting = false, healed = false;
            Run(peers, catalog, 600, (p, tick) =>
            {
                var node = NodeOf(peers[1].Session);
                if (!cutting && tick >= 200)
                {
                    cutting = true;
                    node.Layer.Deaf = true;
                    cut.Restart();
                }
                if (cutting && !healed && cut.Elapsed.TotalSeconds > 2)
                {
                    healed = true;
                    node.Layer.Deaf = false;
                }
            });
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.PlayerDropped);
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Reconnected);
            Assert.Contains(peers[1].Session.Notices, n => n.Kind == SessionNoticeKind.Reconnecting);
            Assert.Equal(1, peers[1].Session.Resyncs);
            Assert.Equal(ReconnectState.None, peers[1].Session.Reconnecting);
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void WhenTheHostIsGoneTheFirstPlayerHostsAndTheOtherComesBackToIt()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            Run(peers, catalog, 600, (p, tick) =>
            {
                if (p != peers[0] || tick < 200 || p.Gone) return;
                // the host's cable is cut for good and it runs no more
                NodeOf(p.Session).Layer.Deaf = true;
                p.Gone = true;
            });
            var (alpha, beta) = (peers[1], peers[2]);
            Assert.True(alpha.Session.IsHost);
            Assert.False(beta.Session.IsHost);
            Assert.Contains(beta.Session.Notices, n => n.Kind == SessionNoticeKind.HostChanged);
            Assert.All(new[] { alpha, beta }, p => Assert.Equal(ReconnectState.None, p.Session.Reconnecting));
            // the old host's slot is left on both: its player was removed with 0x2002B
            Assert.All(new[] { alpha, beta }, p => Assert.Equal(SlotState.Left, p.Session.Description.Slots[0].State));
            AssertEqual(new[] { alpha, beta });
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }
}
