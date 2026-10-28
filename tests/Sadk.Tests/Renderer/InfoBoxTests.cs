using System.Xml.Linq;
using Core.Game;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The info boxes' faults of the second play test against the original's code (sadk-resurrected docs/sim/ingame-ui.md §3.6):
/// the product fans' progress (<c>Worker::GetWorkProgress</c> S 0065ce80), the product shown twice for an output of 2
/// (S 00635c50), the input expansion of an either-group and its sort (S 00635c50, S 00648d10), the headline written every frame
/// (S 006312f0), the castle's soldier tab (S 00633b60), the catapult box (S 006329f0), the boxes' fixed slot counts
/// (<c>InitWithItemCount</c>) and the boxes closing when their building no longer fits them (<c>ResetAndRefresh</c> S 00617db0).
/// The world cases need the converted installation (MP_2P_steinfjord: the local castle at (46, 56)).
/// </summary>
public sealed class InfoBoxTests
{
    static readonly MapPos Castle = new(46, 56);

    static (World World, MenuSelection Selection)? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        return (world, selection);
    }

    static RegistryEntry Entry(string kind, string key)
    {
        Assert.True(MatchKit.Registry.TryGet(kind, key, out var e), key);
        return e;
    }

    // a finished building of the type, placed by the village without a placement test
    static Building Finished(World world, string key, MapPos cell)
    {
        var b = world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], Entry(BaseKinds.Building, key), cell);
        b.Construction.RemainingA = 0f;
        b.Construction.RemainingB = 0f;
        return b;
    }

    // ── the product fans (item 1) ─────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(8, 0.1f)]   // leave the building
    [InlineData(9, 0.2f)]   // move to the target
    [InlineData(10, 0.5f)]  // work
    [InlineData(7, 0f)]
    [InlineData(11, 0f)]
    public void GatherStepProgressIsTheOriginals(int step, float progress) => Assert.Equal(progress, Worker.StepProgress(step));

    [Theory]
    [InlineData(4, 0.5f)]
    [InlineData(5, 1f)]
    [InlineData(0x0c, 1f)]
    [InlineData(3, 0f)]
    public void BringGoodHomeProgressIsTheOriginals(int step, float progress) => Assert.Equal(progress, Worker.BringGoodHomeProgress(step));

    [Fact]
    public void ReturnHomeAndProduceGoodProgressAreTheOriginals()
    {
        Assert.Equal(0.8f, Worker.ReturnHomeProgress(0x0c));
        Assert.Equal(0f, Worker.ReturnHomeProgress(0x18));
        Assert.Equal((10f - 4f) / 10f, Worker.ProduceGoodProgress(10f, 4f));
        Assert.Equal(0f, Worker.ProduceGoodProgress(0f, 0f));
    }

    [Fact]
    public void ProductFansAreFullWithoutAWorkerInAWorkCycle()
    {
        if (Open() is not var (world, _)) return;
        var farm = Finished(world, "farmBav", new MapPos(30, 30));
        Assert.True(world.TryGet<IBuildingView>(farm.Id, out var view));
        // no worker yet: the fans stay full (S 00635c50 starts at 1.0)
        Assert.Equal(1f, InfoBoxContent.ProductProgress(world, view, farm.Definition));
    }

    // ── an output of 2 (item 2) ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AFarmMakingTwoWheatShowsTheProductTwice()
    {
        if (Open() is not var (world, _)) return;
        var farm = Finished(world, "farmBav", new MapPos(30, 30));
        Assert.Equal(2, farm.Definition.Production.Product.Amount);     // bp_setGoods(farmBav, corn, 2)
        var kind = SelectionRules.BuildingKind(world, 0, (IBuildingView)farm);
        var content = BaseSelection.Read<ProductionBoxPart>(world, kind, new SelectionTarget(GameSelection.Building, farm.Id));
        Assert.NotNull(content.Product1);
        Assert.Equal(content.Product0!.Value.Good, content.Product1!.Value.Good);
        Assert.Equal(farm.Definition.Production.Product.Good!.Entry, content.Product1.Value.Good);
    }

    // ── the inputs: either-group expansion and order (items 6, 7) ──────────────────────────────────────────────

    [Fact]
    public void BavarianGoldTakesPretzelsAndHamTwiceEach()
    {
        if (!MatchKit.Available) return;
        // gp_addCost(goldBav, foodGoldBav, 2); foodGoldBav is an EitherGroup of {pretzel 1, fleshham 1}
        var gold = (GoodDef)Entry(BaseKinds.Good, "goldBav").Definition!;
        var inputs = InfoBoxContent.ProductInputs(gold.Costs);
        Assert.Equal(new (RegistryEntry?, int)[] { (Entry(BaseKinds.Good, "pretzel"), 2), (Entry(BaseKinds.Good, "fleshham"), 2) }, inputs);
        // a gold mine with a stock limit of n shows n × 2 input slots, not one per food unit
        var mine = (BuildingDef)Entry(BaseKinds.Building, "goldMineBav").Definition!;
        Assert.Equal(mine.Production.StockLimit * 2, mine.Production.StockLimit * inputs.Count);
        Assert.False(InfoBoxContent.LacksGood(Entry(BaseKinds.Good, "pretzel"), inputs));
        Assert.True(InfoBoxContent.LacksGood(Entry(BaseKinds.Good, "goldBav"), inputs));
    }

    [Fact]
    public void InputsSortByGoodThenAmountThenArrow()
    {
        if (!MatchKit.Available) return;
        var a = Entry(BaseKinds.Good, "pretzel");
        var b = Entry(BaseKinds.Good, "fleshham");
        var (low, high) = GoodOrder.Instance.Compare(a, b) < 0 ? (a, b) : (b, a);
        var onTheWay = new GoodSlot(high, Amount: 1, Arrow: true);
        var inStock = new GoodSlot(high, Amount: 1);
        var missing = new GoodSlot(high, NotAvailable: true);
        var other = new GoodSlot(low, Amount: 1);
        // nMenu_GoodList_CompareEntries S 00648d10: the good id, then the amount (0 first), then the arrow (off first)
        var sorted = InfoBoxContent.SortEntries(new[] { onTheWay, inStock, missing, other });
        Assert.Equal(new[] { other, missing, inStock, onTheWay }, sorted);
    }

    // ── the headline (item 3) ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void HeadlineFollowsTheSecondBuildingOfTheSameKind()
    {
        if (Open() is not var (world, _)) return;
        var farm = Finished(world, "farmBav", new MapPos(30, 30));
        var hunter = Finished(world, "hunter", new MapPos(36, 30));
        var kind = SelectionRules.BuildingKind(world, 0, (IBuildingView)farm);
        // the production layout's headline is empty; a layout headline would be overwritten too (SetHeadlineFromBuilding)
        var first = BaseSelection.Read<ProductionBoxPart>(world, kind, new SelectionTarget(GameSelection.Building, farm.Id), "!SOMETHING");
        var second = BaseSelection.Read<ProductionBoxPart>(world, kind, new SelectionTarget(GameSelection.Building, hunter.Id), "!SOMETHING");
        Assert.True(first.HeadlineFromBuilding);
        Assert.Equal(farm.Definition.Name, first.Headline);
        Assert.Equal(hunter.Definition.Name, second.Headline);
        // the construction box keeps its layout's headline
        var site = BaseSelection.Read<ConstructionBoxPart>(world, SelectionKind.Construction, new SelectionTarget(GameSelection.Building, farm.Id), "!SOMETHING");
        Assert.False(site.HeadlineFromBuilding);
        Assert.Equal("!SOMETHING", site.Headline);
    }

    // ── the castle's soldier tab (item 4) ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void CastleShowsItsSoldierTabPerLevelAndAStoreDoesNot()
    {
        if (Open() is not var (world, selection)) return;
        Assert.True(selection.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, selection.Kind);
        var content = BaseSelection.Read<DepotBoxPart>(world, selection.Kind, selection.Target);
        Assert.True(content.SoldiersTab);
        Assert.Equal(2, content.DepotSoldiers.Count);
        var military = world.System<MilitarySystem>();
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        var castle = world.System<VillageSystem>().BuildingAt(Castle)!;
        var stock = ((IBuildingView)castle).OutputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        for (int kind = 0; kind < 2; kind++)
        {
            var levels = SoldierTable.LevelRange(military.Config, tribe, kind, true).ToList();
            Assert.Equal(levels.Select(l => SoldierTable.GetSoldier(military.Config, tribe, kind, l)?.Entry), content.DepotSoldiers[kind].Select(e => e.Good));
            for (int i = 0; i < levels.Count; i++)
            {
                var good = content.DepotSoldiers[kind][i].Good;
                int present = castle.Military.Garrison.Select(military.SoldierById)
                    .Count(s => s is not null && military.IsPresentInBuilding(s, true) && (int?)(s.Profession.Definition as GoodDef)?.Soldier.SoldierType == kind
                        && military.LevelOf(s) == levels[i]);
                Assert.Equal((good is null ? 0 : stock.GetValueOrDefault(good)) + present, content.DepotSoldiers[kind][i].Amount);
            }
        }
        // a store that is no castle (no barracks, no territory building): the tab hidden, no lists
        var store = Finished(world, "depotBav", new MapPos(30, 30));
        var plain = BaseSelection.Read<DepotBoxPart>(world, SelectionKind.Depot, new SelectionTarget(GameSelection.Building, store.Id));
        Assert.False(plain.SoldiersTab);
        Assert.Empty(plain.DepotSoldiers);
    }

    // ── the catapult box (item 5) ─────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f, "100%")]
    [InlineData(0.5f, "50%")]
    [InlineData(0.57f, "56%")]  // ratio × 100.0 in double: 56.99999928… truncated
    public void CatapultHealthPercentIsTruncatedInDouble(float ratio, string text) => Assert.Equal(text, InfoBoxCatapult.HealthPercent(ratio));

    [Fact]
    public void ProductivityPercentIsTruncatedInFloat() =>
        // the production box stores ratio × 100 as a float first (S 00635d35): 0.57f gives 57.0f
        Assert.Equal("57%", InfoBoxContent.ProductivityPercent(0.57f));

    [Fact]
    public void CatapultBoxShowsHealthStonesWorkerAndNoTargetYet()
    {
        if (Open() is not var (world, _)) return;
        var catapult = Finished(world, "catapultBav", new MapPos(30, 30));
        Assert.Equal(SelectionKind.Catapult, SelectionRules.BuildingKind(world, 0, (IBuildingView)catapult));
        var content = BaseSelection.Read<CatapultBoxPart>(world, SelectionKind.Catapult, new SelectionTarget(GameSelection.Building, catapult.Id));
        Assert.Equal(catapult.Definition.Name, content.Headline);
        var c = Assert.IsType<CatapultBoxContent>(content.Content);
        Assert.Equal(1f, c.Health);
        Assert.False(c.TargetInMap);
        Assert.Equal(EntityId.None, c.TargetBuilding);
        // the stones: the open requests in filing order (nothing delivered), unsorted
        Assert.Equal(((IBuildingView)catapult).Requests.Select(r => r.Good), c.Stones.Select(s => s.Good));
        Assert.Equal(catapult.Definition.Production.Worker?.Entry, content.Worker?.Good);
    }

    // ── the slots (item 8) ────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(SelectionKind.Flag, "listGoods", 12)]                      // S 00638850
    [InlineData(SelectionKind.Construction, "listMaterial", 12)]           // S 00639210 at 0063974b
    [InlineData(SelectionKind.Production, "entryGoods", 12)]               // S 00635710
    [InlineData(SelectionKind.Mine, "entryGoods", 12)]
    [InlineData(SelectionKind.Depot, "goods", 22)]                         // S 00633460
    [InlineData(SelectionKind.Depot, "soldiers0", 3)]
    [InlineData(SelectionKind.Depot, "soldiers1", 3)]
    [InlineData(SelectionKind.Catapult, "stones", 12)]                     // S 00632500; the layout's count="4" follows
    [InlineData(SelectionKind.SacrificeRunning, "goods", 3)]               // S 006369e0 at 00636cab
    public void GoodListsHaveTheOriginalsButtonCounts(string kind, string member, int buttons)
    {
        var m = Assert.Single(BaseSelection.Box(kind).Members, x => x.Name == member);
        Assert.Equal(InfoBoxView.GoodListKind, m.Kind);
        Assert.Equal(buttons, m.Items);
    }

    [Fact]
    public void LayoutCountsAndRowsGiveTheConstructionSixByTwoAndTheCatapultFour()
    {
        var path = MatchKit.Conversion is { } conv ? Path.Combine(conv, "data", UiLayout.IngameFile) : null;
        if (path is null || !File.Exists(path)) return;
        var selection = XDocument.Load(path).Root!.Element("selection")!;
        var material = selection.Element("infoboxConstruction")!.Element("listMaterial")!;
        Assert.Null(material.Attribute("count"));
        Assert.Equal("6", (string?)material.Attribute("itemsPerLine"));                      // 12 buttons → 6 × 2
        Assert.Equal("4", (string?)selection.Element("infoboxCatapult")!.Element("stones")!.Attribute("count"));
        Assert.Equal("11", (string?)selection.Element("infoboxDepot")!.Element("goods")!.Attribute("itemsPerLine"));  // 22 → 11 × 2
    }

    // ── the boxes closing (ResetAndRefresh) ───────────────────────────────────────────────────────────────────

    [Fact]
    public void AFinishedSiteSwitchesToItsBuildingsBox()
    {
        if (Open() is not var (world, selection)) return;
        Assert.True(world.Execute(new PlaceBuilding(Entry(BaseKinds.Building, "woodCutter").OriginalId!.Value, 51, 60), 0).Accepted);
        Assert.True(selection.SelectAt(new MapPos(51, 60)));
        Assert.Equal(SelectionKind.Construction, selection.Kind);
        var target = selection.Target;
        selection.Update();
        Assert.Equal(SelectionKind.Construction, selection.Kind);       // work left: the box stays
        var site = world.System<VillageSystem>().BuildingAt(new MapPos(51, 60))!;
        site.Construction.RemainingA = 0f;
        site.Construction.RemainingB = 0f;
        selection.Update();
        // InfoBoxConstruction::Update S 006397e0 → ResetAndRefresh(0): the game's selection kept, its new kind set
        Assert.Equal(target, selection.Target);
        Assert.Equal(SelectionRules.BuildingKind(world, 0, (IBuildingView)site), selection.Kind);
        Assert.NotEqual(SelectionKind.Construction, selection.Kind);
    }

    [Fact]
    public void ConstructionProgressHalvesTheTwoRemainingFractions()
    {
        Assert.Equal(0f, InfoBoxContent.ProgressOf(1f, 1f));
        Assert.Equal(0.5f, InfoBoxContent.ProgressOf(0f, 1f));
        Assert.Equal(1f, InfoBoxContent.ProgressOf(0f, 0f));
        if (Open() is not var (world, _)) return;
        var site = world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], Entry(BaseKinds.Building, "woodCutter"), new MapPos(30, 30));
        site.Construction.RemainingB = 0f;
        site.Construction.RemainingA = 0.5f;
        Assert.Equal(0.75f, InfoBoxContent.ConstructionProgress(world, (IBuildingView)site));
    }

    // ── the per-frame read (no content record per frame) ──────────────────────────────────────────────────────────

    [Fact]
    public void AnOpenBoxReadsItsContentIntoItsOwnBuffers()
    {
        if (Open() is not var (world, selection)) return;
        Assert.True(selection.SelectAt(new MapPos(46, 55)));
        var flag = selection.Target;
        Assert.True(selection.SelectAt(new MapPos(46, 56)));
        var castle = selection.Target;
        foreach (var (box, target) in new[] { (SelectionKind.Flag, flag), (SelectionKind.BuildingDefault, castle) })
        {
            var part = BaseSelection.Read<InfoBoxPart>(world, box, target);
            for (int i = 0; i < 10; i++) part.Update(world, target, 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) part.Update(world, target, 0);
            // what is left is the views' own reads (a flag's or a building's lookup and the flag's stacks): [TODO] those of the
            // building and street net views allocate per call
            Assert.True((GC.GetAllocatedBytesForCurrentThread() - before) / 100 <= 128, $"{box}: {(GC.GetAllocatedBytesForCurrentThread() - before) / 100} bytes per frame");
        }
    }
}
