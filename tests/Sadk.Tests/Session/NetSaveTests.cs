using System.Net;
using Core.Game;
using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// Saving and loading network matches (docs/remake/multiplayer.md §9) on a real map with three peers over the UDP link on
/// 127.0.0.1: every machine saves after the same tick (the network autosave's gate) and the saves hold one world; a room starts from
/// a save, its humans take their players by name or by the host's swap, a human nobody takes becomes a computer player, and the
/// match runs on in lockstep; a network save loads offline with the other humans as computer players.
/// </summary>
public sealed class NetSaveTests
{
    sealed class Peer(string name, NetSession session) : IDisposable
    {
        public readonly string Name = name;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public readonly SortedDictionary<int, byte[]> Saves = new();

        public void Dispose() => Session.Shutdown();
    }

    const string MapName = "MP_4P_icicles";
    static readonly UdpNodeOptions Network = new() { DisconnectTimeoutMs = 2000, PingIntervalMs = 100, MaxConnectAttempts = 4, ReconnectDelayMs = 100 };

    static NetSessionOptions Options(SimulationCatalog catalog) => new()
    {
        PingSeconds = null,
        ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry)),
        ConnectSeconds = 0.6,
        // a soak's stops on the host, one after another, outlast the game's two tries back to it (3 + 2 x (0.6 + 4) s here): the
        // player would host alone beside it (seed 39: both on past tick 25000, apart). More tries keep the game's margin against a
        // hitch of seconds, and stay inside the host's 60 s wait for the player
    };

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

    // a match of three humans on the map, started from the map as the game's room starts it
    static Peer[] StartFromMap(SimulationCatalog catalog, LoadedMap map, int saveEvery)
    {
        var setup = MatchKit.Setup(map, (i, s) => i > 0 && i < 3 ? s with { Kind = SlotKind.RemoteHuman } : s);
        var options = Options(catalog);
        var hostLink = UdpLink.Listen(IPAddress.Loopback, 0, NetFaults.Node(Network));
        var peers = new List<Peer> { new("host", NetSession.Host(hostLink, catalog.Commands, options with { Name = "host" }, setup, Array.Empty<(string, string)>())) };
        for (int i = 1; i < 3; i++)
        {
            var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port), options: NetFaults.Node(Network));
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
            p.Host = new SimHost(p.World, p.Session, HostOptions(p)) { SaveEvery = saveEvery };
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
        }
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return all;
    }

    // a room of the given names (the host first, the others in join order) that starts from the save; arrange runs on the host's
    // session once the save is set
    static Peer[] StartFromSave(SimulationCatalog catalog, LoadedMap map, byte[] plain, string[] names, Action<NetSession>? arrange = null)
    {
        var options = Options(catalog);
        var hostLink = UdpLink.Listen(IPAddress.Loopback, 0, NetFaults.Node(Network));
        var host = NetSession.HostRoom(hostLink, catalog.Commands, options with { Name = names[0] }, map.Ref.Path, NetGuid.New(), maxPlayers: 3);
        var peers = new List<Peer> { new(names[0], host) };
        for (int i = 1; i < names.Length; i++)
        {
            var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port), options: NetFaults.Node(Network));
            var peer = new Peer(names[i], NetSession.Join(link, catalog.Commands, options with { Name = names[i], Guid = NetGuid.New() }));
            peers.Add(peer);
            PumpUntil(peers, () => peer.Session.LocalSlot >= 0);
        }
        var all = peers.ToArray();
        var (setup, _) = SaveGame.ReadStartOf(plain);
        Assert.NotNull(setup);
        Assert.True(host.SetRoomSave(RoomSave.Of("test", plain, setup!, 0), plain));
        arrange?.Invoke(host);
        PumpUntil(all, () => all.All(p => p.Session.Description.Save is not null));
        foreach (var p in all) p.Session.SendPlayerReady(true);
        PumpUntil(all, () => host.Description.AreAllSlotsReady());
        Assert.True(host.StartLoading());
        PumpUntil(all, () => all.All(p => p.Session.LoadingRequested));
        foreach (var p in all)
        {
            var save = SaveGame.Parse(p.Session.StartSave!, MatchKit.Registry);
            p.Session.SeatSave(save);
            p.World = World.Load(catalog, MatchKit.Registry, save);
            p.Host = new SimHost(p.World, p.Session, HostOptions(p));
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
        }
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return all;
    }

    // one driver step, as the game's: the host's world as a save when a resync wants it (a player that came back after its
    // connection ended), the host's load of a save into the running match and a player's load of the host's world when they are
    // wanted, the save the gate waits for, then a tick; a driver resumed on a loaded world keeps the autosave interval
    static void Step(Peer p)
    {
        Serve(p);
        p.Host!.Step(1);
    }

    // what a driver does for its session between two ticks, also when it runs no more ticks
    static void Serve(Peer p)
    {
        if (p.Session.ResyncSaveWanted is { } held && p.Host!.Net == held) p.Session.ProvideResyncSave(held, p.Host.Save());
        if (p.Session.MatchLoadWanted is { } load && p.Host!.Net == load.At)
        {
            int every = p.Host.SaveEvery;
            p.World = Loaded(p, load.Save);
            p.Host = SimHost.Resume(p.World, p.Session, HostOptions(p), load.At with { Tick = p.World.Tick });
            p.Host.SaveEvery = every;
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
            p.Session.ProvideMatchLoad(load.At, p.World.Tick, p.Host.Save());
        }
        if (p.Session.ResyncWanted is { } resync)
        {
            int every = p.Host!.SaveEvery;
            p.World = Loaded(p, resync.Save);
            p.Host = SimHost.Resume(p.World, p.Session, HostOptions(p), resync.At);
            p.Host.SaveEvery = every;
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
            p.Session.ResyncDone(resync.Round);
        }
        if (p.Host!.SaveDue is int due)
        {
            p.Saves[due] = p.Host.Save();
            p.Host.SaveTaken(due);
        }
    }

    // a save loaded with this machine's seats, as its running world has them (a room's match has no setup in its description)
    static World Loaded(Peer p, byte[] bytes)
    {
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        save.Seats = p.World!.Setup.Slots.Select(s => s.Kind).ToArray();
        return World.Load(p.World!.Catalog, MatchKit.Registry, save);
    }

    static void Run(Peer[] peers, int target, int timeoutMs = 180_000, [System.Runtime.CompilerServices.CallerMemberName] string test = "")
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        var faults = new NetFaults();
        // every machine runs, as a game's driver asks its gate and serves its session every frame, until all reached the target (a
        // soak's stops come before it, then its quiet tail); then the ones behind catch up with the first, so all stand at one tick
        int end = target + (NetFaults.On ? NetFaults.TailTicks : 0);
        bool reached = false;
        while (DateTime.UtcNow < deadline)
        {
            int lowest = peers.Min(p => p.World!.Tick);
            if (lowest >= end) { reached = true; break; }
            if (lowest >= target) faults.Quiet();
            for (int i = 0; i < peers.Length; i++)
            {
                faults.Watch(peers[i].Name, peers[i].Session);
                if (faults.Runs(i, peers.Length, _ => true, k => ((UdpLink)peers[k].Session.Link).Node)) Step(peers[i]);
            }
            Thread.Sleep(1);
        }
        while (reached && DateTime.UtcNow < deadline && peers.Max(p => p.World!.Tick) is var top && peers.Any(p => p.World!.Tick < top))
        {
            foreach (var p in peers)
            {
                if (p.World!.Tick < top) Step(p);
                else
                {
                    Serve(p);
                    p.Session.Pump();
                }
            }
            Thread.Sleep(1);
        }
        reached &= peers.All(p => p.World!.Tick == peers[0].World!.Tick);
        faults.Finish(test, peers.Select(p => (p.Name, p.World!.Tick, p.Session)), reached);
        if (reached) return;
        Assert.Fail($"the peers did not reach tick {target}: {string.Join(", ", peers.Select(p => $"{p.Name}@{p.World?.Tick} ({p.Session.Waiting ?? p.Session.Failure})"))}");
    }

    // the times a player came back after its connection ended (a loaded machine, a soak's stop, NetFaults): it got the host's world
    // then, and a resync's world that stands at a save tick is not saved again
    static int Returns(Peer p) => p.Session.Notices.Count(n => n.Kind == SessionNoticeKind.Reconnected);

    // the host loads a save into the running match once nothing else holds it (a player's return in a soak)
    static void LoadIntoMatch(Peer[] peers, byte[] save)
    {
        var host = peers[0];
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!host.Session.LoadIntoMatch(save, host.World!.Setup))
        {
            Assert.True(DateTime.UtcNow < deadline, "the host did not take the save into the running match");
            foreach (var p in peers) Step(p);
            Thread.Sleep(1);
        }
    }

    static void AssertEqual(IReadOnlyList<Peer> peers)
    {
        foreach (var p in peers.Skip(1))
        {
            Assert.Equal(peers[0].World!.Tick, p.World!.Tick);
            Assert.Equal(peers[0].World!.ComputeStateHash(), p.World.ComputeStateHash());
            Assert.Equal(peers[0].World!.ComputeStateHash(), p.World.ComputeStateHash());
        }
        Assert.All(peers, p => Assert.True(p.Session.InSync, $"{p.Name}: {p.Session.ChecksumReport}"));
        // every machine waits for the checks of the same players: those that play
        Assert.All(peers, p => Assert.True(p.Session.ExpectedChecksums == peers.Count, $"{p.Name} expects {p.Session.ExpectedChecksums} checks of {peers.Count} players"));
    }

    // a three-human match run to 260 ticks with a save every 100 ticks on every machine
    static (Peer[] Peers, SimulationCatalog Catalog, LoadedMap Map) SavedMatch()
    {
        var catalog = MatchKit.Catalog();
        var map = MatchKit.Map(MapName);
        var peers = StartFromMap(catalog, map, saveEvery: 100);
        Run(peers, 260);
        return (peers, catalog, map);
    }

    [Heavy]
    [Fact]
    public void EveryMachineSavesAfterTheSameTickAndTheSavesHoldOneWorld()
    {
        if (!MatchKit.Available) return;
        var (peers, catalog, _) = SavedMatch();
        try
        {
            // the gate held every machine after each 100th tick (100 and 200; a soak's tail runs on past 300), and the match went on in
            // step
            Assert.All(peers.Where(p => Returns(p) == 0), p => Assert.Equal(
                Enumerable.Range(1, p.World!.Tick / 100).Select(i => i * 100).Where(t => t < p.World.Tick), p.Saves.Keys.Where(t => t < p.World.Tick)));
            AssertEqual(peers);
            foreach (int tick in new[] { 100, 200 })
            {
                var loaded = peers.Where(p => p.Saves.ContainsKey(tick)).Select(p => (p, Save: SaveGame.Parse(p.Saves[tick], MatchKit.Registry))).ToList();
                Assert.Contains(loaded, x => x.p == peers[0]);
                var worlds = loaded.Select(x => World.Load(catalog, MatchKit.Registry, x.Save)).ToList();
                // one world in all of them: the checksums and state hashes agree
                Assert.All(worlds, w => Assert.Equal(tick, w.Tick));
                Assert.All(worlds, w => Assert.Equal(worlds[0].ComputeStateHash(), w.ComputeStateHash()));
                Assert.All(worlds, w => Assert.Equal(worlds[0].ComputeStateHash(), w.ComputeStateHash()));
                // what differs is the saving player's view: its own human local, the others remote
                foreach (var (p, save) in loaded)
                {
                    var slots = save.SavedSetup.Slots;
                    Assert.True(save.SavedSetup.Network);
                    Assert.Equal(SlotKind.LocalHuman, slots[p.Session.LocalPlayer].Kind);
                    Assert.Equal(2, slots.Count(s => s.Kind == SlotKind.RemoteHuman));
                    Assert.Equal(new[] { "host", "p1", "p2" }, slots.Take(3).Select(s => s.Name).ToArray());
                }
            }
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// The host loads a save into the running match (docs/remake/multiplayer.md §9): every machine holds at one net tick boundary,
    /// loads the save there with its own seats (the host its file, the players the host's loaded world), and the match runs on
    /// from the save's tick in lockstep. A player cannot load one, nor the host a second while the first waits.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheHostLoadsASaveIntoTheRunningMatchAndEveryMachineGoesOnFromIt()
    {
        if (!MatchKit.Available) return;
        var (peers, _, _) = SavedMatch();
        try
        {
            var host = peers[0];
            Assert.False(peers[1].Session.LoadIntoMatch(host.Saves[100], host.World!.Setup));
            LoadIntoMatch(peers, host.Saves[100]);
            Assert.False(host.Session.LoadIntoMatch(host.Saves[200], host.World!.Setup));
            var returned = peers.ToDictionary(p => p, Returns);
            // the load takes the match back to tick 100; run on to tick 400
            Run(peers, 400);
            // every machine loaded the save of tick 100 at the same boundary, then ran on in lockstep (a player that came back after
            // the load got the host's world of a later tick)
            Assert.All(peers.Where(p => Returns(p) == returned[p]), p => Assert.Equal(100, p.World!.BuiltTick));
            Assert.Equal(1, host.Session.Resyncs);
            Assert.All(peers.Skip(1), p => Assert.InRange(p.Session.Resyncs, 1, 1 + Returns(p)));
            Assert.All(peers, p => Assert.Equal(SlotKind.LocalHuman, p.World!.System<PlayerTable>()[p.Session.LocalPlayer].Kind));
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    /// <summary>
    /// A save the host loads into the match whose players all dropped before they were held (docs/remake/multiplayer.md §5): the host
    /// loads it alone at its boundary, the players who come back get the loaded world, and a load after it is taken again. Before,
    /// the drops ended the hold with the load still pending: the host went on without it and refused every later one.
    /// </summary>
    [Heavy]
    [Fact]
    public void ALoadWhosePlayersAllDroppedGoesOnForTheHostAndThePlayersComeBackToIt()
    {
        if (!MatchKit.Available) return;
        var (peers, _, _) = SavedMatch();
        try
        {
            var host = peers[0];
            // the match's identity, which the players' ways back name (docs/remake/multiplayer.md §5 "The match's identity")
            var match = host.Session.MatchId;
            Assert.True(match.IsValid);
            Assert.All(peers, p => Assert.Equal(match, p.Session.MatchId));
            static UdpNode NodeOf(Peer p) => ((UdpLink)p.Session.Link).Node;
            foreach (var p in peers.Skip(1)) NodeOf(p).Layer.Deaf = true;
            Assert.True(host.Session.LoadIntoMatch(host.Saves[100], host.World!.Setup));
            // the host alone: both players' connections end, and the host loads the save at its boundary
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (host.World!.BuiltTick != 100)
            {
                Assert.True(DateTime.UtcNow < deadline, $"the host did not load the save alone: {host.Session.Hang}");
                Step(host);
                Thread.Sleep(1);
            }
            Assert.All(peers.Skip(1), p => Assert.Equal(SlotState.Dropped, host.Session.Description.Slots[p.Session.LocalSlot].State));
            foreach (var p in peers.Skip(1)) NodeOf(p).Layer.Deaf = false;
            Run(peers, 400);
            AssertEqual(peers);
            // the load kept the match's identity: the players came back to it by name
            Assert.All(peers, p => Assert.Equal(match, p.Session.MatchId));
            // the next load is taken
            LoadIntoMatch(peers, host.Saves[200]);
            Run(peers, 500);
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void ARoomStartsFromASaveTheHumansTakeTheirPlayersByNameAndTheMatchRunsInLockstep()
    {
        if (!MatchKit.Available) return;
        var (old, catalog, map) = SavedMatch();
        byte[] plain = old[0].Saves[200];
        foreach (var p in old) p.Dispose();
        // p2 joins before p1 this time: by name each gets its own player back
        var peers = StartFromSave(catalog, map, plain, new[] { "host", "p2", "p1" });
        try
        {
            Assert.Equal(new[] { 0, 2, 1 }, peers.Select(p => p.Session.LocalPlayer).ToArray());
            // every machine starts from the save, in the same state
            Assert.All(peers, p => Assert.Equal(200, p.World!.Tick));
            Assert.All(peers, p => Assert.Equal(peers[0].World!.ComputeStateHash(), p.World!.ComputeStateHash()));
            Assert.All(peers, p => Assert.Equal(SlotKind.LocalHuman, p.World!.System<PlayerTable>()[p.Session.LocalPlayer].Kind));
            Run(peers, 500);
            // a room's match has no setup in its description (each machine built its own, BuildRoomSetup): the host's load into
            // it is measured against the setup its running world was built on, and every machine goes on from the save's tick
            Assert.Null(peers[0].Session.Description.Setup);
            LoadIntoMatch(peers, plain);
            var returned = peers.ToDictionary(p => p, Returns);
            Run(peers, 760);
            Assert.All(peers.Where(p => Returns(p) == returned[p]), p => Assert.Equal(200, p.World!.BuiltTick));
            AssertEqual(peers);
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void TheHostSwapsTwoSeatsAndAHumanNobodyTakesBecomesAComputerPlayer()
    {
        if (!MatchKit.Available) return;
        var (old, catalog, map) = SavedMatch();
        byte[] plain = old[0].Saves[200];
        foreach (var p in old) p.Dispose();
        // two of the three come back; the host plays p1's player and p1 the host's
        var peers = StartFromSave(catalog, map, plain, new[] { "host", "p1" }, host => Assert.True(host.SetSaveSeat(host.LocalSlot, 1)));
        try
        {
            Assert.Equal(new[] { 1, 0 }, peers.Select(p => p.Session.LocalPlayer).ToArray());
            foreach (var p in peers)
            {
                var table = p.World!.System<PlayerTable>();
                Assert.Equal(SlotKind.Computer, table[2].Kind);
                Assert.Equal(SlotKind.LocalHuman, table[p.Session.LocalPlayer].Kind);
                Assert.Equal(SlotKind.RemoteHuman, table[1 - p.Session.LocalPlayer].Kind);
                Assert.True(p.World.System<ComputerPlayerSystem>().FormerHumansPending);
                // a network match, with the names of who took the seats in its setup (the next save assigns them by name again)
                Assert.True(p.World.Setup.Network);
                Assert.Equal("host", p.World.StartSetup.Slots[1].Name);
                Assert.Equal("p1", p.World.StartSetup.Slots[0].Name);
            }
            Run(peers, 760);
            AssertEqual(peers);
            // the former human's computer player was activated at the first tick, on every machine
            Assert.All(peers, p => Assert.True(p.World!.System<ComputerPlayerSystem>().AiPlayers[2].Active));
        }
        finally { foreach (var p in peers) p.Dispose(); }
    }

    [Heavy]
    [Fact]
    public void ANetworkSaveLoadsOfflineWithTheOtherHumansAsComputerPlayers()
    {
        if (!MatchKit.Available) return;
        var (old, catalog, _) = SavedMatch();
        // a player's save (one that came back in a soak may lack the save of a tick its return's world stood at)
        byte[] plain = old[1].Saves.TryGetValue(200, out var at200) ? at200 : old[1].Saves.Last().Value;
        foreach (var p in old) p.Dispose();
        var save = SaveGame.Parse(plain, MatchKit.Registry);
        Assert.True(save.TakeOffline(2));
        var world = World.Load(catalog, MatchKit.Registry, save);
        var table = world.System<PlayerTable>();
        // the saving player (p1 on player 1) stays the local human; the host and p2 are computer players now
        Assert.Equal(SlotKind.LocalHuman, table[1].Kind);
        Assert.Equal(SlotKind.Computer, table[0].Kind);
        Assert.Equal(SlotKind.Computer, table[2].Kind);
        Assert.False(world.Setup.Network);
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed) with { LocalPlayer = 1 });
        host.Step(300);
        var ai = world.System<ComputerPlayerSystem>();
        Assert.True(ai.AiPlayers[0].Active);
        Assert.True(ai.AiPlayers[2].Active);
        Assert.False(ai.AiPlayers[1].Active);
    }
}
