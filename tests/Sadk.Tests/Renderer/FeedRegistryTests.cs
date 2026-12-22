using System.Reflection;
using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Streets;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Formats.Map;
using Sadk.Session;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The renderer's feeds as entries of a match's record consumers (docs/remake/mod-api.md §5.5, <see cref="BaseFeeds"/>): their
/// names and orders in the registry, the services they offer (the render inputs they keep, the layers' sources), a mod's
/// consumer between two of them and its service over the building source, and the calls the layers get: the same, layer by
/// layer and bit for bit, as from the one consumer <c>core.game.feeds</c> that took every record before (its <c>Apply</c> at
/// 5fe34e0a, transcribed here as the reference). The one difference intended: a record's events reach the feeds feed by feed
/// (all of them to the map objects, then all to the buildings, ...) instead of event by event, so the calls of different
/// layers interleave otherwise; each layer's own calls keep their order. The other moves (the deposits' step after the
/// buildings' logic tick, the animals' events after it) touch no state another feed reads.
/// </summary>
public sealed class FeedRegistryTests : IDisposable
{
    const string Map = "MP_2P_steinfjord";
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    /// <summary>
    /// The feeds' entries in the match's record consumers (<see cref="Registry{T}.Dump"/>): name, owner, order. Before, one line
    /// stood where they stand: <c>core.game.feeds core.game 600</c>.
    /// </summary>
    internal static readonly string[] FeedLines =
    [
        "core.game.feeds.objects core.game 600", "core.game.feeds.buoys core.game 605", "core.game.feeds.buildings core.game 610",
        "core.game.feeds.streets core.game 615", "core.game.feeds.buildingTick core.game 620", "core.game.feeds.deposits core.game 625",
        "core.game.feeds.animals core.game 630", "core.game.feeds.doors core.game 635", "core.game.feeds.settlers core.game 640",
        "core.game.feeds.ships core.game 645", "core.game.feeds.goods core.game 650", "core.game.feeds.depositObjects core.game 660",
        "core.game.feeds.buoyFires core.game 665",
    ];

    // the building layer's input written as calls, every state whole
    sealed class BuildingLog(List<string> all) : IBuildingSink
    {
        public bool Add(BuildingSpawn spawn) { all.Add($"building add {spawn}"); return true; }
        public bool AddRemains(RemainsSpawn spawn) { all.Add($"building ruin {spawn}"); return true; }
        public bool Update(long id, BuildingState state) { all.Add($"building update {id} {state}"); return true; }
        public bool Remove(long id, BuildingExit exit) { all.Add($"building remove {id} {exit}"); return true; }
        public bool Door(long id) { all.Add($"building door {id}"); return true; }
        public bool Work(long id, float duration, float offset = 0, float speed = 1) { all.Add($"building work {id} {duration} {offset} {speed}"); return true; }
    }

    // the street layer's input written as calls
    sealed class StreetLog(List<string> all) : IStreetSink
    {
        public void Add(StreetSpawn street) => all.Add($"street add {street.Id} {street.Owner} {street.Type} {string.Join(";", street.Path)}");
        public void Remove(long id) => all.Add($"street remove {id}");
        public void Upgrade(long id) => all.Add($"street upgrade {id}");
        public void HeightsChanged(GridRect vertices) => all.Add($"street heights {vertices}");
        public void AddDoorPath(DoorPathSpawn path) => all.Add($"street door {path}");
        public void RemoveDoorPath(long building, bool demolished) => all.Add($"street undoor {building} {demolished}");
    }

    /// <summary>
    /// One side's feeds on held layers: every layer's calls written, the character layer's into <see cref="Calls"/>, the
    /// interfaces' into <see cref="Interfaces"/>, the map objects', buildings', streets', the building layer's ticks and the trees'
    /// falls into <see cref="All"/> in the order made.
    /// </summary>
    sealed class Side
    {
        public readonly List<string> All = new(), Calls = new(), Interfaces = new();
        public readonly CharacterLayer Layer = new();
        public readonly SettlerFeed Settlers;
        public readonly ShipFeed Ships;
        public readonly EntrancePasses Doors;
        public readonly DepositGrowth Deposits = new(null!);
        public readonly MapGeometry Geometry;
        public const float TickSeconds = 0.1f;

        public Side(MapGeometry geometry, Func<IMapView?> grids)
        {
            Geometry = geometry;
            Layer.Hold(Calls);
            Layer.Clock = () => new CharacterClock(-1, 1f, TickSeconds);
            var fakes = new ConsumerEquivalenceTests.Fakes(Interfaces);
            Doors = new EntrancePasses { Buildings = fakes };
            Settlers = new SettlerFeed(Layer, geometry) { Doors = Doors, Tools = fakes, Workplaces = fakes, WorkObjects = fakes, DrawsItem = _ => true };
            Settlers.Evasion.Facings = new SimRandom(0x7c0);
            Settlers.Evasion.StreetAt = cell => grids() is { } map && map.InMap(cell)
                                                && map.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street ? street.Value : -1;
            Ships = new ShipFeed(Layer, geometry, null, new ShipSwell());
            Deposits.FallStarted += (tree, _) => All.Add($"fall {tree.Value}");
        }

        public void Watch(SimulationObjects objects)
        {
            objects.Added += p => All.Add($"object add {p.Id} {p.Index} {p.TypeId} {p.Vx} {p.Vy} {p.What} {p.Owner}");
            objects.Removed += id => All.Add($"object remove {id}");
            objects.Turned += (id, heading) => All.Add($"object turn {id} {heading}");
        }

        // the frame's logs, each layer's apart, then cleared
        public string[] Take()
        {
            string[] taken =
            [
                string.Join('\n', Calls), string.Join('\n', Interfaces),
                .. new[] { "object", "building", "street", "fall" }.Select(p => string.Join('\n', All.Where(l => l.StartsWith(p + " ", StringComparison.Ordinal)))),
                string.Join('\n', All),
            ];
            Calls.Clear();
            Interfaces.Clear();
            All.Clear();
            return taken;
        }
    }

    /// <summary>
    /// The one consumer of before (<c>WorldFeeds.Apply</c> at 5fe34e0a) over the same feeds: each event to the map objects,
    /// buildings, streets, deposits and animals in turn, then the building layer's logic tick, the trees', the animals' motion,
    /// the doors, settlers and ships (the buoys, goods, effects and the frame's deposit objects need a scene and are not fed here).
    /// </summary>
    sealed class Reference
    {
        readonly Side side;
        readonly SimulationObjects objects = new();
        readonly SimulationBuildings buildings = new(_ => Colors.White);
        readonly SimulationStreets streets = new();
        readonly AnimalFeed animals = new();

        public Reference(Side side)
        {
            this.side = side;
            side.Watch(objects);
            buildings.Connect(new BuildingLog(side.All));
            streets.Connect(new StreetLog(side.All));
        }

        public void Apply(TickRecord record)
        {
            if (record.Tick >= 0 && !record.BetweenTicks) side.Deposits.Step();
            objects.Note(record.Events.Span);
            foreach (var e in record.Events.Span)
            {
                objects.Apply(e);
                buildings.Apply(e);
                streets.Apply(e);
                side.Deposits.Apply(e);
                animals.Apply(e, record.Tick, side.Layer, side.Geometry);
            }
            if (record.Tick >= 0) side.All.Add($"building tick {Side.TickSeconds}");
            if (record.Tick >= 0) side.Deposits.Tick(1f / Side.TickSeconds);
            animals.Apply(record, side.Layer, side.Geometry);
            side.Doors.Apply(record);
            side.Settlers.Apply(record);
            side.Ships.Apply(record);
        }
    }

    // the feeds' parts of a side: the held layers, its sinks as the layers that take the sources
    static FeedParts Parts(Side side) => new()
    {
        Geometry = side.Geometry, Characters = side.Layer, Settlers = side.Settlers, Ships = side.Ships, Doors = side.Doors,
        Deposits = side.Deposits, TickSeconds = Side.TickSeconds,
        TakeBuildings = source => source.Connect(new BuildingLog(side.All)),
        TakeStreets = source => source.Connect(new StreetLog(side.All)),
        BuildingTick = seconds => side.All.Add($"building tick {seconds}"),
    };

    static readonly MethodInfo MoreFollow = typeof(TickRecord).GetProperty(nameof(TickRecord.MoreFollow))!.GetSetMethod(true)!;

    // the animals' idle choice draws from a stream of the process (AnimalFeed's static generator): a side starts it anew
    static void NewIdleStream() => typeof(AnimalFeed).GetField("idles", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);

    /// <summary>
    /// A match with computer players run for <paramref name="ticks"/> ticks: its build's record, then its tick records in frames
    /// of one to eight (all but a frame's last with <see cref="TickRecord.MoreFollow"/>).
    /// </summary>
    static (List<List<TickRecord>> Frames, World World, MapGeometry Geometry) Records(int ticks, int seed)
    {
        var map = MatchKit.Map(Map);
        var world = MatchKit.Build(map);
        var geometry = new MapGeometry(map.Map, (1.5f, 0.001f, 1.2990375f));
        var rnd = new Random(seed);
        world.AnnounceRenderInputs();
        var frames = new List<List<TickRecord>> { new() { new TickRecord(-1, false, world.TakeEvents().ToArray(), null, -1) } };
        var motion = new List<MotionSample>();
        while (world.Tick < ticks)
        {
            var frame = new List<TickRecord>();
            int count = rnd.Next(1, 9);
            for (int i = 0; i < count; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                motion.Clear();
                world.CollectMotion(motion);
                var record = new TickRecord(world.Tick, false, world.TakeEvents().ToArray(), null, world.Tick, motion.ToArray());
                if (i < count - 1) MoreFollow.Invoke(record, [true]);
                frame.Add(record);
            }
            frames.Add(frame);
        }
        return (frames, world, geometry);
    }

    [Fact]
    public void TheFeedsAsConsumersCallEachLayerAsTheOneConsumerDid()
    {
        if (!MatchKit.Available) return;
        var (frames, world, geometry) = Records(ticks: 1200, seed: 11);

        // before: the one consumer
        NewIdleStream();
        var before = new Side(geometry, () => world.Map);
        var reference = new Reference(before);
        var logsBefore = new List<string[]>();
        foreach (var frame in frames)
        {
            foreach (var record in frame) reference.Apply(record);
            logsBefore.Add(before.Take());
        }

        // now: the feeds as the match's record consumers, the layers' sources taken from the match's services
        NewIdleStream();
        using var match = new RegistrySet("match");
        var events = new MatchEvents(match);
        var after = new Side(geometry, () => world.Map);
        var feeds = new WorldFeeds(_ => Colors.White);
        after.Watch(feeds.Objects);
        feeds.Install(Parts(after), connect: false);
        using var offered = feeds.Offer(events, match.Services);
        feeds.TakeSources(match.Services);
        Assert.Equal(FeedLines, match.Get(MatchEvents.Records).Dump());
        // the streams' own stores beside them: what the feeds keep of the render inputs is what the stores hold
        using var buildingStore = MatchStreams.Install<BuildingRenderInputs>(events, match.Services, "test");
        using var settlerStore = MatchStreams.Install<SettlerRenderInputs>(events, match.Services, "test");
        var buildingInputs = match.Services.Get<IBuildingInputs>()!;
        var settlerInputs = match.Services.Get<ISettlerInputs>()!;
        var storedBuildings = (StreamStore<BuildingRenderInputs>)match.Services.Get<IStreamStore<BuildingRenderInputs>>()!;
        var storedSettlers = (StreamStore<SettlerRenderInputs>)match.Services.Get<IStreamStore<SettlerRenderInputs>>()!;
        Assert.Same(feeds.Buildings, buildingInputs);
        Assert.Same(after.Settlers, settlerInputs);
        Assert.Same(after.Ships, match.Services.Get<IShipInputs>());

        string[] parts = ["character layer", "interfaces", "map objects", "building layer", "street layer", "tree falls"];
        int interleaved = 0, records = 0, inputsCompared = 0;
        for (int f = 0; f < frames.Count; f++)
        {
            foreach (var record in frames[f])
            {
                events.Publish(record);
                records++;
            }
            var now = after.Take();
            for (int p = 0; p < parts.Length; p++)
                if (now[p] != logsBefore[f][p])
                    Assert.Fail($"frame {f}: the {parts[p]}'s calls differ from the one consumer's:\n{FirstDifference(logsBefore[f][p], now[p])}");
            if (now[^1] != logsBefore[f][^1]) interleaved++;
            foreach (var id in storedBuildings.Entities())
            {
                Assert.True(buildingInputs.TryGet(id, out var kept), $"frame {f}: the building feed does not hold building {id.Value}");
                Assert.Equal(storedBuildings.Get(id), kept);
                inputsCompared++;
            }
            foreach (var id in storedSettlers.Entities())
                if (settlerInputs.TryGet(id, out var kept))
                {
                    Assert.Equal(storedSettlers.Get(id), kept);
                    inputsCompared++;
                }
        }
        Assert.True(records > 1200 && inputsCompared > 1000, $"{records} records, {inputsCompared} inputs compared");
        // the intended difference: the layers' calls interleave otherwise where a record has events of more than one layer
        Assert.True(interleaved > 0, "no frame interleaves the layers' calls otherwise");
        Assert.Equal(before.Deposits.Count, after.Deposits.Count);
        Assert.Equal(before.Deposits.Felled, after.Deposits.Felled);
    }

    static string FirstDifference(string a, string b)
    {
        var x = a.Split('\n');
        var y = b.Split('\n');
        int i = 0;
        while (i < x.Length && i < y.Length && x[i] == y[i]) i++;
        return $"line {i}: before \"{(i < x.Length ? x[i] : "(end)")}\", now \"{(i < y.Length ? y[i] : "(end)")}\"";
    }

    // a small flat map for the feeds that need a geometry
    static MapGeometry Flat()
    {
        var m = new S2mMap { Width = 8, Height = 8, VertexWidth = 33, VertexHeight = 33 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[m.Width * m.Height];
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    static TickRecord Record(int tick, params SimEvent[] events) => new(tick, false, events, null, tick);

    static BuildingAdded Building(long id, int x) =>
        new(new EntityId(id), null, 0, new MapPos(x, 2), default, AddReason.Placed, null, new MapPos(x + 1, 2), 0, 0);

    static StreetAdded Street(long id, int x) =>
        new(new EntityId(id), 0, new MapPos(x, 4), default, AddReason.Placed, [new MapPos(x, 4), new MapPos(x + 1, 4)], StreetType.Land,
            EntityId.None, EntityId.None);

    [Fact]
    public void TheFeedsKeepTheirInputsAsServicesAndTheEffectsComeInTheirPlace()
    {
        var side = new Side(Flat(), () => null);
        using var match = new RegistrySet("match");
        var events = new MatchEvents(match);
        var feeds = new WorldFeeds(_ => Colors.White);
        feeds.Install(Parts(side), connect: false);
        using var offered = feeds.Offer(events, match.Services);
        // the layers take their sources only when told (in a match after the mods' match services)
        events.Publish(Record(-1, Building(1, 2)));
        Assert.DoesNotContain(side.All, l => l.StartsWith("building add", StringComparison.Ordinal));
        feeds.TakeSources(match.Services);
        Assert.Contains(side.All, l => l.StartsWith("building add BuildingSpawn { Id = 1,", StringComparison.Ordinal));
        // a building's inputs: the stream's start values until a record changes them, gone with the building
        var inputs = match.Services.Get<IBuildingInputs>()!;
        Assert.True(inputs.TryGet(new EntityId(1), out var start));
        Assert.Equal(BuildingRenderInputs.None, start);
        var firing = BuildingRenderInputs.None with { CatapultFiring = true };
        events.Publish(Record(1, new BuildingRenderInputsChanged(new EntityId(1), firing)));
        Assert.Equal(firing, inputs.Get(new EntityId(1)));
        Assert.Equal(1, inputs.Count);
        events.Publish(Record(2, new EntityRemoved(new EntityId(1), EntityKind.Building, null, 0, new MapPos(2, 2), default, RemoveReason.Removed)));
        Assert.False(inputs.TryGet(new EntityId(1), out _));
        Assert.Equal(BuildingRenderInputs.None, inputs.Get(new EntityId(1)));
        // the scene's effects are a consumer of their own between the goods and the deposits' objects (the part that makes them
        // registers it); the feeds' own list has them in their place
        var effects = new FeedEntry(BaseFeeds.Effects, BaseFeeds.Order.Effects, _ => side.All.Add("effects"));
        using (events.OnRecord(effects.Name, effects.Apply, "core.game", effects.Order))
        {
            var dump = match.Get(MatchEvents.Records).Dump();
            Assert.Equal("core.game.feeds.effects core.game 655", dump[dump.ToList().IndexOf("core.game.feeds.goods core.game 650") + 1]);
        }
        // taken away: no consumer, no service
        offered.Dispose();
        Assert.Empty(match.Get(MatchEvents.Records).Dump());
        Assert.Null(match.Services.Get<IBuildingInputs>());
        Assert.Null(match.Services.Get<IBuildingSource>());
        Assert.Null(match.Services.Get<ISettlerInputs>());
    }

    [Fact]
    public void AModsConsumerGoesBetweenTwoFeedsAndItsServiceWrapsTheBuildingSourceInEveryMatch()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(install);
        var dir = kit.Mod("feedmod", extra: "<Assemblies><Client>bin/FeedMod.dll</Client></Assemblies>");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", "FeedMod");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(built, "bin", "FeedMod.dll"), Path.Combine(dir, "bin", "FeedMod.dll"));
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        BaseMatchParts.Register(scope.For("core.game"));
        var set = LoadAndPlay(install, scope);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.DoesNotContain(MatchParts.Registered, n => n.StartsWith("feedmod", StringComparison.Ordinal));
        Assert.Empty(scope.Get(MatchServices.Registry).Entries);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndPlay(string install, RegistrySet scope)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "feedmod" });
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true, Registries = scope }, order);
        Assert.DoesNotContain(kit.Log, l => l.Contains("error", StringComparison.OrdinalIgnoreCase));
        var entry = set.Mods.Single(m => m.Source.Id == "feedmod").ClientEntries.Single().GetType();
        var calls = (List<string>)entry.GetProperty("Calls")!.GetValue(null)!;
        var installPart = entry.GetMethod("Install")!;
        Assert.Equal("feedmod.marks", MatchParts.Registered[^1]);
        Assert.Equal(new[] { "feedmod.buildings" }, scope.Get(MatchServices.Registry).Entries.Select(e => e.Name));

        // two matches one after the other, as a load makes them: each with its own scope, the same consumers in the same order,
        // nothing of the first left in the second
        IReadOnlyList<string>? firstDump = null;
        List<string>? firstLog = null;
        for (int round = 0; round < 2; round++)
        {
            calls.Clear();
            var log = new List<string>();
            using var match = scope.OpenScope("match");
            var events = new MatchEvents(match);
            var feeds = new WorldFeeds(_ => Colors.White);
            feeds.Install(new FeedParts
            {
                TakeBuildings = source => source.Connect(new BuildingLog(log)),
                // the street layer writes where the mod writes, so the order of the three shows
                TakeStreets = source => source.Connect(new StreetLog(calls)),
            }, connect: false);
            var offered = feeds.Offer(events, match.Services);
            // the mods' match services over the match's, then the layers take their sources (MatchServices.ApplyAll); the mod's
            // service makes no use of the context
            ScopeService<MatchContext>.ApplyAll(match.Get(MatchServices.Registry), null!, match.Services);
            feeds.TakeSources(match.Services);
            var part = (IDisposable)installPart.Invoke(null, [events, "feedmod"])!;
            var dump = match.Get(MatchEvents.Records).Dump();
            int at = dump.ToList().IndexOf("feedmod.between feedmod 1000");
            Assert.True(at > 0, string.Join("\n", dump));
            Assert.Equal("core.game.feeds.buildings core.game 610", dump[at - 1]);
            Assert.Equal("core.game.feeds.streets core.game 615", dump[at + 1]);

            events.Publish(Record(1, Building(10, 2), Street(20, 2), Building(11, 6)));
            events.Publish(Record(2, Street(21, 6), new EntityRemoved(new EntityId(10), EntityKind.Building, null, 0, new MapPos(2, 2), default,
                RemoveReason.Removed)));
            // the layer's building calls came through the mod's source, each record's before the mod's consumer and the streets'
            // after it
            var seen = calls.Where(l => !l.StartsWith("street door", StringComparison.Ordinal) && !l.StartsWith("street undoor", StringComparison.Ordinal))
                .Select(l => l.StartsWith("street add ", StringComparison.Ordinal) ? string.Join(' ', l.Split(' ').Take(3)) : l).ToList();
            Assert.Equal(new[] { "connect", "add 10", "add 11", "between 1", "street add 20", "remove 10", "between 2", "street add 21" }, seen);
            Assert.Equal(new[] { "add", "add", "remove" }, log.Select(l => l.Split(' ')[1]));
            if (round == 0)
            {
                firstDump = dump;
                firstLog = calls.Concat(log).ToList();
            }
            else
            {
                Assert.Equal(firstDump, dump);
                Assert.Equal(firstLog, calls.Concat(log).ToList());
            }
            part.Dispose();
            offered.Dispose();
            feeds.Dispose();
            Assert.Empty(match.Get(MatchEvents.Records).Dump());
            // the mod's service over the feeds' own stands until the match's scope ends
            Assert.Equal("Counted", match.Services.Get<IBuildingSource>()!.GetType().Name);
            match.Dispose();
            Assert.Null(match.Services.Get<IBuildingSource>());
        }
        return set;
    }
}
