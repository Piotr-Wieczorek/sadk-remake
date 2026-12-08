using Core.Game;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The refined mod's fixes of four original bugs that faithful mode keeps (docs/known-bugs.md): the place command's checks
/// (S 00781980), the pattern flush's rectangle (S 006730e0), the promotion's first level (S 00569970) and the strike's blocking
/// chance (S 007798d0). Each is a rule over core.game's: a match with refined runs it, a match without runs the original's, and
/// a mod's rule below it keeps its change.
/// </summary>
public sealed class RefinedFixesTests
{
    // a mod below that refuses everything, allows nothing, starts the promotion at level 2, takes no extra cells
    sealed class RefuseAll : IPlaceBuildingRule
    {
        public bool Allows(in PlaceBuildingQuery query) => false;
    }

    sealed class FromLevelTwo : ISoldierUpgradeRule
    {
        public int FirstLevel(in SoldierUpgradeQuery query) => 2;
    }

    sealed class DirtyOnly : IPatternFlushRule
    {
        public GridRect ConstructionRect(in PatternFlushQuery query) => query.Dirty;
    }

    static (RegistryEntry Entry, BuildingDef Def) FirstOf(TribeDef tribe, Func<RegistryEntry, BuildingDef, bool> pick)
    {
        foreach (var r in tribe.Buildings)
            if (r.Entry is { Definition: BuildingDef b } e && pick(e, b))
                return (e, b);
        throw new InvalidOperationException("no such building type in the tribe");
    }

    [Fact]
    public void RefinedPlacementTakesOnlyWhatTheBuildMenuOffers()
    {
        if (!MatchKit.Available) return;
        var bavarians = (TribeDef)MatchKit.Registry.Get("tribe", "bavarians").Definition!;
        var scots = MatchKit.Registry.Get<TribeDef>("tribe", "scots");
        var (menuEntry, menuType) = FirstOf(bavarians, (_, b) => b.Construction.ConstructionTime > 0 && b.Size != 0);
        var (castleEntry, castleType) = FirstOf(bavarians, (_, b) => b.Construction.ConstructionTime <= 0);
        var (scottishEntry, scottishType) = FirstOf(scots, (e, b) => b.Construction.ConstructionTime > 0 && b.Size != 0
            && !bavarians.Buildings.Any(r => r.Entry?.Id == e.Id));

        var refined = new Refined.PlaceOnlyWhatTheMenuOffers(new OriginalPlaceBuilding());
        var offered = new PlaceBuildingQuery(0, menuEntry, menuType, bavarians, false);
        Assert.True(refined.Allows(offered));
        Assert.False(refined.Allows(offered with { Locked = true }));
        Assert.False(refined.Allows(offered with { Tribe = null }));
        Assert.False(refined.Allows(new PlaceBuildingQuery(0, castleEntry, castleType, bavarians, false)));
        Assert.False(refined.Allows(new PlaceBuildingQuery(0, scottishEntry, scottishType, bavarians, false)));
        // the original allows all of them; a mod below that refuses keeps refusing
        var original = new OriginalPlaceBuilding();
        Assert.True(original.Allows(offered with { Locked = true }));
        Assert.True(original.Allows(new PlaceBuildingQuery(0, castleEntry, castleType, bavarians, false)));
        Assert.False(new Refined.PlaceOnlyWhatTheMenuOffers(new RefuseAll()).Allows(offered));
    }

    /// <summary>
    /// <c>HandlePlaceBuilding</c> S 00781980's validation: core.game lets a castle type through to the site check (a cell where it
    /// cannot stand is refused there, as any type); refined refuses it before, and lets a type of the build menu through to the
    /// site check.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACastlePlacedByCommand(bool refined)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = refined ? MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.RefinedCatalog()) : MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var tribe = (TribeDef)world.System<PlayerTable>()[0].Tribe!.Definition!;
        var (castle, _) = FirstOf(tribe, (_, b) => b.Construction.ConstructionTime <= 0 && b.Size != 0);
        var (offered, _) = FirstOf(tribe, (_, b) => b.Construction.ConstructionTime > 0 && b.Size != 0);
        var ctx = new CommandContext(world, 0);
        // the map's corner takes no building
        Assert.Equal(refined ? "not-allowed" : "cannot-place", new PlaceBuilding(castle.Id, 0, 0).Validate(ctx).Reason);
        Assert.Equal("cannot-place", new PlaceBuilding(offered.Id, 0, 0).Validate(ctx).Reason);
    }

    [Theory]
    [InlineData(2, 1, 3, 3, 0, 0, 7, 7)]
    [InlineData(70, 70, 79, 79, 66, 66, 79, 79)]
    [InlineData(40, 40, 40, 40, 36, 36, 44, 44)]
    public void RefinedPatternFlushGrowsTheRectangleBothWays(int x0, int y0, int x1, int y1, int ex0, int ey0, int ex1, int ey1)
    {
        var q = new PatternFlushQuery(new GridRect(x0, y0, x1, y1), 80, 80);
        Assert.Equal(new GridRect(ex0, ey0, ex1, ey1), new Refined.PatternFlushBothWays(new OriginalPatternFlush()).ConstructionRect(q));
        // over a mod below that keeps the changed cells only, the far side still grows
        Assert.Equal(new GridRect(x0, y0, Math.Min(x1 + 4, 79), Math.Min(y1 + 4, 79)),
            new Refined.PatternFlushBothWays(new DirtyOnly()).ConstructionRect(q));
    }

    [Fact]
    public void RefinedPromotionStartsAtLevelOneAndKeepsAHigherStartBelow()
    {
        var q = new SoldierUpgradeQuery(0, 0);
        Assert.Equal(0, new OriginalSoldierUpgrade().FirstLevel(q));
        Assert.Equal(1, new Refined.PromoteOnlySoldiers(new OriginalSoldierUpgrade()).FirstLevel(q));
        Assert.Equal(2, new Refined.PromoteOnlySoldiers(new FromLevelTwo()).FirstLevel(q));
    }

    /// <summary>
    /// <c>VillageSoldierUpgrade_Finish</c> S 00569970 with a level-0 soldier, a weapon and a drink in the output stock and the coin
    /// in the input stock: the original makes a level-0 soldier from the weapon and the drink and leaves the coin in the output
    /// stock; refined promotes the soldier with the coin to level 1.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APromotionWithWeaponsInTheOutputStock(bool refined)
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
        ISoldierUpgradeRule rule = refined ? new Refined.PromoteOnlySoldiers(new OriginalSoldierUpgrade()) : new OriginalSoldierUpgrade();
        var made = new List<RegistryEntry>();
        training.Finish(tribe, rule, new OriginalPromotionOrder(), made.Add);

        if (refined)
        {
            Assert.Equal(new[] { level1 }, made);
            Assert.Equal(0, castle.OutputStock.GetCount(level0));
            Assert.Equal(1, castle.OutputStock.GetCount(level1));
            Assert.Equal(0, castle.OutputStock.GetCount(coin));
            Assert.True(castle.OutputStock.HasAll(((GoodDef)level0.Definition!).Costs));
        }
        else
        {
            Assert.Equal(new[] { level0 }, made);
            Assert.Equal(2, castle.OutputStock.GetCount(level0));
            Assert.Equal(0, castle.OutputStock.GetCount(level1));
            Assert.Equal(1, castle.OutputStock.GetCount(coin));
        }
    }

    [Fact]
    public void RefinedStrikeTakesTheDefendersBlockingChance()
    {
        var original = OriginalStrike.Instance;
        var fixedStrike = new Refined.DefenderBlocks(original);
        // a level-0 striker (2) against a level-2 defender (6), standing and moving, sword and bow
        foreach (bool moving in new[] { false, true })
            foreach (bool ranged in new[] { false, true })
            {
                var q = new HitThresholdQuery(0, 2, 6, moving, ranged, 0.9f);
                Assert.Equal(StrikeRules.HitThreshold(2, moving, ranged, 0.9f), original.HitThreshold(q));
                Assert.Equal(StrikeRules.HitThreshold(6, moving, ranged, 0.9f), fixedStrike.HitThreshold(q));
            }
        var value = new StrikeValueQuery(0, 7, 1f, false, 0);
        var damage = new DamageQuery(0, 1, 7, 3);
        Assert.Equal(original.StrikeValue(value), fixedStrike.StrikeValue(value));
        Assert.Equal(original.Damage(damage), fixedStrike.Damage(damage));
    }

    [Fact]
    public void ARefinedMatchRunsTheFourFixesAndOneWithoutRunsTheOriginals()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var plain = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        Assert.IsType<OriginalPlaceBuilding>(plain.System<VillageSystem>().PlaceRule);
        Assert.IsType<OriginalPatternFlush>(plain.System<ResourceSystem>().PatternFlush);
        Assert.IsType<OriginalSoldierUpgrade>(plain.System<VillageSystem>().SoldierUpgradeRule);
        Assert.True(plain.Rules.TryGet<IStrikeRule>(out var plainStrike));
        Assert.IsType<OriginalStrike>(plainStrike);

        var refined = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.RefinedCatalog());
        Assert.IsType<Refined.PlaceOnlyWhatTheMenuOffers>(refined.System<VillageSystem>().PlaceRule);
        Assert.IsType<Refined.PatternFlushBothWays>(refined.System<ResourceSystem>().PatternFlush);
        Assert.IsType<Refined.PromoteOnlySoldiers>(refined.System<VillageSystem>().SoldierUpgradeRule);
        Assert.True(refined.Rules.TryGet<IStrikeRule>(out var refinedStrike));
        Assert.IsType<Refined.DefenderBlocks>(refinedStrike);

        var off = MatchKit.Build(map, MatchKit.WithoutComputers(map),
            MatchKit.RefinedCatalog(MatchKit.RefinedFixesOff));
        Assert.IsType<OriginalPlaceBuilding>(off.System<VillageSystem>().PlaceRule);
        Assert.IsType<OriginalPatternFlush>(off.System<ResourceSystem>().PatternFlush);
        Assert.IsType<OriginalSoldierUpgrade>(off.System<VillageSystem>().SoldierUpgradeRule);
        Assert.False(off.Rules.Layered);
    }
}
