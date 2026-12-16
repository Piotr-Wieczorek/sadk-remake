using Core.Game;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// core.game's fixes of four bugs of the original (docs/known-bugs.md "Bugs of the original that core.game fixes"): the place
/// command's checks (S 00781980), the pattern flush's rectangle (S 006730e0), the promotion's first level (S 00569970) and the
/// strike's blocking chance (S 007798d0). Each is core.game's own rule, always on; the former <c>Original…</c> names stay one
/// release as obsolete subclasses that register nothing.
/// </summary>
public sealed class CoreGameFixesTests
{
    static (RegistryEntry Entry, BuildingDef Def) FirstOf(TribeDef tribe, Func<RegistryEntry, BuildingDef, bool> pick)
    {
        foreach (var r in tribe.Buildings)
            if (r.Entry is { Definition: BuildingDef b } e && pick(e, b))
                return (e, b);
        throw new InvalidOperationException("no such building type in the tribe");
    }

    [Fact]
    public void ThePlacementTakesOnlyWhatTheBuildMenuOffers()
    {
        if (!MatchKit.Available) return;
        var bavarians = (TribeDef)MatchKit.Registry.Get("tribe", "bavarians").Definition!;
        var scots = MatchKit.Registry.Get<TribeDef>("tribe", "scots");
        var (menuEntry, menuType) = FirstOf(bavarians, (_, b) => b.Construction.ConstructionTime > 0 && b.Size != 0);
        var (castleEntry, castleType) = FirstOf(bavarians, (_, b) => b.Construction.ConstructionTime <= 0);
        var (scottishEntry, scottishType) = FirstOf(scots, (e, b) => b.Construction.ConstructionTime > 0 && b.Size != 0
            && !bavarians.Buildings.Any(r => r.Entry?.Id == e.Id));

        var rule = new CoreGamePlaceBuilding();
        var offered = new PlaceBuildingQuery(0, menuEntry, menuType, bavarians, false);
        Assert.True(rule.Allows(offered));
        Assert.False(rule.Allows(offered with { Locked = true }));
        Assert.False(rule.Allows(offered with { Tribe = null }));
        Assert.False(rule.Allows(new PlaceBuildingQuery(0, castleEntry, castleType, bavarians, false)));
        Assert.False(rule.Allows(new PlaceBuildingQuery(0, scottishEntry, scottishType, bavarians, false)));
    }

    /// <summary>
    /// <c>HandlePlaceBuilding</c> S 00781980's validation: core.game refuses a castle type before the site check (the original
    /// lets it through, and a castle placed by command completes at once), and lets a type of the build menu through to the
    /// site check.
    /// </summary>
    [Fact]
    public void ACastlePlacedByCommandIsRefused()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var tribe = (TribeDef)world.System<PlayerTable>()[0].Tribe!.Definition!;
        var (castle, _) = FirstOf(tribe, (_, b) => b.Construction.ConstructionTime <= 0 && b.Size != 0);
        var (offered, _) = FirstOf(tribe, (_, b) => b.Construction.ConstructionTime > 0 && b.Size != 0);
        var ctx = new CommandContext(world, 0);
        // the map's corner takes no building
        Assert.Equal("not-allowed", new PlaceBuilding(castle.Id, 0, 0).Validate(ctx).Reason);
        Assert.Equal("cannot-place", new PlaceBuilding(offered.Id, 0, 0).Validate(ctx).Reason);
    }

    [Theory]
    [InlineData(2, 1, 3, 3, 0, 0, 7, 7)]
    [InlineData(70, 70, 79, 79, 66, 66, 79, 79)]
    [InlineData(40, 40, 40, 40, 36, 36, 44, 44)]
    public void ThePatternFlushGrowsTheRectangleOnEverySide(int x0, int y0, int x1, int y1, int ex0, int ey0, int ex1, int ey1) =>
        Assert.Equal(new GridRect(ex0, ey0, ex1, ey1),
            new CoreGamePatternFlush().ConstructionRect(new PatternFlushQuery(new GridRect(x0, y0, x1, y1), 80, 80)));

    [Fact]
    public void ThePromotionStartsAtLevelOne() => Assert.Equal(1, new CoreGameSoldierUpgrade().FirstLevel(new SoldierUpgradeQuery(0, 0)));

    /// <summary>
    /// <c>VillageSoldierUpgrade_Finish</c> S 00569970 with a level-0 soldier, a weapon and a drink in the output stock and the coin
    /// in the input stock: core.game promotes the soldier with the coin to level 1 (the original makes a level-0 soldier from the
    /// weapon and the drink and leaves the coin in the output stock).
    /// </summary>
    [Fact]
    public void APromotionWithWeaponsInTheOutputStockRaisesTheSoldier()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var config = village.MilitaryConfig;
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        var level0 = SoldierTable.GetSoldier(config, tribe, 0, 0)!.Entry!;
        var level1 = SoldierTable.GetSoldier(config, tribe, 0, 1)!.Entry!;
        var training = new SoldierTraining(castle, config, tribe);
        var coin = GoodLists.GoodOf(training.Upgrade.Cost[0])!;
        castle.InputStock.Clear();
        castle.OutputStock.Clear();
        castle.InputStock.AddOne(coin);
        castle.OutputStock.AddOne(level0);
        castle.OutputStock.AddList(((GoodDef)level0.Definition!).Costs);

        training.StartNext(tribe, default);
        Assert.True(training.Upgrade.Active);
        var made = new List<RegistryEntry>();
        training.Finish(tribe, village.SoldierUpgradeRule, new OriginalPromotionOrder(), made.Add);

        Assert.Equal(new[] { level1 }, made);
        Assert.Equal(0, castle.OutputStock.GetCount(level0));
        Assert.Equal(1, castle.OutputStock.GetCount(level1));
        Assert.Equal(0, castle.OutputStock.GetCount(coin));
        Assert.True(castle.OutputStock.HasAll(((GoodDef)level0.Definition!).Costs));
    }

    /// <summary>
    /// <c>village.levelPlot</c>: every large type levels its anchor's neighbours, the large military ones (0x44) too, where the
    /// original tests the size mask for exactly 4 (S 00567f70); no other size does.
    /// </summary>
    [Theory]
    [InlineData(4, true)]
    [InlineData(0x44, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(0x10, false)]
    [InlineData(0x42, false)]
    public void EveryLargeTypeLevelsItsNeighbours(int size, bool levels) =>
        Assert.Equal(levels, new CoreGameLevelPlot().LevelsNeighbours(new LevelPlotQuery(new MapPos(10, 10), null!, new BuildingDef { Size = size })));

    /// <summary>
    /// A fortress placed on a slope has its anchor's six neighbour cells at the anchor's height, as a farm's: the original
    /// levelled only the anchor's disk for it.
    /// </summary>
    [Fact]
    public void AFortressOnASlopeLevelsItsNeighbours()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var ground = world.System<MapSystem>();
        var fortress = world.Registry!.Get(BaseKinds.Building, "fortressBav");
        var def = (BuildingDef)fortress.Definition!;
        // the steepest legal site of player 0's start territory whose neighbours lie at different heights
        MapPos? site = null;
        int steepest = -1;
        for (int y = 0; y < ground.Height; y++)
            for (int x = 0; x < ground.Width; x++)
            {
                var c = new MapPos(x, y);
                if (ground.TerritoryAt(c) != 0 || !ground.Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
                int lo = int.MaxValue, hi = int.MinValue;
                for (int dir = 0; dir < 6; dir++)
                {
                    int h = ground.SampleHeight(HexGrid.Step(c, dir));
                    lo = Math.Min(lo, h);
                    hi = Math.Max(hi, h);
                }
                if (hi - lo > steepest) { steepest = hi - lo; site = c; }
            }
        Assert.NotNull(site);
        Assert.True(steepest > 0);
        world.MapBatch.Begin();
        world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], fortress, site.Value);
        world.MapBatch.End();
        int anchor = ground.SampleHeight(site.Value);
        for (int dir = 0; dir < 6; dir++)
            Assert.Equal(anchor, ground.SampleHeight(HexGrid.Step(site.Value, dir)));
    }

    [Fact]
    public void TheStrikeTakesTheDefendersBlockingChance()
    {
        var strike = CoreGameStrike.Instance;
        // a level-0 striker (2) against a level-2 defender (6), standing and moving, sword and bow
        foreach (bool moving in new[] { false, true })
            foreach (bool ranged in new[] { false, true })
                Assert.Equal(StrikeRules.HitThreshold(6, moving, ranged, 0.9f), strike.HitThreshold(new HitThresholdQuery(0, 2, 6, moving, ranged, 0.9f)));
    }

    [Fact]
    public void AMatchRunsCoreGamesFixedRules()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        Assert.IsType<CoreGamePlaceBuilding>(world.System<VillageSystem>().PlaceRule);
        Assert.IsType<CoreGameLevelPlot>(world.System<VillageSystem>().LevelPlotRule);
        Assert.IsType<CoreGamePatternFlush>(world.System<ResourceSystem>().PatternFlush);
        Assert.IsType<CoreGameSoldierUpgrade>(world.System<VillageSystem>().SoldierUpgradeRule);
        Assert.IsType<CoreGameStreetSplit>(world.System<StreetNetSystem>().StreetSplit);
        Assert.True(world.Rules.TryGet<IStrikeRule>(out var strike));
        Assert.IsType<CoreGameStrike>(strike);
        Assert.False(world.Rules.Layered);
    }

#pragma warning disable SADK0002 // the former names, tested as such
    /// <summary>
    /// The former names of the fixed rules (SADK0002, removed in 0.4): a mod's class that derives from one gets the fixed rule,
    /// and the former name registers no rule of its own.
    /// </summary>
    [Fact]
    public void TheFormerNamesAreTheFixedRulesAndRegisterNothing()
    {
        foreach (var (former, fixedRule) in new[]
                 {
                     (typeof(OriginalPlaceBuilding), typeof(CoreGamePlaceBuilding)), (typeof(OriginalPatternFlush), typeof(CoreGamePatternFlush)),
                     (typeof(OriginalSoldierUpgrade), typeof(CoreGameSoldierUpgrade)), (typeof(OriginalStreetSplit), typeof(CoreGameStreetSplit)),
                 })
        {
            Assert.True(former.IsSubclassOf(fixedRule));
            Assert.False(former.IsDefined(typeof(RuleAttribute), false));
            Assert.Equal("SADK0002", former.GetCustomAttributes(typeof(ObsoleteAttribute), false).Cast<ObsoleteAttribute>().Single().DiagnosticId);
        }
        Assert.Equal(1, new OriginalSoldierUpgrade().FirstLevel(new SoldierUpgradeQuery(0, 0)));
    }
#pragma warning restore SADK0002
}
