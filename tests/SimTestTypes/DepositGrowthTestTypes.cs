using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// resources.depositGrowth layers for LivingMapTests.

/// <summary>
/// <c>resources.depositGrowth</c>: half the growth of the rule below.
/// </summary>
[SlotImplementation]
public sealed class HalvedGrowth(IDepositGrowthRule below) : DepositGrowthLayer(below)
{
    public override float Next(in DepositGrowthQuery q) => q.Growth + (base.Next(q) - q.Growth) / 2;
}

/// <summary>
/// <c>resources.depositGrowth</c>: an answer the rule refuses (a known deposit's growth below 0).
/// </summary>
[SlotImplementation]
public sealed class HiddenGrowth(IDepositGrowthRule below) : DepositGrowthLayer(below)
{
    public override float Next(in DepositGrowthQuery q) => -1f;
}
