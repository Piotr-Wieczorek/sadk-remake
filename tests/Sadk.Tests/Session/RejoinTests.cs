using System.Net;
using Core.Game;
using Core.Game.Map;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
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
        // the driver's fences (sim-boundary.md §10); off where a test changes every side's world alike between ticks
        public bool Fences = true;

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

    static Peer[] Start(int humans, SimulationCatalog catalog, LoadedMap map, bool fences = true)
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
        foreach (var p in all) p.Fences = fences;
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
        SimKit.Options(p.World!.System<VillageSystem>().GameConfig.GameSpeed) with { LocalPlayer = p.Session.LocalPlayer, Fences = p.Fences };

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

    /// <summary>
    /// A player resynced from the host's world after an upgrade, and at a game speed above 1, goes on in sync: the upgraded building's
    /// stock clamp (whose total the original kept above its entries until a load) and the session's speed (which a load starts at 1)
    /// are the host's in the loaded world, so the player is not parted again (one resync, the state hashes equal at the end).
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void APlayerResyncedAfterAnUpgradeGoesOnInSync(int speed)
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(2, catalog, MatchKit.Map("MP_2P_steinfjord"), fences: false);
        try
        {
            var upgraded = new Dictionary<Peer, Building>();
            bool sped = false, parted = false;
            Run(peers, catalog, 700, (p, tick) =>
            {
                if (speed > 1 && p == peers[0] && !sped && tick >= 20)
                {
                    sped = true;
                    Assert.True(p.Host!.Submit(new SetGameSpeed(speed)).Queued);
                }
                // the same upgrade on every side at the same tick, as the lockstep would make it
                if (tick >= 100 && !upgraded.ContainsKey(p)) upgraded[p] = Upgrade(p.World!, 0);
                if (p == peers[1] && tick >= 400 && !parted)
                {
                    parted = true;
                    var depot = p.World!.System<VillageSystem>().DepotBuildings.First(b => b.Owner == p.Session.LocalPlayer);
                    depot.OutputStock.AddEntry(depot.OutputStock.Entries.First().Key, 1);
                }
            });
            var tower = peers[0].World!.System<VillageSystem>().ById(upgraded[peers[0]].Id)!;
            Assert.NotEqual(tower.ConstructionType, tower.Type);                      // the upgrade completed before the resync
            Assert.All(peers, p => Assert.Equal(speed, p.World!.Session.GameSpeed));
            Assert.Equal(1, peers[0].Session.Resyncs);
            Assert.Equal(1, peers[1].Session.Resyncs);
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    // an upgradeable building of the player's tribe placed by its castle, built with the materials delivered as transport delivers them
    // and a builder's work, then upgraded the same way (UpgradeTests); the type changes in the village's next update
    static Building Upgrade(World world, int player)
    {
        var village = world.System<VillageSystem>();
        var owner = world.System<PlayerTable>()[player];
        var type = owner.TribeDef!.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Military.Upgrade: not null });
        var castle = village.Buildings.First(b => b.Owner == player);
        var query = world.System<MapSystem>().Query;
        var target = ((BuildingDef)type.Definition).Military.Upgrade!.Definition;
        // a place where the upgrade's larger type fits as well (block reason 2)
        var cell = HexGrid.Spiral(castle.Cell, 16).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition, c, player) && query.CanPlaceBuildingTypeAt(target, c, player));
        var b = village.PlaceBuilding(owner, type, cell);
        Deliver(village, b, (BuildingDef)type.Definition);
        while (b.UnderConstruction) BuildOneUnit(village, b);
        Assert.True(village.FinishConstructAction(b));
        var started = world.Execute(new StartUpgrade(b.Id.Value), player);
        Assert.True(started.Accepted, $"{type.Key} at {cell}: {started.Reason}");
        Deliver(village, b, target);
        while (b.Upgrade.Site.IsUnderConstruction) BuildOneUnit(village, b);
        Assert.True(village.FinishConstructAction(b));
        return b;

        static void Deliver(VillageSystem village, Building b, BuildingDef def)
        {
            foreach (var cost in def.Construction.FrameCost.Concat(def.Construction.Cost))
                for (int i = 0; i < cost.Amount; i++) village.CollectGoods(b, cost.Good!.Entry!);
        }

        static void BuildOneUnit(VillageSystem village, Building site)
        {
            Assert.True(village.BuilderCanWork(site));
            var work = village.StartConstructWork(site);
            while (village.UpdateConstructWork(site, work, true).Kind != ConstructStepKind.Finished) { }
        }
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
