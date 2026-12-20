using Core.Game.Entities;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The animals' behaviour as a piece (<see cref="IAnimalBehaviour"/>, <see cref="WildAnimal"/>, docs/remake/mod-api.md
/// api-31): a forwarding layer changes nothing, a mod's state is kept through a save, an animal type names a behaviour of its
/// own.
/// </summary>
public class AnimalBehaviourTests
{
    const string Map = "MP_6P_middle_of_nowhere";

    static SimulationCatalog With(params Type[] types) => MatchKit.Catalog(SimulationSource.Of("test", types));

    [Fact]
    public void EveryTypeOfTheOriginalsDataRunsTheWildAnimal()
    {
        var world = PlacementTests.Build();
        var resources = world.System<ResourceSystem>();
        foreach (var entry in world.Registry!.EntriesById(BaseKinds.Animal))
            Assert.IsType<WildAnimal>(resources.BehaviourOf((AnimalDef)entry.Definition!));
        var wrapped = PlacementTests.Build(catalog: With(typeof(SimTestTypes.GrazingAnimal)));
        Assert.IsType<SimTestTypes.GrazingAnimal>(wrapped.System<ResourceSystem>().BehaviourOf(new AnimalDef()));
    }

    [Fact, Trait("Category", "Heavy")]
    public void AForwardingLayerChangesNothingAndAModsStateKeepsThroughASave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var plain = MatchKit.Build(map);
        var forwarded = MatchKit.Build(map, catalog: With(typeof(SimTestTypes.ForwardingAnimal)));
        var grazingCatalog = With(typeof(SimTestTypes.GrazingAnimal));
        var grazing = MatchKit.Build(map, catalog: grazingCatalog);
        Assert.NotEmpty(plain.System<ResourceSystem>().Animals);
        var (p, f, g) = (MatchKit.GameSpeedHost(plain), MatchKit.GameSpeedHost(forwarded), MatchKit.GameSpeedHost(grazing));
        bool grazed = false;
        for (int step = 0; step < 20; step++)
        {
            p.Step(100);
            f.Step(100);
            g.Step(100);
            Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
            grazed |= grazing.System<ResourceSystem>().Animals.Any(a => a.State == SimTestTypes.GrazingAnimal.Grazing);
        }
        Assert.True(grazed);
        Assert.NotEqual(plain.ComputeStateHashes(), grazing.ComputeStateHashes());
        var save = SaveGame.Parse(g.Save(), grazing.Registry!);
        var loaded = World.Load(grazingCatalog, grazing.Registry!, save);
        Assert.Equal(grazing.ComputeStateHashes(), loaded.ComputeStateHashes());
        g.Step(500);
        MatchKit.GameSpeedHost(loaded).Step(500);
        Assert.Equal(grazing.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    [Fact, Trait("Category", "Heavy")]
    public void AnAnimalTypeNamesABehaviourOfItsOwn()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.RegistryWith(r =>
        {
            foreach (var entry in r.EntriesById(BaseKinds.Animal))
                ((AnimalDef)entry.Definition!).Behaviour = new SlotUse(SimTestTypes.StatueAnimal.Name);
        })!;
        var map = MatchKit.Map(Map);
        var world = new World(With(typeof(SimTestTypes.StatueAnimal)), MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        var resources = world.System<ResourceSystem>();
        var start = resources.Animals.ToDictionary(a => a.Id, a => (a.Cell, a.State, a.Counter));
        Assert.NotEmpty(start);
        MatchKit.GameSpeedHost(world).Step(1000);
        foreach (var a in resources.Animals)
            if (start.TryGetValue(a.Id, out var was)) Assert.Equal(was, (a.Cell, a.State, a.Counter));
        Assert.IsType<SimTestTypes.StatueAnimal>(resources.BehaviourOf((AnimalDef)registry.EntriesById(BaseKinds.Animal)[0].Definition!));
    }
}
