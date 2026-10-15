using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The simulation generator against logic-core.md §2.2, §3.3.
/// </summary>
public sealed class SimRandomTests
{
    [Fact]
    public void ANewGameStartsFromTheOriginalsSeedAndSequence()
    {
        var r = new SimRandom(SimRandom.DefaultSeed);
        // 0x5432ACE0 has 13 bits set: the balancing leaves it, and the state starts there
        Assert.Equal(0x5432ACE0u, r.Seed);
        Assert.Equal(0x5432ACE0u, r.State);
        Assert.Equal(new uint[] { 1257492815, 1295171578, 1054465454, 1365830334, 1057720755 },
                     Enumerable.Range(0, 5).Select(_ => r.Next()).ToArray());
        Assert.Equal(5, r.Draws);
    }

    [Fact]
    public void TheStepIsParkMillerMinimalStandard()
    {
        var r = new SimRandom(12345);
        for (int i = 0; i < 1000; i++)
        {
            ulong before = r.State;
            Assert.Equal((uint)(before * 16807 % 0x7FFFFFFF), r.Next());
        }
    }

    [Fact]
    public void SeedsAreBalanced()
    {
        // fewer than 8 bits: bits from the table are set (12, 23, 10, 25, 8, 27, 6, 29 for a seed of 0)
        Assert.Equal((1u << 12) | (1u << 23) | (1u << 10) | (1u << 25) | (1u << 8) | (1u << 27) | (1u << 6) | (1u << 29), SimRandom.BalanceSeed(0));
        // more than 24 bits: table entries 0 .. 32 - count - 1 are cleared (one bit for 31 set bits)
        Assert.Equal(0x7FFFFFFFu & ~(1u << 12), SimRandom.BalanceSeed(0x7FFFFFFF));
        // only the low 31 bits count
        Assert.Equal(SimRandom.BalanceSeed(0), new SimRandom(0x80000000).Seed);
    }

    [Fact]
    public void ARangeIsAnUnsignedModuloWithoutRejection()
    {
        var a = new SimRandom(SimRandom.DefaultSeed);
        var b = new SimRandom(SimRandom.DefaultSeed);
        for (int i = 0; i < 100; i++) Assert.Equal(a.Next() % 7, b.Next(7));
    }

    [Fact]
    public void StateAndSeedRoundTrip()
    {
        var r = new SimRandom(SimRandom.DefaultSeed);
        for (int i = 0; i < 17; i++) r.Next();
        var w = new SimBinaryWriter();
        r.Write(w);
        var copy = new SimRandom(1);
        copy.Read(new SimBinaryReader(w.ToArray()));
        Assert.Equal(r.State, copy.State);
        Assert.Equal(r.Seed, copy.Seed);
        Assert.Equal(r.Next(), copy.Next());
    }
}
