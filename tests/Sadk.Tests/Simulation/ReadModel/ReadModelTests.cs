using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The read model (sim-boundary.md §4.4): the three frames in rotation, the fence on a snapshot kept across frames, publications
/// without garbage once the frames exist, the facade's routing per view, standing and one-shot queries and their fences, posted
/// commands, and the publication at the handoff of the simulation thread (a frame of the live world's tick).
/// </summary>
public sealed class ReadModelTests
{
    sealed record TickQuery : IWorldQuery<int>
    {
        public int Answer(IWorldView live) => live.Tick;
    }

    sealed record RandomQuery : IWorldQuery<uint>
    {
        public uint Answer(IWorldView live) => ((World)live).Random.Next();
    }

    [Fact]
    public void APublicationShowsTheWorldAtItsTick()
    {
        var (world, host, _) = SimKit.Offline();
        host.Step(5);
        var frame = host.PublishNow();
        Assert.Equal(world.Tick, frame.Tick);
        Assert.Equal(1, frame.Generation);
        Assert.True(frame.Publishes(typeof(IPlayerContactsView)));
        Assert.True(frame.Publishes(typeof(IBuildingView)));
        Assert.Empty(FrameDiff.Compare(world, frame, host.Publication.Publishers));
    }

    [Fact]
    public void TheMainThreadTakesTheNewestFrame()
    {
        var (world, host, _) = SimKit.Offline();
        var publication = host.Publication;
        host.Step(2);
        publication.Publish();
        host.Step(3);
        publication.Publish();
        var first = publication.TakeFrame()!;
        Assert.Equal(world.Tick, first.Tick);
        Assert.True(first.IsFront);
        // nothing newer: the same frame
        Assert.Same(first, publication.TakeFrame());
        host.Step(1);
        publication.Publish();
        var second = publication.TakeFrame()!;
        Assert.NotSame(first, second);
        Assert.False(first.IsFront);
        Assert.Equal(world.Tick, second.Tick);
        Assert.Equal(3, publication.Count);
    }

    [Fact]
    public void ASnapshotReadAfterItsFrameWasRecycledThrows()
    {
        var (_, host, _) = SimKit.Offline();
        var contacts = host.PublishNow().View<IPlayerContactsView>()!;
        Assert.IsAssignableFrom<FrameSnapshot>(contacts);
        Assert.True(contacts.Slots > 0);
        host.Step();
        host.PublishNow();
        var e = Assert.Throws<InvalidOperationException>(() => contacts.Slots);
        Assert.Contains("read model fence", e.Message);
    }

    [Fact]
    public void PublishingAllocatesNothingOnceTheFramesExist()
    {
        var (_, host, _) = SimKit.Offline();
        var standing = host.Watch(new TickQuery());
        for (int i = 0; i < 6; i++)
        {
            host.Step();
            host.PublishNow();
        }
        // the live world's own walk of its buildings (the village's sorted map makes an enumerator) is not the publication's
        var ids = new List<EntityId>();
        long bytes = 0, live = 0;
        for (int i = 0; i < 50; i++)
        {
            host.Step();
            long query = GC.GetAllocatedBytesForCurrentThread();
            ids.Clear();
            host.World.Query(EntityKind.Building, new GridRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue), ids);
            live += GC.GetAllocatedBytesForCurrentThread() - query;
            long before = GC.GetAllocatedBytesForCurrentThread();
            var frame = host.PublishNow();
            var contacts = frame.View<IPlayerContactsView>()!;
            bool active = contacts.IsActive(0) && contacts.HasSpotted(0, 0) | true;
            frame.TryAnswer(standing, out int tick);
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(active);
            Assert.Equal(frame.Tick, tick);
        }
        Assert.Equal(live, bytes);
    }

    [Fact]
    public void TheFacadeReadsTheFrameOnlyForTheViewsSwitchedOver()
    {
        var (world, host, _) = SimKit.Offline();
        var shown = host.Shown;
        Assert.Same(shown, ((ISimHost)host).World);
        Assert.Same(world.View<IPlayerContactsView>(), shown.View<IPlayerContactsView>());
        shown.SwitchOver(typeof(IPlayerContactsView));
        // no frame shown: live
        Assert.Same(world.View<IPlayerContactsView>(), shown.View<IPlayerContactsView>());
        host.Step(2);
        var frame = host.PublishNow();
        Assert.IsType<PlayerContactsViewSnapshot>(shown.View<IPlayerContactsView>());
        // the session is not switched over: the live tick
        host.Step(3);
        Assert.Equal(world.Tick, shown.Tick);
        shown.SwitchOver(typeof(ISessionView));
        Assert.Equal(frame.Tick, shown.Tick);
        Assert.NotEqual(world.Tick, shown.Tick);
        shown.SwitchBack(typeof(IPlayerContactsView));
        Assert.Same(world.View<IPlayerContactsView>(), shown.View<IPlayerContactsView>());
    }

    [Fact]
    public void StandingAndOneShotQueriesAreAnsweredAtTheirTick()
    {
        var (world, host, _) = SimKit.Offline();
        var standing = host.Watch(new TickQuery());
        // before its first publication the facade answers it live
        Assert.Equal(world.Tick, host.Shown.Answer(standing));
        host.Step(4);
        var frame = host.PublishNow();
        Assert.True(frame.TryAnswer(standing, out int tick));
        Assert.Equal(world.Tick, tick);
        // without the simulation thread a one-shot query is answered at once
        var ticket = host.Ask(new TickQuery());
        Assert.True(ticket.IsAnswered);
        Assert.Equal(world.Tick, ticket.Result);
        standing.Dispose();
        host.Step();
        Assert.False(host.PublishNow().TryAnswer(standing, out _));
    }

    [Fact]
    public void AQueryThatDrawsARandomNumberIsStopped()
    {
        var (_, host, _) = SimKit.Offline();
        host.Watch(new RandomQuery());
        Assert.Contains("read model fence", Assert.Throws<InvalidOperationException>(() => host.PublishNow()).Message);
        var (_, other, _) = SimKit.Offline();
        Assert.Throws<InvalidOperationException>(() => other.Ask(new RandomQuery()));
    }

    /// <summary>
    /// Until a view or kind is switched over or a standing query is watched, nothing reads a frame, so the simulation thread
    /// publishes none at the handoff: a publication walks every published view of the live world.
    /// </summary>
    [Fact]
    public void NothingIsPublishedUntilSomethingReadsAFrame()
    {
        var (_, host, _) = SimKit.Offline();
        host.StartThread();
        for (int i = 0; i < 20; i++)
        {
            double dt = 1 / 30.0;
            host.Advance(dt, dt);
            host.BeginDraw();
            host.AwaitTicks();
        }
        Assert.Equal(0, host.Publication.Count);
        Assert.Null(host.Shown.Frame);
        host.Shown.SwitchOver(typeof(IBuildingView));
        for (int i = 0; i < 20; i++)
        {
            double dt = 1 / 30.0;
            host.Advance(dt, dt);
            host.BeginDraw();
            host.AwaitTicks();
        }
        Assert.True(host.Publication.Count > 0);
        Assert.NotNull(host.Shown.Frame);
        host.StopThread();
    }

    [Fact]
    public void AtTheHandoffTheFrameIsOfTheLiveWorldsTick()
    {
        var (world, host, _) = SimKit.Offline();
        host.Shown.SwitchOver(typeof(IBuildingView));
        host.StartThread();
        QueryTicket<int>? ticket = null;
        CommandTicket? posted = null;
        for (int i = 0; i < 60; i++)
        {
            double dt = 1 / 30.0;
            host.Advance(dt, dt);
            host.BeginDraw();
            host.AwaitTicks();
            // the main thread holds the world and the frame the drawing's ticks ended with
            var frame = host.Shown.Frame;
            Assert.NotNull(frame);
            Assert.Equal(world.Tick, frame.Tick);
            if (i % 10 == 0) Assert.Empty(FrameDiff.Compare(world, frame, host.Publication.Publishers));
            if (i == 20)
            {
                ticket = host.Ask(new TickQuery());
                posted = host.Post(new Note(5));
                Assert.False(ticket.IsAnswered);
                Assert.False(posted.IsDone);
            }
            if (i == 21)
            {
                // served at the end of the next drawing's ticks, handed over with its frame
                Assert.True(ticket!.IsAnswered);
                Assert.Equal(frame.Tick, ticket.Result);
                Assert.True(posted!.IsDone);
                Assert.True(posted.Result.Queued);
            }
        }
        Assert.True(world.Tick > 10);
        host.StopThread();
        Assert.Null(host.Shown.Frame);
        Assert.Contains(host.Log.Commands, c => c.Command is Note { Value: 5 });
    }

    [Fact]
    public void AViewListIsWalkedWithoutGarbage()
    {
        var list = new ViewList<int>();
        var source = new List<int> { 1, 2, 3 };
        IEnumerable<int> walked = list;
        int sum = 0;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            list.CopyFrom(source);
            foreach (int v in list) sum += v;
            foreach (int v in walked) sum += v;
            for (int i = 0; i < list.Count; i++) sum += list[i];
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            // the first round makes the array and the kept enumerator
            if (round > 0) Assert.Equal(0, bytes);
        }
        Assert.Equal(54, sum);
    }
}

