using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A world's drop (docs/remake/mod-api.md M4, <see cref="World.Drop"/>, <see cref="SimSystem.OnWorldDropped"/>): its owner, the
/// tick driver (<see cref="SimHost.Dispose"/>), lets it go once; each system made is told once, in the reverse of the tick order,
/// on the thread that drops it, after the simulation's thread stopped; a world that is kept is told nothing; a world whose build
/// fails drops the systems it made. Each test has a game seed of its own, which keys what its systems saw (<see cref="DropLog"/>).
/// </summary>
public class WorldDropTests
{
    static readonly SimulationSource Drops = SimulationSource.Of("drop", typeof(DropFirst), typeof(DropSecond), typeof(FailsToStart));

    static readonly Lazy<SimulationCatalog> Catalog = new(() => SimKit.Catalog(SimKit.CoreGame, Drops));

    static World MakeWorld(uint seed) => new(Catalog.Value, new MatchSetup { Players = new[] { 0, 1 }, GameSeed = seed });

    static SimHost MakeHost(World world, ManualClock? clock = null) =>
        new(world, new OfflineTransport(Catalog.Value.Commands), clock is null ? SimKit.Options() : SimKit.Options(clock));

    static IReadOnlyList<string> DropsOf(uint seed) => DropLog.Of(seed).Where(l => l.StartsWith("drop:", StringComparison.Ordinal)).ToList();

    static string[] ReverseTickOrder(int thread) => [$"drop:drop.failing@{thread}", $"drop:drop.second@{thread}", $"drop:drop.first@{thread}"];

    [Fact]
    public void AHostDropsItsWorldOnceWhenItIsDisposed()
    {
        const uint seed = 0xD0D0_0101;
        var world = MakeWorld(seed);
        var host = MakeHost(world);
        host.Step(5);
        Assert.Empty(DropsOf(seed));
        Assert.False(world.Dropped);
        host.Dispose();
        // a second disposal, and the world's own drop after its host's, do nothing
        host.Dispose();
        world.Drop();
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(seed));
        Assert.True(world.Dropped);
        // no tick runs on a dropped world
        Assert.Throws<InvalidOperationException>(world.BeginTick);
    }

    [Fact]
    public void AWorldItsOwnerKeepsIsNotDropped()
    {
        const uint seed = 0xD0D0_0102;
        var clock = new ManualClock();
        var world = MakeWorld(seed);
        var host = MakeHost(world, clock);
        // its thread started and stopped, saved, its ticks run: the host still owns the world
        host.StartThread();
        SimKit.Frame(host, clock, SimKit.Interval * 6);
        host.StopThread();
        host.Save();
        host.Step(3);
        Assert.Empty(DropsOf(seed));
        Assert.False(world.Dropped);
        Assert.Equal(["start:drop.first", "start:drop.second", "start:drop.failing"], DropLog.Of(seed));
        host.Dispose();
    }

    /// <summary>
    /// A resync or a load replaces the match's world (the match's view is closed and a new one made, the headless run's host
    /// disposed and a new one made): the replaced world is dropped, the one that replaces it is not, until its own host goes.
    /// </summary>
    [Fact]
    public void AReplacedWorldIsDroppedAndTheOneThatReplacesItIsKept()
    {
        const uint replaced = 0xD0D0_0103, replacing = 0xD0D0_0104;
        var oldHost = MakeHost(MakeWorld(replaced));
        oldHost.Step(4);
        var bytes = oldHost.Save();
        var newWorld = MakeWorld(replacing);
        var newHost = MakeHost(newWorld);
        oldHost.Dispose();
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(replaced));
        Assert.Empty(DropsOf(replacing));
        newHost.Step(4);
        Assert.Equal(bytes.Length, newHost.Save().Length);
        Assert.Empty(DropsOf(replacing));
        newHost.Dispose();
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(replacing));
        Assert.Equal(3, DropsOf(replaced).Count);
    }

    [Fact]
    public void AThreadedHostStopsItsThreadAndDropsTheWorldOnTheCallingThread()
    {
        const uint seed = 0xD0D0_0105;
        var clock = new ManualClock();
        var world = MakeWorld(seed);
        var host = MakeHost(world, clock);
        host.StartThread();
        SimKit.Frame(host, clock, SimKit.Interval * 8);
        Assert.True(host.Threaded);
        host.Dispose();
        Assert.False(host.Threaded);
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(seed));
    }

    [Fact]
    public void AWorldWhoseBuildFailsDropsTheSystemsItMade()
    {
        var thrown = Assert.Throws<InvalidDataException>(() => MakeWorld(DropLog.FailingSeed));
        Assert.Contains("does not start", thrown.Message);
        // every system of the world was made before the build, and each is dropped once, the build's failure what is thrown
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(DropLog.FailingSeed));
    }

    [Fact]
    public void ADropThatFailsStillDropsEveryOtherSystem()
    {
        var world = MakeWorld(DropLog.FailingDropSeed);
        var host = MakeHost(world);
        host.Step(2);
        var thrown = Assert.Throws<InvalidOperationException>(host.Dispose);
        Assert.Contains("drop.failing", thrown.Message);
        Assert.True(world.Dropped);
        Assert.Equal(ReverseTickOrder(Environment.CurrentManagedThreadId), DropsOf(DropLog.FailingDropSeed));
        // dropped once: a second disposal does nothing
        host.Dispose();
        Assert.Equal(3, DropsOf(DropLog.FailingDropSeed).Count);
    }
}
