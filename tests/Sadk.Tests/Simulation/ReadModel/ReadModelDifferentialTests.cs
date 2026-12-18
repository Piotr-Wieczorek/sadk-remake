using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The read model's differential test (sim-boundary.md §4.4): a frame published at a tick equals the live world at that tick in
/// every view a publisher registers (<see cref="FrameDiff"/>), and the grid patches the records carry bring a copy of the grids
/// along with the live ones. An empty match, and a free game with its computer players on the synchronous driver and at the
/// handoff of the simulation thread.
/// </summary>
public sealed class ReadModelDifferentialTests(ITestOutputHelper output)
{
    [Fact]
    public void AnEmptyMatchsFrameEqualsTheWorld()
    {
        var (world, host, _) = SimKit.Offline();
        for (int round = 0; round < 10; round++)
        {
            host.Step(7);
            Assert.Empty(FrameDiff.Compare(world, host.PublishNow(), host.Publication.Publishers));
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
        var map = world.Map!;
        int[] heights = map.Heights.ToArray(), territory = map.Territory.ToArray();
        int patches = 0, buildings = 0;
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
            Assert.Empty(FrameDiff.Compare(world, frame, host.Publication.Publishers));
            Assert.True(heights.AsSpan().SequenceEqual(map.Heights), $"heights after tick {world.Tick}");
            Assert.True(territory.AsSpan().SequenceEqual(map.Territory), $"territory after tick {world.Tick}");
            var ids = new List<EntityId>();
            frame.Query(EntityKind.Building, new GridRect(0, 0, map.Width, map.Height), ids);
            buildings = ids.Count;
        }
        // and on the simulation thread: the frame it published between two ticks, of the live world's tick while its clock
        // stands (a frame holds what is switched over: here every publisher's view; the comparison reads the live world on
        // the simulation thread, as a question)
        foreach (var publisher in host.Publication.Publishers.Systems.Concat(host.Publication.Publishers.Entities))
            host.Shown.SwitchOver(publisher.View);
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
            Assert.Equal(world.Tick, frame.Tick);
            Assert.Empty(SimKit.OnSimulation(host, w => FrameDiff.Compare(w, frame, host.Publication.Publishers)));
        }
        host.StopThread();
        Assert.True(buildings > 0);
        var p = host.Publication;
        output.WriteLine($"tick {world.Tick}: {buildings} buildings, {patches} grid patches applied, {p.Count} publications, "
            + $"{p.PublishTotalMs / p.Count:0.000} ms each, {bytes / 12} bytes allocated per publication (synchronous rounds)");
    }
}
