using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A session's command log runs the world again to the same state (docs/remake/sim-boundary.md §2: the simulation is a
/// function of initial state and command stream), whatever the frames of the live run looked like.
/// </summary>
public sealed class ReplayTests
{
    /// <summary>
    /// An offline session with irregular frames (presentation randomness, never the simulation's), commands now and then,
    /// a speed change, a refused command.
    /// </summary>
    static (SimHost Host, byte[] Log) Live(int frames = 400)
    {
        var (_, host, _) = SimKit.Offline();
        var frameTimes = new Random(7);
        for (int f = 0; f < frames; f++)
        {
            if (f == 10) host.Submit(new Note(5));
            if (f == 40) host.Submit(new SetGameSpeed(2));
            if (f == 41) { host.Submit(new SetDefenseFactor(0.3f)); host.Submit(new Note(-4)); host.Submit(new Note(6)); }
            if (f == 200) host.Submit(new SetGameSpeed(3));
            if (f == 300) host.Submit(new SetNearAllocationFactor(0.9f));
            double real = 0.004 + frameTimes.NextDouble() * 0.04;
            host.Advance(real * host.Clock.TimeScale, real);
        }
        host.FinishLog();
        var stream = new MemoryStream();
        host.Log.Write(stream, host.World.Catalog.Commands);
        return (host, stream.ToArray());
    }

    /// <summary>
    /// A session on a world loaded from a save (a continued match, a resynced player) logs from the save's tick and says so
    /// (<see cref="CommandLog.StartTick"/>): its replay runs from that save and reaches the live end; without the save it is refused
    /// with a clear message rather than run from the map.
    /// </summary>
    [Fact]
    public void ALogFromALoadedWorldSaysWhereItBeginsAndReplaysFromItsSave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var first = MatchKit.Build(map);
        var firstHost = MatchKit.Host(first);
        firstHost.Step(60);
        var bytes = firstHost.Save();
        var loaded = World.Load(first.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var host = MatchKit.Host(loaded);
        host.Step(50);
        host.FinishLog();
        Assert.Equal(loaded.BuiltTick, host.Log.StartTick);
        Assert.True(host.Log.StartTick > 0);
        var stream = new MemoryStream();
        host.Log.Write(stream, loaded.Catalog.Commands);
        var log = CommandLog.Read(stream.ToArray(), loaded.Catalog.Commands);
        Assert.Equal(host.Log.StartTick, log.StartTick);
        var refused = Assert.Throws<InvalidOperationException>(() => Replay.Run(loaded.Catalog, log, SimKit.Options()));
        Assert.Contains($"tick {log.StartTick}", refused.Message);
        var result = Replay.Run(loaded.Catalog, log, SimKit.Options(),
            inputs: new WorldInputs(MatchKit.Registry) { Save = SaveGame.Parse(bytes, MatchKit.Registry) });
        Assert.True(result.Matches && result.Proven, string.Join("; ", result.Mismatches));
        Assert.Equal(host.Log.EndStateHash, result.EndStateHash);
    }

    [Fact]
    public void AReplayReachesTheLiveRunsChecksumsAndEnd()
    {
        var (live, bytes) = Live();
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var log = CommandLog.Read(bytes, catalog.Commands);
        Assert.Equal(live.Log.Commands, log.Commands);
        Assert.Equal(live.Log.Checksums, log.Checksums);
        Assert.Equal(live.World.Setup, log.Setup);
        var result = Replay.Run(catalog, log, SimKit.Options());
        Assert.True(result.Matches, string.Join("; ", result.Mismatches));
        Assert.Equal(live.World.Tick, result.EndTick);
        Assert.Equal(live.Log.EndStateHash, result.EndStateHash);
        Assert.Equal(log.Checksums.Count, result.Compared);
        Assert.True(log.Commands.Count >= 7);
        Assert.Contains(log.Commands, c => c.Command is Note { Value: -4 });
    }

    [Fact]
    public void TheSameCommandsWithOtherFramesGiveTheSameState()
    {
        var (live, bytes) = Live();
        // the same log run tick by tick by the headless runner's way (no frames at all)
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var log = CommandLog.Read(bytes, catalog.Commands);
        var world = new World(catalog, log.Setup);
        var host = new SimHost(world, new ReplayTransport(log), SimKit.Options(0.1f));
        for (int t = 0; t <= log.EndTick; t++) host.Step();
        host.Flush();
        Assert.Equal(live.Log.EndStateHash, world.ComputeStateHash());
        Assert.Equal(live.World.System<Recorder>().Journal, world.System<Recorder>().Journal);
    }

    [Fact]
    public void AChangedCommandShowsAsADifferentChecksumFromItsNetTickOn()
    {
        var (live, bytes) = Live();
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var log = CommandLog.Read(bytes, catalog.Commands);
        int i = log.Commands.FindIndex(c => c.Command is SetDefenseFactor);
        var original = log.Commands[i];
        log.Commands[i] = original with { Command = new SetDefenseFactor(0.31f) };
        var result = Replay.Run(catalog, log, SimKit.Options());
        Assert.False(result.Matches);
        // offline the command ran between ticks: from the first net tick boundary after it the state differs, and the first check to
        // show it is that of the part holding the defence factor, at its next turn: at most a round of the parts later
        var first = log.Checksums.First(c => c.Tick > original.Tick);
        var mismatch = result.Mismatches[0];
        var parts = new World(catalog, log.Setup).CheckParts;
        Assert.InRange(mismatch.NetTick - first.NetTick, 0, parts.Count - 1);
        Assert.Equal("core.game.players", NetTickCheck.PartName(mismatch.Logged.Part, parts));
        Assert.Contains("core.game.players", mismatch.Difference);
        Assert.NotEqual(live.Log.EndStateHash, result.EndStateHash);
    }

    [Fact]
    public void APartialReplayComparesWhatItRan()
    {
        var (_, bytes) = Live();
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var log = CommandLog.Read(bytes, catalog.Commands);
        var result = Replay.Run(catalog, log, SimKit.Options(), ticks: 50);
        Assert.Equal(49, result.EndTick);
        Assert.Null(result.LoggedEndStateHash);
        Assert.Empty(result.Mismatches);
        Assert.True(result.Matches);
    }

    [Fact]
    public void ALogNeedsItsCommandsAndKeepsItsHeader()
    {
        var (live, bytes) = Live(50);
        var header = CommandLog.ReadHeader(bytes);
        Assert.Equal(new[] { 0, 1 }, header.Setup.Players);
        // without the test types the log's test.note is unknown
        var e = Assert.Throws<InvalidDataException>(() => CommandLog.Read(bytes, SimKit.Catalog(SimKit.CoreGame).Commands));
        Assert.Contains("test.note", e.Message);
        Assert.Throws<InvalidDataException>(() => CommandLog.Read(bytes[..^3], SimKit.Catalog(SimKit.CoreGame, SimKit.Test).Commands));
        Assert.Throws<InvalidDataException>(() => CommandLog.ReadHeader(new byte[] { 1, 2, 3 }));
        Assert.Equal(live.Log.EndTick, CommandLog.Read(bytes, SimKit.Catalog(SimKit.CoreGame, SimKit.Test).Commands).EndTick);
    }
}
