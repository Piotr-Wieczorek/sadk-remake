using Core.Game;
using Core.Game.AI;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The searches that run per question keep one object per system (the allocation round's items of docs/known-bugs.md).
/// </summary>
public sealed class AiSearchAllocationTests
{
    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    static World? Match()
    {
        if (!MatchKit.Available) return null;
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_ladybird_isle");
        return new World(MatchKit.Catalog(), MatchKit.Setup(map), new WorldInputs(registry, map.Map));
    }

    /// <summary>
    /// The searches the computer players and the resources run for every question keep one object per system
    /// (<see cref="Core.Game.AI.Streets.AiFlagSearch"/> through <see cref="ComputerPlayerSystem.FlagSearch"/>, the free-deposit
    /// search of <c>FindNearestFreeDeposit</c> S 00540870, the animals' roam search of S 00543950): once warm, a flag search and a
    /// deposit search allocate nothing, and a roam no more than its walk.
    /// </summary>
    [Fact]
    public void TheSearchesAllocateNothingOnceWarm()
    {
        if (Match() is not { } world) return;
        Run(world, 600);
        var ai = world.ComputerPlayer(1)!;
        var flag = world.System<Core.Game.Net.StreetNetSystem>().FlagsOf(1)[0];
        var tried = new List<MapPos>();
        var resources = world.System<Core.Game.Entities.ResourceSystem>();
        var good = world.Registry!.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { MiningGood: not null });
        void Searches()
        {
            ai.System.FindStreetFlag(ai.System.FlagSearch(flag.Cell, 1, tried, EntityId.None, true, 10));
            resources.FindNearestFreeDeposit(flag.Cell, good, 12);
        }
        Searches();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Searches();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Same(ai.System.FlagSearch(flag.Cell, 1, tried, EntityId.None, true, 10), ai.System.FlagSearch(flag.Cell, 0, tried, EntityId.None, false, 5));
    }
}
