using Core.Game;
using Core.Game.Logic;
using Core.Game.Map;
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
/// Building upgrades (village-buildings.md §3.13, §3.19; commands 0x2000F and 0x20010) on a flat fixture map owned by a start
/// castle, with a Bavarian guard house and tower as the shipped <c>buildings.lua</c> defines them (sizes 0x47 and 0x46, frame
/// plank 1 / 3, cost plank 2 / stoneBav 5, health 60 / 80, stock limit 2 / 4, territory range 9 / 10), and on request a fortress
/// of the fixture's own (size 0x44, the tower's upgrade) and a plain building without an upgrade (a lookout, size 0x47). The
/// builder's and the transport's parts are driven directly, as in <see cref="VillageTests"/>.
/// </summary>
public sealed class UpgradeTests
{
    const int W = 24, H = 24;
    static readonly MapPos Start = new(8, 10), Guard = new(11, 12);
    static int FlagPackageLimit = 8;

    static PropertiesHarness Types(bool fortress, bool lookout = false)
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "c5c945a3");
        h.Create("stoneBav", "gp_create", "733f1e03");
        h.Create("good_builder", "gp_create", "00000401");
        h.Call("gp_setType", G("good_builder"), 1);
        h.Call("gp_setSettlerType", G("good_builder"), 1);
        h.Create("remainsSmall", "rm_create", "00000501");
        h.Call("rm_setBurningTime", G("remainsSmall"), 50);
        h.Call("cfg_setConstructTime", 30.0);
        h.Call("cfg_setFlagPackageLimit", FlagPackageLimit);
        h.Call("mi_setRegenerationRate", 100);
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Call("tp_setConstructor", G("bavarians"), G("good_builder"));
        foreach (var g in new[] { "plank", "stoneBav" }) h.Call("tp_addGood", G("bavarians"), G(g));
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        h.Create("guardHouseBav", "bp_create", "56cb3a61");
        h.Create("towerBav", "bp_create", "3722ff43");
        Military(h, "guardHouseBav", 0x47, ("plank", 1), ("plank", 2), 9, 60, 2);
        Military(h, "towerBav", 0x46, ("plank", 3), ("stoneBav", 5), 10, 80, 4);
        h.Call("bp_setName", G("guardHouseBav"), "GuardHouse");
        h.Call("bp_setName", G("towerBav"), "Tower");
        h.Call("bp_setUpgrade", G("guardHouseBav"), G("towerBav"));
        if (fortress)
        {
            // the fixture's own values: only the size 0x44 matters, whose footprint adds three cells to the tower's
            h.Create("fortressTest", "bp_create", "00000601");
            Military(h, "fortressTest", 0x44, ("plank", 1), ("stoneBav", 1), 11, 100, 2);
            h.Call("bp_setName", G("fortressTest"), "Fortress");
            h.Call("bp_setUpgrade", G("towerBav"), G("fortressTest"));
        }
        if (lookout)
        {
            // the fixture's own: no territory building, no upgrade of its type
            h.Create("lookoutTest", "bp_create", "00000701");
            h.Call("bp_setSize", G("lookoutTest"), 0x47);
            h.Call("bp_addFrameCost", G("lookoutTest"), G("plank"), 1);
            h.Call("bp_addCost", G("lookoutTest"), G("plank"), 2);
            h.Call("bp_setWorkerLimit", G("lookoutTest"), 0);
            h.Call("bp_setRemains", G("lookoutTest"), G("remainsSmall"));
            h.Call("bp_setHealth", G("lookoutTest"), 60);
            h.Call("bp_setName", G("lookoutTest"), "Lookout");
            h.Call("tp_addBuilding", G("bavarians"), G("lookoutTest"));
        }
        h.Registry.Freeze();
        return h;
    }

    // the soldier limit stays 0: soldiers are not built, so the territory activates at placement (IsOccupied S 0055c400)
    static void Military(PropertiesHarness h, string key, int size, (string, int) frame, (string, int) cost, int range, int health, int stockLimit)
    {
        h.Call("bp_setSize", G(key), size);
        h.Call("bp_addFrameCost", G(key), G(frame.Item1), frame.Item2);
        h.Call("bp_addCost", G(key), G(cost.Item1), cost.Item2);
        h.Call("bp_setTerritoryRange", G(key), range);
        h.Call("bp_setTerritoryBuilding", G(key), true);
        h.Call("bp_setWorkerLimit", G(key), 0);
        h.Call("bp_setRemains", G(key), G("remainsSmall"));
        h.Call("bp_setStockLimit", G(key), stockLimit);
        h.Call("bp_setHealth", G(key), health);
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
        public RegistryEntry Type(string key) => World.Registry!.Get(BaseKinds.Building, key);

        public Building Place(string type, MapPos cell) => Village.PlaceBuilding(World.System<PlayerTable>()[0], Type(type), cell);

        public void Tick(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
            }
        }

        public string[] NewPackages() => World.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package).Select(e => e.Type!.Key).ToArray();

        // a finished guard house: placed, its three planks delivered and built in by the fake builder
        public Building FinishedGuardHouse() => Finished("guardHouseBav");

        // a finished building of a type whose frame and cost are three planks
        public Building Finished(string type)
        {
            var b = Place(type, Guard);
            for (int i = 0; i < 3; i++) Village.CollectGoods(b, Good("plank"));
            while (b.UnderConstruction) BuildOneUnit(this, b);
            Assert.True(Village.FinishConstructAction(b));
            return b;
        }

        // the eight units of the tower, delivered as transport delivers them
        public void DeliverTowerCost(Building b)
        {
            for (int i = 0; i < 3; i++) Village.CollectGoods(b, Good("plank"));
            for (int i = 0; i < 5; i++) Village.CollectGoods(b, Good("stoneBav"));
        }
    }

    static Run Make(int flagPackageLimit = 8, bool fortress = false, SimulationCatalog? catalog = null, bool lookout = false)
    {
        FlagPackageLimit = flagPackageLimit;
        var world = new World(catalog ?? MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""),
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(Types(fortress, lookout).Registry, Fixture()));
        world.TakeEvents();
        return new Run(world);
    }

    static string[] Keys(IEnumerable<RegistryEntry> goods) => goods.Select(g => g.Key).ToArray();

    // a simulation property whose setter is internal to core.game (a state the fixture cannot reach by play)
    static void Set(object o, string property, object value) => o.GetType().GetProperty(property)!.SetValue(o, value);

    static (string, int)[] Entries(Stock s) => s.Entries.Select(e => (e.Key.Key, e.Value)).ToArray();

    // the builder's fake: the decision, then Construct from start to end on the effective construction
    static ConstructStep BuildOneUnit(Run run, Building site)
    {
        Assert.True(run.Village.BuilderCanWork(site));
        var work = run.Village.StartConstructWork(site);
        ConstructStep last;
        do last = run.Village.UpdateConstructWork(site, work, true);
        while (last.Kind != ConstructStepKind.Finished);
        return last;
    }

    [Fact]
    public void TheBlockReasonsComeInTheOriginalsOrderAndAStartRequestsTheTargetsFullCost()
    {
        var run = Make();
        var site = run.Place("guardHouseBav", Guard);
        Assert.Equal(3, run.Village.UpgradeBlockReason(site));                       // still under construction
        Assert.False(run.World.Execute(new StartUpgrade(site.Id.Value), 0).Accepted);
        run.Village.RemoveBuilding(site, false);
        var b = run.FinishedGuardHouse();
        Assert.Equal(0, run.Village.UpgradeBlockReason(b));
        Set(b, nameof(Building.VariantKey), 0x102);
        Assert.Equal(4, run.Village.UpgradeBlockReason(b));                          // another tribe's building
        Set(b, nameof(Building.VariantKey), 0x101);
        run.World.TakeEvents();

        // [original-bug] S 00781540 and S 00781150 check no owner; the remake refuses another player's building
        Assert.Equal("not-your-building", run.World.Execute(new StartUpgrade(b.Id.Value), 1).Reason);
        Assert.Equal("not-your-building", run.World.Execute(new DestroyBuilding(b.Id.Value), 1).Reason);
        Assert.Equal("not-your-building", run.World.Execute(new ToggleProduction(b.Id.Value), -1).Reason);
        var result = run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        Assert.True(result.Accepted);
        var started = Assert.Single(run.World.TakeEvents().OfType<UpgradeStarted>());
        Assert.Equal((b.Id, "towerBav"), (started.Id, started.Target!.Key));
        // Bulldozing::Begin(target) → StartWithType on the upgrade's construction: every unit of the tower, frame first
        Assert.Equal(new[] { "plank", "plank", "plank", "stoneBav", "stoneBav", "stoneBav", "stoneBav", "stoneBav" }, Keys(b.NeedGoods));
        Assert.True(b.Upgrade.Active);
        Assert.Same(b.Upgrade.Site, b.EffectiveConstruction);
        Assert.Equal((1f, 1f), (b.Upgrade.Site.RemainingA, b.Upgrade.Site.RemainingB));
        Assert.Equal("towerBav", b.Upgrade.SiteTypeEntry!.Key);
        Assert.False(b.UnderConstruction);                                            // the building itself stays finished
        Assert.Equal(0x46, b.BlockingSize);
        IBuildingView view = b;
        Assert.True(view.Upgrading);
        Assert.Equal("towerBav", view.UpgradeTarget!.Key);
        Assert.Equal(3, run.Village.UpgradeBlockReason(b));
        Assert.Equal("blocked-3", run.World.Execute(new StartUpgrade(b.Id.Value), 0).Reason);
    }

    [Fact]
    public void EveryDeliveryIsCreditedTwiceAndTheClampCutsStoneBav5To4AndTheTotalTo7()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        Assert.True(run.World.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        run.DeliverTowerCost(b);
        // Depot::CollectGoods S 0055aca0: the upgrade's site stock and the finished guard house's input stock both get each unit
        Assert.Equal(new[] { ("plank", 3), ("stoneBav", 5) }, Entries(b.Upgrade.Site.Stock));
        Assert.Equal(new[] { ("plank", 3), ("stoneBav", 5) }, Entries(b.InputStock));
        Assert.Equal(8, b.InputStock.TotalUnits);
        Assert.Empty(b.NeedGoods);

        // the builder works the eight units on the upgrade's construction; the message names the tower
        for (int unit = 0; unit < 8; unit++) BuildOneUnit(run, b);
        Assert.False(b.Upgrade.Site.IsUnderConstruction);
        run.World.TakeEvents();
        Assert.True(run.Village.FinishConstructAction(b));
        var message = Assert.Single(run.World.TakeEvents().OfType<MessagePosted>());
        Assert.Equal(("!Building constructed", "Tower"), (message.MessageKey, message.Args![0]));
        Assert.Equal("guardHouseBav", b.Type!.Key);                                 // the type changes in the next village step

        run.Tick();
        var events = run.World.TakeEvents();
        Assert.False(b.Upgrade.Active);
        Assert.Equal(("towerBav", unchecked((int)0x3722ff43)), (b.Type!.Key, b.TypeId));
        // SetType S 0055c110: "removed" with destroyed set, then "added", then the rescale's hit points (60/60 → 80)
        int removed = Array.FindIndex(events, e => e is BuildingRemoved r && r.Id == b.Id);
        int added = Array.FindIndex(events, e => e is BuildingAdded a && a.Id == b.Id);
        int hitpoints = Array.FindIndex(events, e => e is HitpointsChanged h && h.Id == b.Id);
        Assert.True(removed >= 0 && removed < added && added < hitpoints);
        var r = (BuildingRemoved)events[removed];
        Assert.Equal((RemoveReason.TypeChanged, true, false, "towerBav"), (r.Reason, r.Destroyed, r.LeavesRemains, r.Type!.Key));
        Assert.Equal(AddReason.TypeChanged, ((BuildingAdded)events[added]).Reason);
        Assert.Equal((80, 80), (b.Hitpoints, b.MaxHitpoints));
        // ClampStockToLimit S 0055b090: max(1, trunc(80 / 80 × 4)) = 4 written into the entries; the total goes to 7 with them (the
        // original keeps 8 until a load, Stock.cs), and a load rebuilds the same 7 (Stock::Load S 00539fa0)
        Assert.Equal(new[] { ("plank", 3), ("stoneBav", 4) }, Entries(b.InputStock));
        Assert.Equal(7, b.InputStock.TotalUnits);
        var loaded = new Stock();
        loaded.Load(false, b.InputStock.Entries);
        Assert.Equal(7, loaded.TotalUnits);
        // the own construction keeps the guard house's type: a later removal refunds the guard house's cost
        Assert.Equal("guardHouseBav", b.ConstructionType!.Key);
        Assert.Equal(1, run.Village.UpgradeBlockReason(b));                          // the tower has no upgrade
    }

    [Fact]
    public void ADamagedGuardHouseKeepsItsShareOfHitPointsAndItsStockIsClampedToTheScaledLimit()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        Set(b, nameof(Building.Hitpoints), 45);
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 8; unit++) BuildOneUnit(run, b);
        run.Tick();                                                                  // tick 1: no regeneration step yet
        // trunc(float(45 / 60) × 80) = 60; the stock limit max(1, trunc(60 / 80 × 4)) = 3
        Assert.Equal((60, 80), (b.Hitpoints, b.MaxHitpoints));
        Assert.Equal(new[] { ("plank", 3), ("stoneBav", 3) }, Entries(b.InputStock));
        Assert.Equal(6, b.InputStock.TotalUnits);
    }

    [Fact]
    public void TheUpgradeOrdersABuilderAndCompletesOnlyOnceTheBuilderHasLeft()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        // Upgrade::Update → Construction::Update S 0055ea90: one order for the tribe's constructor good
        run.Tick();
        var order = Assert.Single(b.Orders);
        Assert.Equal("good_builder", order.Good.Key);
        run.Tick();
        Assert.Single(b.Orders);
        // a builder bound to the upgrade's construction (VillageLink_LinkBuilder: the effective construction)
        var builder = new EntityId(424242);
        run.Village.LinkBuilder(b, builder);
        Assert.Equal((builder, EntityId.None), (b.Upgrade.Builder, b.OwnBuilder));
        // the view's builder is the effective construction's (the overlay's "no worker" test, S 006403c0)
        Assert.Equal(builder, ((IBuildingView)b).Builder);
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 8; unit++) BuildOneUnit(run, b);
        run.Tick(3);
        Assert.True(b.Upgrade.Active);                                                // no work left, but the builder is bound
        Assert.Equal("guardHouseBav", b.Type!.Key);
        run.Village.UnlinkBuilder(b, builder);
        run.Tick();
        Assert.False(b.Upgrade.Active);
        Assert.Equal("towerBav", b.Type!.Key);
        Assert.Empty(b.Orders);                                                       // the open order went with the construction
        // the territory updater was active: its source again with the tower's range
        Assert.True(b.TerritoryActive);
        Assert.Equal(10, b.TerritoryRange);
    }

    [Fact]
    public void CancelReturnsTheSiteStockAndTheUnhalvedRefundAndDeletesWhatDoesNotFitOnTheFlag()
    {
        var run = Make(flagPackageLimit: 1);
        var b = run.FinishedGuardHouse();
        run.NewPackages();
        Assert.True(run.World.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        run.DeliverTowerCost(b);
        BuildOneUnit(run, b);                                                        // one frame plank built in
        Assert.Equal(new[] { ("plank", 2), ("stoneBav", 5) }, Entries(b.Upgrade.Site.Stock));
        run.World.TakeEvents();

        Assert.Equal("not-your-building", run.World.Execute(new CancelUpgrade(b.Id.Value), 1).Reason); // S 007815d0 checks no owner
        Assert.True(run.World.Execute(new CancelUpgrade(b.Id.Value), 0).Accepted);
        var events = run.World.TakeEvents();
        // AbortAndReturnGoods: one unit per stack of the six (limit 1): plank 2, stoneBav 4; the flag is then full, so the refund
        // (plank trunc(3 × 0.336 + 0.5) = 1, no halving) places nothing and the fifth stoneBav goes with the construction
        var packages = events.OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package).Select(e => e.Type!.Key).ToArray();
        Assert.Equal(new[] { "plank", "plank", "stoneBav", "stoneBav", "stoneBav", "stoneBav" }, packages);
        Assert.Single(events.OfType<UpgradeCancelled>());
        Assert.False(b.Upgrade.Active);
        Assert.Null(b.Upgrade.Target);
        Assert.Equal(0, b.Upgrade.Site.Stock.TotalUnits);
        Assert.Same(b.Construction, b.EffectiveConstruction);
        Assert.Empty(b.NeedGoods);
        Assert.Equal("guardHouseBav", b.Type!.Key);
        Assert.Equal(0x47, b.BlockingSize);                                          // the guard house's again ([original-bug] S 00567320)
        Assert.Equal(new[] { ("plank", 3), ("stoneBav", 5) }, Entries(b.InputStock)); // the double credit stays
        Assert.Equal("not-upgrading", run.World.Execute(new CancelUpgrade(b.Id.Value), 0).Reason);
        Assert.Equal(0, run.Village.UpgradeBlockReason(b));
    }

    /// <summary>
    /// [original-bug] S 00567320: the original's cancel leaves the footprint blocked with the target's size mask, so a cancelled
    /// tower → fortress upgrade keeps the building bit on the three cells the fortress adds and the tower can never be upgraded
    /// again (block reason 2). The remake's cancel blocks the footprint with the tower's size again.
    /// </summary>
    [Fact]
    public void ACancelledFortressUpgradeFreesTheThreeCellsTheFortressAddsAndCanBeStartedAgain()
    {
        var run = Make(fortress: true);
        var b = run.FinishedGuardHouse();
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.Tick();
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 8; unit++) BuildOneUnit(run, b);
        run.Tick(2);
        Assert.Equal("towerBav", b.Type!.Key);
        Assert.Equal(0x46, b.BlockingSize);

        var map = run.World.System<MapSystem>();
        var added = PlacementClassSet.Base.Footprint(Guard, 0x44).Skip(1).ToArray();
        Assert.Equal(3, added.Length);
        Assert.Single(PlacementClassSet.Base.Footprint(Guard, 0x46));
        Assert.All(added, c => Assert.False(map.HasBits(c, GridBits.Building)));
        Assert.Equal(0, run.Village.UpgradeBlockReason(b));

        Assert.True(run.World.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        Assert.Equal(0x44, b.BlockingSize);
        Assert.All(added, c => Assert.True(map.HasBits(c, GridBits.Building)));

        Assert.True(run.World.Execute(new CancelUpgrade(b.Id.Value), 0).Accepted);
        Assert.Equal("towerBav", b.Type!.Key);
        Assert.Equal(0x46, b.BlockingSize);
        Assert.All(added, c => Assert.False(map.HasBits(c, GridBits.Building)));
        Assert.True(map.HasBits(Guard, GridBits.Building));
        Assert.True(map.HasBits(Guard, GridBits.Blocked));
        Assert.All(added, c => Assert.True(map.Query.IsOwnedCellFree(c, 0, false)));
        Assert.Equal(0, run.Village.UpgradeBlockReason(b));
        Assert.True(run.World.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        Assert.All(added, c => Assert.True(map.HasBits(c, GridBits.Building)));
    }

    /// <summary>
    /// <c>village.upgradeTarget</c>: a mod's layer that skips a step upgrades a guard house to the fixture's fortress at once
    /// (the read model's question, the block reason's placement test for the target's size, the start's target and the
    /// completion all follow it); one that answers none refuses with block reason 1.
    /// </summary>
    [Fact]
    public void AModsUpgradeTargetDecidesTheBlockReasonTheStartAndTheCompletion()
    {
        var run = Make(fortress: true, catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.SkipAStep))));
        Assert.IsType<SimTestTypes.SkipAStep>(run.Village.UpgradeTargetRule);
        var b = run.FinishedGuardHouse();
        Assert.Equal("fortressTest", run.Village.UpgradeTargetOf(b)!.Key);
        Assert.Equal("fortressTest", new Core.Game.ReadModel.Queries.UpgradeTargetOf(b.Id).Answer(run.World)!.Key);
        Assert.Equal(0, run.Village.UpgradeBlockReason(b));
        run.World.TakeEvents();
        Assert.True(run.World.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        Assert.Equal("fortressTest", Assert.Single(run.World.TakeEvents().OfType<UpgradeStarted>()).Target!.Key);
        Assert.Equal(0x44, b.BlockingSize);
        Assert.Equal(new[] { "plank", "stoneBav" }, Keys(b.NeedGoods));
        run.Tick();
        run.Village.CollectGoods(b, run.Good("plank"));
        run.Village.CollectGoods(b, run.Good("stoneBav"));
        for (int unit = 0; unit < 2; unit++) BuildOneUnit(run, b);
        run.Tick(2);
        Assert.Equal("fortressTest", b.Type!.Key);
        Assert.Equal(1, run.Village.UpgradeBlockReason(b));                         // the fortress has no upgrade

        var none = Make(catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.NoUpgrades))));
        var guard = none.FinishedGuardHouse();
        Assert.Null(none.Village.UpgradeTargetOf(guard));
        Assert.Equal(1, none.Village.UpgradeBlockReason(guard));
        Assert.Equal("blocked-1", none.World.Execute(new StartUpgrade(guard.Id.Value), 0).Reason);
    }

    /// <summary>
    /// A computer player's upgrade asks the village's target (<c>village.upgradeTarget</c>, <see cref="VillageSystem.UpgradeTargetOf"/>)
    /// for the cost it checks: with a mod's rule that skips the tower, the stock that holds the fortress's cost but not the
    /// tower's is enough, and the fortress is what starts (<see cref="Core.Game.AI.AiPlayer.TryUpgrade"/>, the test of
    /// <c>TryUpgradeNearbyBuilding</c> S 0059adc0).
    /// </summary>
    [Fact]
    public void AComputerPlayersUpgradeChecksTheCostOfTheVillagesTarget()
    {
        var run = Make(fortress: true, catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.SkipAStep))));
        var b = run.FinishedGuardHouse();
        var ai = run.World.System<Core.Game.AI.ComputerPlayerSystem>().AiPlayers[0];
        ai.GamePlayer.Stock.Add(run.Good("plank").Id, 1);
        ai.GamePlayer.Stock.Add(run.Good("stoneBav").Id, 1);
        run.World.TakeEvents();
        Assert.True(ai.TryUpgrade(b));
        Assert.Equal("fortressTest", Assert.Single(run.World.TakeEvents().OfType<UpgradeStarted>()).Target!.Key);

        // a layer that answers none: the computer player does not upgrade, whatever its stock holds
        var none = Make(catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.NoUpgrades))));
        var guard = none.FinishedGuardHouse();
        var noneAi = none.World.System<Core.Game.AI.ComputerPlayerSystem>().AiPlayers[0];
        none.DeliverTowerCost(guard);
        noneAi.GamePlayer.Stock.Add(none.Good("plank").Id, 10);
        noneAi.GamePlayer.Stock.Add(none.Good("stoneBav").Id, 10);
        none.World.TakeEvents();
        Assert.False(noneAi.TryUpgrade(guard));
        Assert.Empty(none.World.TakeEvents().OfType<UpgradeStarted>());
    }

    // the local player's menu of a building, as a click on its cell opens it
    static Core.Game.Rendering.Selection.MenuSelection Menu(Run run, Building b)
    {
        var w = run.World;
        var s = Sadk.Tests.Renderer.BaseSelection.Selection(() => w, 0, c => w.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => w.Execute(c, 0).Accepted);
        Assert.True(s.SelectAt(b.Cell));
        Assert.Equal(b.Id, s.Target.Id);
        return s;
    }

    /// <summary>
    /// The interface and the look follow <c>village.upgradeTarget</c> through the read model
    /// (<see cref="Core.Game.ReadModel.Queries.UpgradeTargetOf"/>), never the type's own field: a plain building whose type has
    /// no upgrade gets one on its menu's first free button when a mod's layer gives it a target
    /// (<see cref="Core.Game.Rendering.Selection.SelectionRules.OffersUpgrade"/>), available with block reason 0, and its
    /// button starts the layer's target; without the layer its menu has none. The guard house's menu keeps the upgrade on its
    /// second button under a layer that answers none, disabled with block reason 1. Under a layer that skips a step the
    /// building layer's feed draws the target the start names.
    /// </summary>
    [Fact]
    public void TheMenuAndTheLookFollowTheVillagesUpgradeTarget()
    {
        const string Destroy = Core.Game.Rendering.Selection.GameActions.BuildingDestroy;
        const string Upgrade = Core.Game.Rendering.Selection.GameActions.BuildingUpgrade;
        var given = Make(lookout: true, catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.UpgradeTheLookout))));
        var lookout = given.Finished("lookoutTest");
        var s = Menu(given, lookout);
        Assert.Equal(Core.Game.Rendering.Selection.SelectionKind.BuildingDefault, s.Kind);
        Assert.Equal(new string?[] { Destroy, Upgrade, null, null }, s.Actions);
        Assert.Equal((true, 0), s.Availability(Upgrade));
        given.World.TakeEvents();
        s.Execute(Upgrade);
        Assert.Equal("towerBav", Assert.Single(given.World.TakeEvents().OfType<UpgradeStarted>()).Target!.Key);

        var plain = Make(lookout: true);
        Assert.Equal(new string?[] { Destroy, null, null, null }, Menu(plain, plain.Finished("lookoutTest")).Actions);

        var none = Make(catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.NoUpgrades))));
        var guard = Menu(none, none.FinishedGuardHouse());
        Assert.Equal(Core.Game.Rendering.Selection.SelectionKind.TerritoryBuilding, guard.Kind);
        Assert.Equal(Upgrade, guard.Actions[1]);
        Assert.Equal((false, 1), guard.Availability(Upgrade));

        var skip = Make(fortress: true, catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.SkipAStep))));
        var feed = new Core.Game.Rendering.Buildings.SimulationBuildings(_ => Godot.Colors.White);
        var b = skip.FinishedGuardHouse();
        foreach (var e in skip.World.TakeEvents()) feed.Apply(e);
        var sink = new RecordingSink();
        using var connection = feed.Connect(sink);
        Menu(skip, b).Execute(Upgrade);
        foreach (var e in skip.World.TakeEvents()) feed.Apply(e);
        Assert.Equal("fortressTest", sink.Last!.Upgrade!.Target);
    }

    [Fact]
    public void CancelOfAPausedUpgradeSpillsOnlyTheRefundAtTheFullRate()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 4; unit++) BuildOneUnit(run, b);                   // the frame and one stone
        Assert.True(run.World.Execute(new PauseConstruction(b.Id.Value), 0).Accepted); // 0x20029 pauses the upgrade's site
        Assert.True(b.Upgrade.Site.Paused);
        Assert.False(b.Construction.Paused);
        Assert.Equal(new[] { "stoneBav", "stoneBav", "stoneBav", "stoneBav" }, run.NewPackages());
        float doneA = 1f - b.Upgrade.Site.RemainingA;
        Assert.True(doneA > 0.2f && doneA < 0.3f);
        run.World.Execute(new CancelUpgrade(b.Id.Value), 0);
        // the paused site is not aborted again; refund: plank trunc(3 × 1 + 0.5) = 3, stoneBav trunc(5 × doneA + 0.5) = 1
        var packages = run.NewPackages();
        Assert.Equal(3, packages.Count(p => p == "plank"));
        Assert.Equal(1, packages.Count(p => p == "stoneBav"));
    }

    [Fact]
    public void TheSelectionsActionsSendTheUpgradeCommandsAndTheViewsAndEventsFeedThePresentation()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        IUpgradeQueries queries = run.Village;
        Assert.Equal(0, queries.GetUpgradeBlockReason(b.Id));
        Assert.Equal(-1, queries.GetUpgradeBlockReason(new EntityId(1)));
        run.World.TakeEvents();
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.Village.CollectGoods(b, run.Good("plank"));
        BuildOneUnit(run, b);
        var events = run.World.TakeEvents();
        // the upgrade's progress comes as UpgradeChanged, never as the building's own ConstructionChanged
        Assert.Empty(events.OfType<ConstructionChanged>());
        var last = events.OfType<UpgradeChanged>().Last();
        IBuildingView view = b;
        Assert.Equal((last.RemainingA, last.RemainingB), (view.UpgradeRemainingA, view.UpgradeRemainingB));
        Assert.True(view.UpgradeRemainingB < 1f && view.UpgradeRemainingB > 0.6f);
        Assert.Equal((0f, 0f), (view.RemainingA, view.RemainingB));
    }

    sealed class RecordingSink : Core.Game.Rendering.Buildings.IBuildingSink
    {
        public List<string> Calls { get; } = new();
        public Core.Game.Rendering.Buildings.BuildingState? Last { get; private set; }

        public bool Add(Core.Game.Rendering.Buildings.BuildingSpawn spawn)
        {
            Calls.Add($"add {spawn.Type} {spawn.State.UnderConstruction}");
            Last = spawn.State;
            return true;
        }

        public bool AddRemains(Core.Game.Rendering.Buildings.RemainsSpawn spawn) => true;

        public bool Update(long id, Core.Game.Rendering.Buildings.BuildingState state)
        {
            Last = state;
            if (Calls.Count == 0 || !Calls[^1].StartsWith("update")) Calls.Add($"update {state.Upgrade?.Target}");
            return true;
        }

        public bool Remove(long id, Core.Game.Rendering.Buildings.BuildingExit exit)
        {
            Calls.Add($"remove {exit}");
            return true;
        }

        public bool Door(long id) => true;

        public bool Work(long id, float duration, float offset = 0, float speed = 1) => true;
    }

    [Fact]
    public void ThePresentationsFeedShowsTheUpgradeAndSwapsTheModelOnCompletion()
    {
        var run = Make();
        var feed = new Core.Game.Rendering.Buildings.SimulationBuildings(_ => Godot.Colors.White);
        var b = run.FinishedGuardHouse();
        foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        var sink = new RecordingSink();
        using var connection = feed.Connect(sink);
        sink.Calls.Clear();
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 4; unit++) BuildOneUnit(run, b);
        foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        // the upgrade's progress: the frame done, one of five stones; the building itself drawn finished
        var up = sink.Last!.Upgrade!;
        Assert.Equal("towerBav", up.Target);
        Assert.Equal(1f, up.Frame);
        Assert.InRange(up.Build, 0.2f, 0.21f);
        Assert.False(sink.Last.UnderConstruction);
        for (int unit = 0; unit < 4; unit++) BuildOneUnit(run, b);
        run.Tick();
        foreach (var e in run.World.TakeEvents()) feed.Apply(e);
        // completion: the old model vanishes and the tower is added finished, in that order
        Assert.Equal(new[] { "update towerBav", "remove Vanish", "add towerBav False" }, sink.Calls);
        Assert.Null(sink.Last!.Upgrade);
    }

    /// <summary>
    /// The building's own bulldozing helper keeps the type the building was placed as (<c>Bulldozing::ctor</c> S 00567de0,
    /// <c>Begin</c> S 00568040 in <c>ctor_Place</c> S 0055d980); the upgrade levels with a helper of its own and
    /// <c>Building::SetType</c> S 0055c110 changes only the property, so the save and the checksum write the guard house
    /// (<c>Bulldozing::Serialize</c> S 00567e10) for the tower, and a load reads it back (S 00567e40).
    /// </summary>
    [Fact]
    public void AnUpgradedBuildingKeepsThePlacedTypeForItsBulldozingInTheSaveAndAfterALoad()
    {
        var run = Make();
        var b = run.FinishedGuardHouse();
        Assert.Equal("guardHouseBav", b.BulldozingType!.Key);
        run.World.Execute(new StartUpgrade(b.Id.Value), 0);
        run.Tick();
        Assert.Equal(("guardHouseBav", "towerBav"), (b.BulldozingType!.Key, b.Upgrade.BulldozingType!.Key));
        run.DeliverTowerCost(b);
        for (int unit = 0; unit < 8; unit++) BuildOneUnit(run, b);
        run.Tick(2);
        Assert.Equal(("towerBav", "guardHouseBav"), (b.Type!.Key, b.BulldozingType!.Key));
        var checksum = run.World.ComputeStateHash();
        var registry = run.World.Registry!;
        var save = SaveGame.Parse(run.World.Save(run.World.CurrentClock), registry);
        var loaded = World.Load(run.World.Catalog, registry, save);
        var again = loaded.System<VillageSystem>().ById(b.Id)!;
        Assert.Equal(("towerBav", "guardHouseBav"), (again.Type!.Key, again.BulldozingType!.Key));
        Assert.Equal(checksum, loaded.ComputeStateHash());
        // the checksum takes the bulldozing type (Building::StoreForChecksum S 0055c690)
        Set(again, nameof(Building.BulldozingType), again.Type!);
        Assert.NotEqual(checksum, loaded.ComputeStateHash());
    }

    [Fact]
    public void TheSameUpgradeTwiceGivesTheSameChecksumsTickByTick()
    {
        uint[] Sums()
        {
            var run = Make();
            var b = run.FinishedGuardHouse();
            var sums = new List<uint>();
            run.World.Execute(new StartUpgrade(b.Id.Value), 0);
            for (int t = 0; t < 12; t++)
            {
                if (t == 2) run.DeliverTowerCost(b);
                if (t is >= 3 and < 11) BuildOneUnit(run, b);
                run.Tick();
                sums.Add(run.World.ComputeStateHash());
            }
            Assert.Equal("towerBav", b.Type!.Key);
            return sums.ToArray();
        }

        var a = Sums();
        Assert.Equal(a, Sums());
        Assert.Equal(a.Length, a.Distinct().Count());
    }
}
