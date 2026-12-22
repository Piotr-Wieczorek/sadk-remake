using System.Collections;
using System.Reflection;
using System.Text;
using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The record consumers' kept lookups against their plain path (docs/remake/performance.md §3.5): a settler feed with its door
/// passes and boats on the plain path (every figure, record and the tick's length looked up where used) and one on the kept
/// figures, records and tick length take the same records of a match with computer players, on held character layers that
/// write the calls they get (<c>CharacterLayer.Hold</c>). The records are the simulation's own, grouped into frames of one to
/// eight, with what the kept lookups have to notice put in between: a figure removed and added again in the events of the
/// record that samples it, one removed while the record still samples it, one drawn as another settler, one the layer forgets
/// on its own, and a tick length that changes between records. Both make the same calls to the layer, the evasion and the
/// interfaces in the same order, every float bit for bit, and end each frame with the same figures, records, walkers, door
/// passes and rowers. Needs the converted installation.
/// </summary>
public sealed class ConsumerEquivalenceTests
{
    const string Map = "MP_2P_steinfjord";

    /// <summary>
    /// The interfaces the feed and the door passes call, writing each call into the side's log; their answers depend only on
    /// the calls before, so two sides that call alike are answered alike.
    /// </summary>
    internal sealed class Fakes(List<string> log) : IAttachedItems, IWorkplaceAnimations, IWorkObjects, IBuildingEntrances
    {
        readonly Dictionary<long, int> works = new();
        readonly Dictionary<long, (WorkObjectState State, int Finds)> objects = new();

        public bool Attach(long character, string good)
        {
            log.Add($"attach {character} {good}");
            return true;
        }

        public void SetOverridden(long character, bool overridden) => log.Add($"override {character} {overridden}");
        public void Detach(long character) => log.Add($"detach {character}");

        public bool IsWorking(long building)
        {
            // every fourth question about a building finds its work animation ended
            int asked = works.GetValueOrDefault(building);
            works[building] = asked + 1;
            log.Add($"working? {building}");
            return asked % 4 != 0;
        }

        public bool Work(long building, float duration, float offset = 0, float speed = 1)
        {
            log.Add($"work {building} {Bits(duration)} {Bits(offset)} {Bits(speed)}");
            return true;
        }

        bool IWorkplaceAnimations.Door(long building)
        {
            log.Add($"work door {building}");
            return true;
        }

        public float? Yaw(long building)
        {
            log.Add($"yaw {building}");
            return building % 7 == 0 ? null : building % 6 * 1.0471976f - 2.6179938f;
        }

        public WorkObject? Find(long deposit)
        {
            log.Add($"find {deposit}");
            if (deposit % 11 == 0) return null;
            var (state, finds) = objects.GetValueOrDefault(deposit, (WorkObjectState.Standing, 0));
            if (state == WorkObjectState.Falling && ++finds > 8) state = WorkObjectState.Fallen;
            objects[deposit] = (state, finds);
            return new WorkObject(new Vector3(deposit % 997, 0f, deposit / 997 % 991), deposit % 2 == 0, state);
        }

        public bool StartFalling(long deposit, Vector3 direction)
        {
            log.Add($"fall {deposit} {Bits(direction.X)} {Bits(direction.Y)} {Bits(direction.Z)}");
            objects[deposit] = (WorkObjectState.Falling, 0);
            return true;
        }

        public (float Enter, float Leave)? EntranceDistances(long building)
        {
            log.Add($"distances {building}");
            return building % 5 == 0 ? null : (0.3f, 0.6f);
        }

        bool IBuildingEntrances.Door(long building)
        {
            log.Add($"door {building}");
            return true;
        }
    }

    /// <summary>
    /// One side: a held character layer writing its calls, the settler feed on it with its door passes and boats, the fakes.
    /// </summary>
    sealed class Side
    {
        public readonly List<string> Calls = new(), Log = new();
        public readonly CharacterLayer Layer = new();
        public readonly SettlerFeed Feed;
        public readonly EntrancePasses Doors;
        public readonly CarrierBoats Boats;

        public Side(bool plain, MapGeometry geometry, Func<CharacterClock> clock, Func<IMapView?> grids)
        {
            // a quarter of the ground counts as under water, so the swim test changes as figures move
            Layer.Hold(Calls, pose => ((int)MathF.Floor(pose.Drawn.X * 0.5f) & 3) == 0);
            Layer.Clock = clock;
            var fakes = new Fakes(Log);
            Doors = new EntrancePasses { Buildings = fakes };
            Feed = new SettlerFeed(Layer, geometry)
            {
                Plain = plain, Doors = Doors, Tools = fakes, Workplaces = fakes, WorkObjects = fakes, DrawsItem = _ => true,
            };
            Boats = Feed.Boats = new CarrierBoats(Layer, Feed.Evasion, geometry) { Plain = plain, Grids = grids };
            // each side's new figures draw their facings from a generator of their own, seeded as the process's
            Feed.Evasion.Facings = new SimRandom(0x7c0);
            Feed.Evasion.StreetAt = cell => grids() is { } map && map.InMap(cell)
                                            && map.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street ? street.Value : -1;
        }

        public void Apply(TickRecord record)
        {
            Doors.Apply(record);
            Feed.Apply(record);
        }
    }

    [Fact]
    public void TheKeptLookupsCallAsThePlainPathOverAMatch()
    {
        if (!MatchKit.Available) return;
        var (records, frames) = Compare(ticks: 1500, seed: 7);
        Assert.True(records > 1500 && frames > 150, $"{records} records in {frames} frames");
    }

    /// <summary>
    /// Runs a world for <paramref name="ticks"/> ticks and both sides over its records; returns the records and frames compared.
    /// </summary>
    static (int Records, int Frames) Compare(int ticks, int seed)
    {
        var map = MatchKit.Map(Map);
        var world = MatchKit.Build(map);
        var geometry = new MapGeometry(map.Map, (1.5f, 0.001f, 1.2990375f));
        var clock = new CharacterClock(-1, 1f, 0.1);
        var rnd = new Random(seed);
        var plain = new Side(true, geometry, () => clock, () => world.Map);
        var kept = new Side(false, geometry, () => clock, () => world.Map);
        // what the perturbations need: each settler's last add and the settler types seen
        var added = new Dictionary<long, EntityAdded>();
        var types = new List<Sadk.Engine.Registry.RegistryEntry>();
        var buildings = new List<EntityId>();
        int records = 0, frames = 0, readds = 0, removes = 0, relooks = 0, forgets = 0, inputs = 0, works = 0, falls = 0, sinks = 0, mostWorkers = 0;
        void Note(ReadOnlySpan<SimEvent> events)
        {
            foreach (var e in events)
                switch (e)
                {
                    case EntityAdded a when a.Kind == EntityKind.Settler:
                        added[a.Id.Value] = a;
                        if (a.Type is { } t && !types.Contains(t)) types.Add(t);
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Settler:
                        added.Remove(r.Id.Value);
                        break;
                    case BuildingAdded b:
                        buildings.Add(b.Id);
                        break;
                }
        }
        void Both(TickRecord record, string where)
        {
            plain.Apply(record);
            kept.Apply(record);
            Same(plain.Calls, kept.Calls, $"layer calls, {where}");
            Same(plain.Log, kept.Log, $"interface calls, {where}");
            works += kept.Log.Count(l => l.StartsWith("work ", StringComparison.Ordinal));
            falls += kept.Log.Count(l => l.StartsWith("fall ", StringComparison.Ordinal));
            sinks += kept.Calls.Count(l => l.StartsWith("sample ", StringComparison.Ordinal) && !l.EndsWith(" 00000000 True False -", StringComparison.Ordinal)
                                           && !l.EndsWith(" 00000000 False False -", StringComparison.Ordinal));
            plain.Calls.Clear();
            kept.Calls.Clear();
            plain.Log.Clear();
            kept.Log.Clear();
            records++;
        }
        world.AnnounceRenderInputs();
        var build = world.TakeEvents().ToArray();
        Note(build);
        Both(new TickRecord(-1, false, build, null, -1), "the build");
        // workers of the registry beside the match's first settlers (an early match has few): figures of their own, put in
        // with the first record that has settlers, at the place of one, which the simulation never samples
        var professions = MatchKit.Registry.Entries(Sadk.Engine.Content.BaseKinds.Good)
            .Where(e => e.Definition is Sadk.Engine.Content.GoodDef { SettlerType: Sadk.Engine.Content.SettlerType.Worker }).ToList();
        Assert.NotEmpty(professions);
        bool seeded = false;
        var motion = new List<MotionSample>();
        var frame = new List<(int Tick, SimEvent[] Events, MotionSample[] Motion)>();
        while (world.Tick < ticks)
        {
            frame.Clear();
            int count = rnd.Next(1, 9);
            for (int i = 0; i < count; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                motion.Clear();
                world.CollectMotion(motion);
                frame.Add((world.Tick, world.TakeEvents().ToArray(), motion.ToArray()));
            }
            for (int i = 0; i < frame.Count; i++)
            {
                var (tick, events, samples) = frame[i];
                Note(events);
                var list = events.ToList();
                if (!seeded && added.Count > 0)
                {
                    var settlers = added.Values.ToList();
                    for (int n = 0; n < 40; n++)
                    {
                        var near = settlers[rnd.Next(settlers.Count)];
                        var worker = new EntityAdded(new EntityId(900_000_000 + n), EntityKind.Settler, professions[rnd.Next(professions.Count)],
                            near.Owner, near.Cell, new FinePos(near.FinePos.X + rnd.Next(-8, 9), near.FinePos.Y + rnd.Next(-8, 9)), AddReason.Placed);
                        list.Add(worker);
                        added[worker.Id.Value] = worker;
                    }
                    seeded = true;
                }
                // a sampled figure removed and added again, or only removed, at a random place among the record's events
                if (samples.Length > 0 && rnd.Next(4) == 0
                    && samples[rnd.Next(samples.Length)].Id.Value is var id && added.TryGetValue(id, out var add))
                {
                    var removed = new EntityRemoved(add.Id, EntityKind.Settler, add.Type, add.Owner, add.Cell, add.FinePos, RemoveReason.Removed);
                    int at = rnd.Next(list.Count + 1);
                    if (rnd.Next(3) == 0)
                    {
                        list.Insert(at, removed);
                        added.Remove(id);
                        removes++;
                    }
                    else
                    {
                        list.Insert(at, removed);
                        list.Insert(rnd.Next(at + 1, list.Count + 1), add);
                        readds++;
                    }
                }
                // a sampled figure drawn as another settler, or as itself again
                if (samples.Length > 0 && types.Count > 1 && rnd.Next(6) == 0
                    && samples[rnd.Next(samples.Length)].Id.Value is var looked && added.TryGetValue(looked, out var shown))
                {
                    list.Insert(rnd.Next(list.Count + 1),
                        new SettlerLookChanged(shown.Id, shown.Owner, rnd.Next(3) == 0 ? null : types[rnd.Next(types.Count)]));
                    relooks++;
                }
                // what the render logics read, for sampled figures: render inputs (a look-at cell, a ship, an opponent, a site,
                // a work target and deposit, the work animation's speed), a work timer, a workplace, the dying state
                var workers = added.Values.Where(a => (a.Type?.Definition as Sadk.Engine.Content.GoodDef)?.SettlerType == Sadk.Engine.Content.SettlerType.Worker)
                    .Select(a => a.Id).ToList();
                mostWorkers = Math.Max(mostWorkers, workers.Count);
                for (int k = rnd.Next(4); k > 0 && samples.Length > 0; k--)
                {
                    // a sampled figure, or a worker sampled or not
                    var m = samples[rnd.Next(samples.Length)];
                    var who = workers.Count > 0 && rnd.Next(2) == 0 ? workers[rnd.Next(workers.Count)] : m.Id;
                    var near = HexGrid.CellOfVertex(m.To);
                    FinePos? Near() => rnd.Next(3) == 0 ? null : new FinePos(m.To.X + rnd.Next(-9, 10), m.To.Y + rnd.Next(-9, 10));
                    SimEvent e = rnd.Next(6) switch
                    {
                        0 or 1 => new SettlerRenderInputsChanged(who, new SettlerRenderInputs(
                            rnd.Next(2) == 0 ? MapPos.None : new MapPos(near.X + rnd.Next(-2, 3), near.Y + rnd.Next(-2, 3)), Near(), Near(),
                            Near(), Near(), new EntityId(rnd.Next(1, 400)), rnd.Next(2) == 0, rnd.Next(3) == 0 ? null : 0.5f + rnd.Next(3),
                            EntityId.None, rnd.Next(2) == 0, rnd.Next(2) == 0)),
                        2 => new ActionTimerStarted(who, rnd.Next(3) == 0 ? Core.Game.Settlers.Kernels.ActionKinds.AlternativeWork
                            : Core.Game.Settlers.Kernels.ActionKinds.Work, 5f + rnd.Next(60) + 0.25f * rnd.Next(4)),
                        3 when buildings.Count > 0 => new WorkplaceChanged(who, buildings[rnd.Next(buildings.Count)]),
                        // a new path, so the door passes look for the target building again
                        4 => new SettlerPathChanged(who),
                        _ => new EntityStateChanged(who, rnd.Next(4) == 0 ? Core.Game.Settlers.SettlerStates.Dying : rnd.Next(6)),
                    };
                    list.Insert(rnd.Next(list.Count + 1), e);
                    inputs++;
                }
                // a worker set to work at a building: its workplace, a new path (the door passes look for it), what it works at
                // (the building's animation, or a deposit's object that may fall), and a work timer of three to nine seconds
                if (workers.Count > 0 && buildings.Count > 0 && rnd.Next(3) == 0)
                {
                    var worker = workers[rnd.Next(workers.Count)];
                    var at = added[worker.Value].FinePos;
                    bool deposit = rnd.Next(2) == 0;
                    int place = rnd.Next(list.Count + 1);
                    list.InsertRange(place, new SimEvent[]
                    {
                        new WorkplaceChanged(worker, buildings[rnd.Next(buildings.Count)]),
                        new EntityStateChanged(worker, Core.Game.Settlers.SettlerStates.Ready),
                        new SettlerPathChanged(worker),
                        new SettlerRenderInputsChanged(worker, SettlerRenderInputs.None with
                        {
                            Work = new FinePos(at.X + rnd.Next(-6, 7), at.Y + rnd.Next(-6, 7)), WorksAtDeposit = deposit,
                            WorkDeposit = new EntityId(2 * rnd.Next(1, 200)), WorkAnimSpeed = 1f,
                        }),
                        new ActionTimerStarted(worker, Core.Game.Settlers.Kernels.ActionKinds.Work, 30f + rnd.Next(60)),
                    });
                    inputs += 5;
                }
                // a figure the layer forgets on its own (as when the shown map goes, or another party removes it)
                if (rnd.Next(10) == 0 && added.Count > 0)
                {
                    long gone = added.Keys.ElementAt(rnd.Next(added.Count));
                    plain.Layer.Remove(gone);
                    kept.Layer.Remove(gone);
                    plain.Calls.Clear();
                    kept.Calls.Clear();
                    forgets++;
                }
                // the tick's length changes between records, never within one
                clock = new CharacterClock(tick, 1f, rnd.Next(5) == 0 ? 0.05 : 0.1);
                Both(new TickRecord(tick, i < frame.Count - 1, list.ToArray(), null, tick, samples), $"tick {tick}, record {i + 1} of {frame.Count}");
            }
            frames++;
            Same(State(plain), State(kept), $"the state after the frame of tick {world.Tick}");
        }
        Assert.True(readds > 20 && removes > 10 && relooks > 10 && forgets > 10 && inputs > 100,
            $"{readds} re-added, {removes} removed, {relooks} drawn as others, {forgets} forgotten, {inputs} inputs");
        // the logged calls show that what the kept lookups feed reached the interfaces: work starts with their durations, falls
        Assert.True(works > 20 && falls > 0 && sinks > 0, $"{works} work starts, {falls} falls, {sinks} sinking samples, at most {mostWorkers} workers");
        return (records, frames);
    }

    // the first difference of two call lists, with its neighbours
    static void Same(List<string> a, List<string> b, string where)
    {
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i])
                Assert.Fail($"{where}: call {i}: plain \"{a[i]}\", kept \"{b[i]}\" (before: \"{(i > 0 ? a[i - 1] : "")}\")");
        if (a.Count != b.Count)
            Assert.Fail($"{where}: {a.Count} plain calls, {b.Count} kept; the first beyond: \"{(a.Count > n ? a[n] : b[n])}\"");
    }

    static void Same(string a, string b, string where)
    {
        if (a == b) return;
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        int from = Math.Max(0, a.LastIndexOf('\n', Math.Max(0, i - 1)) + 1);
        string Line(string s) => s.Length <= from ? "" : s[from..].Split('\n')[0];
        Assert.Fail($"{where}: plain \"{Line(a)}\", kept \"{Line(b)}\"");
    }

    // ── the state of a side, every float as its bits ─────────────────────────────────────────────────────────────────────

    // the feed's figures without their kept lookups, the layer's records, the evasion's walkers, the door passes' walkers and
    // triggers, the boats' rowers
    static string State(Side s)
    {
        var sb = new StringBuilder();
        Dictionary(sb, "figure", Field(s.Feed, "figures"), "Record", "Now", "NowSerial");
        foreach (var r in s.Layer.Records) Fields(sb.Append("record ").Append(r.Id), r).Append('\n');
        Dictionary(sb, "walker", Field(s.Feed.Evasion, "walkers"));
        Dictionary(sb, "door walker", Field(s.Doors, "walkers"));
        sb.Append("triggers ").Append(s.Doors.Triggers).Append('\n');
        Dictionary(sb, "rower", Field(s.Boats, "rowers"));
        return sb.ToString();
    }

    static object Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;

    static void Dictionary(StringBuilder sb, string what, object dictionary, params string[] skip)
    {
        foreach (DictionaryEntry e in (IDictionary)dictionary) Fields(sb.Append(what).Append(' ').Append(e.Key), e.Value!, skip).Append('\n');
    }

    // every field of an object (an auto-property's by its backing field) but those skipped
    static StringBuilder Fields(StringBuilder sb, object o, params string[] skip)
    {
        foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            if (!skip.Contains(f.Name)) sb.Append(' ').Append(f.Name).Append('=').Append(Describe(f.GetValue(o)));
        return sb;
    }

    // a value with every float as its bits: structs by their fields, lists by their items, definitions by their type and
    // name, other objects (each side's own) by their type alone
    static string Describe(object? o, int depth = 0)
    {
        switch (o)
        {
            case null: return "null";
            case float f: return Bits(f);
            case double d: return BitConverter.DoubleToInt64Bits(d).ToString("x16");
            case string s: return s;
            case Enum or bool or byte or sbyte or short or ushort or int or uint or long or ulong or char: return o.ToString()!;
        }
        var type = o.GetType();
        if (depth > 4) return type.Name;
        if (type.IsValueType)
            return "(" + string.Join(",", type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Select(f => Describe(f.GetValue(o), depth + 1))) + ")";
        if (o is IEnumerable items) return "[" + string.Join(",", items.Cast<object?>().Select(i => Describe(i, depth + 1))) + "]";
        if (type.Namespace is { } ns && ns.StartsWith("Sadk.Engine", StringComparison.Ordinal))
        {
            if (type.GetProperty("Name")?.GetValue(o) is string name) return $"{type.Name}:{name}";
            // a record (the events' inputs) by its members
            if (type.GetMethod("<Clone>$") is not null) return o.ToString()!;
            return $"{type.Name}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o)}";
        }
        return type.Name;
    }

    static string Bits(float f) => BitConverter.SingleToInt32Bits(f).ToString("x8");
}
