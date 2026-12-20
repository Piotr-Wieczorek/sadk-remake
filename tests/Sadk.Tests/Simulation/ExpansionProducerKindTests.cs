using Core.Game.AI;
using Core.Game.AI.Expansion;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The expansion producers as a kind (<see cref="IExpansionProducer"/>, docs/remake/mods.md §14.6): the base game's four
/// are the original's sources 1..4 over the very requests the old fixed calls read, each dropping its request as the old
/// switch's case did; a mod's producer joins the arbiter after them.
/// </summary>
public sealed class ExpansionProducerKindTests(ITestOutputHelper output)
{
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

    [Fact]
    public void TheBaseProducersAreTheOriginalsFourOverTheirRequests()
    {
        var producers = ComputerPlayerSystem.ResolveExpansionProducers(SimKit.Catalog(SimKit.CoreGame).Named);
        Assert.Equal(new[] { 1, 2, 3, 4 }, producers.Select(p => p.Id));
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var ai = world.System<ComputerPlayerSystem>();
        var computer = ai.AiPlayers.First(p => p.Active);
        Assert.Equal(producers.Select(p => p.GetType()), ai.ExpansionProducers.Select(p => p.GetType()));
        // the four requests ExpansionSystem::Update S 00590fd0 asks in this order
        var old = new[] { computer.ResourceAi.Target, computer.Cells.CellExpansionTarget, computer.NeedsArrangement.Target,
            computer.Military.AttackExpansionTarget };
        for (int i = 0; i < 4; i++) Assert.Same(old[i], ai.ExpansionProducers[i].TargetOf(computer));
        // the old switch of Finish: the resource system's failure counter halved on success, raised on failure; the others kind 0
        var at = new MapPos(40, 40);
        var cell = new GridPos(at.X / 16, at.Y / 16);
        uint failures = computer.LowResResourceAdds.Failures(cell);
        computer.ResourceAi.Target.Set(1, at, 5f);
        ai.ExpansionProducers[0].Finish(computer, false);
        Assert.Equal((0, failures + 1), (computer.ResourceAi.Target.Kind, computer.LowResResourceAdds.Failures(cell)));
        computer.ResourceAi.Target.Set(1, at, 5f);
        ai.ExpansionProducers[0].Finish(computer, false);
        computer.ResourceAi.Target.Set(1, at, 5f);
        ai.ExpansionProducers[0].Finish(computer, true);
        Assert.Equal((0, (failures + 2) >> 1), (computer.ResourceAi.Target.Kind, computer.LowResResourceAdds.Failures(cell)));
        for (int i = 1; i < 4; i++)
        {
            old[i].Set(2, at, 7f);
            ai.ExpansionProducers[i].Finish(computer, i % 2 == 0);
            Assert.Equal((0, at, 7f), (old[i].Kind, old[i].Pos, old[i].Time));
        }
    }

    [Fact]
    public void AModsProducerIsAskedAfterTheBaseGamesAndToldItsResult()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.AnywhereProducer)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var ai = world.System<ComputerPlayerSystem>();
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, ai.ExpansionProducers.Select(p => p.Id));
        var computer = ai.AiPlayers.First(p => p.Active);
        bool sourced = false;
        Run(world, 4000, () =>
        {
            sourced |= computer.Expansion.Source == 5;
            return SimTestTypes.AnywhereProducer.Of(computer).Finished > 0;
        });
        var request = SimTestTypes.AnywhereProducer.Of(computer);
        output.WriteLine($"tick {world.Tick}: source 5 seen {sourced}, results told {request.Finished}, source now {computer.Expansion.Source}");
        Assert.True(sourced, "the mod's older request never became the source");
        Assert.Equal(1, request.Finished);
        Assert.Equal(0, request.Target.Kind);
        Assert.Throws<InvalidOperationException>(() => ComputerPlayerSystem.ResolveExpansionProducers(
            SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", typeof(ClashingProducer))).Named));
    }

    [SlotImplementation("test.clashingProducer")]
    sealed class ClashingProducer : IExpansionProducer
    {
        public int Id => 2;
        public Core.Game.AI.Needs.ExpansionTarget TargetOf(AiPlayer player) => new();
        public void Finish(AiPlayer player, bool succeeded) { }
    }
}
