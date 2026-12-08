using Core.Game;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The barracks' surface of the mod-surface plan, round 1 (mod-surface.md §4.1 M1–M3): the rule <c>military.promotionOrder</c>
/// over <c>VillageSoldierUpgrade_Finish</c> S 00569970 with the test mod <c>tests/TestMods/HighestFirstMod</c>, the training
/// operations (<c>SetGoodIdAndEnable</c> S 00569c70, the switches S 00566db0 / S 00566dd0) and the events
/// <see cref="SoldierTrained"/> (S 00569d10) and <see cref="SoldierPromoted"/> (S 00569970). The barracks is player 0's castle
/// on MP_2P_steinfjord with a training made anew (<see cref="VillageSystem.CreateTraining"/>: every part on), so its stocks
/// hold only what a test puts there.
/// </summary>
public sealed class PromotionOrderTests
{
    /// <summary>
    /// A <c>military.promotionOrder</c> that answers the given levels whatever it is asked.
    /// </summary>
    sealed class Answers(IReadOnlyList<int> levels) : IPromotionOrderRule
    {
        public IReadOnlyList<int> Levels(in PromotionOrderQuery query) => levels;
    }

    /// <summary>
    /// The simulation of core.game with the HighestFirst mod (its switch as given) and, when <paramref name="refinedPromotion"/>
    /// is set, the refined mod with only its promotion fix, on or off.
    /// </summary>
    static SimulationCatalog Catalog(bool highestFirst, bool? refinedPromotion = null)
    {
        var values = new ModSettings();
        var sources = new List<SimulationSource> { SimKit.CoreGame };
        var settings = new List<(string, string)>();
        if (refinedPromotion is { } refined)
        {
            values.Declare("refined", new Refined.RefinedSettings());
            sources.Add(SimKit.Refined);
            settings.AddRange(MatchKit.RefinedFixesOff.Select(s => ($"refined.{s.Name}", s.Name == Refined.RefinedSettings.SoldierPromotion ? (refined ? "true" : "false") : s.Value)));
        }
        values.Declare("highestfirst", new HighestFirst.HighestFirstSettings());
        sources.Add(new SimulationSource("highestfirst", new[] { typeof(HighestFirst.HighestFirstMod).Assembly }));
        settings.Add(($"highestfirst.{HighestFirst.HighestFirstSettings.Switch}", highestFirst ? "true" : "false"));
        values.SetValues(settings);
        var c = SimulationCatalog.Build(sources, values);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    sealed record Barracks(World World, VillageSystem Village, Building Castle, RegistryEntry Tribe, RegistryEntry Coin)
    {
        public RegistryEntry Soldier(int kind, int level) => SoldierTable.GetSoldier(Village.MilitaryConfig, Tribe, kind, level)!.Entry!;

        public int Output(RegistryEntry good) => Castle.OutputStock.GetCount(good);
    }

    /// <summary>
    /// Player 0's castle with a training made anew and both stocks empty, the world's events taken.
    /// </summary>
    static Barracks? Castle(SimulationCatalog? catalog = null)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        village.CreateTraining(castle, world.System<PlayerTable>()[0]);
        castle.InputStock.Clear();
        castle.OutputStock.Clear();
        world.TakeEvents();
        var training = castle.Training!;
        return new Barracks(world, village, castle, world.System<PlayerTable>()[0].Tribe!, GoodLists.GoodOf(training.Upgrade.Cost[0])!);
    }

    /// <summary>
    /// A cycle of the castle's training as the village runs it: started (a promotion that can start becomes due), finished.
    /// </summary>
    static SimEvent[] Cycle(Barracks b)
    {
        b.Village.StartTraining(b.Castle);
        b.Village.FinishTraining(b.Castle);
        return b.World.TakeEvents();
    }

    [Fact]
    public void TheBaseOrderIsTheOriginalsAscendingScan()
    {
        var rule = new OriginalPromotionOrder();
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, rule.Levels(new PromotionOrderQuery(0, 0, 0, 4)));
        Assert.Equal(new[] { 1, 2, 3, 4 }, rule.Levels(new PromotionOrderQuery(0, 1, 1, 4)));
        Assert.Empty(rule.Levels(new PromotionOrderQuery(0, 0, 0, -1)));
        Assert.Empty(rule.Levels(new PromotionOrderQuery(0, 0, 3, 2)));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, SoldierUpgrade.LevelsTried(rule, new PromotionOrderQuery(0, 0, 0, 4)));
    }

    /// <summary>
    /// <see cref="SoldierUpgrade.LevelsTried"/>: the answer's levels inside <c>FirstLevel .. TopLevel</c> in its order and once,
    /// then the levels it left out, ascending; levels outside the range and repeats are passed over, so every level of the
    /// range is tried exactly once.
    /// </summary>
    [Theory]
    [InlineData(new int[0], 0, 4, new[] { 0, 1, 2, 3, 4 })]
    [InlineData(new[] { 4, 3, 2, 1, 0 }, 0, 4, new[] { 4, 3, 2, 1, 0 })]
    [InlineData(new[] { 2 }, 0, 4, new[] { 2, 0, 1, 3, 4 })]
    [InlineData(new[] { 3, 3, 1, 3 }, 1, 4, new[] { 3, 1, 2, 4 })]
    [InlineData(new[] { 7, -1, 0, 9, 2, 2 }, 1, 4, new[] { 2, 1, 3, 4 })]
    [InlineData(new[] { 5, 0 }, 1, 4, new[] { 1, 2, 3, 4 })]
    [InlineData(new[] { 1, 2 }, 2, 1, new int[0])]
    [InlineData(new[] { 0 }, 0, -1, new int[0])]
    public void AnAnswerChangesOnlyTheOrderOfTheRange(int[] answer, int first, int top, int[] tried)
    {
        Assert.Equal(tried, SoldierUpgrade.LevelsTried(new Answers(answer), new PromotionOrderQuery(0, 0, first, top)));
    }

    [Fact]
    public void ANullAnswerIsTheRangeAscending()
    {
        Assert.Equal(new[] { 1, 2, 3, 4 }, SoldierUpgrade.LevelsTried(new Answers(null!), new PromotionOrderQuery(0, 0, 1, 4)));
    }

    [Fact]
    public void TheHighestFirstLayerReversesTheOrderBelow()
    {
        var q = new PromotionOrderQuery(0, 0, 1, 4);
        Assert.Equal(new[] { 4, 3, 2, 1 }, new HighestFirst.HighestFirst(new OriginalPromotionOrder()).Levels(q));
        Assert.Equal(new[] { 1, 3, 2 }, new HighestFirst.HighestFirst(new Answers(new[] { 2, 3, 1 })).Levels(q));
    }

    /// <summary>
    /// A match without the mod runs core.game's rule; one with the mod runs its layer while its match setting is on, and the
    /// rule below while it is off (no layer: the match's rules stay the base game's).
    /// </summary>
    [Fact]
    public void AMatchRunsTheLayerOnlyWithItsSettingOn()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        Assert.IsType<OriginalPromotionOrder>(MatchKit.Build(map, MatchKit.WithoutComputers(map)).System<VillageSystem>().PromotionOrderRule);
        var on = MatchKit.Build(map, MatchKit.WithoutComputers(map), Catalog(highestFirst: true));
        Assert.IsType<HighestFirst.HighestFirst>(on.System<VillageSystem>().PromotionOrderRule);
        Assert.True(on.Rules.Layered);
        var off = MatchKit.Build(map, MatchKit.WithoutComputers(map), Catalog(highestFirst: false));
        Assert.IsType<OriginalPromotionOrder>(off.System<VillageSystem>().PromotionOrderRule);
        Assert.False(off.Rules.Layered);
    }

    /// <summary>
    /// A level-0 sword and a sword one level below the top in the output stock (the base data's swords have the levels 0..2,
    /// so a level 1), the coin in the input stock: the original raises the level 0 to 1 (the first level from 0 up that the
    /// stock pays); with HighestFirst on the higher sword rises to the top level. Either way the coin is spent and the
    /// promotion is announced with the soldier that rose.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HighestFirstRaisesTheHighestSoldierThatCanRise(bool on)
    {
        if (Castle(Catalog(highestFirst: on)) is not { } b) return;
        int top = SoldierTable.GetMaxSoldierLevel(b.Village.MilitaryConfig, b.Tribe, 0);
        Assert.True(top >= 2, "the tribe's swords have fewer than three levels");
        b.Castle.InputStock.AddOne(b.Coin);
        b.Castle.OutputStock.AddOne(b.Soldier(0, 0));
        b.Castle.OutputStock.AddOne(b.Soldier(0, top - 1));

        var events = Cycle(b);

        var (from, to) = on ? (b.Soldier(0, top - 1), b.Soldier(0, top)) : (b.Soldier(0, 0), b.Soldier(0, 1));
        Assert.Equal(new SoldierPromoted(b.Castle.Id, 0, from, to), Assert.Single(events.OfType<SoldierPromoted>()));
        // the swords per level afterwards: the one that rose is gone, the other stays, the new one is there
        var swords = new int[top + 1];
        if (on) (swords[0], swords[top]) = (1, 1);
        else
        {
            swords[1]++;
            swords[top - 1]++;
        }
        Assert.Equal(swords, Enumerable.Range(0, top + 1).Select(level => b.Output(b.Soldier(0, level))).ToArray());
        Assert.Equal(0, b.Output(b.Coin));
        Assert.Equal(0, b.Castle.InputStock.GetCount(b.Coin));
        Assert.False(b.Castle.Training!.Upgrade.Active);
        Assert.Empty(events.OfType<SoldierTrained>());
    }

    /// <summary>
    /// A bow at level 0 and a sword's weapon and drink in the output stock, the coin in the input stock. The original's search
    /// starts at level 0, so under HighestFirst too (the top level down to 0) the sword's try makes a level-0 sword from the weapon and
    /// the drink ([original-bug] S 00569970). Refined's <c>PromoteOnlySoldiers</c> starts at level 1, which the reversed order
    /// keeps: the sword's try finds nothing, the bow's raises the bow to level 1, and no sword is made.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefinedPromotionStillHoldsUnderHighestFirst(bool refined)
    {
        if (Castle(Catalog(highestFirst: true, refinedPromotion: refined)) is not { } b) return;
        Assert.IsType<HighestFirst.HighestFirst>(b.Village.PromotionOrderRule);
        Assert.IsType(refined ? typeof(Refined.PromoteOnlySoldiers) : typeof(OriginalSoldierUpgrade), b.Village.SoldierUpgradeRule);
        var sword0Costs = ((GoodDef)b.Soldier(0, 0).Definition!).Costs;
        b.Castle.InputStock.AddOne(b.Coin);
        b.Castle.OutputStock.AddOne(b.Soldier(1, 0));
        b.Castle.OutputStock.AddList(sword0Costs);

        var promoted = Assert.Single(Cycle(b).OfType<SoldierPromoted>());

        if (refined)
        {
            Assert.Equal(new SoldierPromoted(b.Castle.Id, 0, b.Soldier(1, 0), b.Soldier(1, 1)), promoted);
            Assert.Equal(0, b.Output(b.Soldier(0, 0)));
            Assert.True(b.Castle.OutputStock.HasAll(sword0Costs));
            Assert.Equal(0, b.Output(b.Coin));
        }
        else
        {
            Assert.Equal(new SoldierPromoted(b.Castle.Id, 0, null, b.Soldier(0, 0)), promoted);
            Assert.Equal(1, b.Output(b.Soldier(0, 0)));
            Assert.Equal(1, b.Output(b.Soldier(1, 0)));
            Assert.Equal(1, b.Output(b.Coin));
        }
    }

    /// <summary>
    /// core.game's rules give the original's results over the stocks a barracks meets: for every set of sword levels (0 up to
    /// the tribe's top) in the output stock, with and without a sword's weapon and drink there, and a bow at level 0 or not,
    /// the soldier made is the one the original's scan picks: the kinds 0 then 1, each from level 0 up to its highest, the
    /// first level whose cost the stock (with the coin moved in) pays. Where nothing can rise the promotion never becomes due.
    /// </summary>
    [Fact]
    public void TheBaseRulesPickWhatTheOriginalsScanPicks()
    {
        if (Castle() is not { } b) return;
        var config = b.Village.MilitaryConfig;
        var sword0Costs = ((GoodDef)b.Soldier(0, 0).Definition!).Costs;
        int levels = SoldierTable.GetMaxSoldierLevel(config, b.Tribe, 0) + 1, costsBit = 1 << levels, bowBit = costsBit << 1;
        int due = 0, made = 0;
        for (int mask = 0; mask < bowBit << 1; mask++)
        {
            b.Village.CreateTraining(b.Castle, b.World.System<PlayerTable>()[0]);
            b.Castle.InputStock.Clear();
            b.Castle.OutputStock.Clear();
            for (int level = 0; level < levels; level++)
                if ((mask & (1 << level)) != 0) b.Castle.OutputStock.AddOne(b.Soldier(0, level));
            if ((mask & costsBit) != 0) b.Castle.OutputStock.AddList(sword0Costs);
            if ((mask & bowBit) != 0) b.Castle.OutputStock.AddOne(b.Soldier(1, 0));
            b.Castle.InputStock.AddOne(b.Coin);
            b.World.TakeEvents();
            bool canStart = b.Castle.Training!.Upgrade.CanStart(config, b.Tribe, b.Castle.InputStock, b.Castle.OutputStock, default);

            // the original's scan, over a copy of the output stock with the coin moved in
            var stock = b.Castle.OutputStock.CopyEntries();
            stock.AddOne(b.Coin);
            RegistryEntry? expected = null;
            for (int kind = 0; kind < 2 && expected is null; kind++)
                for (int level = 0; level <= SoldierTable.GetMaxSoldierLevel(config, b.Tribe, kind) && expected is null; level++)
                    if (SoldierTable.GetSoldier(config, b.Tribe, kind, level)?.Entry is { Definition: GoodDef def } soldier && stock.CanAffordCost(def.Costs))
                        expected = soldier;

            var promoted = Cycle(b).OfType<SoldierPromoted>().SingleOrDefault();
            if (!canStart)
            {
                Assert.Null(promoted);
                continue;
            }
            due++;
            Assert.Equal(expected, promoted?.To);
            if (promoted is not null) made++;
        }
        // in the base data every due promotion finds a level: a soldier below the top pays the next level with the coin
        Assert.Equal(due, made);
        Assert.True(due >= bowBit, $"only {due} promotions were due");
    }

    /// <summary>
    /// <see cref="SoldierTraining.SetSlotGood"/>: the slot trains the new good, switched on; its costs are requested and the
    /// old good's costs no part needs any more are no longer; the change is announced; a cycle trains the new good and
    /// announces it (<see cref="SoldierTrained"/>).
    /// </summary>
    [Fact]
    public void ASlotGivenAnotherGoodTrainsIt()
    {
        if (Castle() is not { } b) return;
        var training = b.Castle.Training!;
        var sword0 = b.Soldier(0, 0);
        var sword1 = b.Soldier(0, 1);
        var oldCosts = ((GoodDef)sword0.Definition!).Costs;
        var newCosts = ((GoodDef)sword1.Definition!).Costs;
        training.SetSlotEnabled(0, false);
        b.World.TakeEvents();

        training.SetSlotGood(0, sword1);

        Assert.Same(sword1, training.Slots[0].Good);
        Assert.True(training.Slots[0].Enabled);
        foreach (var entry in newCosts) Assert.True(b.Castle.Requests.CountRequested(GoodLists.GoodOf(entry)!) > 0);
        foreach (var entry in oldCosts)
            if (GoodLists.GoodOf(entry) is { } old && !training.RequiredGoods.HasGood(old))
                Assert.Equal(0, b.Castle.Requests.CountRequested(old));
        var events = b.World.TakeEvents();
        Assert.Contains(new TrainingChanged(b.Castle.Id), events);
        Assert.Contains(new BuildingStockChanged(b.Castle.Id), events);

        // switched on with the old good's costs requested, then given the new good: the old costs no part needs are cancelled
        training.SetSlotGood(0, sword0);
        foreach (var entry in oldCosts) Assert.True(b.Castle.Requests.CountRequested(GoodLists.GoodOf(entry)!) > 0);
        training.SetSlotGood(0, sword1);
        foreach (var entry in oldCosts)
            if (GoodLists.GoodOf(entry) is { } old && !training.RequiredGoods.HasGood(old))
                Assert.Equal(0, b.Castle.Requests.CountRequested(old));

        training.SetUpgradeEnabled(false);
        b.Castle.InputStock.AddList(newCosts);
        b.World.TakeEvents();
        var cycle = Cycle(b);
        Assert.Equal(new SoldierTrained(b.Castle.Id, 0, sword1), Assert.Single(cycle.OfType<SoldierTrained>()));
        Assert.Equal(1, b.Output(sword1));

        Assert.Throws<ArgumentOutOfRangeException>(() => training.SetSlotGood(2, sword1));
        Assert.Throws<ArgumentException>(() => training.SetSlotGood(0, b.Castle.Type!));
    }

    /// <summary>
    /// A slot with its own good trains it and announces it; the training switches' friendly forms switch the parts and
    /// announce it as the commands do.
    /// </summary>
    [Fact]
    public void TrainingIsAnnouncedAndTheSwitchesAreOperations()
    {
        if (Castle() is not { } b) return;
        var sword0 = b.Soldier(0, 0);
        b.Castle.InputStock.AddList(((GoodDef)sword0.Definition!).Costs);
        Assert.Equal(new SoldierTrained(b.Castle.Id, 0, sword0), Assert.Single(Cycle(b).OfType<SoldierTrained>()));

        b.Castle.SetTrainingSlot(1, false);
        Assert.False(b.Castle.Training!.Slots[1].Enabled);
        Assert.Contains(new TrainingChanged(b.Castle.Id), b.World.TakeEvents());
        b.Castle.SetTrainingUpgrade(false);
        Assert.False(b.Castle.Training.Upgrade.Enabled);
        Assert.Contains(new TrainingChanged(b.Castle.Id), b.World.TakeEvents());
        b.Castle.SetTrainingSlot(1, true);
        b.Castle.SetTrainingUpgrade(true);
        Assert.True(b.Castle.Training.Slots[1].Enabled && b.Castle.Training.Upgrade.Enabled);
    }
}
