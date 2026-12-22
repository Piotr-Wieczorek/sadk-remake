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
public sealed class RejoinTests(Xunit.Abstractions.ITestOutputHelper output)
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
        // a soak's stops (up to NetFaults.LongestStop, one after another) end in a player's return, not in a host of its own: more
        // tries, and a new host that waits for the others as long against them as the original's 30 s against its 2 x 5 s tries. The
        // stops last as long as in a game while the tries are a tenth of the game's, so the next host's tries back to the old one can
        // run late by several of the soak's whole windows (seed 28: 9 s of stops on it, the other gave up on it after 8 s, both hosts);
        // the game's 5 x (5 + 4) s against its 2 x (5 + 4) s give the same margin against a hitch of seconds as 60 of these against 10
        Reconnector = new ReconnectorTimes { ClientWaits = 0.1, ClientWaitsFailed = 0.2, ClientRetries = 5, HostWaitForClients = 5 },
    };

    // adjust: a peer's own options, by its index (the host is 0)
    // network: the sockets' settings (the tests' fast ones without)
    static Peer[] Start(int humans, SimulationCatalog catalog, LoadedMap map, bool fences = true, Func<int, NetSessionOptions, NetSessionOptions>? adjust = null,
        UdpNodeOptions? network = null)
    {
        var setup = MatchKit.Setup(map, (i, s) => i > 0 && i < humans ? s with { Kind = SlotKind.RemoteHuman } : s);
        var options = Options(catalog);
        adjust ??= (_, o) => o;
        network ??= Network;
        var hostLink = UdpLink.Listen(IPAddress.Loopback, 0, NetFaults.Node(network));
        var peers = new List<Peer> { new("host", NetSession.Host(hostLink, catalog.Commands, adjust(0, options with { Name = "host" }), setup, Array.Empty<(string, string)>())) };
        for (int i = 1; i < humans; i++)
        {
            // one after the other, so the first joiner has the first free slot
            var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port), options: NetFaults.Node(network));
            var peer = new Peer($"p{i}", NetSession.Join(link, catalog.Commands, adjust(i, options with { Name = $"p{i}", Guid = NetGuid.New() })));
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

    // one step of a driver: what the session asks of it (Serve), then a tick
    static void Step(Peer p, SimulationCatalog catalog)
    {
        Serve(p, catalog);
        p.Host!.Step(1);
    }

    // what a driver does for its session between two ticks, also when it runs no more ticks: the host's world as a save when it is
    // wanted, the host's world loaded when it came
    static void Serve(Peer p, SimulationCatalog catalog)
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
    }

    static void Run(Peer[] peers, SimulationCatalog catalog, int target, Action<Peer, int>? before = null, int timeoutMs = 120_000,
        [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        var faults = new NetFaults();
        Peer[] Live() => peers.Where(p => !p.Gone).ToArray();
        // every machine runs, as a game's driver asks its gate and serves its session every frame, until all reached the target (a
        // soak's stops come before it, then its quiet tail); then the ones behind catch up with the first, so all stand at one tick
        int end = target + (NetFaults.On ? NetFaults.TailTicks : 0);
        bool reached = false;
        while (DateTime.UtcNow < deadline)
        {
            var live = Live();
            int lowest = live.Min(p => p.World!.Tick);
            if (lowest >= end) { reached = true; break; }
            if (lowest >= target) faults.Quiet();
            foreach (var p in live)
            {
                faults.Watch(p.Name, p.Session);
                if (!faults.Runs(Array.IndexOf(peers, p), peers.Length, i => !peers[i].Gone, i => NodeOf(peers[i].Session))) continue;
                before?.Invoke(p, p.World!.Tick);
                if (!p.Gone) Step(p, catalog);
            }
            Thread.Sleep(1);
        }
        while (reached && DateTime.UtcNow < deadline && Live() is var all && all.Max(p => p.World!.Tick) is var top && all.Any(p => p.World!.Tick < top))
        {
            foreach (var p in all)
            {
                if (p.World!.Tick < top) Step(p, catalog);
                else
                {
                    Serve(p, catalog);
                    p.Session.Pump();
                }
            }
            Thread.Sleep(1);
        }
        reached &= Live() is var at && at.All(p => p.World!.Tick == at[0].World!.Tick);
        faults.Finish(test, Live().Select(p => (p.Name, p.World!.Tick, p.Session)), reached);
        if (reached) return;
        Assert.Fail($"the peers did not reach tick {target}: {string.Join(", ", peers.Where(p => !p.Gone).Select(p => $"{p.Name}@{p.World?.Tick} ({p.Session.Waiting ?? p.Session.Failure})"))}");
    }

    // the times a player came back to a host: each brings the host's world unless it froze where a new host did (a machine that
    // stops past the disconnect timeout, in a soak or on a loaded machine, comes back)
    static int Returns(Peer p) => p.Session.Notices.Count(n => n.Kind == SessionNoticeKind.Reconnected);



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
        // every machine waits for the checks of the same players: those that play
        Assert.All(live, p => Assert.True(p.Session.ExpectedChecksums == live.Length, $"{p.Name} expects {p.Session.ExpectedChecksums} checks of {live.Length} players"));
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
            AssertEqual(peers);
            if (NetFaults.On) return;
            Assert.Equal(1, peers[0].Session.Resyncs);
            // the desync's, and one for each time a loaded machine's connection ended and the player came back
            Assert.InRange(peers[1].Session.Resyncs, 1, 1 + Returns(peers[1]));
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Desync);
            Assert.Contains(peers[1].Session.Notices, n => n.Kind == SessionNoticeKind.Resync);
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
            AssertEqual(peers);
            if (NetFaults.On) return;
            var tower = peers[0].World!.System<VillageSystem>().ById(upgraded[peers[0]].Id)!;
            Assert.NotEqual(tower.ConstructionType, tower.Type);                      // the upgrade completed before the resync
            Assert.All(peers, p => Assert.Equal(speed, p.World!.Session.GameSpeed));
            Assert.Equal(1, peers[0].Session.Resyncs);
            Assert.InRange(peers[1].Session.Resyncs, 1, 1 + Returns(peers[1]));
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
            AssertEqual(peers);
            Assert.Equal(ReconnectState.None, peers[1].Session.Reconnecting);
            if (NetFaults.On) return;
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.PlayerDropped);
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Reconnected);
            Assert.Contains(peers[1].Session.Notices, n => n.Kind == SessionNoticeKind.Reconnecting);
            // one for each time the player came back
            Assert.InRange(peers[1].Session.Resyncs, 1, Returns(peers[1]));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// The host's machine stops between two of its ticks for longer than the disconnect timeout (a long frame, a pause of the
    /// runtime, a machine under load) while it holds the player's packages up to its own net tick: both connections end, the
    /// player comes back on a new connection and gets the host's world, and the match goes on. The host's packages know a block by
    /// the net id of the connection it came on; the player's blocks from before are its blocks under its new net id
    /// (<c>TickPackageList.Rebind</c>), so the host does not wait for blocks it holds while the player waits for the host.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerDroppedWhileTheHostHoldsItsNewestPackagesComesBackAndTheMatchGoesOn()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(2, catalog, MatchKit.Map("MP_2P_steinfjord"));
        try
        {
            var (host, player) = (peers[0], peers[1]);
            Run(peers, catalog, 200);
            HoldTheNewestPackages(host, player, catalog);
            uint id = host.Session.Description.Slots[player.Session.LocalSlot].PlayerId;
            // the host's machine stops: nothing arrives or leaves, its ticks do not run, until both ends gave the connection up
            NodeOf(host.Session).Layer.Deaf = true;
            Until(() =>
            {
                Step(player, catalog);
                return player.Session.Reconnecting != ReconnectState.None && !host.Session.Link.Users.Contains(id);
            });
            NodeOf(host.Session).Layer.Deaf = false;
            Run(peers, catalog, 600, timeoutMs: 60_000);
            AssertEqual(peers);
            Assert.Equal(ReconnectState.None, player.Session.Reconnecting);
            if (NetFaults.On) return;
            Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.PlayerDropped);
            Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.Reconnected);
            Assert.InRange(player.Session.Resyncs, 1, Returns(player));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A host change in which the player that comes back froze two net ticks past the new host (it had the old host's merged packages
    /// the new host missed): the new host resyncs it, and its world comes a while after the new host's 0x3000f (the game's host
    /// captures it between two of its ticks on the simulation thread and packs it). The player waits for that world (the host holds
    /// it before the 0x3000f) instead of running on from a world of its own, and the new host reads from its packages which ones of the
    /// player it holds, so neither waits for the other.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerBackWithANewHostThatResyncsItWaitsForTheWorldAndTheMatchGoesOn()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            // the old host's merged packages no longer reach alpha: alpha stops at its gate, the old host a net tick later, beta two past
            // alpha; then the old host is gone for good
            NodeOf(alpha.Session).Layer.Percent = 100;
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(p => p.Session.Stall is not null) && beta.Host!.Net.NetTick >= alpha.Host!.Net.NetTick + 2;
            });
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            NodeOf(alpha.Session).Layer.Percent = 0;
            // alpha hosts and goes on (0x3000f), but its world for beta takes a while: its driver runs its gate and does not hand it yet
            void Pace()
            {
                Step(beta, catalog);
                alpha.Host!.Step(1);
                Thread.Sleep(1);
            }
            Until(() =>
            {
                Pace();
                return alpha.Session.IsHost && alpha.Session.Reconnecting == ReconnectState.None;
            });
            var late = System.Diagnostics.Stopwatch.StartNew();
            Until(() =>
            {
                Pace();
                return late.Elapsed.TotalSeconds > 1.5;
            });
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost);
            Assert.False(beta.Session.IsHost);
            AssertEqual(new[] { alpha, beta });
            if (NetFaults.On) return;
            Assert.Contains(alpha.Session.Notices, n => n.Kind == SessionNoticeKind.Reconnected && n.Text.Contains("it gets the host's world"));
            Assert.InRange(beta.Session.Resyncs, 1, Returns(beta));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A player back with the host after a drop is held for the host's world (0x3f002), and the host is gone before the world
    /// arrives: the hold ended with that connection, so the player that becomes the next host does not wait for a world that will
    /// not come, the other player comes back to it, and the match goes on.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerHeldForTheWorldOfAHostThatIsGoneHostsNextAndTheMatchGoesOn()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            // alpha's machine stops until both ends gave its connection up
            uint id = old.Session.Description.Slots[alpha.Session.LocalSlot].PlayerId;
            NodeOf(alpha.Session).Layer.Deaf = true;
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return alpha.Session.Reconnecting != ReconnectState.None && !old.Session.Link.Users.Contains(id);
            });
            NodeOf(alpha.Session).Layer.Deaf = false;
            // alpha comes back and the host holds it for its world, but the host's driver does not capture it yet (it runs no tick);
            // beta has the host's word that alpha is back (a host gone while a player is dropped is another case: the players do not
            // agree on the next host, docs/known-bugs.md); then the host is gone for good
            int seen = alpha.Session.Notices.Count;
            int slot = alpha.Session.LocalSlot;
            Until(() =>
            {
                Step(alpha, catalog);
                Step(beta, catalog);
                old.Session.Pump();
                return alpha.Session.Notices.Skip(seen).Any(n => n.Kind == SessionNoticeKind.ResyncStarted && n.Text.Contains("waits for the host's world"))
                       && beta.Session.Description.Slots[slot] is { State: SlotState.Occupied } s && s.PlayerId != NetIds.None;
            });
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost);
            Assert.False(beta.Session.IsHost);
            AssertEqual(new[] { alpha, beta });
            if (NetFaults.On) return;
            Assert.Contains(alpha.Session.Notices, n => n.Kind == SessionNoticeKind.HostChanged && n.Text.Contains("this player hosts"));
            Assert.Contains(alpha.Session.Notices, n => n.Kind == SessionNoticeKind.Reconnected && n.Text.Contains("p2 is back"));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A player back with the host whose world came but is not loaded yet when the host is gone, its driver standing still for the
    /// game's whole tries back to the old host (3 + 2 x (5 + 4) s, the game's reconnector times on the session's clock, which the test
    /// moves on): it becomes the next host with that world pending, loads it then, and the other player comes back to it in sync.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerWhoseWorldCameButIsNotLoadedHostsNextAndTheMatchGoesOn()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        double skew = 0;
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"), adjust: (i, o) => i != 1 ? o : o with
        {
            Clock = () => watch.Elapsed.TotalSeconds + Volatile.Read(ref skew),
            ConnectSeconds = 5,
            OldHostTries = 2,
            Reconnector = new ReconnectorTimes(),
        });
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            // alpha's machine stops until both ends gave its connection up
            uint id = old.Session.Description.Slots[alpha.Session.LocalSlot].PlayerId;
            NodeOf(alpha.Session).Layer.Deaf = true;
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return alpha.Session.Reconnecting != ReconnectState.None && !old.Session.Link.Users.Contains(id);
            });
            NodeOf(alpha.Session).Layer.Deaf = false;
            // alpha comes back and the host's world arrives, but alpha's driver does not load it (only its session runs); its first try
            // waits timeClientWaits on its clock
            Until(() =>
            {
                Interlocked.Exchange(ref skew, skew + 0.5);
                alpha.Session.Pump();
                Step(old, catalog);
                Step(beta, catalog);
                return alpha.Session.ResyncWanted is not null;
            }, 60_000);
            // then the host is gone for good; alpha's driver stands still through the game's tries back to it
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            double from = skew;
            Until(() =>
            {
                Interlocked.Exchange(ref skew, skew + 0.5);
                alpha.Session.Pump();
                Step(beta, catalog);
                return alpha.Session.IsHost;
            }, 60_000);
            Assert.True(skew - from >= 3 + 2 * (5 + 4) - 1, $"alpha hosted after {skew - from} s of its clock");
            Assert.NotNull(alpha.Session.ResyncWanted);
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            AssertEqual(new[] { alpha, beta });
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// Brings the match to where a host whose machine stops holds the player's newest packages: the host inside a net tick (its next
    /// tick does not close it), the player one net tick ahead at its gate (it sent its packages up to the host's net tick), and the
    /// host's gate would close its net tick (the player's package of the net tick before is in; the probe is the driver's own call).
    /// </summary>
    static void HoldTheNewestPackages(Peer host, Peer player, SimulationCatalog catalog)
    {
        Until(() =>
        {
            if (!host.Host!.Net.NextTickClosesNetTick && Quiet(host) && Quiet(player)) return true;
            Step(host, catalog);
            Step(player, catalog);
            return false;
        });
        int h = host.Host!.Net.NetTick;
        Until(() =>
        {
            host.Session.Pump();
            Step(player, catalog);
            return player.Session.Stall is { NetTick: var n } && n == h + 1;
        });
        Until(() =>
        {
            host.Session.Pump();
            return host.Session.CanAdvance(host.Host.Net with { SubTick = host.Host.Net.TicksPerNetTick - 1 });
        });
        Assert.Equal(h, host.Host.Net.NetTick);
    }

    // no return, resync or wait for a player under way (a soak's run before may leave one)
    static bool Quiet(Peer p) => p.Session.Reconnecting == ReconnectState.None && p.Session.Hang is null
        && p.Session.Waiting?.Contains("core.game.net.") != true && p.Session.ResyncWanted is null && p.Session.ResyncSaveWanted is null;

    static void Until(Func<bool> done, int timeoutMs = 20_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the match did not reach the expected point in time");
            Thread.Sleep(1);
        }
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
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            Assert.Contains(beta.Session.Notices, n => n.Kind == SessionNoticeKind.HostChanged);
            Assert.All(new[] { alpha, beta }, p => Assert.Equal(ReconnectState.None, p.Session.Reconnecting));
            // the old host's slot is left on both: its player was removed with 0x2002B
            Assert.All(new[] { alpha, beta }, p => Assert.Equal(SlotState.Left, p.Session.Description.Slots[0].State));
            AssertEqual(new[] { alpha, beta });
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    // what the peers noticed of a host change, for a failure's message
    static string Changes(params Peer[] peers) => string.Join("; ", peers.SelectMany(p => p.Session.Notices
        .Where(n => n.Kind is SessionNoticeKind.HostChanged or SessionNoticeKind.Left or SessionNoticeKind.Reconnected or SessionNoticeKind.PlayerDropped
            or SessionNoticeKind.Refused)
        .Select(n => $"{p.Name}: {n.Text}")));

    /// <summary>
    /// The next host is late (its machine stands still while the other's tries for it run out, soak seeds 9, 25 and 28 of the host
    /// change): the other hosts first, by its own place in the order, and keeps trying the one before it; when that one hosts, it
    /// gives way and comes back to it, so the match has one host. The original's player hosts alone and stays so
    /// (<c>Reconnector_DropRemotePlayers</c> S 004109b0).
    /// </summary>
    [Heavy]
    [Fact]
    public void ALateNextHostIsJoinedByTheOneThatHostedBeforeIt()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            // the host is gone for good; alpha's machine stands still (no tick, no session) until beta hosts
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            Until(() =>
            {
                Step(beta, catalog);
                return beta.Session.IsHost;
            }, 30_000);
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            AssertEqual(new[] { alpha, beta });
            if (NetFaults.On) return;
            Assert.Contains(beta.Session.Notices, n => n.Kind == SessionNoticeKind.HostChanged && n.Text.Contains("gives way"));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// The host is gone while a player is dropped (its connection ended, it is within its 60 s; soak seed 5 of the held player's
    /// test: two hosts from 11.2 s). The player does not know itself dropped, and the other does not pass it over for it: both hold
    /// the same order, so the dropped player hosts and the other comes to it.
    /// </summary>
    [Heavy]
    [Fact]
    public void AHostGoneWhileAPlayerIsDroppedLeavesOneHost()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            int slot = alpha.Session.LocalSlot;
            uint id = old.Session.Description.Slots[slot].PlayerId;
            // alpha's machine stops until both ends gave its connection up and beta has the host's word that alpha is dropped
            NodeOf(alpha.Session).Layer.Deaf = true;
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return alpha.Session.Reconnecting != ReconnectState.None && !old.Session.Link.Users.Contains(id)
                       && beta.Session.Description.Slots[slot].State == SlotState.Dropped;
            });
            // then the host is gone for good, alpha still within its 60 s
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            NodeOf(alpha.Session).Layer.Deaf = false;
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            AssertEqual(new[] { alpha, beta });
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// The host's machine stands still longer than the player's tries back to it and the player's wait as the new host (soak seed 39
    /// of the save tests: both on past tick 25000, apart): the player hosts, removes the old host after its wait and keeps trying it;
    /// when the old host runs again it answers, and the player gives way and comes back to it with its slot kept, so the match has
    /// one host again, and the player takes the host's view with its world (the checks expected, the old host not gone).
    /// </summary>
    [Heavy]
    [Fact]
    public void AHostThatWasOnlySlowGetsItsPlayerBack()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(2, catalog, MatchKit.Map("MP_2P_steinfjord"));
        try
        {
            var (host, player) = (peers[0], peers[1]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            NodeOf(host.Session).Layer.Deaf = true;
            Until(() =>
            {
                Step(player, catalog);
                return player.Session.IsHost && player.Session.Reconnecting == ReconnectState.None;
            }, 30_000);
            NodeOf(host.Session).Layer.Deaf = false;
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(host.Session.IsHost, Changes(host, player));
            Assert.False(player.Session.IsHost, Changes(host, player));
            AssertEqual(peers);
            if (NetFaults.On) return;
            Assert.Contains(player.Session.Notices, n => n.Kind == SessionNoticeKind.HostChanged && n.Text.Contains("gives way"));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A player whose machine stands still through the whole host change (the old host gone, the next host's wait over): it comes back
    /// later, within its 60 s, is kept dropped and not removed, gets the new host's world and takes the host's view of the lockstep
    /// with it (it expected the old host's checks still, as at the start), so the match goes on in sync.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerBackAfterTheNewHostsWaitGetsItsWorldAndTheMatchGoesOn()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            // beta's machine stands still; the host is gone for good; alpha hosts and its wait for the others ends
            NodeOf(beta.Session).Layer.Deaf = true;
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            Until(() =>
            {
                Step(alpha, catalog);
                return alpha.Session.IsHost && alpha.Session.Reconnecting == ReconnectState.None;
            }, 30_000);
            Assert.Equal(SlotState.Dropped, alpha.Session.Description.Slots[beta.Session.LocalSlot].State);
            NodeOf(beta.Session).Layer.Deaf = false;
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            AssertEqual(new[] { alpha, beta });
            if (NetFaults.On) return;
            Assert.True(beta.Session.Resyncs >= 1, Changes(alpha, beta));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// The game's own times of the way back (<c>network.ini [Reconnector]</c>, its tries and its sockets) for a partition's measurement
    /// (<c>SADK_NET_GAME_TIMES=1</c>); the tests' own are a tenth of them.
    /// </summary>
    static readonly bool GameTimes = Environment.GetEnvironmentVariable("SADK_NET_GAME_TIMES") == "1";

    /// <summary>
    /// A partition that heals within the way back's 60 s (docs/remake/multiplayer.md §5 "A partition"), both sides: one machine of
    /// three cannot reach the others for a while and every machine runs on. Cut off the old host (<paramref name="cut"/> 0): the
    /// players walk to the first of them, which hosts its group of two while the old host waits for them; cut off the last player
    /// (2): it hosts alone and waits for the player before it, the old host's group waits for it. The cut holds a while after the
    /// second host appeared (1.5 s at the tests' times, 10 s at the game's, but no later than 50 s after the cut, inside the way
    /// back's 60 s); when it heals, the later host reaches the old one at its
    /// next try and gives way, its group takes the old host's world, and what it played on its own is replaced. Measured: how long two
    /// hosts stood, the time from the heal to one host and to every machine back in step, and what each machine's world lost: its
    /// ticks (the test's driver runs them unpaced) and the seconds its side ran on its own (at speed 1, ten ticks a second). The rule's
    /// bound is one try's interval (<c>timeClientWaitsFailed</c>) and a connection after the heal.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void APartitionThatHealsWithinTheWayBackEndsWithOneHostAndTheOldHostsWorld(int cut)
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        // the game's times: the sockets' and the reconnector's defaults, the game's tries
        var network = GameTimes ? new UdpNodeOptions() : Network;
        var reconnector = GameTimes ? new ReconnectorTimes() : Options(catalog).Reconnector;
        double connect = GameTimes ? new NetSessionOptions().ConnectSeconds : Options(catalog).ConnectSeconds;
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"), network: network,
            adjust: GameTimes ? (_, o) => o with { Reconnector = reconnector, ConnectSeconds = connect } : null);
        try
        {
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double twoHosts = -1, sideRuns = -1, dropAt = -1;
            int Hosts() => peers.Count(p => p.Session.IsHost);
            static bool Ended(Peer p) => p.Session.State == NetSessionState.None || p.Session.LeaveCompleted;
            var later = peers[cut == 0 ? 1 : 2];
            // one round of every machine: a world a resync brings is loaded before the tick, and what it replaced is counted
            var lost = peers.ToDictionary(p => p, _ => 0);
            var replaced = peers.ToDictionary(p => p, _ => -1.0);
            void Round()
            {
                foreach (var p in peers)
                {
                    var before = p.World!;
                    int tick = before.Tick;
                    Serve(p, catalog);
                    if (p.World != before)
                    {
                        lost[p] += Math.Max(0, tick - p.World!.Tick);
                        if (replaced[p] < 0) replaced[p] = clock.Elapsed.TotalSeconds;
                    }
                    p.Host!.Step(1);
                }
                double now = clock.Elapsed.TotalSeconds;
                if (twoHosts < 0 && Hosts() > 1) twoHosts = now;
                // the old host notices the drop: its 60 s for the dropped player begin
                if (dropAt < 0 && peers[0].Session.Description.Slots.Any(s => s.State == SlotState.Dropped)) dropAt = now;
                // the later host's side runs its match: the host's wait for its players is over
                if (sideRuns < 0 && later.Session.IsHost && later.Session.Reconnecting == ReconnectState.None) sideRuns = now;
                Thread.Sleep(1);
            }
            var ticksAtCut = peers.Select(p => p.World!.Tick).ToArray();
            NodeOf(peers[cut].Session).Layer.Deaf = true;
            Until(() =>
            {
                Round();
                return Hosts() == 2;
            }, GameTimes ? 120_000 : 30_000);
            // the hold ends inside the way back: the old host counts its 60 s from the drop it notices after the cut
            double healAt = Math.Min(twoHosts + (GameTimes ? 10 : 1.5), GameTimes ? 50 : 30);
            while (clock.Elapsed.TotalSeconds < healAt) Round();
            var ticksAtHeal = peers.Select(p => p.World!.Tick).ToArray();
            var statesAtHeal = peers.Select(p => p.Session.Reconnecting).ToArray();
            NodeOf(peers[cut].Session).Layer.Deaf = false;
            double heal = clock.Elapsed.TotalSeconds, oneHost = -1;
            var settle = DateTime.UtcNow.AddSeconds(GameTimes ? 120 : 30);
            while (true)
            {
                Round();
                if (oneHost < 0 && Hosts() == 1) oneHost = clock.Elapsed.TotalSeconds;
                if (Hosts() == 1 && peers.All(p => Quiet(p) || Ended(p))) break;
                Assert.True(DateTime.UtcNow < settle, $"no single host in step after the heal: {string.Join(", ", peers.Select(p => $"{p.Name} " +
                    $"{(p.Session.IsHost ? "hosts" : "plays")} {p.Session.Reconnecting} {p.Session.Waiting} {p.Session.Failure}"))}; {Changes(peers)}");
            }
            double inStep = clock.Elapsed.TotalSeconds;
            var ended = peers.Where(Ended).ToList();
            string Played(Peer p) => replaced[p] < 0 || sideRuns < 0 ? "0 s" : $"{Math.Max(0, replaced[p] - sideRuns):0.00} s";
            output.WriteLine($"cut {peers[cut].Name} ({(GameTimes ? "the game's times" : "the tests' times")}): ticks at the cut {string.Join(", ", ticksAtCut)}, " +
                             $"at the heal {string.Join(", ", ticksAtHeal)} ({string.Join(", ", statesAtHeal)})");
            output.WriteLine($"  the old host noticed the drop at {dropAt:0.00} s; two hosts from {twoHosts:0.00} s to {oneHost:0.00} s after the cut " +
                             $"({oneHost - twoHosts:0.00} s); the later host's side ran from {(sideRuns < 0 ? "never" : $"{sideRuns:0.00} s")}; the heal at {heal:0.00} s");
            output.WriteLine($"  one host {oneHost - heal:0.00} s after the heal, every machine back in step {inStep - heal:0.00} s after it");
            output.WriteLine($"  lost: {string.Join(", ", peers.Select(p => $"{p.Name} {lost[p]} ticks, its side's own play {Played(p)}"))}");
            if (ended.Count > 0)
                output.WriteLine($"  {later.Name} gave way {oneHost - dropAt:0.00} s after the old host's drop, past its 60 s: refused, its session ended");
            // a later host that gave way only after the old host's 60 s for it is refused there and its session ends: it does not go
            // on hosting a match of its own (§5)
            Assert.True(ended.Count == 0 || ended.SequenceEqual([later])
                && peers[0].Session.Notices.Any(n => n.Text.Contains("did not come back within", StringComparison.Ordinal)), Changes(peers));
            var playing = peers.Except(ended).ToArray();
            Run(playing, catalog, Math.Max(600, playing.Max(p => p.World!.Tick) + 100), timeoutMs: GameTimes ? 180_000 : 60_000);
            // the old host stays the host: it never gave way, the later host did
            Assert.True(peers[0].Session.IsHost, Changes(peers));
            if (GameTimes) output.WriteLine($"  notices: {Changes(peers)}; expected checks {string.Join(", ", playing.Select(p => $"{p.Name} {p.Session.ExpectedChecksums}"))}");
            AssertEqual(playing);
            if (NetFaults.On) return;
            // one host within one try's interval and a connection's tries after the heal
            Assert.InRange(oneHost - heal, 0, reconnector.ClientWaitsFailed + connect + 1);
            // the old host's machine lost nothing
            Assert.Equal(0, lost[peers[0]]);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A player that does not come back within its time (<see cref="NetSessionOptions.ReconnectSeconds"/>, 3 s here) is removed by
    /// the host, and every machine stops counting it: the others expect the checks of those that play and stay in sync. Before, a
    /// client looked the leaver up among the connected slots only, missed the dropped one, kept expecting its checks and compared
    /// its last one, of the net tick it dropped at, with the match's next (<c>ErrorChecksumTimeDiffers</c>, the worlds equal). Under
    /// the network soak a stop (up to 3 s, the connection's timeout on top) can keep the other player out past its 3 s as well: the
    /// host removes it by the same rule, it is refused when it comes back and its match ends, and the host goes on alone.
    /// </summary>
    [Heavy]
    [Fact]
    public void APlayerNotBackInItsTimeLeavesEveryMachinesCount()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"), adjust: (_, o) => o with { ReconnectSeconds = 3 });
        try
        {
            // under the soak a player whose match ended leaves the run (before the cut too)
            var players = peers.Skip(1).ToArray();
            void Out(Peer p, int _)
            {
                if (NetFaults.On && players.Contains(p) && (p.Session.State == NetSessionState.None || p.Session.LeaveCompleted)) p.Gone = true;
            }
            Run(peers, catalog, 200, Out);
            NodeOf(peers[2].Session).Layer.Deaf = true;
            var playing = peers.Take(2).ToArray();
            Run(playing, catalog, 700, Out);
            Assert.Contains(peers[0].Session.Notices, n => n.Text.Contains($"{peers[2].Name} did not come back within", StringComparison.Ordinal));
            // a player whose match ended under the soak ended only by the same rule
            foreach (var gone in players.Where(p => p.Gone))
                Assert.Contains(peers[0].Session.Notices, n => n.Text.Contains($"{gone.Name} did not come back within", StringComparison.Ordinal));
            AssertEqual(playing);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// Players who come back before the host closed the match's first net tick (the host heard nothing from the start, so it holds no
    /// block of theirs for net tick 0, and they ran out of packages and timed out) are not waited for there: the host's resync puts
    /// their block of the net tick before its own in, and at the match's first net tick it has no checksum of its own to put in it
    /// (it keeps a net tick's checksum from that net tick's close on). Before, it left such a block out while the players sent from
    /// its net tick on, so the host waited for their net tick 0 and they for its packages, for good (the network soak, seed 22).
    /// </summary>
    [Heavy]
    [Fact]
    public void PlayersBackBeforeTheFirstNetTickClosedAreNotWaitedForThere()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var peers = Start(3, catalog, MatchKit.Map("MP_4P_icicles"));
        try
        {
            NodeOf(peers[0].Session).Layer.Deaf = true;
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.Skip(1).All(p => p.Session.Reconnecting != ReconnectState.None);
            }, 30_000);
            Assert.True(peers[0].World!.Tick < 8, $"the host closed its first net ticks: tick {peers[0].World!.Tick}");
            NodeOf(peers[0].Session).Layer.Deaf = false;
            Run(peers, catalog, 200, timeoutMs: 30_000);
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    // a room of another match on the port the old host had, as the old host's machine opens it when its player leaves the match and
    // hosts again (the LAN's host port, a lobby game's mapped port)
    static NetSession OtherMatchOn(int port, SimulationCatalog catalog, LoadedMap map) =>
        NetSession.HostRoom(UdpLink.Listen(IPAddress.Loopback, port, Network), catalog.Commands, Options(catalog) with { Name = "other" },
            map.Ref.Path, NetGuid.New(), maxPlayers: 3);

    /// <summary>
    /// The way back of a new host meets another match (docs/remake/multiplayer.md §5 rule 3): the old host's player left the match
    /// and hosts a room of another match on the same port within the new host's 60 s of tries back to it. That host must not answer
    /// the tries, so the new host keeps its match and its players stay with it, and the other room takes nobody. Before the tries
    /// named their match, any host of the protocol answered: the new host gave way to it, its players followed, and each was refused
    /// there with <c>!COULD NOT RECONNECT</c> and left its match.
    /// </summary>
    [Heavy]
    [Fact]
    public void AnotherMatchOnTheOldHostsPortDoesNotAnswerTheNewHostsTries()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var map = MatchKit.Map("MP_4P_icicles");
        var peers = Start(3, catalog, map);
        NetSession? other = null;
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            int port = ((UdpLink)old.Session.Link).Port;
            // what alpha met before the cut (under the network soak a stop of the old host's machine can make alpha host and give
            // way back before it) is not this test's
            int before = alpha.Session.Notices.Count;
            // the old host's machine stops; alpha hosts by the walk, beta comes back to it, and alpha tries the old host for 60 s
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            Until(() =>
            {
                Step(alpha, catalog);
                Step(beta, catalog);
                return alpha.Session.IsHost && alpha.Session.Reconnecting == ReconnectState.None && beta.Session.Reconnecting == ReconnectState.None;
            }, 30_000);
            // the old host's player leaves the match and hosts another one on the same port
            old.Session.Shutdown();
            other = OtherMatchOn(port, catalog, map);
            var until = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < until)
            {
                Step(alpha, catalog);
                Step(beta, catalog);
                other.Pump();
                Thread.Sleep(1);
            }
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.DoesNotContain(alpha.Session.Notices.Skip(before), n => n.Kind == SessionNoticeKind.HostChanged && n.Text.Contains("gives way"));
            Assert.All(new[] { alpha, beta }, p => Assert.Null(p.Session.Failure));
            Assert.Equal(1, other.Description.Slots.Count(s => s.Kind == SlotKindNet.Human && s.IsFilled));
            Run(peers, catalog, 600, timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            AssertEqual(new[] { alpha, beta });
        }
        finally
        {
            other?.Shutdown();
            foreach (var p in peers) p.Dispose();
        }
    }

    /// <summary>
    /// The players' tries back to the old host meet another match (docs/remake/multiplayer.md §5): the old host's player left the
    /// match the moment it was cut off and hosts a room of another match on the same port before its players tried it. That host
    /// must not take them back, so they pass it over as a host that is gone, walk the order and go on as one match: the first
    /// player hosts and the other comes to it. Before the returns named their match, that host took the connection and refused the
    /// player with <c>!COULD NOT RECONNECT</c>, and the player left its match.
    /// </summary>
    [Heavy]
    [Fact]
    public void AnotherMatchOnTheOldHostsPortDoesNotTakeItsPlayersBack()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var map = MatchKit.Map("MP_4P_icicles");
        var peers = Start(3, catalog, map);
        NetSession? other = null;
        try
        {
            var (old, alpha, beta) = (peers[0], peers[1], peers[2]);
            Run(peers, catalog, 200);
            Until(() =>
            {
                foreach (var p in peers) Step(p, catalog);
                return peers.All(Quiet);
            });
            int port = ((UdpLink)old.Session.Link).Port;
            NodeOf(old.Session).Layer.Deaf = true;
            old.Gone = true;
            old.Session.Shutdown();
            other = OtherMatchOn(port, catalog, map);
            var room = other;
            Run(peers, catalog, 600, (_, _) => room.Pump(), timeoutMs: 60_000);
            Assert.True(alpha.Session.IsHost, Changes(alpha, beta));
            Assert.False(beta.Session.IsHost, Changes(alpha, beta));
            Assert.All(new[] { alpha, beta }, p => Assert.Null(p.Session.Failure));
            Assert.Equal(1, other.Description.Slots.Count(s => s.Kind == SlotKindNet.Human && s.IsFilled));
            AssertEqual(new[] { alpha, beta });
        }
        finally
        {
            other?.Shutdown();
            foreach (var p in peers) p.Dispose();
        }
    }
}
