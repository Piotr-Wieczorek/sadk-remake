using Core.Game.Settlers.Kernels;
using Core.Game.Work;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Step-built behaviours for the step library's tests (StepBehaviourTests), apart from Sadk.Tests as the other test types.

/// <summary>
/// Two fallbacks: a find that never finds, then a unit of the building's product taken from its input stock and worked into
/// one product, then a rest of 40 ticks.
/// </summary>
[WorkBehaviour("test.stepsTwoFallbacks")]
public sealed class TwoFallbackSteps : StepBehaviour
{
    sealed class Nowhere : ITargetQuery
    {
        public MapPos Find(in WorkContext job) => MapPos.None;
    }

    protected override Job Plan(in WorkContext job)
    {
        var product = job.Building.Definition.Production.Product;
        return new Job().Find(new Nowhere(), out var target).WalkTo(target).Act(ActionKinds.Work, 10)
            .Otherwise().Take(product.Good!.Entry!).Act(ActionKinds.Work, 20).Produce(product)
            .Otherwise().Rest(40);
    }
}

/// <summary>
/// A find that never finds: the job runs its otherwise steps, a rest of 40 ticks.
/// </summary>
[WorkBehaviour("test.stepsNothingFound")]
public sealed class NothingFoundSteps : StepBehaviour
{
    sealed class Nowhere : ITargetQuery
    {
        public MapPos Find(in WorkContext job) => MapPos.None;
    }

    protected override Job Plan(in WorkContext job) =>
        new Job().Find(new Nowhere(), out var target).WalkTo(target).Act(ActionKinds.Work, 10)
            .Otherwise().Rest(40);
}

/// <summary>
/// A unit of the product carried, a work of 20 ticks, the unit delivered into the input stock, the product made.
/// </summary>
[WorkBehaviour("test.stepsCarry")]
public sealed class CarryingSteps : StepBehaviour
{
    protected override Job Plan(in WorkContext job)
    {
        var product = job.Building.Definition.Production.Product;
        return new Job().Carry(product.Good!.Entry!).Act(ActionKinds.Work, 20).Deliver().Produce(product);
    }
}
