using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Submit → transport → execution at the right tick → event → log (docs/remake/sim-boundary.md §4.1, §7; game-commands.md
/// §3.1-§3.3): offline commands run between two ticks with the previous tick's counter, in submission order; network-style
/// commands run at the start of the tick that closes a net tick, before its systems; a command is validated where it runs.
/// </summary>
public sealed class CommandPipelineTests
{
    [Fact]
    public void AnOfflineCommandRunsAtOnceBetweenTicksWithThePreviousTicksCounter()
    {
        var (world, host, transport) = SimKit.Offline();
        host.Advance(0, 0);                                   // tick 0
        Assert.True(host.Submit(new Note(1)).Queued);
        // inside the submission, as the original's QueueGameCommand dispatches it offline
        Assert.Equal(0, transport.Pending);
        Assert.Equal(new[] { "update 0", "note 1 at 0 from 0" }, world.System<Recorder>().Journal);
        Assert.Equal(new LoggedCommand(0, CommandPhase.BetweenTicks, 0, new Note(1)), Assert.Single(host.Log.Commands));
        var frame = host.Advance(0.01, 0.01);                 // no tick due; the gap's events are published
        Assert.Equal(0, frame.Ticks);
        var gap = Assert.Single(frame.Records);
        Assert.True(gap.BetweenTicks);
        Assert.Equal(0, gap.Tick);
        Assert.Equal(new SimEvent[] { new Noted(1), new CommandResolved(0, "test.note", CommandResult.Ok) }, gap.Events.ToArray());
        host.Advance(SimKit.Interval, SimKit.Interval);
        Assert.Equal(new[] { "update 0", "note 1 at 0 from 0", "update 1" }, world.System<Recorder>().Journal);
    }

    [Fact]
    public void CommandsRunInTheOrderTheyWereSubmittedBeforeTheFramesTicks()
    {
        var (world, host, _) = SimKit.Offline();
        host.Advance(0, 0);
        foreach (var v in new[] { 3, 1, 2 }) host.Submit(new Note(v));
        var frame = host.Advance(0.25, 0.25);                 // two ticks due
        Assert.Equal(new[] { "update 0", "note 3 at 0 from 0", "note 1 at 0 from 0", "note 2 at 0 from 0", "update 1", "update 2" },
                     world.System<Recorder>().Journal);
        Assert.Equal(new[] { true, false, false }, frame.Records.Select(r => r.BetweenTicks));
        Assert.Equal(new[] { 3, 1, 2 }, host.Log.Commands.Select(c => ((Note)c.Command).Value));
    }

    [Fact]
    public void BoundaryCommandsRunAtTheTickThatClosesANetTickBeforeItsSystems()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 }, NetTickLength = 4 });
        var transport = new ScriptedTransport();
        // the merged package that runs when net tick 1 closes: player 1's command arrived before player 0's
        transport.AtNetTick[1] = new() { new(1, new Note(10)), new(0, new Note(11)) };
        transport.AtNetTick[2] = new() { new(0, new SetGameSpeed(2)) };
        var host = new SimHost(world, transport, SimKit.Options());
        var records = host.Step(30).Records;
        var journal = world.System<Recorder>().Journal;
        int i = journal.IndexOf("note 10 at 7 from 1");
        Assert.Equal("update 6", journal[i - 1]);
        Assert.Equal("note 11 at 7 from 0", journal[i + 1]);
        Assert.Equal("update 7", journal[i + 2]);
        // S = 4 logic ticks per net tick; from the speed command at tick 11 on, S = 4 × 2
        Assert.Equal(new[] { (1, 3), (2, 7), (3, 11), (4, 19), (5, 27) }, transport.Ended.Select(e => (e.NetTick, e.Tick)));
        Assert.Equal(new[] { 3, 7, 11, 19, 27 }, records.Where(r => r.Checksum is not null).Select(r => r.Tick));
        Assert.Equal(8, host.Net.TicksPerNetTick);
        Assert.Equal(new[] { (7, CommandPhase.NetTickBoundary), (7, CommandPhase.NetTickBoundary), (11, CommandPhase.NetTickBoundary) },
                     host.Log.Commands.Select(c => (c.Tick, c.Phase)));
        // the speed command's events come first in its tick's record
        var speedTick = records.Single(r => r.Tick == 11);
        Assert.Equal(new SpeedChanged(2), speedTick.Events.Span[0]);
        Assert.Equal(transport.Started, host.Log.Checksums[0].Value);
    }

    [Fact]
    public void OfflineEveryTickClosesANetTickUntilTheSpeedPacksMore()
    {
        var (_, host, _) = SimKit.Offline();
        // the build's record (the world's begin and end) comes first, between ticks
        var first = host.Step(4).Records;
        Assert.True(first[0].BetweenTicks && first[0].Tick == -1);
        Assert.All(first.Skip(1), r => Assert.NotNull(r.Checksum));
        host.Submit(new SetGameSpeed(2));
        var after = host.Step(6).Records.Where(r => !r.BetweenTicks).ToList();
        Assert.Equal(new[] { false, true, false, true, false, true }, after.Select(r => r.Checksum is not null));
        Assert.Equal(1 + 4 + 3, host.Log.Checksums.Count);
    }

    [Fact]
    public void ACommandIsValidatedWhereItRunsAndARefusalChangesNothing()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        // this machine's player is 2, who does not take part
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options() with { LocalPlayer = 2 });
        host.Advance(0, 0);
        uint before = world.ComputeStateHash();
        host.Submit(new SetDefenseFactor(0.9f));
        host.Submit(new Note(-1));
        var gap = host.Advance(0, 0).Records.Single();
        Assert.Equal(new SimEvent[]
        {
            new CommandResolved(2, "core.game.defensefactor", CommandResult.Refused("player-inactive")),
            new CommandResolved(2, "test.note", CommandResult.Refused("negative")),
        }, gap.Events.ToArray());
        Assert.Equal(0.5f, world.System<PlayerTable>()[2].Military.DefenseFactor);
        Assert.Equal(before, world.ComputeStateHash());
        Assert.Equal(2, host.Log.Commands.Count);            // refused commands ran their validation: they are logged
        // the allocation factors have no active check in the original; a player index outside the table is refused
        host.Submit(new SetNearAllocationFactor(0.25f));
        host.Advance(0, 0);
        Assert.Equal(0.25f, world.System<PlayerTable>()[2].Military.NearFactor);
        var outside = new SimHost(new World(catalog, new MatchSetup { Players = new[] { 0 } }), new OfflineTransport(catalog.Commands), SimKit.Options() with { LocalPlayer = 9 });
        outside.Advance(0, 0);
        outside.Submit(new ResetMilitarySettings());
        Assert.Contains(new CommandResolved(9, "core.game.militaryreset", CommandResult.Refused("no-such-player")), SimKit.Events(outside.Advance(0, 0).Records));
    }

    [Fact]
    public void AnAcceptedSettingsCommandChangesTheStateAndTheChecksum()
    {
        var (world, host, _) = SimKit.Offline();
        host.Advance(0, 0);
        uint before = world.ComputeStateHash();
        host.Submit(new SetDefenseFactor(0.8f));
        host.Submit(new SetFarAllocationFactor(0.2f));
        host.Advance(0, 0);
        var military = world.View<IPlayersView>()!.MilitaryOf(0);
        Assert.Equal((0.8f, 0.2f), (military.DefenseFactor, military.FarFactor));
        Assert.NotEqual(before, world.ComputeStateHash());
        host.Submit(new ResetMilitarySettings());
        host.Advance(0, 0);
        Assert.Equal(before, world.ComputeStateHash());
    }

    [Fact]
    public void ADrawOutsideATickOrCommandTripsTheRandomFence()
    {
        var (world, host, _) = SimKit.Offline();
        host.Advance(0, 0);
        world.Random.Next();                                  // presentation code must never do this
        var e = Assert.Throws<InvalidOperationException>(() => host.Advance(SimKit.Interval, SimKit.Interval));
        Assert.Contains("random fence", e.Message);
    }

    [Fact]
    public void ATypeThatIsNoCommandOfTheSetIsRejectedAtOnce()
    {
        var (_, host, _) = SimKit.Offline();
        Assert.Throws<ArgumentException>(() => host.Submit(new NotRegistered()));
    }

    sealed record NotRegistered : IGameCommand
    {
        public void Execute(CommandContext ctx) { }
    }
}
