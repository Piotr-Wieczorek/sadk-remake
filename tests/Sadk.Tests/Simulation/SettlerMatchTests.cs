using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Settlers on a shipped map with the shipped data (MP_2P_steinfjord), driven through the tick driver with its fences and the
/// debug command: NPCs walk to cells around a target, workers without a workplace go home into the start castle. The step times are
/// checked against the float32 rules of settlers-jobs.md §3.8.1 with each step's slope factor from the map's heights, and
/// printed.
/// </summary>
public sealed class SettlerMatchTests(ITestOutputHelper output)
{
    sealed record Walk(EntityId Id, List<(MapPos From, MapPos To, int Ticks, float Factor)> Steps);

    static (World World, SimHost Host, List<TickRecord> Records) Start()
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        // the start building is not placed yet, so nothing explores the start area: reveal the map, or a homeless settler finds
        // no explored neighbour to stray to and dies where it stands (Stray::Start S 0077e0c0)
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { RevealMap = true });
        var host = MatchKit.Host(world);
        var records = new List<TickRecord>(host.Flush().Records);
        records.AddRange(host.Step().Records); // commands before tick 0 are dropped, as the original drops them
        var start = world.System<MapSystem>().Info.StartPositions[0];
        var npc = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc });
        var worker = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Worker });
        Assert.True(host.Submit(new DebugSpawnSettlers(0, npc.OriginalId!.Value, start.X, start.Y, 6, start.X + 8, start.Y)).Queued);
        Assert.True(host.Submit(new DebugSpawnSettlers(0, worker.OriginalId!.Value, start.X, start.Y, 2, LeaveBuilding: true)).Queued);
        return (world, host, records);
    }

    [Heavy]
    [Fact]
    public void NpcsWalkTheMapInTheOriginalsStepTimesAndWorkersWithoutWorkGoHome()
    {
        if (!MatchKit.Available) return;
        var (world, host, records) = Start();
        var settlers = world.System<SettlerSystem>();
        var map = world.System<MapSystem>();
        var walks = new Dictionary<EntityId, Walk>();
        var last = new Dictionary<EntityId, (MapPos Cell, int Tick)>();
        for (int i = 0; i < 3000; i++)
        {
            records.AddRange(host.Step().Records);
            foreach (var s in settlers.Of(SettlerType.Npc))
            {
                if (!last.TryGetValue(s.Id, out var l)) { last[s.Id] = (s.Cell, world.Tick); continue; }
                if (s.Cell == l.Cell) continue;
                float factor = SlopeRules.CellStepFactor(map.Grid, map.Grid, MapGrid.Of(l.Cell), MapGrid.Of(s.Cell));
                if (!walks.TryGetValue(s.Id, out var w)) walks[s.Id] = w = new Walk(s.Id, new());
                w.Steps.Add((l.Cell, s.Cell, world.Tick - l.Tick, factor));
                last[s.Id] = (s.Cell, world.Tick);
            }
        }
        var events = records.SelectMany(r => r.Events.ToArray()).ToList();
        var added = events.OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Settler).ToList();
        Assert.Equal(8, added.Count);
        // the expected ticks of each step from the rules of §3.8.1 in float32, written out here: the walk starts at progress 0,
        // each step at the carry the previous one left, a step ends when progress exceeds 1. On mixed ground a slow cell after a
        // fast one ends early by the carry (a 0.4 cell after a flat one: 41 or 42 ticks, not only 43 or 44)
        float speed = settlers.Config.SettlerSpeed;
        Assert.Equal(6, walks.Count);
        foreach (var w in walks.Values)
        {
            output.WriteLine($"NPC {w.Id}: " + string.Join(" ", w.Steps.Select(s => $"{s.From}->{s.To} {s.Ticks}{(s.Factor != 1f ? $"@{s.Factor}" : "")}")));
            float carry = 0f;
            var expected = new List<int>();
            foreach (var step in w.Steps)
            {
                float v = step.Factor * speed;
                float rate = 1.0f / (1 / v);
                float progress = carry;
                int n = 0;
                do
                {
                    progress = rate + progress;
                    if (progress >= 1f) carry = progress - 1f;
                    n++;
                } while (!(progress > 1f));
                expected.Add(n);
            }
            expected[0]++; // the first step's count includes the tick in which the NPC's 0x29 rule started the walk
            Assert.Equal(expected, w.Steps.Select(s => s.Ticks));
            if (w.Steps[0].Factor == 1f) Assert.Equal(19, w.Steps[0].Ticks);
        }
        // the workers without a workplace: they leave the castle they were made in and go home into it (the village's depot list)
        foreach (var s in settlers.All) output.WriteLine($"left: {s}, LeaveMap step {s.LeaveMap.CurrentStep}, strays {s.LeaveMap.StrayRetries}");
        foreach (var d in events.OfType<EntityRemoved>()) output.WriteLine($"removed: {d.Id} {d.Reason} at {d.Cell}");
        var gone = events.OfType<EntityRemoved>().Where(e => e.Kind == EntityKind.Settler).ToList();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        Assert.Equal(2, gone.Count);
        Assert.All(gone, d => Assert.Equal((RemoveReason.Entered, castle.Id), (d.Reason, d.Into)));
        Assert.DoesNotContain(events.OfType<EntityAdded>(), e => e.Kind == EntityKind.Doodad && e.Reason == AddReason.Spawned);
        // motion samples were published with the ticks, and the NPCs stand at the end
        Assert.Contains(records, r => r.Motion.Length > 0);
        Assert.All(settlers.Of(SettlerType.Npc), n => Assert.False(n.Movement.IsBusy));
        output.WriteLine($"settlers left: {settlers.Count}; draws {world.Random.Draws}; ids up to {world.Ids.Next}");
    }

    [Heavy]
    [Fact]
    public void TheSameSessionTwiceGivesTheSameNetTickChecksums()
    {
        if (!MatchKit.Available) return;
        List<NetTickCheck> Once()
        {
            var (_, host, _) = Start();
            host.Step(700);
            return host.FinishLog().Checksums.Select(c => c.Value).ToList();
        }
        var a = Once();
        Assert.Equal(a, Once());
        Assert.True(a.Distinct().Count() > 100);
    }
}
