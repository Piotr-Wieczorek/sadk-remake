using Core.Game;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The production cycle per building type (<see cref="ProductionSection.Cycle"/>, docs/remake/mod-api.md api-29): a type that
/// names none runs the base game's choice, the casern branches of the original's production calls as
/// <see cref="VillageNames.Training"/> and every other type's as <see cref="VillageNames.Production"/>; a type that names a
/// mod's cycle runs it; a name nothing registers is a load error naming the type.
/// </summary>
public sealed class ProductionCycleTests
{
    static SimulationSource Mod(params Type[] types) => SimulationSource.Of("test", types);

    static VillageSystem VillageOf(SimulationCatalog catalog) =>
        new World(catalog, new MatchSetup { Players = new[] { 0, 1 } }).System<VillageSystem>();

    /// <summary>
    /// Every shipped building type names no cycle and runs the base game's: the training for the types that train soldiers
    /// (the casern branches), the production for every other, as the original's <c>if (casern)</c> chose; the base game alone
    /// records no named implementation.
    /// </summary>
    [Fact]
    public void EveryShippedTypeRunsTheCycleTheOriginalsCasernTestChose()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame);
        Assert.Null(catalog.Named.Record);
        if (!MatchKit.Available) return;
        var village = VillageOf(catalog);
        int caserns = 0, others = 0;
        foreach (var e in MatchKit.Registry.Entries(BaseKinds.Building))
        {
            var d = e.As<BuildingDef>();
            Assert.Equal("", d.Production.Cycle.Use);
            var cycle = village.CycleOf(d);
            if (d.Military.Casern)
            {
                Assert.Equal(typeof(TrainingCycle), cycle.GetType());
                Assert.Equal(VillageNames.Training, VillageSystem.CycleNameOf(d));
                caserns++;
            }
            else
            {
                Assert.Equal(typeof(ProductionCycle), cycle.GetType());
                Assert.Equal(VillageNames.Production, VillageSystem.CycleNameOf(d));
                others++;
            }
        }
        Assert.True(caserns >= 2 && others >= 100, $"{caserns} caserns, {others} others");
        Assert.Same(village.Production, village.CycleOf(new BuildingDef { Name = "plain" }));
    }

    /// <summary>
    /// A type that names a mod's cycle runs it, a casern that names the production runs the production, and a mod's layer
    /// over the training wraps the base training; the match records the mod's names.
    /// </summary>
    [Fact]
    public void ATypeRunsTheCycleItNames()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(DoubleCycle), typeof(CountingTraining)));
        var village = VillageOf(catalog);
        var brewery = new BuildingDef { Name = "brewery" };
        brewery.Production.Cycle = new SlotUse(DoubleCycle.Name);
        Assert.IsType<DoubleCycle>(village.CycleOf(brewery));
        var drillGround = new BuildingDef { Name = "drillGround" };
        drillGround.Military.Casern = true;
        drillGround.Production.Cycle = new SlotUse(VillageNames.Production);
        Assert.Equal(typeof(ProductionCycle), village.CycleOf(drillGround).GetType());
        var barracks = new BuildingDef { Name = "barracks" };
        barracks.Military.Casern = true;
        Assert.IsType<CountingTraining>(village.CycleOf(barracks));
        var record = catalog.Named.Record!;
        Assert.Contains(("productionCycle:test.double", $"test:{typeof(DoubleCycle).FullName}"), record);
        Assert.Contains(record, p => p.Name == "productionCycle:village.training" && p.Implementation.Contains(typeof(CountingTraining).FullName!));
    }

    [Fact]
    public void ANameNothingRegistersIsALoadErrorNamingTheType()
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var lost = new BuildingDef { Name = "lost" };
        lost.Production.Cycle = new SlotUse("test.missing");
        registry.Define(BaseKinds.Building, "lostBuilding", lost, "test", 0x3001);
        registry.Freeze();
        var catalog = SimKit.Catalog(SimKit.CoreGame);
        var errors = new Sadk.Engine.Diagnostics();
        SlotUses.Check(registry, catalog.Named, errors, VillageNames.ProductionRegistry);
        Assert.Equal(new[] { "[test] building 'lostBuilding': unknown production cycle 'test.missing'" }, errors.Texts());
        var e = Assert.Throws<InvalidOperationException>(() => VillageOf(catalog).CycleOf(lost));
        Assert.Contains("test.missing", e.Message);
        Assert.Contains("lost", e.Message);
    }

    /// <summary>
    /// In a match, a sawmill whose type names the mod's cycle delivers every product twice; the match records the mod's cycle.
    /// </summary>
    [Heavy]
    [Fact]
    public void AShippedTypeNamingAModsCycleRunsItInAMatch()
    {
        if (MatchKit.RegistryWith(r => r.Entries(BaseKinds.Building).First(x => x.Key == "sawMillBav").As<BuildingDef>()
                .Production.Cycle = new SlotUse(DoubleCycle.Name)) is not { } registry) return;
        var catalog = MatchKit.Catalog(Mod(typeof(DoubleCycle)));
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        int bavarians = registry.Get(BaseKinds.Tribe, "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians } : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = new World(catalog, setup with { GodPlayers = new[] { 0 } }, new WorldInputs(registry, map.Map));
        Assert.Contains(world.Identity.Named!, p => p.Name == "productionCycle:test.double");
        var village = world.System<VillageSystem>();
        var sawmill = GuildModTests.Place(world, "sawMillBav", connect: true);
        Assert.IsType<DoubleCycle>(village.CycleOf(sawmill));
        ProductsDelivered? first = null;
        for (int i = 0; i < 6000 && first is null; i++)
            first = GuildModTests.Step(world).OfType<ProductsDelivered>().FirstOrDefault(e => e.Building == sawmill.Id);
        Assert.NotNull(first);
        var (good, amount) = Assert.Single(first.Goods);
        Assert.Equal(sawmill.Definition.Production.Product.Good!.Entry, good);
        Assert.Equal(2 * sawmill.Definition.Production.Product.Amount, amount);
    }
}
