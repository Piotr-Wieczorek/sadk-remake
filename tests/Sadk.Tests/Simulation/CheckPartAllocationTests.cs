using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The lockstep's check hashes one part of the state a net tick (<see cref="World.ComputeNetTickCheck"/>) on the simulation
/// thread; what its writers allocate is garbage of every net tick. A part walks its containers as they are: a list by its
/// struct enumerator or by index, an interface by index, a sorted map only when it holds something (its enumerator allocates
/// even when it is empty).
/// </summary>
public sealed class CheckPartAllocationTests
{
    /// <summary>
    /// On a running match of six computer players the sacrifices' part allocates nothing, the settlers' and the statistics'
    /// less than two objects: they walked every player's empty sorted maps (2,240 bytes a hash), each settler's free path through
    /// its interface and each player's good histories through a sorted map's enumerator (1,000 and 1,064 bytes).
    /// </summary>
    [Fact]
    public void TheSacrificesSettlersAndStatisticsPartsAllocateAlmostNothing()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var setup = MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.LocalHuman ? s with { Kind = SlotKind.Computer } : s);
        var world = MatchKit.Build(map, setup);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(1500);
        long Bytes(string part)
        {
            int index = world.CheckParts.ToList().IndexOf(part);
            Assert.True(index >= 0, part);
            world.ComputePartHash(index);
            long before = GC.GetAllocatedBytesForCurrentThread();
            world.ComputePartHash(index);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, Bytes("core.game.sacrifices"));
        Assert.InRange(Bytes("core.game.settlers"), 0, 256);
        Assert.InRange(Bytes("core.game.statistics"), 0, 256);
    }
}
