using Core.Game.Navy;
using Core.Game.Entities;
using Core.Game.Sacrifices;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The services between systems (docs/remake/mod-api.md M2, <see cref="ServiceAttribute"/>, <see cref="World.Service{T}"/>):
/// core.game's systems serve them, a mod's system that offers one replaces core.game's for every system that asks, and covers
/// the one below it; a loaded world asks again in its start and finds the same.
/// </summary>
public sealed class ServiceTests
{
    [Fact]
    public void CoreGamesSystemsServeTheNamedServices()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        Assert.Same(world.System<SacrificeSystem>(), world.Service<IVillageSacrifices>());
        Assert.Same(world.System<NavySystem>(), world.Service<IVillageNavy>());
        Assert.Same(world.System<ResourceSystem>(), world.Service<IAnimalRemover>());
        Assert.Same(world.System<VillageSystem>(), world.Service<ITransportVillage>());
        Assert.Same(world.System<VillageSystem>(), world.Service<Core.Game.Settlers.ISettlerHomes>());
        Assert.Same(world.System<Core.Game.Military.MilitarySystem>(), world.Service<Core.Game.Settlers.ISoldierJobs>());
        Assert.Same(world.System<VillageSystem>(), world.Service<Core.Game.Settlers.ISettlerWorkplaces>());
        Assert.Null(world.ServiceBelow(world.Service<IVillageSacrifices>()!));
        var names = world.ServiceProviders.Select(p => p.Name).ToList();
        foreach (var name in new[] { "village.sacrifices", "village.ai", "village.navy", "village.animalRemover", "sacrifice.navy",
                     "sacrifice.script", "military.sacrifices", "military.navy", "military.ai", "navy.ai", "transport.village",
                     "settlers.homes", "settlers.buildings", "settlers.streets", "settlers.transport", "settlers.ships", "settlers.workplaces",
                     "settlers.workerJobs", "settlers.carrierJobs", "settlers.constructorJobs", "settlers.specialistJobs",
                     "settlers.soldierJobs" })
            Assert.Contains(name, names);
        Assert.Throws<InvalidOperationException>(() => world.Service<IDisposable>());
    }

    [Fact]
    public void AModsSystemReplacesAServiceAndCoversTheOneBelowThroughSaveAndLoad()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(FastProduction)));
        var world = MatchKit.Build(map, catalog: catalog);
        var fast = world.System<FastProduction>();
        var sacrifices = world.System<SacrificeSystem>();
        Assert.Same(fast, world.Service<IVillageSacrifices>());
        Assert.Same(fast, world.System<VillageSystem>().Sacrifices);
        Assert.Same(sacrifices, fast.Below);
        Assert.Equal(2 * sacrifices.ProductionSpeedFactor(0), fast.ProductionSpeedFactor(0));
        Assert.Equal("test.fastproduction", world.ServiceProviders.Single(p => p.Name == "village.sacrifices").System);
        for (int i = 0; i < 20; i++) { world.BeginTick(); world.UpdateSystems(); }

        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        Assert.Same(loaded.System<FastProduction>(), loaded.System<VillageSystem>().Sacrifices);
        Assert.Same(loaded.System<SacrificeSystem>(), loaded.System<FastProduction>().Below);
    }
}
