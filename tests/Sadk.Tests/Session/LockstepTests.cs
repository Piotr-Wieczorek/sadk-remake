using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// The lockstep session (network-session.md §3) over the in-process loopback: several peers, each with its own world and
/// tick driver, in one process.
/// </summary>
public sealed class LockstepTests
{
    sealed class Peer(string name, NetSession session)
    {
        public readonly string Name = name;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public bool Stopped;
        public uint Id => Session.Link.LocalId;
    }

    sealed class ManualClock
    {
        public double Now;
        public double Read() => Now;
    }

    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    static MatchSetup Setup(int humans)
    {
        var slots = new MatchSlot[MatchSetup.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i < humans ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot();
        return new MatchSetup { Players = Enumerable.Range(0, humans).ToArray(), Slots = slots };
    }

    // the original's rules: a player whose connection ends leaves at once, a desync is reported and not mended (the remake's own are
    // in RejoinTests)
    static NetSessionOptions Options(string name, ManualClock? clock = null) => new()
    {
        Name = name,
        PingSeconds = null,
        ReconnectSeconds = 0,
        Resyncs = 0,
        Clock = clock is null ? null : clock.Read,
    };

    static void PumpUntil(IEnumerable<Peer> peers, Func<bool> done, int rounds = 200)
    {
        for (int i = 0; i < rounds && !done(); i++)
            foreach (var p in peers) p.Session.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    /// <summary>
    /// A host and its clients through the join and the match start, each with its world and driver.
    /// </summary>
    static (LoopbackHub Hub, Peer Host, Peer[] Clients) Start(int clients, NetSessionOptions? hostOptions = null, Func<int, NetSessionOptions>? clientOptions = null,
        Func<long>? timestamp = null, Func<World, int, NetTickCheck>? clientCheck = null, SimulationCatalog? catalog = null)
    {
        catalog ??= Catalog;
        var hub = new LoopbackHub();
        var host = new Peer("host", NetSession.Host(hub.Host(), catalog.Commands, hostOptions ?? Options("host"), Setup(clients + 1), Array.Empty<(string, string)>()));
        var joined = Enumerable.Range(1, clients)
            .Select(i => new Peer($"c{i}", NetSession.Join(hub.Join(), catalog.Commands, clientOptions?.Invoke(i) ?? Options($"c{i}"))))
            .ToArray();
        var all = joined.Prepend(host).ToArray();
        PumpUntil(all, () => joined.All(c => c.Session.LocalSlot >= 0) && host.Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == clients + 1);
        Assert.True(host.Session.StartLoading());
        PumpUntil(all, () => all.All(p => p.Session.LoadingRequested));
        foreach (var p in all) Build(p, timestamp, p == host ? null : clientCheck, catalog);
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return (hub, host, joined);
    }

    static void Build(Peer p, Func<long>? timestamp = null, Func<World, int, NetTickCheck>? check = null, SimulationCatalog? catalog = null)
    {
        p.World = new World(catalog ?? Catalog, p.Session.LocalSetup, new WorldInputs { MatchSettings = p.Session.MatchSettings });
        p.Host = new SimHost(p.World, p.Session, SimKit.Options() with { LocalPlayer = p.Session.LocalPlayer, Timestamp = timestamp, LongestSleepMilliseconds = timestamp is null ? 50 : 1, Check = check });
        p.Session.StateHashes = p.World.ComputeStateHashes;
        p.Session.CheckParts = p.World.CheckParts;
    }

    /// <summary>
    /// Steps every running peer one tick at a time until all reach the tick; <c>atTick</c> runs between ticks.
    /// </summary>
    static void Run(Peer[] peers, int tick, Action<Peer, int>? atTick = null, int maxRounds = 100_000)
    {
        for (int round = 0; round < maxRounds; round++)
        {
            bool all = true;
            foreach (var p in peers)
            {
                if (p.Stopped || p.World!.Tick >= tick) continue;
                all = false;
                int before = p.World.Tick;
                atTick?.Invoke(p, before);
                p.Host!.Step(1);
            }
            if (all) return;
        }
        Assert.Fail($"the peers did not reach tick {tick}: {string.Join(", ", peers.Select(p => $"{p.Name} at {p.World!.Tick} ({p.Session.Waiting})"))}");
    }

    static IEnumerable<(int Tick, int Sender, string Command)> Commands(Peer p) =>
        p.Host!.Log.Commands.Where(c => c.Phase == CommandPhase.NetTickBoundary).Select(c => (c.Tick, c.Sender, c.Command.ToString()!));

    [Fact]
    public void TwoPeersWithCommandsFromBothStayEqual()
    {
        var (_, host, clients) = Start(1);
        var client = clients[0];
        var peers = new[] { host, client };
        var submitted = new Dictionary<string, int>();
        Run(peers, 200, (p, tick) =>
        {
            if (tick is 10 or 37 or 90)
            {
                var note = new Note(p == host ? tick : 1000 + tick);
                Assert.True(p.Host!.Submit(note).Queued);
                submitted[note.ToString()] = p.Host.Net.NetTick;
            }
        });
        Assert.Equal(host.Host!.Log.Checksums, client.Host!.Log.Checksums);
        Assert.Equal(host.World!.ComputeStateHash(), client.World!.ComputeStateHash());
        var commands = Commands(host).ToList();
        Assert.Equal(commands, Commands(client));
        Assert.Equal(6, commands.Count(c => c.Command.StartsWith("Note")));
        Assert.Contains(commands, c => c.Sender == 0 && c.Command == new Note(10).ToString());
        Assert.Contains(commands, c => c.Sender == 1 && c.Command == new Note(1010).ToString());
        // the two-net-tick delay: queued in net tick T, executed at the logic tick that closes net tick T + 2
        foreach (var c in commands.Where(c => c.Command.StartsWith("Note")))
            Assert.Equal(host.Host.Log.Checksums.First(s => s.NetTick == submitted[c.Command] + 3).Tick, c.Tick);
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.DoesNotContain(host.Session.Notices.Concat(client.Session.Notices), n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.Error);
    }

    /// <summary>
    /// Two peers whose ticks run on threads of their own, each by its own clock (<see cref="SimHost.StartThread"/>;
    /// docs/remake/sim-boundary.md §4.3), with a main thread each that takes the records and posts commands at its own
    /// moments: the gate holds each thread at a net tick until the other's data is there, and both run the same commands at
    /// the same ticks to the same checksums. The session's events are raised on the main thread alone.
    /// </summary>
    [Fact]
    public void TwoPeersOnThreadsOfTheirOwnStayEqual()
    {
        // each simulation thread by a clock 50 times the real one: 400 ticks a second
        var (_, host, clients) = Start(1, timestamp: () => System.Diagnostics.Stopwatch.GetTimestamp() * 50);
        var client = clients[0];
        var peers = new[] { host, client };
        int main = Environment.CurrentManagedThreadId, elsewhere = 0;
        foreach (var p in peers)
        {
            p.Session.EventThread = main;
            p.Session.DescriptionChanged += _ => { if (Environment.CurrentManagedThreadId != main) elsewhere++; };
            p.Host!.StartThread();
        }
        var r = new Random(11);
        var tickets = new List<CommandTicket>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (peers.Any(p => p.Host!.Clock.Tick < 320))
            {
                Assert.True(watch.Elapsed.TotalSeconds < 120, $"the peers stand at {host.Host!.Clock.Tick} ({host.Host.Clock.Stalled}) and {client.Host!.Clock.Tick} ({client.Host.Clock.Stalled})");
                foreach (var p in peers)
                {
                    p.Host!.Advance(0, 0);
                    p.Session.RaiseEvents();
                    if (p.Host.Clock.Tick is > 5 and < 220 && r.Next(6) == 0)
                        tickets.Add(p.Host.Post(new Note((p == host ? 0 : 1000) + tickets.Count)));
                }
                Thread.Sleep(r.Next(0, 3));
            }
        }
        finally
        {
            foreach (var p in peers) p.Host!.StopThread();
        }
        Assert.Equal(0, elsewhere);
        Assert.True(tickets.Count > 5, $"{tickets.Count} commands posted");
        Assert.All(tickets, t => Assert.True(t.IsDone && t.Result.Queued, $"{t.Command}: {t.Result}"));
        // the threads stopped where each stood: on the synchronous driver both go on to the same tick
        Run(peers, Math.Max(host.World!.Tick, client.World!.Tick) + 1);
        Assert.Equal(host.Host!.Log.Checksums, client.Host!.Log.Checksums);
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
        var commands = Commands(host).ToList();
        Assert.Equal(commands, Commands(client));
        Assert.Equal(tickets.Count, commands.Count(c => c.Command.StartsWith("Note")));
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.DoesNotContain(host.Session.Notices.Concat(client.Session.Notices), n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.Error);
    }

    [Fact]
    public void AJoinerIsRefusedByEachGate()
    {
        var hub = new LoopbackHub();
        var setup = Setup(2);
        var hostOptions = Options("host") with { ContentHash = 11, Password = "secret" };
        var host = NetSession.Host(hub.Host(), Catalog.Commands, hostOptions, setup, Array.Empty<(string, string)>());

        string Refusal(NetSessionOptions o)
        {
            var client = NetSession.Join(hub.Join(), Catalog.Commands, o);
            for (int i = 0; i < 20 && client.State != NetSessionState.None && client.LocalSlot < 0; i++)
            {
                host.Pump();
                client.Pump();
            }
            return client.State == NetSessionState.None ? client.Failure! : "joined";
        }

        var good = Options("j") with { ContentHash = 11, Password = "secret" };
        Assert.Equal("!VERSION MISMATCH", Refusal(good with { ProtocolVersion = 34688 }));
        Assert.Equal("!CHECKSUM MISMATCH", Refusal(good with { ContentHash = 12 }));
        Assert.Equal("!PASSWORD_MISMATCH", Refusal(good with { Password = "guess" }));
        Assert.Equal("!PASSWORD_MISMATCH", Refusal(good with { Password = null }));
        Assert.Equal("joined", Refusal(good));
        Assert.Equal("!GAME FULL", Refusal(good with { Guid = NetGuid.New() }));
        Assert.Equal(4, host.Notices.Count(n => n.Kind == SessionNoticeKind.Refused) - 1);
        Assert.Equal(1, host.Description.Slots[1].PlayerIndex);
        Assert.Equal("j", host.Description.Slots[1].Name);
    }

    [Fact]
    public void ALeaverIsRemovedByPlayerLeftAtTheSameTickOnBoth()
    {
        var (_, host, clients) = Start(2);
        var peers = clients.Prepend(host).ToArray();
        var leaver = clients[1];
        Run(peers, 40);
        leaver.Session.Leave();
        for (int round = 0; round < 10_000 && !leaver.Session.LeaveCompleted; round++)
            foreach (var p in peers) p.Host!.Step(1);
        Assert.True(leaver.Session.LeaveCompleted);
        leaver.Stopped = true;
        leaver.Session.Shutdown();
        var stayed = new[] { host, clients[0] };
        Run(stayed, host.World!.Tick + 80);
        Run(stayed, Math.Max(host.World.Tick, clients[0].World!.Tick));
        var left = Commands(host).Where(c => c.Command.StartsWith("PlayerLeft")).ToList();
        // the clean leave and the dropped connection each queue one (network-session.md §3.10)
        Assert.Equal(2, left.Count);
        Assert.All(left, c => Assert.Equal("PlayerLeft { Player = 2 }", c.Command));
        Assert.Equal(left, Commands(clients[0]).Where(c => c.Command.StartsWith("PlayerLeft")));
        Assert.Equal(host.World.ComputeStateHash(), clients[0].World!.ComputeStateHash());
        Assert.Equal(2, host.Session.ExpectedChecksums);
        Assert.Equal(SlotState.Left, host.Session.Description.Slots[2].State);
        Assert.True(host.Session.InSync, host.Session.ChecksumReport);
    }

    /// <summary>
    /// What the world does for a leaver is the leaver command's handler stack (the rule slot of a leaver,
    /// docs/remake/multiplayer.md §5 "A player who leaves"): a mod's layer on <c>core.game.playerleft</c> runs on every peer at
    /// the same tick, with the player index the host's session gave the command.
    /// </summary>
    [Fact]
    public void AModsLayerOnTheLeaverCommandRunsOnEveryPeer()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test, SimulationSource.Of("leaver", typeof(NotesTheLeaver)));
        var (_, host, clients) = Start(2, catalog: catalog);
        var peers = clients.Prepend(host).ToArray();
        var leaver = clients[1];
        Run(peers, 40);
        leaver.Session.Leave();
        for (int round = 0; round < 10_000 && !leaver.Session.LeaveCompleted; round++)
            foreach (var p in peers) p.Host!.Step(1);
        leaver.Stopped = true;
        leaver.Session.Shutdown();
        var stayed = new[] { host, clients[0] };
        Run(stayed, host.World!.Tick + 80);
        Run(stayed, Math.Max(host.World.Tick, clients[0].World!.Tick));
        var noted = host.World.System<Recorder>().Journal.Where(l => l.StartsWith("left ", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "left 2", "left 2" }, noted);
        Assert.Equal(noted, clients[0].World!.System<Recorder>().Journal.Where(l => l.StartsWith("left ", StringComparison.Ordinal)));
        Assert.True(host.Session.InSync, host.Session.ChecksumReport);
    }

    [Fact]
    public void TheNetTickLengthChangesAtTheSameTickOnEveryPeer()
    {
        var clock = new ManualClock();
        var (hub, host, clients) = Start(1, Options("host", clock) with { PingSeconds = 1 }, i => Options($"c{i}", clock));
        var peers = new[] { host, clients[0] };
        Run(peers, 20);
        Assert.True(host.Session.RequestNetTickLength(2));
        Run(peers, 100);
        Assert.Equal(2, host.World!.Session.NetTickLength);
        Assert.Equal(2, clients[0].World!.Session.NetTickLength);
        Assert.Equal(2, clients[0].Session.NetTickLength);
        // the host's adaptation from the ping: 300 ms over DSL-like connections → ceil(300 × 0.5 × 1.1 × 0.01) = 2;
        // 700 ms → 4
        Assert.Equal(2, NetSession.NetTickLengthFor(300, 3));
        Assert.Equal(1, NetSession.NetTickLengthFor(20, 4));
        Assert.Equal(9, NetSession.NetTickLengthFor(5000, 0));
        hub.SetLatency(clients[0].Id, 700);
        clock.Now += 2;
        Run(peers, 200);
        Assert.Equal(4, host.World.Session.NetTickLength);
        var changes = Commands(host).Where(c => c.Command.StartsWith("SetNetTickLength")).ToList();
        Assert.Equal(new[] { "SetNetTickLength { Length = 2 }", "SetNetTickLength { Length = 4 }" }, changes.Select(c => c.Command));
        Assert.Equal(changes, Commands(clients[0]).Where(c => c.Command.StartsWith("SetNetTickLength")));
        Assert.Equal(host.Host!.Log.Checksums, clients[0].Host!.Log.Checksums.Take(host.Host.Log.Checksums.Count));
    }

    [Fact]
    public void AStallIsReportedAndTheTimeoutDropsTheSilentPeer()
    {
        var clock = new ManualClock();
        var (hub, host, clients) = Start(1, Options("host", clock) with { StallTimeoutSeconds = 5 }, i => Options($"c{i}", clock));
        var client = clients[0];
        var peers = new[] { host, client };
        Run(peers, 30);
        hub.Hold(client.Id, true);
        for (int i = 0; i < 60; i++)
            foreach (var p in peers) p.Host!.Step(1);
        int stalledAt = host.World!.Tick;
        var stall = host.Session.Stall;
        Assert.NotNull(stall);
        Assert.Equal(new[] { 1 }, stall!.Slots);
        Assert.Equal(new[] { "c1" }, stall.Names);
        Assert.Contains("c1", host.Session.Waiting);
        Assert.True(host.Host!.Step(1).Stalled);
        Assert.Equal(stalledAt, host.World.Tick);
        // the timeout: the host drops the silent client, which leaves as a lost connection does
        clock.Now += 6;
        host.Session.Pump();
        Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.StallTimeout && n.Slot == 1);
        client.Stopped = true;
        Run(new[] { host }, stalledAt + 40);
        Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.Left && n.Slot == 1);
        Assert.Contains(Commands(host), c => c.Command == "PlayerLeft { Player = 1 }");
        Assert.Null(host.Session.Stall);
    }

    [Fact]
    public void AnInducedDesyncIsDetectedWithTheSystemNamed()
    {
        var (_, host, clients) = Start(1);
        var client = clients[0];
        var peers = new[] { host, client };
        // a round of the check's parts after the perturbation, and the packages' delay (four ticks a net tick)
        Run(peers, 50 + (host.World!.CheckParts.Count + 4) * 4, (p, tick) =>
        {
            if (p == client && tick == 50) p.World!.System<Recorder>().Journal.Add("perturbed");
        });
        foreach (var p in peers)
        {
            Assert.Contains(p.Session.Notices, n => n.Kind == SessionNoticeKind.Desync);
            var report = Assert.Single(p.Session.DesyncReports);
            var system = Assert.Single(report.Systems);
            Assert.Equal("test.recorder", system.System);
            Assert.False(p.Session.InSync);
            // the check of the recorder's turn named it, and the player's letter with it
            Assert.Equal("test.recorder", p.Session.DesyncPart);
            Assert.Contains(p.Session.Notices, n => n.Kind == SessionNoticeKind.Desync && n.Message!.Args.SequenceEqual(new[] { "test.recorder" }));
        }
        // the recorder's state differs from net tick 13 on (the first to begin after tick 50, four ticks a net tick); its hash goes
        // with the net ticks whose turn is its part, so the first differing check is taken at the first such net tick from 13 on,
        // at most N - 1 later for N parts, and seen at the boundary whose package carries it: two net ticks after it was taken
        var parts = host.World!.CheckParts;
        int part = parts.ToList().IndexOf("test.recorder"), first = 50 / 4 + 1;
        int taken = first + (part - first % parts.Count + parts.Count) % parts.Count;
        Assert.InRange(taken - first, 0, parts.Count - 1);
        Assert.Equal(taken + 2 + 1, host.Session.DesyncReports[0].NetTick);
    }

    /// <summary>
    /// Every part of the check (docs/remake/multiplayer.md §6) is seen within one round of the parts when it alone parts: the random
    /// generator and the id counter at the net tick they part, a part of the world at its next turn. The part is played as parted
    /// by the check alone (<see cref="SimHostOptions.Check"/>), so each part is tried without knowing how to change its state.
    /// </summary>
    [Fact]
    public void EveryPartsDifferenceIsSeenWithinOneRoundOfTheParts()
    {
        var parts = new World(Catalog, Setup(2), new WorldInputs()).CheckParts;
        Assert.True(parts.Count > 10, $"{parts.Count} parts");
        foreach (var name in parts.Prepend("ids").Prepend("random"))
        {
            const int From = 30;
            var (_, host, clients) = Start(1, clientCheck: (w, n) =>
            {
                var c = w.ComputeNetTickCheck(n);
                if (n < From) return c;
                return name switch
                {
                    "random" => c with { Random = ~c.Random },
                    "ids" => c with { Ids = c.Ids + 1 },
                    _ => parts[c.Part] == name ? c with { Hash = ~c.Hash } : c,
                };
            });
            var peers = new[] { host, clients[0] };
            int ticksPerNetTick = host.World!.Session.TicksPerNetTick;
            Run(peers, (From + parts.Count + 4) * ticksPerNetTick);
            // the first: a part that parts only on its turn agrees again at the next net tick and parts again a round later
            var desync = host.Session.Notices.First(n => n.Kind == SessionNoticeKind.Desync);
            int part = parts.ToList().IndexOf(name);
            int taken = part < 0 ? From : From + (part - From % parts.Count + parts.Count) % parts.Count;
            Assert.Contains($"!DESYNC DETECTED at net tick {taken + 3}:", desync.Text);
            Assert.Equal(name switch { "random" => "random generator", "ids" => "unique id counter", _ => name }, host.Session.DesyncPart);
        }
    }

    [Fact]
    public void TheEventsAndPackagesHaveTheirWireForm()
    {
        var codec = new NetCodec(Catalog.Commands);
        var guid = NetGuid.New();
        var check = new NetTickCheck(0xdeadbeef, 5, 3, 0x12345678);
        var sum = codec.Encode(new UserChecksumEvent(7, check, guid) { SenderId = NetIds.Host, SenderSlot = 0 });
        // class tag, type id, sender net id, sender slot, net tick, then the remake's check where the original's checksum stands (the
        // generator's state, the id counter and the part as variable-length numbers, the part's hash), raw NetGUID (vftable pointer
        // b4 42 7d 00)
        Assert.Equal(new byte[] { 0x50, 0x50, 0x55, 0x55, 0x09, 0x00, 0x03, 0x00, 0xcc, 0xff, 0xff, 0xef, 0, 0, 0, 0, 7, 0, 0, 0, 0xef, 0xbe, 0xad, 0xde, 0x05, 0x03, 0x78, 0x56, 0x34, 0x12, 0xb4, 0x42, 0x7d, 0x00 }, sum[..34]);
        Assert.Equal(16 + 4 + 10 + 20, sum.Length);
        var back = Assert.IsType<UserChecksumEvent>(codec.Decode(sum));
        Assert.Equal((7, check, guid), (back.Tick, back.Checksum, back.Guid));
        // a game command with an original id travels in the remake's form under that id (0x20023 GE_Logic_SpeedUp; one wire form,
        // docs/remake/multiplayer.md §2): the class, the id, the sender, then the registry form as a block
        Assert.True(Catalog.Commands.TryGetByOriginal(0x20023, out var speedType));
        var speed = (IGameCommand)Activator.CreateInstance(speedType.Type, 2)!;
        var bytes = codec.Encode(new CommandEvent(speed) { SenderId = 1, SenderSlot = 1 });
        Assert.Equal(new byte[] { 0x01, 0x01, 0xdc, 0x5a, 0x23, 0x00, 0x02, 0x00, 1, 0, 0, 0, 1, 0, 0, 0, 8, 0xa3, 0x80, 0x08, 4, 2, 0, 0, 0 }, bytes);
        Assert.Equal(speed, Assert.IsType<CommandEvent>(codec.Decode(bytes)).Command);
        // a mod's command travels in the same form
        var note = Assert.IsType<CommandEvent>(codec.Decode(codec.Encode(new CommandEvent(new Note(5)))));
        Assert.Equal(new Note(5), note.Command);
        // the session description with the remake's block
        var d = new SessionDescription { GameName = "game", MapName = "maps/x", MaxPlayers = 2, GameSeed = 99, Setup = Setup(2), MatchSettings = new[] { ("a", "1") } };
        d.Slots[1].Name = "p1";
        var info = Assert.IsType<GameInformationEvent>(codec.Decode(codec.Encode(new GameInformationEvent(NetEventIds.GameInformation, d))));
        Assert.Equal(("game", "maps/x", (sbyte)2, 99u, "p1"), (info.Description.GameName, info.Description.MapName, info.Description.MaxPlayers, info.Description.GameSeed, info.Description.Slots[1].Name));
        Assert.Equal(d.Setup, info.Description.Setup);
        Assert.Equal(d.MatchSettings, info.Description.MatchSettings);
        // a tick package: "2S", the net tick, "8K", the events
        var package = new TickPackage(3);
        package.AddEvent(sum);
        var wire = package.ToBytes();
        Assert.Equal(new byte[] { 0x32, 0x53, 3, 0, 0, 0, 0x38, 0x4b }, wire[..8]);
        Assert.True(TickPackage.IsPackage(wire, out int tick) && tick == 3);
        var merged = new TickPackage(3);
        Assert.True(merged.AppendBlock(wire, 1));
        Assert.False(merged.AppendBlock(wire, 1));
        Assert.False(new TickPackage(4).AppendBlock(wire, 1));
        Assert.Equal(sum, merged.Events());
        // Public snapshots stay independent of later appends and of the session's reader.
        var snapshot = merged.Events();
        snapshot[0] ^= 1;
        Assert.True(merged.AppendBlock(wire, 2));
        Assert.Equal(sum.Concat(sum), merged.Events());
        Assert.Equal(sum.Length * 2, merged.EventBytes);
    }
}

/// <summary>
/// A layer on the leaver command (<c>core.game.playerleft</c>, the rule slot of a leaver): notes the leaver in the recorder's
/// journal and keeps what the base game does.
/// </summary>
[SlotImplementation("core.game.playerleft")]
public sealed class NotesTheLeaver(ICommandHandler below) : CommandHandler<Core.Game.Victory.PlayerLeft>(below)
{
    public override void Execute(Core.Game.Victory.PlayerLeft command, CommandContext ctx)
    {
        ctx.World.System<Recorder>().Journal.Add($"left {command.Player}");
        base.Execute(command, ctx);
    }
}
