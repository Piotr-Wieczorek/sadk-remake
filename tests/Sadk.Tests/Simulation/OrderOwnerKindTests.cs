using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Construction;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The construction system's order owners as a kind (<see cref="IAiOrderOwner"/>, docs/remake/mods.md §14.6): the base game's
/// nine are the original's modules under their ids, registered in the original's order over the very requests the modules
/// hold; a mod wraps one by its name; a mod's owner that a profile lists is polled after them, its request built and its
/// result told, and a save keeps it as the active owner by its id.
/// </summary>
public sealed class OrderOwnerKindTests(ITestOutputHelper output)
{
    const string Map = "MP_2P_steinfjord";

    static SimulationCatalog Catalog => MatchKit.Catalog(SimulationSource.Of("test", typeof(TestOrderLog), typeof(TestDepotOrders),
        typeof(CountedForesterOrders)));

    static Sadk.Engine.Registry.Registry? Registry() => MatchKit.RegistryWith(r =>
    {
        foreach (var e in r.Entries(BaseKinds.AiProfile)) e.As<AiProfileDef>().OrderOwners.Add(new SlotUse(TestDepotOrders.Name));
    });

    static void Run(World world, int ticks, Func<bool>? until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            if (until?.Invoke() == true) return;
        }
    }

    /// <summary>
    /// The IOrderOwner vtables' slot 3 (S 007ea750 4, S 007ea7d8 7, S 007ea810 8, S 007ea1ec 2, S 007ea58c 1, S 007ea510 6, and
    /// 3, 5, 9 of the military's three) in the registration order of <c>ConstructionSystem::Activate</c> S 00592a20 and
    /// <c>Player::Activate</c> S 00582870, each over its module's request.
    /// </summary>
    [Fact]
    public void TheBaseOwnersAreTheOriginalsNineInTheirOrder()
    {
        Assert.Equal(new[]
        {
            "ai.order.forester", "ai.order.ships", "ai.order.hunter", "ai.order.needs", "ai.order.depots", "ai.order.clearing",
            "ai.order.militaryBuildings", "ai.order.catapults", "ai.order.casern",
        }, AiOrderOwnerNames.Base);
        var registered = MatchKit.Catalog().Named.Registry(AiOrderOwnerNames.Registry)!;
        foreach (var name in AiOrderOwnerNames.Base) Assert.True(registered.Contains(name), name);
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(Map));
        var ai = world.System<ComputerPlayerSystem>().AiPlayers.First(p => p.Active);
        Assert.Equal(new[] { 4, 7, 8, 2, 1, 6, 3, 5, 9 }, ai.Construction.Owners.Select(o => o.Id));
        var requests = new[]
        {
            ai.Construction.Forester.Request, ai.Construction.Ships.Request, ai.Construction.Hunter.Request, ai.NeedsConstruction.Request,
            ai.Cells.DepotCreation.Request, ai.Cells.Clearing.Request, ai.Military.MilitaryCreation.Request, ai.Military.Catapults.Request,
            ai.Military.Casern.Request,
        };
        for (int i = 0; i < requests.Length; i++) Assert.Same(requests[i], ai.Construction.Owners[i].RequestOf(ai));
    }

    [Fact]
    public void AModsOwnerIsPolledAfterTheBaseGamesAndKeptBySaves()
    {
        if (!MatchKit.Available || Registry() is not { } registry) return;
        var problems = new Diagnostics();
        SlotUses.Check(registry, Catalog.Named, problems);
        AiOrderOwnerNames.Check(registry, Catalog.Named, problems);
        Assert.False(problems.HasErrors, string.Join("\n", problems.Errors));
        var map = MatchMaps.Load(MatchKit.Vfs, registry, Map);
        var world = new World(Catalog, MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        var ai = world.System<ComputerPlayerSystem>().AiPlayers.First(p => p.Active);
        Assert.Equal(new[] { 4, 7, 8, 2, 1, 6, 3, 5, 9, 20 }, ai.Construction.Owners.Select(o => o.Id));
        Assert.IsType<CountedForesterOrders>(ai.Construction.Owners[0]);

        Run(world, 3000, () => ai.Construction.ActiveOwnerId == 20);
        output.WriteLine($"tick {world.Tick}: active owner {ai.Construction.ActiveOwnerId}, forester polls {world.System<TestOrderLog>().ForesterAsks}");
        Assert.Equal(20, ai.Construction.ActiveOwnerId);
        Assert.True(world.System<TestOrderLog>().ForesterAsks > 0, "the wrapped forester owner was never polled");

        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(Catalog, registry, SaveGame.Parse(bytes, registry));
        var loadedAi = loaded.System<ComputerPlayerSystem>().AiPlayers[ai.Slot];
        Assert.Equal(new[] { 4, 7, 8, 2, 1, 6, 3, 5, 9, 20 }, loadedAi.Construction.Owners.Select(o => o.Id));
        Assert.Equal(20, loadedAi.Construction.ActiveOwnerId);

        var log = world.System<TestOrderLog>();
        var loadedLog = loaded.System<TestOrderLog>();
        for (int t = 0; t < 2000 && log.Placed.Count + log.Finished.Count == 0; t++)
        {
            Run(world, 1);
            Run(loaded, 1);
        }
        output.WriteLine($"tick {world.Tick}: placed {string.Join(",", log.Placed)}, finished {string.Join(",", log.Finished)}");
        Assert.Equal(new[] { ai.Slot }, log.Placed.Concat(log.Finished));
        Assert.Equal(log.Placed, loadedLog.Placed);
        Assert.Equal(log.Finished, loadedLog.Finished);
        Assert.Equal(world.ComputeStateHashes().First(h => h.Id == "core.game.ai").Hash,
            loaded.ComputeStateHashes().First(h => h.Id == "core.game.ai").Hash);
    }

    [Fact]
    public void TheLoadRefusesBadOwners()
    {
        static IReadOnlyList<string> Problems(SimulationCatalog catalog, params SlotUse[] owners)
        {
            var r = new Sadk.Engine.Registry.Registry();
            BaseKinds.Register(r, "engine");
            var profile = new AiProfileDef();
            foreach (var o in owners) profile.OrderOwners.Add(o);
            r.Define(BaseKinds.AiProfile, "p", profile, "test");
            var problems = new Diagnostics();
            SlotUses.Check(r, catalog.Named, problems);
            AiOrderOwnerNames.Check(r, catalog.Named, problems);
            return problems.Texts().ToList();
        }

        Assert.Empty(Problems(Catalog, new SlotUse(TestDepotOrders.Name)));
        Assert.Contains("unknown computer player order owner 'test.nope'", Assert.Single(Problems(Catalog, new SlotUse("test.nope"))));
        Assert.Contains("polled by every computer player", Assert.Single(Problems(Catalog, new SlotUse(AiOrderOwnerNames.Casern))));
        Assert.Contains("listed twice", Assert.Single(Problems(Catalog, new SlotUse(TestDepotOrders.Name), new SlotUse(TestDepotOrders.Name))));
        var clash = Problems(MatchKit.Catalog(SimulationSource.Of("test", typeof(ClashingOrderOwner))));
        Assert.Contains(clash, p => p.Contains("takes an id above 9"));
        Assert.Contains(clash, p => p.Contains("share the id 3"));
    }
}
