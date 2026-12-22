using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// A standing question over the players' contacts (<see cref="IPlayerContactsView"/>, what the match's music reads): every
/// slot's state, tribe and spotted flags as one line, which the read model's tests compare between a frame and the live world.
/// </summary>
sealed record ContactsQuery : IWorldQuery<string>
{
    public string Answer(IWorldView live)
    {
        var c = live.View<IPlayerContactsView>()!;
        var b = new System.Text.StringBuilder().Append(c.Slots);
        for (int slot = 0; slot < c.Slots; slot++)
        {
            b.Append(' ').Append(slot).Append(c.IsActive(slot) ? '+' : '-').Append(c.TribeOf(slot)?.Key ?? "none").Append(':');
            for (int other = 0; other < c.Slots; other++) b.Append(c.HasSpotted(slot, other) ? '1' : '0');
        }
        return b.ToString();
    }
}

/// <summary>
/// The read model's differential test (sim-boundary.md §4.4): a frame published at a tick holds the standing answers and the
/// session values of the live world at that tick, and the grid patches the records carry bring a copy of the grids along with
/// the live ones. An empty match, and a free game with its computer players on the synchronous driver and at the handoff of the
/// simulation thread. What the drawing reads of the entities comes with the change streams, whose differential tests are
/// <c>WorldStreamTests</c> and <c>SettlerStreamTests</c>.
/// </summary>
public sealed class ReadModelDifferentialTests(ITestOutputHelper output)
{
    static void AssertFrameIsTheWorld(World world, IWorldFrame frame, StandingQuery<string> contacts)
    {
        Assert.Equal(world.Tick, frame.Tick);
        Assert.True(frame.TryAnswer(contacts, out string? answered));
        Assert.Equal(new ContactsQuery().Answer(world), answered);
        Assert.Equal((world.Session.GameSpeed, world.Session.NetTickLength, world.Session.TicksPerNetTick),
            (frame.Session.GameSpeed, frame.Session.NetTickLength, frame.Session.TicksPerNetTick));
    }

    [Fact]
    public void AnEmptyMatchsFrameEqualsTheWorld()
    {
        var (world, host, _) = SimKit.Offline();
        var contacts = host.Watch(new ContactsQuery());
        for (int round = 0; round < 10; round++)
        {
            host.Step(7);
            AssertFrameIsTheWorld(world, host.PublishNow(), contacts);
        }
    }

    [Heavy]
    [Fact]
    public void AFreeGamesFrameEqualsTheWorld()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(clock, world.System<VillageSystem>().GameConfig.GameSpeed))
        {
            GridPatches = true,
        };
        var contacts = host.Watch(new ContactsQuery());
        var map = world.Map!;
        int[] heights = map.Heights.ToArray(), territory = map.Territory.ToArray();
        int patches = 0;
        long bytes = 0;
        void Apply(FrameTicks frame)
        {
            foreach (var record in frame.Records)
                foreach (var patch in record.Grids.Span)
                {
                    var target = patch.Layer == MapLayer.Heights ? heights : patch.Layer == MapLayer.Territory ? territory : null;
                    if (target is null) continue;
                    int width = patch.Layer == MapLayer.Heights ? map.VertexWidth : map.Width, w = patch.Rect.X1 - patch.Rect.X0 + 1;
                    var values = patch.Values<int>();
                    for (int y = patch.Rect.Y0, row = 0; y <= patch.Rect.Y1; y++, row += w)
                        values.Slice(row, w).CopyTo(target.AsSpan(y * width + patch.Rect.X0, w));
                    patches++;
                }
        }
        for (int round = 0; round < 12; round++)
        {
            Apply(host.Step(50));
            long before = GC.GetAllocatedBytesForCurrentThread();
            var frame = host.PublishNow();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            AssertFrameIsTheWorld(world, frame, contacts);
            Assert.True(heights.AsSpan().SequenceEqual(map.Heights), $"heights after tick {world.Tick}");
            Assert.True(territory.AsSpan().SequenceEqual(map.Territory), $"territory after tick {world.Tick}");
        }
        // and on the simulation thread: the frame it published between two ticks, of the live world's tick while its clock
        // stands (the comparison reads the live world on the simulation thread, as a question)
        host.StartThread();
        for (int i = 0; i < 120; i++)
        {
            double dt = 1 / 30.0;
            clock.Advance(dt);
            Apply(host.Advance(dt, dt));
            if (i % 20 != 0) continue;
            // the thread ran the ticks that were due, one after the other, and published once, after the first of them (a
            // frame is made when the main thread has taken the last one): the main thread takes that frame, and the thread,
            // idle now, publishes the world as it stands
            host.AwaitIdle();
            Apply(host.Advance(0, 0));
            host.AwaitIdle();
            Apply(host.Advance(0, 0));
            var frame = host.Shown.Frame!;
            // the frame's values first: the main thread holds it until it takes a newer one
            Assert.True(frame.TryAnswer(contacts, out string? answered));
            var (shownTick, shownSpeed) = (frame.Tick, frame.Session.GameSpeed);
            var (tick, live, speed) = SimKit.OnSimulation(host, w => (w.Tick, new ContactsQuery().Answer(w), w.Session.GameSpeed));
            Assert.Equal(tick, shownTick);
            Assert.Equal(live, answered);
            Assert.Equal(speed, shownSpeed);
        }
        host.StopThread();
        Assert.True(patches > 0);
        var p = host.Publication;
        output.WriteLine($"tick {world.Tick}: {patches} grid patches applied, {p.Count} publications, "
            + $"{p.PublishTotalMs / p.Count:0.000} ms each, {bytes / 12} bytes allocated per publication (synchronous rounds)");
    }
}
