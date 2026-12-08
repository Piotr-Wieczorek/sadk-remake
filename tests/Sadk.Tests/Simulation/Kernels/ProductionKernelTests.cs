using Core.Game.Logic;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using static Sadk.Tests.Simulation.Kernels.KernelContent;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The production cycle (village-buildings.md §3.6 to §3.8): start and re-request, duration, delivery, the mine food rule
/// and yield, the productivity statistic and the building timers.
/// </summary>
public class ProductionKernelTests
{
    readonly KernelContent c = new();

    sealed class Requests : IWareRequests
    {
        public List<RegistryEntry> Filed { get; } = new();

        public void AddRequest(RegistryEntry good) => Filed.Add(good);

        public int CountRequested(RegistryEntry good) => Filed.Count(g => ReferenceEquals(g, good));
    }

    static MineOwner Human(int level) => new(0, level, 0);

    [Fact]
    public void TheBakeryConsumesItsRecipeAndRequestsItAgainAtOnce()
    {
        var state = new ProductionState();
        var input = new Stock();
        var output = new Stock();
        var requests = new Requests();
        input.AddOne(c.Flour);
        Assert.False(ProductionRules.CanStart(c.Bakery, SimKit.WorkOf(c.Bakery), state, 1, input, Human(1), false, 0));
        input.AddOne(c.Corn);
        Assert.True(ProductionRules.CanStart(c.Bakery, SimKit.WorkOf(c.Bakery), state, 1, input, Human(1), false, 0));
        Assert.False(ProductionRules.CanStart(c.Bakery, SimKit.WorkOf(c.Bakery), state, 0, input, Human(1), false, 0));
        state.Enabled = false;
        Assert.False(ProductionRules.CanStart(c.Bakery, SimKit.WorkOf(c.Bakery), state, 1, input, Human(1), false, 0));
        state.Enabled = true;

        ProductionRules.Start(c.Bakery, SimKit.WorkOf(c.Bakery), state, input, requests, c.Scots, Human(1));
        Assert.True(state.CycleRunning);
        Assert.Equal(0, input.TotalUnits);
        Assert.Equal(new[] { c.Flour, c.Corn }, requests.Filed);   // bread costs flour 1, corn 1 (Goods.lua)

        var delivered = ProductionRules.Finish(c.Bakery, state, output, 1, doublingFlag: 0, Original);
        Assert.False(state.CycleRunning);
        Assert.Equal(new[] { (c.Bread, 1) }, delivered);
        Assert.Equal(1, output.GetCount(c.Bread));
    }

    [Fact]
    public void DurationIsScaledForModesSixAndTenOnly()
    {
        Assert.Equal(333f * 0.75f, ProductionRules.Duration(c.Bakery, SimKit.WorkOf(c.Bakery), 0.75f));        // Producing
        Assert.Equal(75f, ProductionRules.Duration(c.SheepBreeding, SimKit.WorkOf(c.SheepBreeding), 0.75f));          // AnimalBreeding
        Assert.Equal(83f, ProductionRules.Duration(c.Farm, SimKit.WorkOf(c.Farm), 0.75f));                   // Farming
    }

    static readonly IProductAmountRule Original = new Core.Game.Rules.OriginalProductAmount();

    /// <summary>
    /// <c>GetEntryWithModifiers</c> S 00661c50 by core.game's rule <c>production.productAmount</c>, the original's: a slot holding
    /// the literal <c>corn</c> (the compare at S 00661c6f, <see cref="GoodRulesDef.DoubledByCornSacrifice"/>) doubles under flag
    /// 12, whatever building makes it; an Egyptian farm's <c>egyptCorn</c> never does.
    /// </summary>
    [Fact]
    public void TheOriginalRuleDoublesOnlyTheLiteralCorn()
    {
        Assert.Equal((c.Corn, 1), ProductionRules.ProductOutput(c.Farm, 0, 0, 0, Original));
        Assert.Equal((c.Corn, 2), ProductionRules.ProductOutput(c.Farm, 0, 0, 1, Original));
        Assert.Equal((c.EgyptCorn, 3), ProductionRules.ProductOutput(EgyptFarm, 0, 0, 1, Original));
        Assert.Equal((c.Corn, 4), ProductionRules.ProductOutput(CornMill, 0, 0, 1, Original));
        Assert.Null(ProductionRules.ProductOutput(c.Farm, 1, 0, 1, Original));
        // DeliverProducts S 00565990 reads both slots through the same rule
        var output = new Stock();
        Assert.Equal(new[] { (c.Corn, 2) }, ProductionRules.DeliverProducts(c.Farm, output, 0, 1, Original));
        Assert.Equal(new[] { (c.EgyptCorn, 3) }, ProductionRules.DeliverProducts(EgyptFarm, output, 0, 1, Original));
    }

    /// <summary>
    /// The refined mod's rule wrapped around the original's (<c>Refined.FieldBlessingOfEveryFarm</c>): every product slot of a
    /// farming building (working mode 2) doubles under flag 12, the Egyptians' <c>egyptCorn</c> farm included; any other
    /// building is asked to the rule below (the original's: its literal corn still doubles); without the flag nothing doubles.
    /// </summary>
    [Fact]
    public void TheRefinedRuleDoublesEveryFarmsProduct()
    {
        IProductAmountRule refined = new global::Refined.FieldBlessingOfEveryFarm(Original);
        Assert.Equal((c.Corn, 1), ProductionRules.ProductOutput(c.Farm, 0, 0, 0, refined));
        Assert.Equal((c.Corn, 2), ProductionRules.ProductOutput(c.Farm, 0, 0, 1, refined));
        Assert.Equal((c.EgyptCorn, 3), ProductionRules.ProductOutput(EgyptFarm, 0, 0, 0, refined));
        Assert.Equal((c.EgyptCorn, 6), ProductionRules.ProductOutput(EgyptFarm, 0, 0, 1, refined));
        Assert.Equal((c.Corn, 4), ProductionRules.ProductOutput(CornMill, 0, 0, 1, refined));
        Assert.Equal((c.Bread, 1), ProductionRules.ProductOutput(c.Bakery, 0, 0, 1, refined));
        var output = new Stock();
        Assert.Equal(new[] { (c.EgyptCorn, 6) }, ProductionRules.DeliverProducts(EgyptFarm, output, 0, 1, refined));
        Assert.Equal(6, output.GetCount(c.EgyptCorn));
    }

    /// <summary>
    /// The refined rule builds on the rule below it: over a mod's rule that adds a unit to every product, a blessed farm yields
    /// twice the mod's amount, and the original's own doubling of <c>corn</c> is not applied a second time.
    /// </summary>
    [Fact]
    public void TheRefinedBlessingDoublesWhatAModBelowYields()
    {
        IProductAmountRule refined = new global::Refined.FieldBlessingOfEveryFarm(new OneMore(Original));
        Assert.Equal((c.Corn, 2), ProductionRules.ProductOutput(c.Farm, 0, 0, 0, refined));
        Assert.Equal((c.Corn, 4), ProductionRules.ProductOutput(c.Farm, 0, 0, 1, refined));
        Assert.Equal((c.EgyptCorn, 8), ProductionRules.ProductOutput(EgyptFarm, 0, 0, 1, refined));
        Assert.Equal((c.Bread, 2), ProductionRules.ProductOutput(c.Bakery, 0, 0, 1, refined));
    }

    // a mod's rule below refined: one unit more of every product
    sealed class OneMore(IProductAmountRule below) : ProductAmountLayer(below)
    {
        public override int Amount(in ProductAmountQuery query) => base.Amount(query) + 1;
    }

    // an Egyptian farm as the data has it (farmClay: egyptCorn, working mode 2), its amount 3 to tell the numbers apart
    BuildingDef EgyptFarm
    {
        get
        {
            var b = new BuildingDef();
            b.Production.Product = new GoodAmount(R(c.EgyptCorn), 3);
            b.Production.WorkingMode = BuildingWorkingMode.Farming;
            return b;
        }
    }

    // a building of the mill's working mode whose product is corn 2 (no shipped type; the original's test reads only the good)
    BuildingDef CornMill
    {
        get
        {
            var b = new BuildingDef();
            b.Production.Product = new GoodAmount(R(c.Corn), 2);
            b.Production.WorkingMode = c.Mill.Production.WorkingMode;
            return b;
        }
    }

    [Fact]
    public void AnimalBreedingStopsAboveNineteenAnimals()
    {
        var state = new ProductionState();
        Assert.True(ProductionRules.CanStart(c.SheepBreeding, SimKit.WorkOf(c.SheepBreeding), state, 1, new Stock(), Human(0), false, 19));
        Assert.False(ProductionRules.CanStart(c.SheepBreeding, SimKit.WorkOf(c.SheepBreeding), state, 1, new Stock(), Human(0), false, 20));
    }

    [Fact]
    public void FoodAlternativesAreTakenInTheTribesGoodsOrder()
    {
        // foodScots lists fishScots, bread, sheepHam; the tribe lists sheepHam, bread, fishScots
        Assert.Equal(new[] { c.SheepHam, c.Bread, c.FishScots }, ProductionRules.GroupMembers(c.FoodScots, c.Scots));

        var state = new ProductionState();
        var input = new Stock();
        input.AddOne(c.FishScots);
        input.AddOne(c.Bread);
        var requests = new Requests();
        ProductionRules.Start(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, input, requests, c.Scots, Human(1));
        Assert.Equal(new[] { c.Bread }, requests.Filed);
        Assert.Equal(1, input.GetCount(c.FishScots));
        Assert.Equal(0, input.GetCount(c.Bread));
    }

    [Theory]
    [InlineData(0, 0, 0, false)]   // human, high: no food
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 2, 0, true)]
    [InlineData(0, 3, 0, true)]
    [InlineData(1, 0, 0, true)]    // computer: only level 3 is its default
    [InlineData(1, 2, 0, true)]
    [InlineData(1, 3, 0, false)]
    [InlineData(0, 1, 1, false)]   // MinerNeedNoFood
    [InlineData(1, 1, 1, false)]
    [InlineData(0, 1, 2, true)]    // the flag must be exactly 1
    public void TheMineFoodRule(int kind, int level, int flag, bool mustEat) =>
        Assert.Equal(mustEat, new MineOwner(kind, level, flag).MustEat);

    [Fact]
    public void AMineStartsOnALinkedCellAndOnFoodOnlyWhenItMustEat()
    {
        var state = new ProductionState();
        var empty = new Stock();
        Assert.False(ProductionRules.CanStart(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, 1, empty, Human(1), true, 0));
        Assert.True(ProductionRules.CanStart(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, 1, empty, Human(0), true, 0));
        Assert.False(ProductionRules.CanStart(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, 1, empty, Human(0), false, 0));
        var fed = new Stock();
        fed.AddOne(c.FishScots);
        Assert.True(ProductionRules.CanStart(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, 1, fed, Human(1), true, 0));

        // a mine that need not eat consumes and requests nothing
        var requests = new Requests();
        ProductionRules.Start(c.CoalMine, SimKit.WorkOf(c.CoalMine), state, fed, requests, c.Scots, Human(0));
        Assert.True(state.CycleRunning);
        Assert.Empty(requests.Filed);
        Assert.Equal(1, fed.TotalUnits);
    }

    [Fact]
    public void TheMineTestReadsTheTotalNotTheEntries()
    {
        // after ClampEntriesTo the total is above the counts: a mine whose food entries are gone still starts on the
        // unit the total remembers (village-buildings.md §3.7, §3.8)
        var input = new Stock();
        input.AddEntry(c.Bread, 2);
        input.ClampEntriesTo(1);
        input.RemoveOne(c.Bread);
        Assert.Equal(0, input.EntryCount);
        Assert.Equal(1, input.TotalUnits);
        Assert.True(ProductionRules.CanStart(c.CoalMine, SimKit.WorkOf(c.CoalMine), new ProductionState(), 1, input, Human(1), true, 0));
        Assert.False(MineRules.CanStart(true, 0, 1, mustEat: true));
    }

    [Fact]
    public void ACellOfAmountNGivesMinNEightMinusOneProducts()
    {
        for (int n = 0; n <= 12; n++)
        {
            int amount = n;
            bool hasType = true;
            int products = 0;
            while (MineRules.ConsumeAnyResourceAtCell(ref amount, ref hasType)) products++;
            Assert.Equal(Math.Max(0, Math.Min(n, 8) - 1), products);
            Assert.False(hasType);
            Assert.Equal(0, amount);
        }
        int unlimited = 1000;
        bool type = true;
        for (int i = 0; i < 10_000; i++) Assert.True(MineRules.ConsumeAnyResourceAtCell(ref unlimited, ref type));
        Assert.Equal(1000, unlimited);
        int none = 5;
        bool noType = false;
        Assert.False(MineRules.ConsumeAnyResourceAtCell(ref none, ref noType));
        Assert.Equal(5, none);
    }

    [Fact]
    public void InputRequestsFillUpToTheScaledLimit()
    {
        var input = new Stock();
        input.AddEntry(c.Flour, 2);
        var requests = new Requests();
        requests.AddRequest(c.Corn);
        ProductionRules.RequestAllInputs(c.Bakery, SimKit.WorkOf(c.Bakery), input, requests, c.Scots, Human(1), hitpoints: 0);
        // stockLimit 6: flour 6 - 2 = 4, corn 6 - 0 - 1 = 5
        Assert.Equal(4, requests.Filed.Count(g => ReferenceEquals(g, c.Flour)));
        Assert.Equal(6, requests.Filed.Count(g => ReferenceEquals(g, c.Corn)));

        // a mine requests each food alternative up to the unscaled limit, and only for a non-default owner
        var mine = new Requests();
        ProductionRules.RequestAllInputs(c.CoalMine, SimKit.WorkOf(c.CoalMine), new Stock(), mine, c.Scots, Human(0), 0);
        Assert.Empty(mine.Filed);
        var food = new Stock();
        food.AddOne(c.Bread);
        ProductionRules.RequestAllInputs(c.CoalMine, SimKit.WorkOf(c.CoalMine), food, mine, c.Scots, Human(2), 0);
        Assert.Equal(new[] { c.SheepHam, c.SheepHam, c.Bread, c.FishScots, c.FishScots }, mine.Filed);
    }

    [Theory]
    [InlineData(80, 4)]
    [InlineData(79, 3)]   // 0.9875 · 4 = 3.95
    [InlineData(40, 2)]
    [InlineData(10, 1)]   // trunc(0.5) = 0, at least 1
    [InlineData(0, 1)]
    public void TheStockLimitScalesWithHitPoints(int hitpoints, int limit) =>
        Assert.Equal(limit, ProductionRules.HpScaledStockLimit(c.Tower, hitpoints));

    [Fact]
    public void TheFirstOccupancyLatchRequestsOnce()
    {
        var s = new ProductionState();
        Assert.False(s.LatchFirstOccupancy(1, occupied: false));
        Assert.False(s.InitialInputsRequested);
        Assert.False(s.LatchFirstOccupancy(0, occupied: true));
        Assert.True(s.LatchFirstOccupancy(1, occupied: true));
        Assert.False(s.LatchFirstOccupancy(1, occupied: true));
        var off = new ProductionState { Enabled = false };
        Assert.False(off.LatchFirstOccupancy(1, true));
        Assert.True(off.InitialInputsRequested);
    }

    [Fact]
    public void ProductivityRisesByAQuarterAndDecaysEverySixHundredTicks()
    {
        var t = new ProductivityTable();
        t.Reset(7);
        Assert.True(t.TryGet(7, out float v) && v == 0.5f);
        t.RegisterEvent(7);
        t.RegisterEvent(7);
        t.RegisterEvent(7);
        Assert.True(t.TryGet(7, out v) && v == 1.0f);
        t.RegisterEvent(9);                      // a missing entry starts at 0.5
        Assert.True(t.TryGet(9, out v) && v == 0.5f);
        t.Reset(11);

        Assert.True(ProductivityTable.IsDecayTick(0));
        Assert.False(ProductivityTable.IsDecayTick(599));
        Assert.True(ProductivityTable.IsDecayTick(1200));

        // 7 finished, 9 under construction, 11 gone
        t.Decay(id => id switch { 7 => true, 9 => false, _ => null });
        Assert.True(t.TryGet(7, out v) && v == 0.95f);
        Assert.True(t.TryGet(9, out v) && v == 0.5f);
        Assert.False(t.TryGet(11, out _));
        // GetProductivity S 005373b0: -1.0 for a building without an entry, so the "no resources found" rules count it as
        // unproductive (below 0.5)
        Assert.Equal(-1f, t.Get(11));
        Assert.Equal(0.5f, t.Get(9));
        Assert.Equal(1, t.DecayCount(7));
        for (int i = 0; i < 30; i++) t.Decay(_ => true);
        Assert.True(t.TryGet(7, out v) && v == 0f);
    }

    [Fact]
    public void TheWorkerRequestComesOnThe101stFinishedUpdate()
    {
        var ticker = BuildingTimings.NewWorkerTicker();
        var due = Enumerable.Range(1, 202).Where(_ => BuildingTimings.WorkerRequestDue(ticker, 0, 1, false)).ToArray();
        Assert.Equal(new[] { 101, 202 }, due.Select(i => i));
        Assert.False(BuildingTimings.WorkerRequestDue(new Ticker(0), 1, 1, false));
        Assert.False(BuildingTimings.WorkerRequestDue(new Ticker(0), 0, 1, true));
        Assert.True(BuildingTimings.IsStockKeepingTick(25, 5));
        Assert.False(BuildingTimings.IsStockKeepingTick(26, 5));
    }
}
