using Core.Game.Logic;
using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using static Sadk.Tests.Simulation.Kernels.KernelContent;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// Construction (village-buildings.md §3.4, §3.5): material requests with the float32 skip count, the stroke model and
/// its completion edge, the refund with its halving and the spill.
/// </summary>
public class ConstructionKernelTests
{
    readonly KernelContent c = new();

    static float ConstructTime => 30f;   // cfg_setConstructTime(30), config.lua

    List<RegistryEntry> Requests(ConstructionSite site, Sadk.Engine.Content.BuildingDef b)
    {
        var requests = new List<RegistryEntry>();
        site.RequestMaterials(b.Construction.FrameCost, b.Construction.Cost, requests.Add);
        return requests;
    }

    [Fact]
    public void ANewSiteRequestsEveryUnitOfBothLists()
    {
        Assert.Equal(new[] { c.Plank, c.Plank }, Requests(new ConstructionSite(), c.Woodcutter));
        Assert.Equal(new[] { c.Plank, c.Plank, c.StoneScots, c.StoneScots }, Requests(new ConstructionSite(), c.Bakery));
    }

    [Fact]
    public void UnitsInTheSiteStockAreNotRequestedAgain()
    {
        var site = new ConstructionSite();
        site.Stock.AddOne(c.Plank);
        site.Stock.AddOne(c.StoneScots);
        // one copy of the site stock serves both lists
        Assert.Equal(new[] { c.Plank, c.StoneScots }, Requests(site, c.Bakery));
        Assert.Equal(1, site.Stock.GetCount(c.Plank));
    }

    /// <summary>
    /// Runs the builder's work on one unit with the hammer always ended; returns the steps.
    /// </summary>
    static List<ConstructStep> RunUnit(ConstructionSite site, Sadk.Engine.Content.BuildingDef b)
    {
        var work = new ConstructWork();
        work.Start(site, b.Construction.FrameCost, b.Construction.Cost, ConstructTime);
        var steps = new List<ConstructStep>();
        while (true)
        {
            var step = work.Update(site, hammerEnded: true, ConstructTime);
            steps.Add(step);
            if (step.Kind == ConstructStepKind.Finished) return steps;
        }
    }

    static int Strokes(List<ConstructStep> steps) => steps.Count(s => s.Kind is ConstructStepKind.Stroke or ConstructStepKind.Finished);

    [Fact]
    public void OneUnitIsFourWalksAndOneHundredTwentyOneStrokes()
    {
        var site = new ConstructionSite();
        site.Stock.AddOne(c.Plank);
        var steps = RunUnit(site, c.Woodcutter);
        Assert.Equal(new[] { 0, 1, 2, 3 }, steps.Where(s => s.Kind == ConstructStepKind.Walk).Select(s => s.Position));
        Assert.Equal(121, Strokes(steps));
        Assert.Equal(30, steps.SkipWhile(s => s.Kind != ConstructStepKind.Walk).Skip(1).TakeWhile(s => s.Kind == ConstructStepKind.Stroke).Count());
        Assert.Equal(0, site.Stock.EntryCount);                 // the unit left the site stock at the start
        // woodcutter, frame plank 1: workPerStroke = (1/1)/(30·4); after 120 strokes 6.1653554E-07 is left in float32,
        // so the frame phase takes all 121 strokes and nothing carries over
        Assert.Equal(1f / 120f, ConstructWork.ComputeWorkPerStroke(1, ConstructTime));
        Assert.Equal(0f, site.RemainingB);
        Assert.Equal(1f, site.RemainingA);
        Assert.True(site.IsFramePhaseDone);
        Assert.DoesNotContain(steps, s => s.BuildingCompleted || s.SiteCompleted);
    }

    [Fact]
    public void TheWoodcuttersMainUnitCompletesOnItsFinalStroke()
    {
        var site = new ConstructionSite { RemainingB = 0f };
        site.Stock.AddOne(c.Plank);
        var steps = RunUnit(site, c.Woodcutter);
        Assert.Equal(121, Strokes(steps));
        var last = steps[^1];
        Assert.Equal(ConstructStepKind.Finished, last.Kind);
        Assert.True(last.BuildingCompleted);   // 6.1653554E-07 - 1/120 drops below 0 on the 121st stroke
        Assert.True(last.SiteCompleted);
        Assert.False(site.IsUnderConstruction);
    }

    [Fact]
    public void TheLastFrameUnitsLeftoverStrokesGoToTheMainPhaseAtTheFrameRate()
    {
        // bakery: frame plank 2, cost stoneScots 2
        var site = new ConstructionSite();
        site.Stock.AddEntry(c.Plank, 2);
        site.Stock.AddEntry(c.StoneScots, 2);
        var unit1 = RunUnit(site, c.Bakery);
        Assert.Equal(0.4958338f, site.RemainingB);
        var unit2 = RunUnit(site, c.Bakery);
        // the frame phase reaches 0 on the 120th stroke of unit 2; the 121st goes to the main phase at 1/240
        Assert.Equal(0f, site.RemainingB);
        Assert.Equal(1f - 1f / 240f, site.RemainingA);
        Assert.Equal(0.99583334f, site.RemainingA);
        var unit3 = RunUnit(site, c.Bakery);
        Assert.Equal(0.49166715f, site.RemainingA);
        Assert.Equal(1, site.Stock.GetCount(c.StoneScots));
        var unit4 = RunUnit(site, c.Bakery);
        // the main phase drops below 0 on the 119th stroke of unit 4, at its fourth position; the strokes of that
        // position end, the final stroke changes nothing and completes the site
        var strokes = unit4.Where(s => s.Kind == ConstructStepKind.Stroke).ToList();
        Assert.Equal(119, strokes.Count);
        Assert.True(strokes[^1].BuildingCompleted);
        Assert.Single(unit4, s => s.BuildingCompleted);
        Assert.Equal(4, unit4.Count(s => s.Kind == ConstructStepKind.Walk));
        Assert.True(unit4[^1].SiteCompleted);
        Assert.False(unit4[^1].BuildingCompleted);
        Assert.Equal(0, site.Stock.EntryCount);
        Assert.All(new[] { unit1, unit2, unit3 }, u => Assert.Equal(121, Strokes(u)));
    }

    [Fact]
    public void BuildingCompletedIsRaisedOnlyWhenTheMainPhaseDropsBelowZero()
    {
        var site = new ConstructionSite { RemainingB = 0f, RemainingA = 0.5f };
        Assert.False(site.AdvanceWork(0.5f));      // lands exactly on 0.0: no notification
        Assert.False(site.IsUnderConstruction);
        Assert.False(site.AdvanceWork(0.5f));      // nothing left to work

        site = new ConstructionSite { RemainingB = 0f, RemainingA = 0.5f };
        Assert.True(site.AdvanceWork(0.75f));
        Assert.Equal(0f, site.RemainingA);

        site = new ConstructionSite { RemainingB = 0.25f };
        Assert.False(site.AdvanceWork(0.5f));      // the frame phase clamps at 0 and never notifies
        Assert.Equal(0f, site.RemainingB);
        Assert.Equal(1f, site.RemainingA);

        Assert.True(new ConstructionSite().Complete());          // immediate completion of a full site notifies
        Assert.False(new ConstructionSite { RemainingA = 0f, RemainingB = 0f }.Complete());
    }

    [Fact]
    public void PausingAfterExactlyOneHundredTwentyStrokesSkipsByTheFloat32Fraction()
    {
        // bakery: one plank delivered and taken by the builder, who works 120 strokes (four positions) and is
        // paused before his final stroke
        var site = new ConstructionSite();
        site.Stock.AddOne(c.Plank);
        var work = new ConstructWork();
        work.Start(site, c.Bakery.Construction.FrameCost, c.Bakery.Construction.Cost, ConstructTime);
        int strokes = 0;
        while (strokes < 120)
            if (work.Update(site, true, ConstructTime).Kind == ConstructStepKind.Stroke) strokes++;
        Assert.Equal(0.5000005f, site.RemainingB);     // float32 stepping leaves it just above one half

        // pause: nothing in the site stock to put on the flag; continue: request what is missing
        Assert.Equal(0, site.Pause(_ => false, _ => { }));
        Assert.True(site.Paused);
        var requests = new List<RegistryEntry>();
        site.Continue(c.Bakery.Construction.FrameCost, c.Bakery.Construction.Cost, requests.Add);
        Assert.False(site.Paused);
        // done = 1 - 0.5000005 = 0.4999995, done / (1/2) = 0.999999 → skip 0: both planks again (exact arithmetic,
        // 120 / 240 of the phase, would skip one)
        Assert.Equal(0, ConstructionSite.SkipCount(site.RemainingB, 2));
        Assert.Equal(new[] { c.Plank, c.Plank, c.StoneScots, c.StoneScots }, requests);
    }

    [Fact]
    public void AFinishedUnitIsSkippedOnContinue()
    {
        var site = new ConstructionSite();
        site.Stock.AddEntry(c.Plank, 2);
        RunUnit(site, c.Bakery);                          // 121 strokes: 1 - 0.4958338 = 0.5041662 → skip 1
        Assert.Equal(1, ConstructionSite.SkipCount(site.RemainingB, 2));
        var made = new List<RegistryEntry>();
        Assert.Equal(1, site.Pause(_ => false, made.Add));  // the second plank goes back to the flag
        Assert.Equal(new[] { c.Plank }, made);
        var requests = new List<RegistryEntry>();
        site.Continue(c.Bakery.Construction.FrameCost, c.Bakery.Construction.Cost, requests.Add);
        Assert.Equal(new[] { c.Plank, c.StoneScots, c.StoneScots }, requests);
    }

    [Fact]
    public void PauseStopsPerGoodWhenTheFlagIsFullAndKeepsTheRest()
    {
        var site = new ConstructionSite();
        site.Stock.AddEntry(c.Plank, 3);
        site.Stock.AddEntry(c.StoneScots, 2);
        int planks = 0;
        var made = new List<RegistryEntry>();
        site.Pause(g => ReferenceEquals(g, c.Plank) && planks >= 2, g =>
        {
            made.Add(g);
            if (ReferenceEquals(g, c.Plank)) planks++;
        });
        Assert.Equal(new[] { c.Plank, c.Plank, c.StoneScots, c.StoneScots }, made);
        Assert.Equal(1, site.Stock.GetCount(c.Plank));
        Assert.Equal(0, site.Stock.GetCount(c.StoneScots));
    }

    [Fact]
    public void TheBuilderWorksOnTheFirstFrameGoodThenOnAnyMaterial()
    {
        var site = new ConstructionSite();
        var frame = c.TwoFrameGoods.Construction.FrameCost;   // plank 2, stoneScots 3
        site.Stock.AddOne(c.StoneScots);
        Assert.False(site.BuilderCanWork(frame));
        site.Stock.AddOne(c.Plank);
        Assert.True(site.BuilderCanWork(frame));
        site.Paused = true;
        Assert.False(site.BuilderCanWork(frame));
        site = new ConstructionSite { RemainingB = 0f };
        Assert.False(site.BuilderCanWork(frame));
        site.Stock.AddOne(c.Corn);
        Assert.True(site.BuilderCanWork(frame));
    }

    [Fact]
    public void TheMainPhaseConsumesTheFirstCostGoodTheStockHolds()
    {
        var site = new ConstructionSite { RemainingB = 0f };
        site.Stock.AddOne(c.StoneScots);
        site.Stock.AddOne(c.Corn);
        var work = new ConstructWork();
        work.Start(site, c.TwoFrameGoods.Construction.FrameCost, c.TwoFrameGoods.Construction.Cost, ConstructTime);
        Assert.Equal(0, site.Stock.GetCount(c.StoneScots));
        Assert.Equal(1f / 5f / 120f, work.WorkPerStroke);    // the cost list: plank 1 + stoneScots 4
        work.Start(site, c.TwoFrameGoods.Construction.FrameCost, c.TwoFrameGoods.Construction.Cost, ConstructTime);
        Assert.Equal(1, site.Stock.GetCount(c.Corn));        // no cost good held: nothing consumed
    }

    [Fact]
    public void RefundTakesTheFirstFrameGoodAndTheCostListByProgress()
    {
        // finished: the full cost
        var full = RemovalSpill.CollectReturnedGoods(c.TwoFrameGoods.Construction.FrameCost, c.TwoFrameGoods.Construction.Cost, 0f, 0f);
        Assert.Equal(new[] { (c.Plank, 3), (c.StoneScots, 4) }, full.Entries.Select(e => (e.Key, e.Value)));   // plank 2 + 1; stoneScots of the frame not refunded
        // half the frame done, nothing of the main phase
        var half = RemovalSpill.CollectReturnedGoods(c.TwoFrameGoods.Construction.FrameCost, c.TwoFrameGoods.Construction.Cost, 1f, 0.5f);
        Assert.Equal(new[] { (c.Plank, 1) }, half.Entries.Select(e => (e.Key, e.Value)));   // trunc(2·0.5 + 0.5)
        // a third of the main phase: left = trunc(5 · 0.3333333 + 0.5) = 2 → plank 1, stoneScots 1
        var third = RemovalSpill.CollectReturnedGoods(c.TwoFrameGoods.Construction.FrameCost, c.TwoFrameGoods.Construction.Cost, 2f / 3f, 0f);
        Assert.Equal(new[] { (c.Plank, 3), (c.StoneScots, 1) }, third.Entries.Select(e => (e.Key, e.Value)));
        // the bakery after its first unit: 2 · 0.5041662 + 0.5 = 1.508 → 1 plank
        var bakery = RemovalSpill.CollectReturnedGoods(c.Bakery.Construction.FrameCost, c.Bakery.Construction.Cost, 1f, 0.4958338f);
        Assert.Equal(new[] { (c.Plank, 1) }, bakery.Entries.Select(e => (e.Key, e.Value)));
        // no frame cost: nothing at all, not even the cost list
        Assert.Equal(0, RemovalSpill.CollectReturnedGoods(c.NoFrame.Construction.FrameCost, c.NoFrame.Construction.Cost, 0f, 0f).EntryCount);
    }

    [Fact]
    public void TheRemovalHalvesTribeGoodsRoundingUpAndDropsOthers()
    {
        Assert.Equal(new[] { 0, 1, 1, 2, 2, 3 }, Enumerable.Range(0, 6).Select(n => RemovalSpill.Halve(n, true)));
        Assert.Equal(0, RemovalSpill.Halve(5, false));

        var refund = new Stock();
        refund.AddEntry(c.Plank, 3);      // a Scots good
        refund.AddEntry(c.StoneBav, 4);   // not a Scots good
        var site = new Stock();
        site.AddEntry(c.StoneBav, 1);
        var output = new Stock();
        output.AddEntry(c.Bread, 2);
        output.AddOne(c.Helper);           // a settler good: not spilled
        var input = new Stock();
        input.AddEntry(c.Flour, 1);
        var goods = RemovalSpill.CollectGoods(refund, c.Scots, site, output, input);
        // signed order: bread 0x90ab8923, plank 0xc5c945a3, flour 0xe70c72d3, then stoneBav 0x733f1e03
        Assert.Equal(new[] { (c.Bread, 2), (c.Plank, 2), (c.Flour, 1), (c.StoneBav, 1) }, goods.Select(e => (e.Key, e.Value)));
    }

    [Fact]
    public void TheSpillGoesRoundRobinAndStopsAtTheFirstFullGood()
    {
        // ascending signed order: plank (0xc5c945a3) < corn (0x17626a03) < stone (0x55e952d3)
        var goods = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance) { [c.Stone] = 2, [c.Corn] = 1, [c.Plank] = 3 };
        var placed = new List<RegistryEntry>();
        int stones = 0;
        int n = RemovalSpill.Spill(goods, g => ReferenceEquals(g, c.Stone) && stones >= 1, g =>
        {
            placed.Add(g);
            if (ReferenceEquals(g, c.Stone)) stones++;
        });
        // pass 1: plank, corn, stone; pass 2: plank, then stone is full: the whole spill stops, the third plank is lost
        Assert.Equal(new[] { c.Plank, c.Corn, c.Stone, c.Plank }, placed);
        Assert.Equal(4, n);
        Assert.Equal(1, goods[c.Plank]);
        Assert.Equal(1, goods[c.Stone]);

        var all = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance) { [c.Corn] = 2, [c.Plank] = 0 };
        Assert.Equal(2, RemovalSpill.Spill(all, _ => false, _ => { }));
    }
}
