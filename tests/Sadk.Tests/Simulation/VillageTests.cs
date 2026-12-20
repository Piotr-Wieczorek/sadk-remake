using Core.Game;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The village's construction and production (village-buildings.md §3.4..§3.12, §4) on a flat fixture map owned by a start
/// castle: material requests with the float32 skip count, stroke-exact construction through the builder's calls, refund and
/// spill with remains, production with the either-group food of a mine and the mine yield, the order of stocks and the
/// rates of the finished branch. The builder's and the transport's parts are driven directly (a fake builder, a fake
/// transport), as the spec's scenarios 3..8 ask.
/// </summary>
public sealed class VillageTests
{
    const int W = 24, H = 24;
    static readonly MapPos Start = new(8, 10);
    const uint PlankId = 0xc5c945a3, StoneId = 0x409ed753;
    static int FlagPackageLimit = 8;

    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "c5c945a3");
        h.Create("stoneScots", "gp_create", "409ed753");
        h.Create("corn", "gp_create", "17626a03");
        h.Create("flour", "gp_create", "e70c72d3");
        h.Create("bread", "gp_create", "90ab8923");
        h.Call("gp_addCost", G("bread"), G("flour"), 1);
        h.Call("gp_addCost", G("bread"), G("corn"), 1);
        h.Create("fishScots", "gp_create", "5fa2d953");
        h.Create("sheepHam", "gp_create", "ca724c43");
        h.Create("foodScots", "gp_create", "ff351463");
        h.Call("gp_setType", G("foodScots"), 3);
        h.Call("gp_addCost", G("foodScots"), G("fishScots"), 1);
        h.Call("gp_addCost", G("foodScots"), G("bread"), 1);
        h.Call("gp_addCost", G("foodScots"), G("sheepHam"), 1);
        h.Create("coal", "gp_create", "0000c0a1");
        h.Create("coalScots", "gp_create", "9d676ab3");
        h.Call("gp_addCost", G("coalScots"), G("foodScots"), 1);
        h.Call("gp_setMiningGood", G("coalScots"), G("coal"));
        foreach (var (key, id, type) in new[] { ("good_builder", "00000401", 1), ("good_baker", "00000402", 0), ("good_miner", "00000403", 0) })
        {
            h.Create(key, "gp_create", id);
            h.Call("gp_setType", G(key), 1);
            h.Call("gp_setSettlerType", G(key), type);
        }
        h.Create("remainsSmall", "rm_create", "00000501");
        h.Call("rm_setBurningTime", G("remainsSmall"), 50);
        h.Call("cfg_setConstructTime", 30.0);
        h.Call("cfg_setFlagPackageLimit", FlagPackageLimit);
        h.Call("mi_setRegenerationRate", 100);
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Call("tp_setConstructor", G("bavarians"), G("good_builder"));
        foreach (var g in new[] { "plank", "stoneScots", "corn", "flour", "sheepHam", "bread", "fishScots", "coalScots" })
            h.Call("tp_addGood", G("bavarians"), G(g));
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        Building(h, "woodcutter", "00000210", 7, b =>
        {
            h.Call("bp_addFrameCost", G(b), G("plank"), 1);
            h.Call("bp_addCost", G(b), G("plank"), 1);
            h.Call("bp_setWorker", G(b), G("good_baker"));
        });
        Building(h, "bakery", "00000211", 6, b =>
        {
            h.Call("bp_addFrameCost", G(b), G("plank"), 2);
            h.Call("bp_addCost", G(b), G("stoneScots"), 2);
        });
        Building(h, "fourStones", "00000212", 7, b =>
        {
            h.Call("bp_addFrameCost", G(b), G("plank"), 1);
            h.Call("bp_addCost", G(b), G("stoneScots"), 4);
        });
        Building(h, "bakeryNow", "00000213", 6, b =>
        {
            h.Call("bp_setConstructionTime", G(b), -1);
            h.Call("bp_addFrameCost", G(b), G("plank"), 2);
            h.Call("bp_addCost", G(b), G("stoneScots"), 3);
            h.Call("bp_setGoods", G(b), G("bread"), 1);
            h.Call("bp_setStockLimit", G(b), 6);
            h.Call("bp_setProductionTime", G(b), 333.0);
            h.Call("bp_setWorker", G(b), G("good_baker"));
        });
        Building(h, "noFrameNow", "00000214", 7, b =>
        {
            h.Call("bp_setConstructionTime", G(b), -1);
            h.Call("bp_addCost", G(b), G("plank"), 3);
        });
        Building(h, "coalMineNow", "00000215", 8, b =>
        {
            h.Call("bp_setConstructionTime", G(b), -1);
            h.Call("bp_setGoods", G(b), G("coalScots"), 1);
            h.Call("bp_setStockLimit", G(b), 2);
            h.Call("bp_setWorkingRadius", G(b), 3);
            h.Call("bp_setWorker", G(b), G("good_miner"));
        });
        Building(h, "storeNow", "00000216", 7, b =>
        {
            h.Call("bp_setConstructionTime", G(b), -1);
            h.Call("bp_setDepot", G(b), 1);
            h.Call("bp_setWorkerLimit", G(b), 0);
        });
        Building(h, "woodcutterNow", "00000217", 7, b =>
        {
            h.Call("bp_setConstructionTime", G(b), -1);
            h.Call("bp_setWorker", G(b), G("good_baker"));
        });
        h.Registry.Freeze();
        return h;
    }

    static void Building(PropertiesHarness h, string key, string id, int size, Action<string> fill)
    {
        h.Create(key, "bp_create", id);
        h.Call("bp_setSize", G(key), size);
        h.Call("bp_setRemains", G(key), G("remainsSmall"));
        fill(key);
        h.Call("tp_addBuilding", G("bavarians"), G(key));
    }

    static S2mMap Fixture()
    {
        var m = new S2mMap
        {
            Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Repeat(GridBits.Buildable | GridBits.Mining, W * H).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Repeat(-1, W * H).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        m.Info.StartPositions.Add(new Cell(Start.X, Start.Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    sealed class Run(World world)
    {
        public World World { get; } = world;
        public VillageSystem Village => World.System<VillageSystem>();
        public RegistryEntry Good(string key) => World.Registry!.Get(BaseKinds.Good, key);

        public Building Place(string type, MapPos cell) =>
            Village.PlaceBuilding(World.System<PlayerTable>()[0], World.Registry!.Get(BaseKinds.Building, type), cell);

        public void Tick(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
            }
        }

        // the packages made since the last call, in creation order: their goods
        public string[] NewPackages() => World.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package).Select(e => e.Type!.Key).ToArray();
    }

    static Run Make(int startResources = 1, int flagPackageLimit = 8, params SimulationSource[] mods)
    {
        FlagPackageLimit = flagPackageLimit;
        var world = new World(MatchKit.Catalog(mods), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""), StartResources = startResources,
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(Types().Registry, Fixture()));
        world.TakeEvents();
        return new Run(world);
    }

    static string[] Keys(IEnumerable<RegistryEntry> goods) => goods.Select(g => g.Key).ToArray();

    // the builder's fake: Construct from start to its end, the strokes counted
    static int BuildOneUnit(Run run, Building site, out ConstructStep last)
    {
        var work = run.Village.StartConstructWork(site);
        int strokes = 0;
        do
        {
            last = run.Village.UpdateConstructWork(site, work, true);
            if (last.Kind is ConstructStepKind.Stroke or ConstructStepKind.Finished) strokes++;
        } while (last.Kind != ConstructStepKind.Finished);
        return strokes;
    }

    [Fact]
    public void ANewSiteRequestsEveryUnitAndAPauseAfter120StrokesSkipsOneUnitFewerInFloat32()
    {
        var run = Make();
        var woodcutter = run.Place("woodcutter", new MapPos(12, 12));
        Assert.Equal(new[] { "plank", "plank" }, Keys(woodcutter.NeedGoods));
        var bakery = run.Place("bakery", new MapPos(14, 14));
        Assert.Equal(new[] { "plank", "plank", "stoneScots", "stoneScots" }, Keys(bakery.NeedGoods));

        // two planks delivered: the plank requests go, the site stock has them
        var plank = run.Good("plank");
        run.Village.CollectGoods(bakery, plank);
        run.Village.CollectGoods(bakery, plank);
        Assert.Equal(new[] { "stoneScots", "stoneScots" }, Keys(bakery.NeedGoods));
        Assert.Equal(2, bakery.Construction.Stock.GetCount(plank));
        // one unit taken, 120 strokes of 1/(2·120): float32 leaves 0.5000005, not 0.5
        var work = run.Village.StartConstructWork(bakery);
        Assert.Equal(1, bakery.Construction.Stock.GetCount(plank));
        int strokes = 0;
        while (strokes < 120)
            if (run.Village.UpdateConstructWork(bakery, work, true).Kind == ConstructStepKind.Stroke) strokes++;
        float expected = 1f;
        for (int i = 0; i < 120; i++) expected -= 1f / 2 / (30f * 4);
        Assert.Equal(expected, bakery.Construction.RemainingB);
        Assert.True(expected > 0.5f);

        // pause (0x20029): requests cleared, the site's plank goes onto the entrance flag as a package
        run.World.TakeEvents();
        Assert.True(run.World.Execute(new PauseConstruction(bakery.Id.Value), 0).Accepted);
        Assert.True(bakery.Construction.Paused);
        Assert.Empty(bakery.NeedGoods);
        Assert.Equal(new[] { "plank" }, run.NewPackages());
        Assert.Equal(0, bakery.Construction.Stock.TotalUnits);
        // continue (0x2002a): skip = trunc(0.4999995 / 0.5) = 0, so both frame units are requested again (the unit in the
        // builder's hands too), then both stones: 4 requests where exact arithmetic would give 3
        Assert.True(run.World.Execute(new ContinueConstruction(bakery.Id.Value), 0).Accepted);
        Assert.False(bakery.Construction.Paused);
        Assert.Equal(new[] { "plank", "plank", "stoneScots", "stoneScots" }, Keys(bakery.NeedGoods));
        Assert.Equal(0, ConstructionSite.SkipCount(bakery.Construction.RemainingB, 2));
    }

    [Fact]
    public void AWoodcutterTakes121StrokesPerUnitAndCompletesOnlyWhenTheMainPhaseDropsBelowZero()
    {
        var run = Make();
        var site = run.Place("woodcutter", new MapPos(12, 12));
        var plank = run.Good("plank");
        run.World.TakeEvents();
        run.Village.CollectGoods(site, plank);
        // the frame unit: 4 walks, 4 × 30 strokes and the final one; 6.17e-7 is left after 120, the 121st ends the phase
        Assert.Equal(121, BuildOneUnit(run, site, out var last));
        Assert.Equal((0f, 1f), (site.Construction.RemainingB, site.Construction.RemainingA));
        Assert.False(last.SiteCompleted);
        Assert.False(run.Village.FinishConstructAction(site));
        Assert.True(run.Village.BuilderCanWork(site) == false);           // no material for the main phase yet
        run.Village.CollectGoods(site, plank);
        Assert.True(run.Village.BuilderCanWork(site));
        Assert.Equal(121, BuildOneUnit(run, site, out last));
        Assert.True(last.SiteCompleted && last.BuildingCompleted);
        Assert.False(site.UnderConstruction);
        Assert.Empty(site.NeedGoods);
        Assert.True(run.Village.FinishConstructAction(site));
        var events = run.World.TakeEvents();
        Assert.Single(events.OfType<BuildingCompleted>());
        Assert.Equal(242, events.OfType<ConstructionChanged>().Count());
        var message = Assert.Single(events.OfType<MessagePosted>());
        Assert.Equal(("!Building constructed", 7, site.Cell), (message.MessageKey, message.Type, message.Cell));
        // the next village update takes the finished branch: the worker ticker starts
        run.Tick();
        Assert.Equal(1, site.Ticker.Elapsed);
    }

    [Fact]
    public void FourMainUnitsEndOnTheLastStrokeOfTheFourthPositionAndTheFinalStrokeCompletesTheSite()
    {
        var run = Make();
        var site = run.Place("fourStones", new MapPos(12, 12));
        run.Village.CollectGoods(site, run.Good("plank"));
        BuildOneUnit(run, site, out _);
        run.World.TakeEvents();
        // four main units of 1/(4·120) each: every unit hammers 121 strokes, slightly more than its share, so the fourth unit
        // drops the main phase below 0 on its 117th stroke, the 480th = 4 × 120 overall (village-buildings.md §8: totals 4, 6,
        // 7), during the hammering and not on a final stroke
        int strokes = 0, completedAt = -1;
        ConstructStep last = default;
        for (int unit = 0; unit < 4; unit++)
        {
            run.Village.CollectGoods(site, run.Good("stoneScots"));
            var work = run.Village.StartConstructWork(site);
            do
            {
                last = run.Village.UpdateConstructWork(site, work, true);
                if (last.Kind is ConstructStepKind.Stroke or ConstructStepKind.Finished) strokes++;
                if (last.BuildingCompleted) completedAt = strokes;
            } while (last.Kind != ConstructStepKind.Finished);
        }
        Assert.Equal(480, completedAt);
        Assert.Equal(481, strokes);                             // 3 × 121, then 117 of the fourth unit and its final stroke
        Assert.True(last.SiteCompleted && !last.BuildingCompleted);
        Assert.False(site.UnderConstruction);
        Assert.Single(run.World.TakeEvents().OfType<BuildingCompleted>());
    }

    [Fact]
    public void TheRuinReachesTheBuildingLayerWithTheDeadBuildingsTypeAndGoesWithItsRemains()
    {
        // Scene::OnRemainsAdded S 0067f210 → BuildingRenderer::AddRuin S 006a19b0: the ruin is drawn by the remains type and the
        // variant's tribe, its decal by the dead building's type; it goes when the remains burn out
        var run = Make();
        var b = run.Place("bakeryNow", new MapPos(12, 12));
        var feed = new Core.Game.Rendering.Buildings.SimulationBuildings(_ => Godot.Colors.White);
        var sink = new RuinSink();
        using var connection = feed.Connect(sink);
        foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        Assert.True(run.World.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        var remains = Assert.Single(run.Village.AllRemains);
        var ruin = Assert.Single(sink.Ruins);
        Assert.Equal((remains.Id.Value, remains.Type!.Key, b.Tribe!.Key, new Cell(12, 12), "bakeryNow"),
            (ruin.Id, ruin.Remains, ruin.Tribe, ruin.Cell, ruin.Building));
        Assert.Contains($"remove {b.Id.Value} Demolish", sink.Calls);
        // a source connected later hands the ruin over too
        var late = new RuinSink();
        using (feed.Connect(late)) Assert.Single(late.Ruins);
        using var again = feed.Connect(sink);
        for (int i = 0; i < 50; i++)
        {
            run.Tick();
            foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        }
        Assert.Empty(run.Village.AllRemains);
        Assert.Equal($"remove {remains.Id.Value} Vanish", sink.Calls[^1]);
    }

    [Fact]
    public void AModsCodeReadsABuildingsPlacesAndRemovesItsRemainsAtOnce()
    {
        // the village's opened operations: GetEntrancePosition S 0055d1f0, the site's own type, RemoveRemains S 00558ec0
        var run = Make();
        var b = run.Place("bakeryNow", new MapPos(12, 12));
        Assert.Equal(b.Entrance, VillageSystem.EntrancePosition(b));
        Assert.Same(b.Definition, VillageSystem.OwnSiteType(b));
        Assert.False(run.Village.HasPresentSoldier(b));
        Assert.True(run.World.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        run.World.TakeEvents();
        var remains = Assert.Single(run.Village.AllRemains);
        run.Village.RemoveRemains(remains);
        Assert.Empty(run.Village.AllRemains);
        Assert.Contains(run.World.TakeEvents(), e => e is EntityRemoved r && r.Kind == EntityKind.Remains && r.Id == remains.Id);
    }

    sealed class RuinSink : Core.Game.Rendering.Buildings.IBuildingSink
    {
        public List<Core.Game.Rendering.Buildings.RemainsSpawn> Ruins { get; } = new();
        public List<string> Calls { get; } = new();
        public bool Add(Core.Game.Rendering.Buildings.BuildingSpawn spawn) => true;

        public bool AddRemains(Core.Game.Rendering.Buildings.RemainsSpawn spawn)
        {
            Ruins.Add(spawn);
            return true;
        }

        public bool Update(long id, Core.Game.Rendering.Buildings.BuildingState state) => true;

        public bool Remove(long id, Core.Game.Rendering.Buildings.BuildingExit exit)
        {
            Calls.Add($"remove {id} {exit}");
            return true;
        }

        public bool Door(long id) => true;
        public bool Work(long id, float duration, float offset = 0, float speed = 1) => true;
    }

    [Fact]
    public void DestroyingRefundsTheFirstFrameGoodAndTheCostHalvedSpillsUntilAFullStackAndLeavesRemainsFor50Ticks()
    {
        var run = Make();
        var b = run.Place("bakeryNow", new MapPos(12, 12));
        var flagCell = HexGrid.Step(b.Cell, 1);
        b.OutputStock.AddEntry(run.Good("bread"), 3);
        b.OutputStock.AddEntry(run.Good("good_builder"), 1);   // a settler good is no plain ware: not spilled
        b.InputStock.AddEntry(run.Good("corn"), 2);
        run.World.TakeEvents();
        Assert.True(run.World.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        var events = run.World.TakeEvents();
        // refund: plank trunc(2 · 1 + 0.5) = 2 → (2 + 1) / 2 = 1; stoneScots 3 → 2; then bread 3, corn 2; passes in signed id
        // order, one package per good per pass, on the entrance flag (the transport's PutPackageOnFlag)
        var packages = events.OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package).Select(e => e.Type!.Key).ToArray();
        var order = new[] { "plank", "stoneScots", "corn", "bread" }.OrderBy(k => run.Good(k), GoodOrder.Instance).ToArray();
        Assert.Equal(order.Concat(order.Where(k => k is "stoneScots" or "corn" or "bread")).Concat(new[] { "bread" }), packages);
        Assert.Null(run.Village.ById(b.Id));
        var removed = Assert.Single(events.OfType<BuildingRemoved>());
        Assert.True(removed.LeavesRemains);
        var remains = Assert.Single(run.Village.AllRemains);
        Assert.Equal((b.Cell, 50), (remains.Cell, remains.BurnTicks));
        // "remains added" carries what the ruin is drawn by (AddRuin S 006a19b0): the dead building's type and its tribe
        var added = Assert.Single(events.OfType<RemainsAdded>());
        Assert.Equal((remains.Id, EntityKind.Remains, "bakeryNow", b.Cell), (added.Id, added.Kind, added.BuildingType?.Key, added.Cell));
        Assert.Same(b.Tribe, added.Tribe);
        Assert.NotNull(added.Tribe);
        Assert.True(run.World.System<MapSystem>().HasBits(b.Cell, GridBits.Blocked));
        // the entrance flag holds the packages, so it stays
        Assert.NotNull(run.World.System<StreetNetSystem>().FindFlagAt(0, flagCell));
        run.Tick(49);
        Assert.Single(run.Village.AllRemains);
        run.Tick();
        Assert.Empty(run.Village.AllRemains);
        Assert.False(run.World.System<MapSystem>().HasBits(b.Cell, GridBits.Blocked));

        // the spill stops at the first good whose stacks are full: six stacks of one package each take plank, stoneScots and
        // four of the ten breads, then the next bread finds the flag full and the rest is lost
        var run2 = Make(flagPackageLimit: 1);
        var b2 = run2.Place("bakeryNow", new MapPos(12, 12));
        b2.OutputStock.AddEntry(run2.Good("bread"), 10);
        run2.World.TakeEvents();
        run2.Village.DestroyBuilding(b2);
        Assert.Equal(6, run2.NewPackages().Length);

        // a type without frame cost refunds nothing, not even its cost list; its empty, unlinked flag goes with it
        var run3 = Make();
        var b3 = run3.Place("noFrameNow", new MapPos(12, 12));
        run3.World.TakeEvents();
        run3.Village.DestroyBuilding(b3);
        Assert.Empty(run3.NewPackages());
        Assert.Null(run3.World.System<StreetNetSystem>().FindFlagAt(0, HexGrid.Step(b3.Cell, 1)));
    }

    [Fact]
    public void ABakeryConsumesItsRecipeAndRequestsItAgainAtOnceAndDeliversBread()
    {
        var run = Make();
        var b = run.Place("bakeryNow", new MapPos(12, 12));
        var settlers = run.World.System<SettlerSystem>();
        var baker = settlers.CreateSettler(0, b.Entrance, run.Good("good_baker"), false)!;
        run.Village.LinkWorker(b, baker.Id);
        Assert.Equal(b.Id, ((Worker)baker).WorkplaceBuilding);
        Assert.False(run.Village.IsOccupied(b));                 // state 1: not arrived
        baker.State = 0x23;
        Assert.True(run.Village.IsOccupied(b));
        // the first-occupancy latch requests every recipe entry up to the stock limit, in recipe order
        run.Tick();
        Assert.True(b.Production.InitialInputsRequested);
        Assert.Equal(Enumerable.Repeat("flour", 6).Concat(Enumerable.Repeat("corn", 6)), Keys(b.NeedGoods));
        Assert.False(run.Village.CanStartProduction(b));
        run.Village.CollectGoods(b, run.Good("flour"));
        run.Village.CollectGoods(b, run.Good("corn"));
        Assert.Equal(10, b.Requests.Count);
        Assert.True(run.Village.CanStartProduction(b));
        run.Village.StartProductionCycle(b);
        Assert.True(b.Production.CycleRunning);
        Assert.Equal(0, b.InputStock.TotalUnits);
        Assert.Equal(12, b.Requests.Count);                     // re-requested at once
        Assert.Equal(333f, run.Village.ProductionDuration(b));
        var delivered = run.Village.OnProductionFinished(b);
        Assert.Equal(new[] { ("bread", 1) }, delivered.Select(d => (d.Good.Key, d.Amount)));
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("bread")));
        Assert.False(b.Production.CycleRunning);
        // 0.5 at the placement, the decay of tick 0 (tick mod 600 == 0, the double 0.05), then +0.25
        Assert.True(run.World.System<StatisticsSystem>().Productivity.TryGet((ulong)b.Id.Value, out float p));
        Assert.Equal(X87Single.SubtractDouble(0.5f, 0.05) + 0.25f, p);
        // switching off (0x2000a) clears the requests and moves the input stock out
        run.Village.CollectGoods(b, run.Good("corn"));
        Assert.True(run.World.Execute(new ToggleProduction(b.Id.Value), 0).Accepted);
        Assert.False(b.Production.Enabled);
        Assert.Empty(b.NeedGoods);
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("corn")));
        // the worker's end unlinks it
        settlers.RemoveSettler(baker);
        Assert.Equal(0, b.WorkerCount);
    }

    [Fact]
    public void AMineEatsTheFirstFoodAlternativeInTheTribesOrderAndACellOfThreeYieldsTwo()
    {
        var run = Make(startResources: 1);
        var mine = run.Place("coalMineNow", new MapPos(12, 12));
        var settlers = run.World.System<SettlerSystem>();
        var miner = settlers.CreateSettler(0, mine.Entrance, run.Good("good_miner"), false)!;
        run.Village.LinkWorker(mine, miner.Id);
        miner.State = 0x23;
        // a human at start resources "medium": the mine must eat; the alternatives of foodScots in the tribe's goods order
        Assert.True(run.Village.MineOwnerOf(mine).MustEat);
        run.Tick();
        Assert.Equal(new[] { "sheepHam", "sheepHam", "bread", "bread", "fishScots", "fishScots" }, Keys(mine.NeedGoods));
        // the coal cell at distance 2, found by the resource search on the 101st update
        var map = run.World.System<MapSystem>();
        var cell = HexGrid.Step(mine.Cell, 0, 2);
        map.SetResource(cell, new CellResource(3, run.Good("coal").OriginalId!.Value));
        run.Tick(99);
        Assert.True(mine.FieldConnection.IsNone);
        run.Tick();
        Assert.Equal(cell, mine.FieldConnection);
        // no food: no cycle; bread and fish delivered: the cycle eats bread (before fish in the tribe's list) and asks again
        Assert.False(run.Village.CanStartProduction(mine));
        run.Village.CollectGoods(mine, run.Good("fishScots"));
        run.Village.CollectGoods(mine, run.Good("bread"));
        int delivered = 0, cycles = 0;
        while (run.Village.CanStartProduction(mine) && cycles < 10)
        {
            run.Village.StartProductionCycle(mine);
            delivered += run.Village.OnProductionFinished(mine).Sum(d => d.Amount);
            cycles++;
            run.Village.CollectGoods(mine, run.Good("sheepHam"));
        }
        // amount 3: 2 products, the third cycle empties the cell and delivers nothing; the link is dropped
        Assert.Equal((3, 2), (cycles, delivered));
        Assert.True(mine.FieldConnection.IsNone);
        Assert.Equal(-1, map.ResourceAt(cell).Type);
        Assert.Equal(1, mine.InputStock.GetCount(run.Good("fishScots")));
    }

    [Fact]
    public void AtStartResourcesHighAHumansMineNeitherRequestsNorEatsFood()
    {
        var run = Make(startResources: 0);
        var mine = run.Place("coalMineNow", new MapPos(12, 12));
        var miner = run.World.System<SettlerSystem>().CreateSettler(0, mine.Entrance, run.Good("good_miner"), false)!;
        run.Village.LinkWorker(mine, miner.Id);
        miner.State = 0x23;
        run.Tick();
        Assert.False(run.Village.MineOwnerOf(mine).MustEat);
        Assert.Empty(mine.NeedGoods);
    }

    [Fact]
    public void AMustEatLayerLetsAMineWorkWithoutEatingTheFoodItStillAsksFor()
    {
        // production.mustEat asked only while layered and only for a mine: CanStartProduction S 00565bd0 and
        // Production::Start S 005657c0 take its answer, the requests (S 00565a70) the owner's MinesNeedFood
        var plain = Make(startResources: 1);
        Assert.Null(plain.Village.MustEatRule);
        var run = Make(1, 8, SimulationSource.Of("test", typeof(SimTestTypes.MinersFast)));
        Assert.IsType<SimTestTypes.MinersFast>(run.Village.MustEatRule);
        var mine = run.Place("coalMineNow", new MapPos(12, 12));
        var miner = run.World.System<SettlerSystem>().CreateSettler(0, mine.Entrance, run.Good("good_miner"), false)!;
        run.Village.LinkWorker(mine, miner.Id);
        miner.State = 0x23;
        Assert.Equal(new MineOwner(MinesNeedFood: true, MustEat: false), run.Village.MineOwnerOf(mine));
        run.Tick();
        Assert.NotEmpty(mine.NeedGoods);
        var map = run.World.System<MapSystem>();
        map.SetResource(HexGrid.Step(mine.Cell, 0, 2), new CellResource(3, run.Good("coal").OriginalId!.Value));
        run.Tick(100);
        Assert.False(mine.FieldConnection.IsNone);
        // no food in stock: the mine starts and takes none
        run.Village.CollectGoods(mine, run.Good("bread"));
        Assert.True(run.Village.CanStartProduction(mine));
        run.Village.StartProductionCycle(mine);
        Assert.Equal(1, mine.InputStock.GetCount(run.Good("bread")));
        // a non-mine is not asked: the bakery's owner answers the original's
        var bakery = run.Place("bakeryNow", new MapPos(20, 20));
        Assert.True(run.Village.MineOwnerOf(bakery).MustEat);
    }

    [Fact]
    public void AStartLevelLayerThatFreesASlotsMinesFromFoodIsObeyedByTheMines()
    {
        // players.startLevel's MinesNeedFood (Player::IsStateNotDefault S 005be330) is what the mines read: slot 0's mines
        // under Handicaps neither request nor eat food
        var run = Make(1, 8, SimulationSource.Of("test", typeof(SimTestTypes.Handicaps)));
        var mine = run.Place("coalMineNow", new MapPos(12, 12));
        var miner = run.World.System<SettlerSystem>().CreateSettler(0, mine.Entrance, run.Good("good_miner"), false)!;
        run.Village.LinkWorker(mine, miner.Id);
        miner.State = 0x23;
        run.Tick();
        Assert.Equal(new MineOwner(MinesNeedFood: false, MustEat: false), run.Village.MineOwnerOf(mine));
        Assert.Empty(mine.NeedGoods);
    }

    [Fact]
    public void StocksRunInSignedIdOrderAndTheRatesOfTheFinishedBranchAreTheOriginals()
    {
        var run = Make();
        var store = run.Place("storeNow", new MapPos(12, 12));
        var plank = run.Good("plank");
        var stone = run.Good("stoneScots");
        run.Village.CollectGoods(store, stone);
        run.Village.CollectGoods(store, plank);
        // a depot collects into its output stock; plank (0xc5c945a3, negative) before stoneScots (0x409ed753)
        Assert.Equal(new[] { "plank", "stoneScots" }, store.OutputStock.Entries.Select(e => e.Key.Key));
        Assert.True(unchecked((int)PlankId) < unchecked((int)StoneId));

        // the worker request: the ticker fires on the 101st update of the finished branch
        var hut = run.Place("woodcutterNow", new MapPos(14, 10));
        run.Tick(100);
        Assert.Empty(hut.Orders);
        run.Tick();
        var order = Assert.Single(hut.Orders);
        Assert.Equal("good_baker", order.Good.Key);
        Assert.Equal(0, order.Category);

        // the deposit and hunt searches: the counter runs 0, 2, ..., 100, and the 51st update searches and wraps
        var hut2 = run.Place("woodcutterNow", new MapPos(11, 6));
        run.Tick(50);
        Assert.Equal(100, hut2.TickCounter);
        run.Tick();
        Assert.Equal(0, hut2.TickCounter);
        run.Tick();
        Assert.Equal(2, hut2.TickCounter);

        // the stock keeping of a store: a switched-on ware gets its one unassigned request at the tick (tick + id) mod 30 == 0
        Assert.True(run.World.Execute(new ToggleGoodFlag(store.Id.Value, unchecked((int)PlankId)), 0).Accepted);
        Assert.True(store.GoodFlags[plank]);
        Assert.Empty(store.NeedGoods);
        while (!BuildingTimings.IsStockKeepingTick(run.World.Tick + 1, (ulong)store.Id.Value, 30))
        {
            run.Tick();
            Assert.Empty(store.NeedGoods);
        }
        run.Tick();
        Assert.Equal(new[] { "plank" }, Keys(store.NeedGoods));
        run.Tick(30);
        Assert.Single(store.NeedGoods);
        // switched off: the unassigned request is cancelled at once
        run.World.Execute(new ToggleGoodFlag(store.Id.Value, unchecked((int)PlankId)), 0);
        Assert.Empty(store.NeedGoods);
    }

    /// <summary>
    /// The order categories are a kind (<see cref="OrderCategory"/>): the base game's seven are the original's buckets under its
    /// numbers 0..6, each bucket at its number's place, and each flag says what the literal compares of the original's code said
    /// of that number (S 00568620, S 005626c0, S 00562280, S 00562440, S 005619d0, S 00569290, S 00569430, S 00561e20).
    /// </summary>
    [Fact]
    public void TheBaseOrderCategoriesAreTheOriginalsBucketsAndTheirFlagsItsLiterals()
    {
        var categories = Make().Village.Categories;
        Assert.Equal(new[] { OrderCategoryNames.Common, OrderCategoryNames.PromotionNear, OrderCategoryNames.PromotionFar,
            OrderCategoryNames.Restock, OrderCategoryNames.KindExchange, OrderCategoryNames.Replacement, OrderCategoryNames.Expedition },
            categories.Select(c => c.Name));
        for (int c = 0; c < categories.Count; c++)
        {
            var k = categories[c];
            Assert.Equal(c, k.Id);
            Assert.Equal(c, k.Index);
            Assert.Equal(c == 1 ? 2 : null, k.AlsoIndexedUnder?.Id);               // IndexOrder: category 1 also under 2
            Assert.Equal(c == 3, k.Restock);                                        // category == 3
            Assert.Equal(c == 1 ? 2 : c == 2 ? 1 : 0, k.PromotionZone);             // case 1 or 2; zone = category == 1 ? 2 : 1
            Assert.Equal(c == 4, k.ReleasesUnsupplied);                             // category == 4
            Assert.Equal(c == 5, k.Replacement);                                    // category == 5
            Assert.Equal(c == 6, k.EverySoldierKind);                               // case 6
        }
    }

    /// <summary>
    /// A mod's order category (<see cref="SimTestTypes.UrgentOrders"/>, id 7): resolved after the base game's seven, an order
    /// placed under it is indexed and announced under it, kept by a save and load (the order index's second tail) with equal
    /// state hashes in the live and the loaded world as both run on, and removed; a mod's category under a base game's number
    /// is refused. <see cref="OrderCategoryMatchTests"/> serves such an order in a match.
    /// </summary>
    [Fact]
    public void AModsOrderCategoryIsServedAfterTheBaseGamesAndKeptByASave()
    {
        var run = Make(mods: SimulationSource.Of("test", typeof(SimTestTypes.UrgentOrders)));
        var urgent = Assert.IsType<OrderCategory>(run.Village.CategoryNamed(SimTestTypes.UrgentOrders.Name));
        Assert.Equal((7, 7), (urgent.Id, urgent.Index));
        Assert.Same(urgent, run.Village.Categories[^1]);

        var hut = run.Place("woodcutterNow", new MapPos(14, 10));
        var order = run.Village.CreateBuildingOrder(hut, run.Good("good_baker"), urgent);
        Assert.Same(urgent, order.OwnCategory);
        Assert.Equal(7, order.Category);
        Assert.Same(urgent, run.Village.CategoryOf(order));
        Assert.Equal(7, Assert.Single(run.World.TakeEvents().OfType<SettlerOrderCreated>()).Category);

        var bytes = run.World.Save(run.World.CurrentClock);
        var loaded = new Run(World.Load(run.World.Catalog, run.World.Registry!, SaveGame.Parse(bytes, run.World.Registry!)));
        var again = Assert.Single(loaded.Village.Orders, o => o.Id == order.Id);
        Assert.Equal(SimTestTypes.UrgentOrders.Name, again.OwnCategory?.Name);
        Assert.Equal(run.World.ComputeStateHash(), loaded.World.ComputeStateHash());

        for (int t = 0; t < 200; t++)
        {
            run.Tick();
            loaded.Tick();
            Assert.Equal(run.World.ComputeStateHash(), loaded.World.ComputeStateHash());
        }
        run.Village.RemoveOrder(order);
        Assert.DoesNotContain(run.Village.Orders, o => o.Id == order.Id);

        var clash = Make(mods: SimulationSource.Of("test", typeof(SimTestTypes.ClashingOrders)));
        Assert.Contains("share the id 3", Assert.Throws<InvalidOperationException>(() => clash.Village.Categories).Message);
    }

    /// <summary>
    /// The neutral sacrifice modifiers of an index that is no slot are the world's own and read-only, every modifier
    /// neutral; a player's own table is writable.
    /// </summary>
    [Fact]
    public void TheNeutralSacrificeModifiersAreReadOnly()
    {
        var sacrifices = Make().World.System<Core.Game.Sacrifices.SacrificeSystem>();
        var neutral = sacrifices.Modifiers(-1);
        Assert.True(neutral.ReadOnly);
        Assert.Same(sacrifices.ModifierKinds, neutral.Kinds);
        foreach (var m in sacrifices.ModifierKinds.All) Assert.Equal((1f, 0), (neutral.Effective(m), neutral.Flag(m)));
        Assert.False(sacrifices.Modifiers(0).ReadOnly);

        // the rules' readers, asked per settler step and production cycle, allocate nothing (a field and an array read)
        float sum = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++)
        {
            int p = i & 7;
            sum += sacrifices.SettlerSpeedFactor(p, SettlerType.Carrier) + sacrifices.ProductionSpeedFactor(p) + sacrifices.SoldierDamageFactor(p)
                + sacrifices.TerritoryBonus(p) + (sacrifices.IsPeaceTime(p) ? 1 : 0) + sacrifices.Modifiers(-1).Effective(sacrifices.ModifierKinds.ShipSpeed);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(100_000 * 4f, sum);
    }

    /// <summary>
    /// The worker slots stay compact (<c>Building.RemoveWorker</c>, the fix of the hole S 0055b470 leaves): random links and
    /// unlinks on a bakery against a reference list that closes each hole, a save and load in the middle, and from there the
    /// live and the loaded world take the same steps: equal slots, equal answers of the slot readers (<c>IsOccupied</c>, which
    /// scans the first <c>WorkerCount</c> slots, and slot 0) and an equal checksum after every step and every later tick.
    /// </summary>
    [Fact]
    public void TheWorkerSlotsStayCompactAndALoadedWorldAnswersAsTheLiveOne()
    {
        var run = Make();
        var b = run.Place("bakeryNow", new MapPos(12, 12));
        var settlers = run.World.System<SettlerSystem>();
        var pool = new List<EntityId>();
        for (int i = 0; i < 14; i++)
        {
            var s = settlers.CreateSettler(0, b.Entrance, run.Good("good_baker"), false)!;
            if (i % 3 == 0) s.State = 0x23;                    // arrived: IsOccupied's answer depends on where it sits
            pool.Add(s.Id);
        }
        var rng = new Random(1234);
        var reference = new List<EntityId>();
        Run? loaded = null;
        Building? lb = null;

        void Compare()
        {
            var expected = reference.Concat(Enumerable.Repeat(EntityId.None, b.WorkerSlots.Count - reference.Count)).ToArray();
            Assert.Equal(expected, b.WorkerSlots.ToArray());
            Assert.Equal(reference.Count, b.WorkerCount);
            if (loaded is null) return;
            Assert.Equal(b.WorkerSlots.ToArray(), lb!.WorkerSlots.ToArray());
            Assert.Equal(b.WorkerCount, lb.WorkerCount);
            Assert.Equal(run.Village.IsOccupied(b), loaded.Village.IsOccupied(lb));
            Assert.Equal(settlers.ById(b.WorkerSlots[0])?.State, loaded.World.System<SettlerSystem>().ById(lb.WorkerSlots[0])?.State);
            Assert.Equal(run.World.ComputeStateHash(), loaded.World.ComputeStateHash());
        }

        for (int step = 0; step < 400; step++)
        {
            if (step == 200)
            {
                var bytes = run.World.Save(run.World.CurrentClock);
                loaded = new Run(World.Load(run.World.Catalog, run.World.Registry!, SaveGame.Parse(bytes, run.World.Registry!)));
                lb = loaded.Village.ById(b.Id)!;
                Compare();
            }
            bool add = reference.Count < b.WorkerSlots.Count && (reference.Count == 0 || rng.Next(100) < 55);
            var free = pool.Where(id => !reference.Contains(id)).ToList();
            var id = add ? free[rng.Next(free.Count)] : rng.Next(10) == 0 ? free[rng.Next(free.Count)] : reference[rng.Next(reference.Count)];
            foreach (var (village, building) in loaded is null ? new[] { (run.Village, b) } : new[] { (run.Village, b), (loaded.Village, lb!) })
                if (add) village.LinkWorker(building, id);
                else village.UnlinkWorker(building, id);
            if (add) reference.Add(id);
            else reference.Remove(id);
            Compare();
        }
        for (int tick = 0; tick < 50; tick++)
        {
            run.Tick();
            loaded!.Tick();
            Assert.Equal(run.World.ComputeStateHash(), loaded.World.ComputeStateHash());
            Assert.Equal(b.WorkerSlots.ToArray(), lb!.WorkerSlots.ToArray());
        }
    }
}
