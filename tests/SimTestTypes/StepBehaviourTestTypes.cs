using Core.Game.Settlers.Kernels;
using Core.Game.Work;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Step-built behaviours for the step library's tests (StepBehaviourTests), apart from Sadk.Tests as the other test types.

/// <summary>
/// Two fallbacks: a find that never finds, then a unit of the building's product taken from its input stock and worked into
/// one product, then a rest of 40 ticks.
/// </summary>
[SlotImplementation("test.stepsTwoFallbacks")]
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
[SlotImplementation("test.stepsNothingFound")]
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
[SlotImplementation("test.stepsCarry")]
public sealed class CarryingSteps : StepBehaviour
{
    protected override Job Plan(in WorkContext job)
    {
        var product = job.Building.Definition.Production.Product;
        return new Job().Carry(product.Good!.Entry!).Act(ActionKinds.Work, 20).Deliver().Produce(product);
    }
}

/// <summary>
/// A step kind of a mod (<see cref="IJobStepKind"/>): counts <c>ticks</c> (1 or more) down in the job's timer.
/// </summary>
[SlotImplementation(Name)]
public sealed class TallyStep : IJobStepKind
{
    public const string Name = "test.tally";

    public IEnumerable<string> CheckParameters(Sadk.Engine.Content.SlotUse use, Sadk.Engine.Registry.Registry registry) =>
        use.Int("ticks", 0) < 1 ? new[] { "ticks must be 1 or more" } : Array.Empty<string>();

    public StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        state.Cost = state.Timer = step.Parameters!.Int("ticks", 0);
        state.Phase = 1;
        return StepOutcome.Running;
    }

    public StepOutcome Continue(in WorkContext job, JobState state, JobStep step) =>
        --state.Timer > 0 ? StepOutcome.Running : StepOutcome.Done;

    public int Cost(in WorkContext job, JobStep step) => step.Parameters!.Int("ticks", 0);
}

/// <summary>
/// A layer over the library's <c>work.step.act</c> (<see cref="JobStepKinds.Act"/>): every act of every job takes half its
/// ticks.
/// </summary>
[SlotImplementation(JobStepKinds.Act)]
public sealed class HalfActs(IJobStepKind below) : IJobStepKind
{
    static JobStep Halved(JobStep step) => step with { Ticks = step.Ticks / 2 };

    public IEnumerable<string> CheckParameters(Sadk.Engine.Content.SlotUse use, Sadk.Engine.Registry.Registry registry) =>
        below.CheckParameters(use, registry);

    public StepOutcome Begin(in WorkContext job, JobState state, JobStep step) => below.Begin(job, state, Halved(step));

    public StepOutcome Continue(in WorkContext job, JobState state, JobStep step) => below.Continue(job, state, step);

    public int Cost(in WorkContext job, JobStep step) => below.Cost(job, Halved(step));
}

/// <summary>
/// A target query of a mod's own (<see cref="ITargetQueryKind"/>): the cell <c>argument</c> steps from the building's entrance
/// flag cell in direction 0.
/// </summary>
[SlotImplementation(Name)]
public sealed class StraightAheadQuery : ITargetQueryKind
{
    public const string Name = "test.straightAhead";

    public MapPos Find(in WorkContext job, int argument)
    {
        var cell = HexGrid.Step(job.Building.Cell, 1);
        for (int i = 0; i < argument; i++) cell = HexGrid.Step(cell, 0);
        return cell;
    }
}
