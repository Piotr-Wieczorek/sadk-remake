using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The change streams the world drives (docs/remake/mod-api.md §5.3): the test types' two probe systems
/// (<see cref="PlainProbes"/>, compared whole every tick; <see cref="MarkedProbes"/>, which marks its changes) in a match on
/// MP_2P_ladybird_isle without computers. A main-thread store fed from the records equals the sources after every tick
/// (<see cref="StreamDifferential"/>) through spawns at and off the start, changes, ticks without a change (no event),
/// removals, an id made again in the same tick (with the same values and with others), values given up and taken again; the
/// events come in the same order in two runs; a save's world announces in its build what the store needs, and a store that
/// is handed a new world (a resync) forgets the old one; the announcers' bookkeeping is outside the save and the state hash;
/// a change without its mark throws under <see cref="World.CheckRenderInputMarks"/>. Skipped without a conversion.
/// </summary>
public sealed class StreamTests
{
    const string Map = "MP_2P_ladybird_isle";

    static readonly SimulationSource Probes = SimulationSource.Of("test", typeof(PlainProbes), typeof(MarkedProbes));

    static readonly Lazy<SimulationCatalog> Catalog = new(() => MatchKit.Catalog(Probes));

    static World MakeWorld()
    {
        var map = MatchKit.Map(Map);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), Catalog.Value);
        world.CheckRenderInputMarks = true;
        return world;
    }

    sealed class Fed
    {
        public readonly StreamStore<ProbeShown> Plain = new();
        public readonly StreamStore<MarkedProbeShown> Marked = new();
        public readonly List<string> Events = new();
        public int Changes, Removals, Clears;

        public Fed()
        {
            Plain.Changed = (_, _) => Changes++;
            Marked.Changed = (_, _) => Changes++;
            Plain.Removed = _ => Removals++;
            Marked.Removed = _ => Removals++;
            Plain.Cleared = () => Clears++;
        }

        public int Take(IReadOnlyList<TickRecord> records)
        {
            int before = Changes;
            foreach (var r in records)
            {
                Plain.Apply(r.Events.Span);
                Marked.Apply(r.Events.Span);
                foreach (var e in r.Events.Span)
                    if (e is ProbeShownChanged or MarkedProbeShownChanged) Events.Add($"{r.Tick}: {e}");
            }
            return Changes - before;
        }

        public void Compare(World world, string where)
        {
            var found = StreamDifferential.Differences(Plain, world.System<PlainProbes>())
                .Concat(StreamDifferential.Differences(Marked, world.System<MarkedProbes>())).ToList();
            Assert.True(found.Count == 0, $"{where}:\n{string.Join("\n", found)}");
        }
    }

    // the probes' schedule changes something at a tick divisible by one of these
    static bool Quiet(int tick) => new[] { 3, 5, 7, 11, 13, 17 }.All(d => tick % d != 0);

    [Fact]
    public void AStoreFedFromTheRecordsEqualsTheSourcesAfterEveryTick()
    {
        if (!MatchKit.Available) return;
        var world = MakeWorld();
        using var host = MatchKit.Host(world);
        var fed = new Fed();
        int quiet = 0, reusedSame = 0, reusedOther = 0, givenUp = 0, startSpawns = 0;
        for (int i = 0; i < 400; i++)
        {
            int changes = fed.Take(host.Step(1).Records);
            fed.Compare(world, $"after tick {world.Tick}");
            int t = world.Tick;
            if (Quiet(t))
            {
                Assert.True(changes == 0, $"tick {t} changed nothing but announced {changes}");
                quiet++;
            }
            if (t % 11 == 0) { if (t % 2 == 0) reusedSame++; else reusedOther++; }
            if (t % 13 == 0) givenUp++;
            if (t % 3 == 0 && t % 4 == 0 && t % 5 != 0 && t % 11 != 0) startSpawns++;
        }
        // the schedule went through every case
        Assert.True(quiet > 50 && reusedSame > 5 && reusedOther > 5 && givenUp > 5 && startSpawns > 5, $"{quiet} {reusedSame} {reusedOther} {givenUp} {startSpawns}");
        Assert.True(fed.Removals > 50, $"{fed.Removals} removals");
        // a probe spawned at the start's values costs no event: the plain store holds fewer probes than the source follows
        var plain = world.System<PlainProbes>();
        Assert.True(fed.Plain.Count < plain.Probes.Count, $"{fed.Plain.Count} held, {plain.Probes.Count} followed");
        // a store holds values only: the stream's struct is made of values (the generator refuses anything else)
        foreach (var f in typeof(ProbeShown).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            Assert.True(f.FieldType.IsValueType || f.FieldType == typeof(string), $"{f.Name} is a {f.FieldType}");
    }

    [Fact]
    public void TwoRunsAnnounceInTheSameOrder()
    {
        if (!MatchKit.Available) return;
        var runs = new List<List<string>>();
        for (int run = 0; run < 2; run++)
        {
            var world = MakeWorld();
            using var host = MatchKit.Host(world);
            var fed = new Fed();
            for (int i = 0; i < 150; i++) fed.Take(host.Step(1).Records);
            runs.Add(fed.Events);
        }
        Assert.True(runs[0].Count > 100, $"{runs[0].Count} events");
        Assert.Equal(runs[0], runs[1]);
    }

    [Fact]
    public void ALoadedSavesBuildAnnouncesWhatTheStoreNeedsAndTheHashIgnoresTheAnnouncers()
    {
        if (!MatchKit.Available) return;
        var world = MakeWorld();
        using var host = MatchKit.Host(world);
        var fed = new Fed();
        for (int i = 0; i < 90; i++) fed.Take(host.Step(1).Records);
        var bytes = host.Save();
        // the loaded world's first record (its build's) gives a fresh store all it needs
        var loaded = World.Load(Catalog.Value, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        loaded.CheckRenderInputMarks = true;
        using var loadedHost = MatchKit.Host(loaded);
        var fresh = new Fed();
        for (int i = 0; i < 120; i++)
        {
            fed.Take(host.Step(1).Records);
            fresh.Take(loadedHost.Step(1).Records);
            fresh.Compare(loaded, $"loaded, after tick {loaded.Tick}");
            Assert.Equal(world.Tick, loaded.Tick);
            // the announcers' last values are not part of the world: the loaded world, whose announcers began afresh, hashes alike
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
            // both stores answer alike for every entity either holds (one may hold an entity at its start values, which the
            // other's build did not need to announce)
            Assert.Equal(Answers(fed.Plain, fresh.Plain), Answers(fresh.Plain, fed.Plain));
            Assert.Equal(Answers(fed.Marked, fresh.Marked), Answers(fresh.Marked, fed.Marked));
        }
    }

    static List<(EntityId, T)> Answers<T>(StreamStore<T> a, StreamStore<T> b) where T : struct, IStreamValues<T> =>
        a.Entities().Union(b.Entities()).Order().Select(id => (id, a.Get(id))).ToList();

    [Fact]
    public void AStoreHandedANewWorldForgetsTheOldOne()
    {
        if (!MatchKit.Available) return;
        var world = MakeWorld();
        using var host = MatchKit.Host(world);
        var fed = new Fed();
        for (int i = 0; i < 40; i++) fed.Take(host.Step(1).Records);
        var early = host.Save();
        for (int i = 0; i < 60; i++) fed.Take(host.Step(1).Records);
        // a resync: the match goes on in a world made from an older state, the same store reads its records
        var replaced = World.Load(Catalog.Value, MatchKit.Registry, SaveGame.Parse(early, MatchKit.Registry));
        replaced.CheckRenderInputMarks = true;
        using var replacedHost = MatchKit.Host(replaced);
        int clears = fed.Clears;
        for (int i = 0; i < 30; i++)
        {
            fed.Take(replacedHost.Step(1).Records);
            fed.Compare(replaced, $"replaced, after tick {replaced.Tick}");
        }
        Assert.Equal(clears + 1, fed.Clears);
    }

    [Fact]
    public void AChangeWithoutItsMarkThrowsUnderTheCheck()
    {
        if (!MatchKit.Available) return;
        var world = MakeWorld();
        using var host = MatchKit.Host(world);
        // a tick at which the schedule only sets a probe's level (divisible by 5 alone, after a few spawns), without the marked
        // probes' mark
        int forget = Enumerable.Range(world.Tick + 12, 200).First(t => t % 5 == 0 && new[] { 3, 7, 11, 13, 17 }.All(d => t % d != 0));
        ProbeSystem.ForgetAtTick = forget;
        try
        {
            host.Step(forget - 1 - world.Tick);
            Assert.Equal(forget - 1, world.Tick);
            var thrown = Assert.ThrowsAny<Exception>(() => host.Step(1));
            var inner = thrown is InvalidOperationException ? thrown : thrown.InnerException ?? thrown;
            Assert.Contains("test.markedProbe", inner.Message);
            Assert.Contains("nothing marked it", inner.Message);
        }
        finally { ProbeSystem.ForgetAtTick = -1; }
    }
}
