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

    /// <summary>
    /// The base game's animal alone runs its steps directly (<c>WildAnimal.UpdateAlone</c>); a mod's layer gets every call
    /// (each animal's update and state switch every tick, its handlers), and over the layer the animals walk, idle and draw as
    /// on the direct path.
    /// </summary>
    [Fact]
    public void AModsLayerIsAskedEveryTickAndTheDirectPathTicksAsTheChain()
    {
        var plain = Animals();
        var counted = Animals(typeof(SimTestTypes.CountingAnimal));
        var resources = counted.System<ResourceSystem>();
        var layer = Assert.IsType<SimTestTypes.CountingAnimal>(resources.BehaviourOf(new AnimalDef()));
        Assert.IsType<WildAnimal>(plain.System<ResourceSystem>().BehaviourOf(new AnimalDef()));
        int expected = 0;
        for (int tick = 0; tick < 400; tick++)
        {
            expected += resources.Animals.Count;
            LivingMapTests.Tick(plain);
            LivingMapTests.Tick(counted);
            Assert.Equal(State(plain), State(counted));
        }
        Assert.Equal(expected, layer.Updates);
        Assert.Equal(expected, layer.States);
        Assert.True(layer.Idles > 0);
        Assert.Equal(plain.Random.Draws, counted.Random.Draws);
        Assert.Contains(resources.Animals, a => a.State == AnimalStates.Walking);

        static World Animals(params Type[] mod)
        {
            var types = LivingMapTests.Types();
            var world = LivingMapTests.Flat(types, null, mod);
            var r = world.System<ResourceSystem>();
            var deer = LivingMapTests.Entry(types, "animal", 0x21);
            for (int i = 0; i < 6; i++) r.SpawnAnimal(deer, new MapPos(8 + 3 * i, 8 + 2 * i));
            r.SpawnAnimalWalking(deer, new MapPos(20, 12));
            return world;
        }

        static string State(World w) => string.Join(";", w.System<ResourceSystem>().Animals
            .Select(a => $"{a.Id} {a.Cell} {a.State} {a.Counter} {a.TimeStamp} {a.Interpolator.Progress}"));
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
