using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Economy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players' rules of the site and the street (<c>ai.siteScore</c>, <c>ai.streetKind</c>): a mod's layer decides
/// what the computer player of MP_2P_ladybird_isle (slot 1) builds where and which streets it lays, and the match goes on
/// in step through a save and a load.
/// </summary>
public sealed class AiRuleTests
{
    const string Map = "MP_2P_ladybird_isle";

    static World? Match(params Type[] types)
    {
        if (!MatchKit.Available) return null;
        var catalog = types.Length == 0 ? MatchKit.Catalog() : MatchKit.Catalog(SimulationSource.Of("test", types));
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, Map);
        var world = new World(catalog, MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        Assert.NotNull(world.ComputerPlayer(1));
        return world;
    }

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    static string[] TypesOf(World world, int player) =>
        world.System<VillageSystem>().Buildings.Where(b => b.Owner == player).Select(b => b.Definition.Entry!.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// With no site good for a woodcutter the computer player builds none, where the base game's builds one early; it builds
    /// its other types all the same.
    /// </summary>
    [Fact]
    public void AModsSiteScoreKeepsAComputerPlayerFromATypesSites()
    {
        if (Match() is not { } plain || Match(typeof(NoWoodcutterSites)) is not { } world) return;
        Run(plain, 1500);
        Run(world, 1500);
        Assert.Contains(TypesOf(plain, 1), k => k.StartsWith("woodCutter", StringComparison.Ordinal));
        var types = TypesOf(world, 1);
        Assert.DoesNotContain(types, k => k.StartsWith("woodCutter", StringComparison.Ordinal));
        Assert.True(types.Length > 1, string.Join(", ", types));
    }

    /// <summary>
    /// With a mod's street kind the computer player lays its land streets as upgraded streets; a save and a load go on in step.
    /// </summary>
    [Fact]
    public void AModsStreetKindIsTheKindAComputerPlayerLays()
    {
        if (Match(typeof(UpgradedAiStreets)) is not { } world) return;
        Run(world, 1500);
        var streets = world.System<StreetNetSystem>().Streets(1).ToList();
        Assert.NotEmpty(streets);
        Assert.All(streets, s => Assert.NotEqual(StreetType.Land, s.StreetType));
        Assert.Contains(streets, s => s.StreetType == StreetType.Upgraded);

        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The base game's building roles are the original's tests: over every tribe of the installation each finder answers the
    /// type the original's predicate finds (S 0059f580, S 0059f940, S 0059f5f0, S 0059f670, S 0059f850, S 0059f9d0,
    /// S 0059fa60, S 0059fb80, S 0059f6f0), and the mine role is <c>size</c> 8 for every building type.
    /// </summary>
    [Fact]
    public void TheBuildingRolesAreTheOriginalsTests()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var data = new AiData(registry);
        int First(TribeDef t, Func<BuildingDef, bool> p) => AiData.BuildingsOf(t).FirstOrDefault(p) is { } b ? AiData.IdOf(b) : -1;
        bool Mined(BuildingDef b, Func<AiGoodRolesDef, bool> role) =>
            EconomyTribe.Roles(data, EconomyTribe.MiningGood(data, AiData.Product(b, 0).Good)) is { } r && role(r);
        int tribes = 0;
        foreach (var e in registry.EntriesById(BaseKinds.Tribe))
        {
            if (e.Definition is not TribeDef t) continue;
            tribes++;
            Assert.Equal(First(t, b => (b.Size & 0x10) != 0), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.Shipyard));
            Assert.Equal(First(t, b => b.Depot && !(b.Military.Casern && b.Military.TerritoryBuilding)), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.PlainDepot));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Hunting), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.Hunter));
            Assert.Equal(AiData.BuildingsOf(t).FirstOrDefault(b => b.Production.WorkingMode == BuildingWorkingMode.Sacrifice) is { } s ? AiData.Product(s, 0).Good : -1,
                EconomyTribe.SacrificeGood(data, t));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Mining && Mined(b, r => r.Timber)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Gatherer, AiRoleNames.Timber));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Mining && Mined(b, r => r.Stone)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Gatherer, AiRoleNames.Stone));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Fishing && Mined(b, r => r.Fish)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Fisher, AiRoleNames.Fish));
            Assert.Equal(First(t, b => EconomyTribe.Roles(data, AiData.PlantedGood(b)) is { Timber: true }), EconomyTribe.FindPlanterOf(data, t, AiRoleNames.Timber));
            foreach (var b in AiData.BuildingsOf(t)) Assert.Equal(b.Size == 8, data.HasRole(b, AiRoleNames.Mine));
            Assert.NotEqual(-1, EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.PlainDepot));
        }
        Assert.True(tribes >= 3, $"{tribes} tribes");
        Assert.Equal(registry.EntriesById(BaseKinds.Good).First(g => AiGoodRolesDef.Of(g.Definition as GoodDef) is { Ship: true }).Id,
            EconomyTribe.FirstGoodWithRole(registry, AiRoleNames.Ship));
    }

    /// <summary>
    /// A good's roles go by name: the original's four by their flags, a mod's own by <see cref="AiGoodRolesDef.Names"/>.
    /// </summary>
    [Fact]
    public void AGoodsRolesGoByName()
    {
        var roles = new AiGoodRolesDef { Stone = true };
        roles.Names.Add("hill.banner");
        Assert.True(roles.Has(AiRoleNames.Stone));
        Assert.False(roles.Has(AiRoleNames.Timber));
        Assert.True(roles.Has("hill.banner"));
        Assert.False(roles.Has("hill.flag"));
    }

    /// <summary>
    /// With a mod's building roles that name no hunter the computer player has no hunter type and builds none; a save and a
    /// load go on in step.
    /// </summary>
    [Fact]
    public void AModsBuildingRoleIsTheRoleAComputerPlayerFindsByIt()
    {
        if (Match(typeof(NoAiHunters)) is not { } world) return;
        Run(world, 1500);
        var ai = world.ComputerPlayer(1)!;
        Assert.Equal(-1, ai.Construction.Hunter.HunterType);
        Assert.DoesNotContain(world.System<VillageSystem>().Buildings, b => b.Owner == 1 && b.Definition.Production.WorkingMode == BuildingWorkingMode.Hunting);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Equal(-1, loaded.ComputerPlayer(1)!.Construction.Hunter.HunterType);
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The pure rules of mod-surface.md A8 over the original's: the military ranking (S 005a8310) in a mod's order, a site rank
    /// (S 005a8040) by a derived class's limit, the soldier kind (S 0059f370) and the construction score (S 00593190) by a
    /// layer; the base answers are the original's formulas.
    /// </summary>
    [Fact]
    public void TheAiPureRulesAreAskedWhileLayered()
    {
        var rank = new Core.Game.AI.Expansion.AiSiteRankQuery(1, new MapPos(5, 5), false, 0, 20, 0, true, false, 41, 20000, false);
        Assert.Equal(1, Core.Game.AI.Expansion.CoreGameAiSiteRank.Original(rank, 19, 24, 30, 40, 18000));
        Assert.Equal(3, new FarSightedSiteRank().Rank(rank with { Aggressive = true }));
        var kind = new Core.Game.AI.Military.AiSoldierKindQuery(1, new MapPos(5, 5), 1, 4, 0.5f, 0.5f, 0.5f, 0.3f, 0.5f, 0.2f, 0.5f);
        Assert.Equal(1, Core.Game.AI.Military.CoreGameAiSoldierKind.Original(kind));
        Assert.Equal(0, Core.Game.AI.Military.CoreGameAiSoldierKind.Original(kind with { StockShare = 1f, Draw = 0.74f, CellBuildings = 8 }));
        var good = new GoodDef();
        Assert.Equal(3 * 5 * 0.9f / 0.2f * 0.1f, Core.Game.AI.Needs.CoreGameAiConstructionScore.Original(
            new Core.Game.AI.Needs.AiConstructionScoreQuery(1, good, 3, 0, 5, 10, 0f)));

        if (Match() is not { } plain || Match(typeof(DescendingRanking), typeof(FarSightedSiteRank), typeof(BowmenEverywhere),
                typeof(NothingWorthBuilding)) is not { } world) return;
        var basePlayer = plain.ComputerPlayer(1)!;
        var ai = world.ComputerPlayer(1)!;
        Assert.True(basePlayer.Military.Upgrade.Ranking.Types.Count > 1);
        Assert.Equal(basePlayer.Military.Upgrade.Ranking.Types.Reverse(), ai.Military.Upgrade.Ranking.Types);
        var start = world.System<VillageSystem>().Buildings.First(b => b.Owner == 1).Cell;
        Assert.True(ai.Military.Upgrade.Ranking.ComputeSiteRank(start, true, 0) > basePlayer.Military.Upgrade.Ranking.ComputeSiteRank(start, true, 0));
        bool baseOrdered = false, ordered = false;
        for (int t = 0; t < 3000; t++)
        {
            Run(plain, 1);
            Run(world, 1);
            baseOrdered |= basePlayer.NeedsConstruction.Order.IsValid;
            ordered |= ai.NeedsConstruction.Order.IsValid;
        }
        Assert.True(baseOrdered);
        Assert.False(ordered);
        var mirror = ai.Cells.All.SelectMany(c => c.Military).First(m => m.Village is not null);
        Assert.Equal(1, ai.Military.Upgrade.ChooseSoldierKind(mirror));
    }

    /// <summary>
    /// The producer rule's normal map leaves out the mines by the match's building roles (S 005936e0's <c>size</c> 8 test as the
    /// role <c>mine</c>): with every type a mine, no good has a normal producer and every produced good a special one.
    /// </summary>
    [Fact]
    public void TheProducersMineTestAsksTheBuildingRole()
    {
        if (Match() is not { } plain || Match(typeof(EveryTypeAMine)) is not { } world) return;
        var basePlayer = plain.ComputerPlayer(1)!;
        var ai = world.ComputerPlayer(1)!;
        var goods = ai.Data.GoodsOf(ai.Tribe!).ToArray();
        Assert.Contains(goods, g => basePlayer.NeedsConstruction.ProducerType(g, false) >= 0);
        Assert.All(goods, g => Assert.Equal(-1, ai.NeedsConstruction.ProducerType(g, false)));
        Assert.All(goods.Where(g => basePlayer.NeedsConstruction.ProducerType(g, false) >= 0),
            g => Assert.True(ai.NeedsConstruction.ProducerType(g, true) >= 0));
    }

    static World Reloaded(World world) => World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));

    static void RunUntil(World world, AiPlayer ai, float seconds)
    {
        for (int i = 0; i < 200 && ai.Now <= seconds; i++) Run(world, 47);
    }

    /// <summary>
    /// <c>ai.buildOrder</c> (mod-surface.md A5, S 0058d370): a mod's build order reaches the smithy's stage at 60 s and tests the
    /// growth ten times as often, where the base game's is still at stage 1 with its first multiplier; a save and a load go on
    /// in step.
    /// </summary>
    [Fact]
    public void AModsBuildOrderDecidesTheStagesAndTheGrowth()
    {
        if (Match() is not { } plain || Match(typeof(HastyBuildOrder)) is not { } world) return;
        RunUntil(plain, plain.ComputerPlayer(1)!, 120f);
        RunUntil(world, world.ComputerPlayer(1)!, 120f);
        var basePlayer = plain.ComputerPlayer(1)!.NeedCreation;
        var ai = world.ComputerPlayer(1)!.NeedCreation;
        Assert.Equal((1, 1), (basePlayer.Stage, basePlayer.PeriodMultiplier));
        Assert.True(ai.Stage >= 2);
        Assert.True(ai.PeriodMultiplier >= 2);
        Assert.True(world.ComputerPlayer(1)!.CasernPlacementEnabled);
        var loaded = Reloaded(world);
        Assert.Equal((ai.Stage, ai.PeriodMultiplier), (loaded.ComputerPlayer(1)!.NeedCreation.Stage, loaded.ComputerPlayer(1)!.NeedCreation.PeriodMultiplier));
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// <c>ai.attackTargeting</c> (mod-surface.md A6, S 005a8750): a mod's value makes the first area of the walk the target, with
    /// its radius; the walk, the start of −100 and "strictly greater" stay the base loop's, so the first target player wins the
    /// tie. A save keeps the target; a load goes on in step.
    /// </summary>
    [Fact]
    public void AModsAttackTargetingChoosesTheArea()
    {
        if (Match() is not { } plain || Match(typeof(FirstAreaTargeting)) is not { } world) return;
        plain.ComputerPlayer(1)!.Military.ChooseNewAttackTarget();
        Assert.All(plain.ComputerPlayer(1)!.Military.Attack.Selection.Targets, t => Assert.True(!t.IsSet || t.Radius == 12));
        var ai = world.ComputerPlayer(1)!;
        ai.Military.ChooseNewAttackTarget();
        var target = ai.Military.Attack.Selection.Targets.Single(t => t.IsSet);
        int enemy = Enumerable.Range(0, PlayerTable.SlotCount).First(p => ai.System.Players[p].Active && ai.IsEnemy(p));
        Assert.Equal((new GridPos(0, 0), 20, enemy), (target.Pos, target.Radius, target.Player));
        var loaded = Reloaded(world);
        Assert.Contains(loaded.ComputerPlayer(1)!.Military.Attack.Selection.Targets, t => t.IsSet && t.Radius == 20);
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// <c>ai.sacrificePolicy</c> (mod-surface.md A7, S 0059ce50, S 0059d120): a mod's policy makes no sacrifice usable and aims
    /// every one at the player itself (the draw stays: one candidate); the base game's uses some. The given good of a named
    /// exchange effect comes from the effect (<c>ISacrificeEffect.GivenGood</c>). A save and a load go on in step.
    /// </summary>
    [Fact]
    public void AModsSacrificePolicyDecidesUseAndTarget()
    {
        if (Match() is not { } plain || Match(typeof(NoAiSacrifices)) is not { } world) return;
        Run(plain, 600);
        Run(world, 600);
        var baseState = plain.ComputerPlayer(1)!.SacrificeManager.State;
        var state = world.ComputerPlayer(1)!.SacrificeManager.State;
        baseState.Refresh();
        state.Refresh();
        Assert.NotEmpty(state.MapSacrifices);
        Assert.Contains(baseState.MapSacrifices, id => baseState.CanUse(id));
        Assert.All(state.MapSacrifices, id => Assert.False(state.CanUse(id)));
        Assert.All(state.MapSacrifices, id => Assert.Equal(1, state.PickTarget(id)));
        var plank = world.Registry!.Entries(BaseKinds.Good).First();
        var exchange = new SacrificeDef();
        exchange.NamedEffects.Add(new SlotUse("sacrifice.functionGoodExchange", ("good", plank.Key)));
        Assert.Equal(plank.Id, state.GivenGood(exchange));
        var loaded = Reloaded(world);
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }
}
