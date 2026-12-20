using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's production cycle that a building type names (ProductionCycleTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's cycle: the base game's production, each product delivered twice.
/// </summary>
[SlotImplementation(Name)]
public sealed class DoubleCycle : ProductionCycle
{
    public const string Name = "test.double";

    protected override IReadOnlyList<(RegistryEntry Good, int Amount)> Products(in ProductionContext c) =>
        base.Products(c).Select(p => (p.Good, p.Amount * 2)).ToList();
}

/// <summary>
/// A mod's layer over the base game's soldier training: it counts the training cycles that finish.
/// </summary>
[SlotImplementation(VillageNames.Training)]
public sealed class CountingTraining(IProductionCycle below) : TrainingCycle(below)
{
    public static int Finished;

    public override IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(in ProductionContext c)
    {
        Finished++;
        return base.Finish(c);
    }
}
