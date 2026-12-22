using Core.Game;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A settler's profession changed in place (mods.md §14.4) through the mod builderprofession ("Builder uses building
/// profession", src/Mods/BuilderProfession): on MP_2P_steinfjord with the shipped data a site of player 0 is placed next to
/// the castle and connected; its builder comes, builds, and with the mod on becomes the building's first worker with the same
/// id (a woodcutter's hut), without a second worker order; a worker that needs no tool leaves the builder's tool at the flag;
/// a building without a worker slot (a guard house) and a cost the depots cannot pay send the builder back. With the mod's
/// switch off a match has core.game's state hashes; with it on a match with a computer player runs on.
/// </summary>
public sealed class BuilderProfessionTests(ITestOutputHelper output)
{
    sealed record Session(World World, Building Site, EntityId Builder, List<SimEvent> Events);

    // MP_2P_steinfjord without computers, a site of the first type of player 0's tribe whose key starts with typeKey placed
    // next to the castle and connected to its flag (prepare runs on the world before, while no builder is sent); run until its
    // builder is dispatched
    static Session? Open(string typeKey, bool on, Sadk.Engine.Registry.Registry? registry = null, Action<World>? prepare = null)
    {
        if (!MatchKit.Available) return null;
        registry ??= MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(MatchKit.BuilderProfessionCatalog(on), MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        world.TakeEvents();
        prepare?.Invoke(world);
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Key.StartsWith(typeKey, StringComparison.OrdinalIgnoreCase));
        var def = (BuildingDef)type.Definition;
        var path = new List<MapPos>();
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && ((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var site = village.BuildingAt(cell)!;
        var events = new List<SimEvent>(world.TakeEvents());
        for (int i = 0; i < 3000 && !site.Builder.IsValid; i++) Step(world, events);
        Assert.True(site.Builder.IsValid, "the site got its builder");
        return new Session(world, site, site.Builder, events);
    }

    static void Step(World world, List<SimEvent> events)
    {
        world.BeginTick();
        world.UpdateSystems();
        events.AddRange(world.TakeEvents());
    }

    // until the site is done and its builder left it
    static void RunToCompletion(Session s)
    {
        for (int i = 0; i < 8000 && (s.Site.UnderConstruction || s.Site.Builder.IsValid); i++) Step(s.World, s.Events);
        Assert.False(s.Site.UnderConstruction, "the site was built");
        Assert.False(s.Site.Builder.IsValid);
    }

    static RegistryEntry WorkerGood(Building b) => b.Definition.Production.Worker!.Entry!;

    [Fact]
    public void TheWoodcuttersBuilderBecomesItsWoodcutterWithoutASecondOrder()
    {
        if (Open("woodCutter", on: true) is not { } s) return;
        var settlers = s.World.System<SettlerSystem>();
        var castle = s.World.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        RunToCompletion(s);
        int stockAfter = castle.OutputStock.Entries.Sum(e => e.Value);
        var worker = Assert.IsType<Worker>(settlers.ById(s.Builder));
        Assert.Same(WorkerGood(s.Site), worker.Profession);
        Assert.Equal(s.Site.Id, worker.WorkplaceBuilding);
        Assert.Equal(1, s.Site.WorkerCount);
        Assert.Empty(s.Site.Orders);
        Assert.DoesNotContain(settlers.Of(SettlerType.Constructor), c => c.Id == s.Builder);
        var changed = Assert.Single(s.Events.OfType<SettlerProfessionChanged>());
        Assert.Equal(s.Builder, changed.Settler);
        Assert.Equal(SettlerType.Constructor, ((GoodDef)changed.From.Definition).SettlerType);
        Assert.Contains(s.Events, e => e is EntityRemoved { Reason: RemoveReason.TypeChanged } r && r.Id == s.Builder);
        Assert.Contains(s.Events, e => e is EntityAdded { Reason: AddReason.TypeChanged } a && a.Id == s.Builder);
        // the worker goes to work; no second worker is ordered and none comes
        bool worked = false;
        for (int i = 0; i < 1500; i++)
        {
            Step(s.World, s.Events);
            Assert.False(s.Site.HasOrderFor(WorkerGood(s.Site)), "no worker order for the slot the builder took");
            worked |= settlers.ById(s.Builder) is Worker { State: SettlerStates.Work or SettlerStates.SecondWork };
        }
        Assert.True(worked, "the converted woodcutter works");
        Assert.Equal(1, s.Site.WorkerCount);
        Assert.Single(settlers.Of(SettlerType.Worker), w => ((Worker)w).WorkplaceBuilding == s.Site.Id);
        output.WriteLine($"converted at tick {s.World.Tick}; castle stock units {stockAfter}");
    }

    [Fact]
    public void AWorkerWithoutAToolLeavesTheBuildersToolAtTheFlag()
    {
        // a mod's worker profession that costs nothing (as the carrier good_helper): the woodcutters' cost lists emptied
        var registry = MatchKit.RegistryWith(r =>
        {
            foreach (var e in r.Entries(BaseKinds.Good).Where(e => e.Key.StartsWith("good_woodcutter", StringComparison.OrdinalIgnoreCase)))
            {
                var costs = e.As<GoodDef>().Costs;
                while (costs.Count > 0) costs.Remove(costs[0].Good!);
            }
        });
        if (registry is null || Open("woodCutter", on: true, registry) is not { } s) return;
        var tool = GoodLists.GoodOf(((GoodDef)s.World.System<SettlerSystem>().ById(s.Builder)!.Profession.Definition).Costs[0]);
        Assert.NotNull(tool);
        Assert.Empty(((GoodDef)WorkerGood(s.Site).Definition).Costs);
        RunToCompletion(s);
        Assert.IsType<Worker>(s.World.System<SettlerSystem>().ById(s.Builder));
        // in the tick of the change, after it: one package of the builder's tool on the site's flag, free to be carried off
        var flag = s.World.System<StreetNetSystem>().FlagById(s.Site.EntranceFlag)!;
        int at = s.Events.FindIndex(e => e is SettlerProfessionChanged);
        Assert.True(at >= 0);
        var put = s.Events.Skip(at).OfType<EntityAdded>().Where(a => a.Kind.Name == "package" && a.Cell == flag.Cell).ToList();
        Assert.Single(put);
        Assert.Same(tool, put[0].Type);
        // it is carried off the flag and reaches a depot
        bool Gone() => s.Events.Skip(at).Any(e => e is EntityRemoved { Kind.Name: "package" } r && r.Id == put[0].Id);
        for (int i = 0; i < 3000 && !Gone(); i++) Step(s.World, s.Events);
        Assert.True(Gone(), "the tool was carried off");
    }

    [Fact]
    public void AGuardHouseSendsItsBuilderBack()
    {
        if (Open("guardHouse", on: true) is not { } s) return;
        Assert.Equal(0, s.Site.Definition.Production.WorkerLimit);
        RunToCompletion(s);
        var builder = Assert.IsType<Constructor>(s.World.System<SettlerSystem>().ById(s.Builder));
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());
    }

    // the woodcutters cost two tools: one more than the builder brings
    static Sadk.Engine.Registry.Registry? TwoToolWoodcutters() => MatchKit.RegistryWith(r =>
    {
        foreach (var e in r.Entries(BaseKinds.Good).Where(e => e.Key.StartsWith("good_woodcutter", StringComparison.OrdinalIgnoreCase)))
        {
            var costs = e.As<GoodDef>().Costs;
            costs.Set(costs[0].Good!, 2);
        }
    });

    // the tool player 0's woodcutter costs (its tribe's builder costs it too)
    static RegistryEntry WoodcutterTool(World world)
    {
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var hut = tribe.Buildings.Select(r => r.Entry!).First(e => e.Key.StartsWith("woodCutter", StringComparison.OrdinalIgnoreCase));
        var worker = ((BuildingDef)hut.Definition).Production.Worker!.Entry!;
        return GoodLists.GoodOf(((GoodDef)worker.Definition).Costs[0])!;
    }

    // how many of the tool a builder of the registry costs (his good is made of it when he is sent)
    static int BuilderTools(World world, RegistryEntry tool) =>
        world.Registry!.Entries(BaseKinds.Good).Select(e => e.Definition).OfType<GoodDef>()
            .Where(g => g.SettlerType == SettlerType.Constructor)
            .Select(g => g.Costs.Where(c => ReferenceEquals(GoodLists.GoodOf(c), tool)).Sum(c => c.Amount)).Max();

    [Fact]
    public void ACostTheDepotCannotPaySendsAPlainBuilderWhoWalksBack()
    {
        // the castle holds the builder's tool and no more when he is sent: the woodcutter's second tool cannot be paid
        if (TwoToolWoodcutters() is not { } registry) return;
        if (Open("woodCutter", on: true, registry, world =>
            {
                var tool = WoodcutterTool(world);
                foreach (var depot in world.System<VillageSystem>().DepotBuildings.Where(d => d.Owner == 0))
                    depot.OutputStock.RemoveEntry(tool, depot.OutputStock.GetCount(tool));
                world.System<VillageSystem>().Buildings.First(b => b.Owner == 0).OutputStock.AddEntry(tool, BuilderTools(world, tool));
            }) is not { } s) return;
        var settlers = s.World.System<SettlerSystem>();
        Assert.Null(settlers.ById(s.Builder)!.Look);
        Assert.Empty(s.Events.OfType<SettlerLookChanged>());
        RunToCompletion(s);
        var builder = Assert.IsType<Constructor>(settlers.ById(s.Builder));
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Equal(0, s.Site.WorkerCount);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());
    }

    [Fact]
    public void TheDepotHeLeavesPaysTheWorkersToolWhenHeLeaves()
    {
        if (TwoToolWoodcutters() is not { } registry) return;
        int before = 0;
        Building? castle = null;
        if (Open("woodCutter", on: true, registry, world =>
            {
                castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
                castle.OutputStock.AddEntry(WoodcutterTool(world), 3);
                before = castle.OutputStock.GetCount(WoodcutterTool(world));
            }) is not { } s) return;
        var tool = WoodcutterTool(s.World);
        var builder = s.World.System<SettlerSystem>().ById(s.Builder)!;
        // sent out: one tool for the builder (his good made of it, ConsumeSettlerGood) and the one the woodcutter needs more
        int builderTools = ((GoodDef)builder.Profession.Definition).Costs.Where(c => ReferenceEquals(GoodLists.GoodOf(c), tool)).Sum(c => c.Amount);
        int sent = castle!.OutputStock.GetCount(tool);
        Assert.Equal(before - builderTools - 1, sent);
        Assert.Same(WorkerGood(s.Site), builder.Look);
        // nothing more at the end
        RunToCompletion(s);
        Assert.IsType<Worker>(s.World.System<SettlerSystem>().ById(s.Builder));
        Assert.Equal(sent, castle.OutputStock.GetCount(tool));
    }

    [Fact]
    public void TheBuilderLeavesTheDepotInTheWorkersLookAndKeepsHisJob()
    {
        if (Open("woodCutter", on: true) is not { } s) return;
        var settlers = s.World.System<SettlerSystem>();
        var builder = Assert.IsType<Constructor>(settlers.ById(s.Builder));
        Assert.Same(WorkerGood(s.Site), builder.Look);
        Assert.Equal(s.Site.Id, builder.Site);
        var look = Assert.Single(s.Events.OfType<SettlerLookChanged>());
        Assert.Equal((s.Builder, WorkerGood(s.Site)), (look.Settler, look.Look));
        // announced after he was made, in the same tick (before his first update)
        Assert.True(s.Events.FindIndex(e => e is EntityAdded a && a.Id == s.Builder) < s.Events.IndexOf(look));
        RunToCompletion(s);
        // the worker he became is drawn as himself: the look stays with the builder that was
        var worker = Assert.IsType<Worker>(settlers.ById(s.Builder));
        Assert.Null(worker.Look);
        Assert.Single(s.Events.OfType<SettlerLookChanged>());
        Assert.Null(global::BuilderProfession.Promise.Of(s.World, s.Builder));
        Assert.Empty(s.World.Components.All(global::BuilderProfession.Promise.Name));
    }

    [Fact]
    public void APromisedBuilderWhoseSiteGoesBringsTheToolBack()
    {
        if (TwoToolWoodcutters() is not { } registry) return;
        if (Open("woodCutter", on: true, registry, world =>
                world.System<VillageSystem>().Buildings.First(b => b.Owner == 0).OutputStock.AddEntry(WoodcutterTool(world), 3)) is not { } s) return;
        var tool = WoodcutterTool(s.World);
        var village = s.World.System<VillageSystem>();
        var builder = s.World.System<SettlerSystem>().ById(s.Builder)!;
        Assert.Same(WorkerGood(s.Site), builder.Look);
        int builderTools = ((GoodDef)builder.Profession.Definition).Costs.Where(c => ReferenceEquals(GoodLists.GoodOf(c), tool)).Sum(c => c.Amount);
        int stocked = village.DepotBuildings.Where(d => d.Owner == 0).Sum(d => d.OutputStock.GetCount(tool));
        // the site is torn down while he walks to it: he goes home and enters a depot
        Assert.True(s.World.Execute(new DestroyBuilding(s.Site.Id.Value), 0).Accepted);
        EntityRemoved? entered = null;
        for (int i = 0; i < 4000 && entered is null; i++)
        {
            int from = s.Events.Count;
            Step(s.World, s.Events);
            entered = s.Events.Skip(from).OfType<EntityRemoved>().FirstOrDefault(e => e.Id == s.Builder);
        }
        Assert.NotNull(entered);
        Assert.Equal(RemoveReason.Entered, entered.Reason);
        Assert.Same(WorkerGood(s.Site), entered.Look);
        // his own tool (the base game's return) and the one paid for him as the woodcutter
        Assert.Equal(stocked + builderTools + 1, village.DepotBuildings.Where(d => d.Owner == 0).Sum(d => d.OutputStock.GetCount(tool)));
    }

    [Fact]
    public void ThePromiseIsSavedAsTheBuildersComponentWithHisLook()
    {
        if (Open("woodCutter", on: true) is not { } s) return;
        Assert.Same(WorkerGood(s.Site), global::BuilderProfession.Promise.Of(s.World, s.Builder));
        var bytes = s.World.Save(s.World.CurrentClock);
        var loaded = World.Load(s.World.Catalog, MatchKit.Registry, Sadk.Engine.Simulation.SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Empty(loaded.BuildWarnings);
        var builder = loaded.System<SettlerSystem>().ById(s.Builder)!;
        Assert.Equal(WorkerGood(s.Site).Key, builder.Look?.Key);
        Assert.Equal(WorkerGood(s.Site).Key, global::BuilderProfession.Promise.Of(loaded, s.Builder)?.Key);
        Assert.Equal(bytes, loaded.Save(loaded.CurrentClock));
        Assert.Equal(s.World.ComputeStateHash(), loaded.ComputeStateHash());
        // the loaded settler announces its look after it is added
        var events = loaded.TakeEvents().ToList();
        int added = events.FindIndex(e => e is EntityAdded a && a.Id == s.Builder);
        int look = events.FindIndex(e => e is SettlerLookChanged l && l.Settler == s.Builder);
        Assert.True(added >= 0 && look > added, "the look follows the settler's announcement");
    }

    [Fact]
    public void SwitchedOffTheBuilderWalksBackAsInTheOriginal()
    {
        if (Open("woodCutter", on: false) is not { } s) return;
        RunToCompletion(s);
        var builder = Assert.IsType<Constructor>(s.World.System<SettlerSystem>().ById(s.Builder));
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());
    }

    // core.game alone and {core.game, builderprofession} switched off: the same state while the computer builds, part by part
    // (the world's and every system's state hash). The whole state hash differs by the mod set's fingerprint alone: the mod's
    // component type (its promise) is a named implementation of the set whether the switch is on or off.
    [Heavy]
    [Fact]
    public void SwitchedOffTheModRunsTheOriginalsStateHashes()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var original = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.Catalog()));
        var off = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.BuilderProfessionCatalog(false)));
        var on = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.BuilderProfessionCatalog(true)));
        // the mod's class over the piece construction.builder is left out while its switch is off, and the piece runs the base
        // game's class alone, which is not recorded
        Assert.DoesNotContain(off.World.Named.Record ?? Array.Empty<(string, string)>(), r => r.Name.EndsWith(ConstructionNames.Builder));
        Assert.Contains(on.World.Named.Record!, r => r.Name.EndsWith(ConstructionNames.Builder)
            && r.Implementation == "core.game:Core.Game.Settlers.CoreGameConstructionBuilder>builderprofession:BuilderProfession.BuilderBecomesWorker");
        int converted = 0;
        for (int i = 0; i < 15; i++)
        {
            original.Step(200);
            off.Step(200);
            foreach (var r in on.Step(200).Records) converted += r.Events.ToArray().OfType<SettlerProfessionChanged>().Count();
            Assert.Equal(original.World.ComputeStateHashes(), off.World.ComputeStateHashes().Where(p => p.Id != "builderprofession.dispatch"));
            Assert.Equal(0, off.World.Components.Count);
        }
        output.WriteLine($"tick {off.World.Tick}; builders converted with the mod on: {converted}");
        Assert.True(converted > 0, "with the mod on the computer's builders became workers");
        Assert.NotEqual(original.World.ComputeStateHash(), on.World.ComputeStateHash());
    }

    // with the mod on a match with a computer player runs a few thousand ticks: its builders become workers, its buildings
    // are manned and none holds more workers than slots or orders a worker for a full building
    [Heavy]
    [Fact]
    public void AComputersEconomyRunsWithTheModOn()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var host = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.BuilderProfessionCatalog(true)));
        var world = host.World;
        var village = world.System<VillageSystem>();
        var settlers = world.System<SettlerSystem>();
        int converted = 0, completed = 0;
        for (int i = 0; i < 5000; i += 100)
        {
            foreach (var r in host.Step(100).Records)
                foreach (var e in r.Events.ToArray())
                {
                    if (e is SettlerProfessionChanged { Owner: 1 }) converted++;
                    if (e is BuildingCompleted c && village.ById(c.Id) is { Owner: 1 }) completed++;
                }
            foreach (var b in village.Buildings.Where(b => b.Finished))
            {
                Assert.True(b.WorkerCount <= b.Definition.Production.WorkerLimit || b.Definition.Production.WorkerLimit == 0, $"{b} holds more workers than slots");
                if (b.WorkerCount >= b.Definition.Production.WorkerLimit && b.Definition.Production.Worker?.Entry is { } g && b.Definition.Production.WorkerLimit > 0)
                    Assert.False(b.HasOrderFor(g), $"{b} orders a worker for a full building");
            }
            foreach (var w in settlers.Of(SettlerType.Worker).Cast<Worker>())
                if (village.ById(w.WorkplaceBuilding) is { } at) Assert.Contains(w.Id, at.WorkerSlots);
        }
        int manned = village.Buildings.Count(b => b.Owner == 1 && b.WorkerCount > 0);
        output.WriteLine($"tick {world.Tick}: computer buildings completed {completed}, builders converted {converted}, manned {manned}");
        Assert.True(converted > 0);
        Assert.True(manned >= converted / 2);
        Assert.True(world.System<PlayerTable>()[1].Active);
    }

    // SettlerLists.Exchange keeps the loop right when the settler being updated changes its list
    [Fact]
    public void AnExchangeDuringTheLoopNeitherSkipsNorRepeats()
    {
        var lists = new SettlerLists<Fake>();
        var updated = new List<string>();
        var a = new Fake("a", updated);
        var b = new Fake("b", updated);
        var c = new Fake("c", updated);
        var w = new Fake("w", updated);
        var x = new Fake("x", updated);
        lists.Add(SettlerTypes.Constructor, a);
        lists.Add(SettlerTypes.Constructor, b);
        lists.Add(SettlerTypes.Constructor, c);
        lists.Add(SettlerTypes.Worker, w);
        b.OnUpdate = () => lists.Exchange(SettlerTypes.Constructor, b, SettlerTypes.Worker, x);
        lists.Update();
        // constructors before workers: a, b (turns into x), c; then the worker list w and the new x in the same tick
        Assert.Equal(new[] { "a", "b", "c", "w", "x" }, updated);
        Assert.Equal(new[] { a, c }, lists[SettlerTypes.Constructor]);
        Assert.Equal(new[] { w, x }, lists[SettlerTypes.Worker]);
        updated.Clear();
        b.OnUpdate = null;
        // the same list: the slot is kept, the replacement is updated from the next tick
        var y = new Fake("y", updated);
        a.OnUpdate = () => lists.Exchange(SettlerTypes.Constructor, a, SettlerTypes.Constructor, y);
        lists.Update();
        Assert.Equal(new[] { "a", "c", "w", "x" }, updated);
        Assert.Equal(new[] { y, c }, lists[SettlerTypes.Constructor]);
    }

    sealed class Fake(string name, List<string> log) : IListedSettler
    {
        public Action? OnUpdate { get; set; }
        public int State => 1;

        public void Update()
        {
            log.Add(name);
            OnUpdate?.Invoke();
        }
    }
}
