using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The read model (sim-boundary.md §4.4): the three frames in rotation, a frame's tick and session values, publications without
/// garbage once the frames exist, the facade's live reads without the simulation thread, standing and one-shot queries and their
/// fences, posted commands, and the publication at the handoff of the simulation thread (a frame of the live world's tick).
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
        var (world, host, transport) = SimKit.Offline();
        transport.Submit(0, new Core.Game.SetGameSpeed(3));
        host.Step(5);
        var frame = host.PublishNow();
        Assert.Equal(world.Tick, frame.Tick);
        Assert.Equal(1, frame.Generation);
        Assert.Equal(3, world.Session.GameSpeed);
        Assert.Equal((world.Session.GameSpeed, world.Session.NetTickLength, world.Session.TicksPerNetTick),
            (frame.Session.GameSpeed, frame.Session.NetTickLength, frame.Session.TicksPerNetTick));
        // the frame keeps the session values of its tick
        transport.Submit(0, new Core.Game.SetGameSpeed(2));
        host.Step();
        Assert.Equal(2, world.Session.GameSpeed);
        Assert.Equal(3, frame.Session.GameSpeed);
        // the match's fixed values are the live world's; a frame holds no view (the drawing takes the tick records, the
        // interface asks questions)
        Assert.Same(world.Setup, frame.Setup);
        Assert.Same(world.Registry, frame.Registry);
        Assert.Null(frame.View<IPlayerContactsView>());
        Assert.False(frame.TryGet<IBuildingView>(new EntityId(1), out _));
        Assert.Null(frame.Map);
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
    public void PublishingAllocatesNothingOnceTheFramesExist()
    {
        var (_, host, _) = SimKit.Offline();
        var standing = host.Watch(new TickQuery());
        for (int i = 0; i < 6; i++)
        {
            host.Step();
            host.PublishNow();
        }
        // a publication that allocates does so each time (or every few times, a list that grows): at most one of 50 may, the
        // test thread's one-off work inside the full suite (a first use of a static, tiered compilation)
        var allocating = new List<long>();
        for (int i = 0; i < 50; i++)
        {
            host.Step();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var frame = host.PublishNow();
            int speed = frame.Session.GameSpeed;
            frame.TryAnswer(standing, out int tick);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (bytes != 0) allocating.Add(bytes);
            Assert.Equal(1, speed);
            Assert.Equal(frame.Tick, tick);
        }
        Assert.True(allocating.Count <= 1, $"{allocating.Count} of 50 publications allocated: {string.Join(", ", allocating)} bytes");
    }

    [Fact]
    public void WithoutTheSimulationThreadTheFacadeReadsTheLiveWorld()
    {
        var (world, host, _) = SimKit.Offline();
        var shown = host.Shown;
        Assert.Same(shown, ((IMatchHost)host).World);
        Assert.Same(world.View<IPlayerContactsView>(), shown.View<IPlayerContactsView>());
        host.Step(2);
        var frame = host.PublishNow();
        Assert.Same(frame, shown.Frame);
        // a frame shown changes no read: the views, the tick and the session are the live world's; the frame keeps its own
        Assert.Same(world.View<IPlayerContactsView>(), shown.View<IPlayerContactsView>());
        host.Step(3);
        Assert.Equal(world.Tick, shown.Tick);
        Assert.NotEqual(world.Tick, frame.Tick);
        Assert.Same(world.Session, shown.Session);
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
    /// Until a standing query is watched, nothing reads a frame, so the simulation thread publishes none.
    /// </summary>
    [Fact]
    public void NothingIsPublishedUntilSomethingReadsAFrame()
    {
        var (_, host, clock) = SimKit.Clocked();
        host.StartThread();
        for (int i = 0; i < 20; i++) SimKit.Frame(host, clock, 1 / 30.0);
        Assert.Equal(0, host.Publication.Count);
        Assert.Null(host.Shown.Frame);
        var standing = host.Watch(new TickQuery());
        for (int i = 0; i < 20; i++) SimKit.Frame(host, clock, 1 / 30.0);
        Assert.True(host.Publication.Count > 0);
        Assert.NotNull(host.Shown.Frame);
        Assert.True(host.Shown.TryAnswer(standing, out int tick));
        Assert.Equal(host.Shown.Frame!.Tick, tick);
        host.StopThread();
    }

    [Fact]
    public void TheFrameTheSimulationThreadPublishesIsOfTheWorldsTick()
    {
        var (world, host, clock) = SimKit.Clocked();
        // a frame is published while something reads it: a standing query, here over the players' contacts
        var contacts = host.Watch(new ContactsQuery());
        host.StartThread();
        QueryTicket<int>? ticket = null;
        CommandTicket? posted = null;
        for (int i = 0; i < 60; i++)
        {
            // the clock moves on; the main thread takes the last frame, the simulation thread runs what is due, serves what
            // was asked and publishes; the main thread takes that
            clock.Advance(1 / 30.0);
            SimKit.Settle(host);
            // the world stands (its clock does) and the frame shown is of its tick
            var frame = host.Shown.Frame;
            Assert.NotNull(frame);
            Assert.Equal(world.Tick, frame.Tick);
            if (i % 10 == 0)
            {
                // the frame's answer and session values are the live world's, read on the simulation thread as a question
                Assert.True(frame.TryAnswer(contacts, out string? answered));
                int shownSpeed = frame.Session.GameSpeed;
                var (live, speed) = SimKit.OnSimulation(host, w => (new ContactsQuery().Answer(w), w.Session.GameSpeed));
                Assert.Equal(live, answered);
                Assert.Equal(speed, shownSpeed);
            }
            if (i == 20)
            {
                ticket = host.Ask(new TickQuery());
                posted = host.Post(new Note(5));
                // an answer is handed over by a frame; the command the thread may have run already
                Assert.False(ticket.IsAnswered);
            }
            if (i == 21)
            {
                // served at the simulation thread's next service point, handed over with a frame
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

