using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The step library's own steps as core.game's step kinds (<see cref="IJobStepKind"/>, registry <see cref="JobStepKinds.Registry"/>):
/// one piece per <see cref="JobStepKind"/> under its name (<see cref="JobStepKinds.NameOf"/>), which every
/// <see cref="StepBehaviour"/>'s job runs, a step list's and a coded behaviour's alike (<see cref="JobStepKindSet"/>). The remake's
/// own: no type of the original runs a job of steps. A mod derives from one and registers its class under the same name, with
/// a constructor that takes <see cref="IJobStepKind"/> to wrap the piece below it (see "Named pieces stack"); what a step
/// is written with (its element and parameters in a step list, its <see cref="Job"/> builder call) stays the library's, so
/// a replaced step reads the same <see cref="JobStep"/> fields.
/// </summary>
[ModApi(Since = "0.4")]
public static class LibrarySteps
{
    /// <summary>
    /// A new instance of each library step, indexed by <see cref="JobStepKind"/> (<see cref="JobStepKind.Custom"/>'s slot
    /// empty).
    /// </summary>
    public static IJobStepKind[] All()
    {
        var kinds = new IJobStepKind[(int)JobStepKind.Custom + 1];
        kinds[(int)JobStepKind.Find] = new CoreGameFindStep();
        kinds[(int)JobStepKind.WalkTo] = new CoreGameWalkToStep();
        kinds[(int)JobStepKind.Act] = new CoreGameActStep();
        kinds[(int)JobStepKind.Carry] = new CoreGameCarryStep();
        kinds[(int)JobStepKind.Deliver] = new CoreGameDeliverStep();
        kinds[(int)JobStepKind.Produce] = new CoreGameProduceStep();
        kinds[(int)JobStepKind.Rest] = new CoreGameRestStep();
        kinds[(int)JobStepKind.Consume] = new CoreGameConsumeStep();
        kinds[(int)JobStepKind.Take] = new CoreGameTakeStep();
        kinds[(int)JobStepKind.Custom] = null!;
        return kinds;
    }
}

/// <summary>
/// The base of the library's steps: every use is accepted (a step list's library steps are checked by the list,
/// <see cref="StepListWork"/>).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class LibraryStep : IJobStepKind
{
    /// <inheritdoc/>
    public virtual IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    /// <inheritdoc/>
    public abstract StepOutcome Begin(in WorkContext job, JobState state, JobStep step);

    /// <inheritdoc/>
    public virtual StepOutcome Continue(in WorkContext job, JobState state, JobStep step) => StepOutcome.Done;

    /// <inheritdoc/>
    public virtual int Cost(in WorkContext job, JobStep step) => 0;
}

/// <summary>
/// <c>work.step.find</c>: the step's query (<see cref="JobStep.Query"/>) asked once; its cell into the step's target slot
/// (<see cref="JobStep.Target"/>), nothing found: the step cannot be done.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Find)]
public class CoreGameFindStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        var found = step.Query!.Find(job);
        if (found == MapPos.None) return StepOutcome.Failed;
        state.SetTarget(step.Target.Index, found);
        return StepOutcome.Done;
    }
}

/// <summary>
/// <c>work.step.walkTo</c>: to a found target, leaving the building first with the worker's <c>LeaveBuilding</c> (S 00776f40)
/// and walking with <c>MoveToCell</c> (S 00658000, <see cref="StepBehaviour.StartWalk"/>) in state 0x1d; home
/// (<see cref="JobTarget.Door"/>) with the gatherers' <c>ReturnHome</c> (S 0065c370's way back) in state 0x21. Its phases in
/// <see cref="JobState.Phase"/>: <see cref="Leaving"/>, <see cref="Walking"/>, <see cref="GoingHome"/>; its cost the cells
/// from where the worker stands. A target no find gave, or a walk that cannot start: the step cannot be done.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.WalkTo)]
public class CoreGameWalkToStep : LibraryStep
{
    /// <summary>The phase while the worker leaves the building.</summary>
    public const int Leaving = 1;

    /// <summary>The phase while the worker walks to the target.</summary>
    public const int Walking = 2;

    /// <summary>The phase while the worker walks home.</summary>
    public const int GoingHome = 3;

    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        var (village, worker, b) = job;
        if (step.Target.IsDoor)
        {
            if (StepBehaviour.AtHome(job)) return StepOutcome.Done;
            state.Cost = HexGrid.Distance(worker.Cell, b.Entrance);
            state.Phase = GoingHome;
            worker.SetStateAndStartMovie(village.GathererJobs.GatherersOf(worker)!.ReturnHome, SettlerStates.ReturnHome);
            return StepOutcome.Running;
        }
        var dest = state.Targets[step.Target.Index];
        if (dest == MapPos.None) return StepOutcome.Failed;
        state.Cost = HexGrid.Distance(worker.Cell, dest);
        if (StepBehaviour.AtHome(job))
        {
            state.Phase = Leaving;
            return worker.SetStateAndStartMovie(worker.LeaveBuilding, SettlerStates.Work) ? StepOutcome.Running : StepOutcome.Failed;
        }
        worker.State = SettlerStates.Work;
        state.Phase = Walking;
        return StepBehaviour.StartWalk(worker, dest) ? StepOutcome.Running : StepOutcome.Failed;
    }

    /// <inheritdoc/>
    public override StepOutcome Continue(in WorkContext job, JobState state, JobStep step)
    {
        var (village, worker, _) = job;
        switch (state.Phase)
        {
            case Leaving:
                if (!worker.LeaveBuilding.Update()) return StepOutcome.Running;
                state.Phase = Walking;
                return StepBehaviour.StartWalk(worker, state.Targets[step.Target.Index]) ? StepOutcome.Running : StepOutcome.Failed;
            case Walking:
                return worker.Movement.IsBusy ? StepOutcome.Running : StepOutcome.Done;
            case GoingHome:
                if (!village.GathererJobs.GatherersOf(worker)!.ReturnHome.Update()) return StepOutcome.Running;
                worker.State = SettlerStates.Work;
                return StepOutcome.Done;
            default:
                throw new InvalidOperationException($"the job step {step.Kind} has no phase {state.Phase}");
        }
    }
}

/// <summary>
/// <c>work.step.act</c>: the worker's action timer of the step's kind (<see cref="JobStep.ActionKind"/>) for its ticks
/// (<see cref="StepBehaviour.ActTicks"/>: the production speed applied when the behaviour scales with it), in state 0x1d;
/// then a stamp (<c>lastWorkTick</c>). No ticks: done at once. Its cost the ticks.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Act)]
public class CoreGameActStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        int ticks = StepBehaviour.ActTicks(job, step.Ticks);
        if (ticks <= 0) return StepOutcome.Done;
        job.Worker.State = SettlerStates.Work;
        job.Worker.Timer.Start(step.ActionKind, ticks);
        state.Cost = state.Timer = ticks;
        state.Phase = 1;
        return StepOutcome.Running;
    }

    /// <inheritdoc/>
    public override StepOutcome Continue(in WorkContext job, JobState state, JobStep step)
    {
        if (--state.Timer > 0) return StepOutcome.Running;
        job.Village.GathererJobs.Stamp(job.Worker);
        return StepOutcome.Done;
    }

    /// <inheritdoc/>
    public override int Cost(in WorkContext job, JobStep step) => StepBehaviour.ActTicks(job, step.Ticks);
}

/// <summary>
/// <c>work.step.rest</c>: a wait of the step's ticks where the worker stands, in state 0x23. No ticks: done at once. Its cost
/// the ticks.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Rest)]
public class CoreGameRestStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        if (step.Ticks <= 0) return StepOutcome.Done;
        job.Worker.State = SettlerStates.Rest;
        state.Cost = state.Timer = step.Ticks;
        state.Phase = 1;
        return StepOutcome.Running;
    }

    /// <inheritdoc/>
    public override StepOutcome Continue(in WorkContext job, JobState state, JobStep step) =>
        --state.Timer > 0 ? StepOutcome.Running : StepOutcome.Done;

    /// <inheritdoc/>
    public override int Cost(in WorkContext job, JobStep step) => step.Ticks;
}

/// <summary>
/// <c>work.step.carry</c>: what the worker holds gone (<see cref="StepBehaviour.DropCarried"/>), a unit of the step's good in
/// its hands (<c>CreateCarriedPackage</c> S 0064cce0). Without a transport: nothing.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Carry)]
public class CoreGameCarryStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        if (job.Village.World.TryGetSystem<TransportSystem>(out var transport))
        {
            StepBehaviour.DropCarried(transport, job.Worker);
            transport.CreateCarriedPackage(job.Worker, step.Good!);
        }
        return StepOutcome.Done;
    }
}

/// <summary>
/// <c>work.step.deliver</c>: the carried unit out of the worker's hands into the building's input stock; nothing carried:
/// nothing.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Deliver)]
public class CoreGameDeliverStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        var (village, worker, b) = job;
        if (worker.CarriedGood is { } carried && village.World.TryGetSystem<TransportSystem>(out var t))
        {
            StepBehaviour.DropCarried(t, worker);
            b.InputStock.AddEntry(carried, 1);
            village.World.Emit(new BuildingStockChanged(b.Id));
        }
        return StepOutcome.Done;
    }
}

/// <summary>
/// <c>work.step.consume</c>: the carried unit used up, into no stock; nothing carried: nothing.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Consume)]
public class CoreGameConsumeStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        if (job.Village.World.TryGetSystem<TransportSystem>(out var used)) StepBehaviour.DropCarried(used, job.Worker);
        return StepOutcome.Done;
    }
}

/// <summary>
/// <c>work.step.take</c>: a unit of the step's good out of the building's input stock and requested again at once, as a
/// production cycle takes its recipe (<c>StartProductionCycle</c> S 005657c0); none there: the step cannot be done.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Take)]
public class CoreGameTakeStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        var b = job.Building;
        if (b.InputStock.GetCount(step.Good!) <= 0) return StepOutcome.Failed;
        b.InputStock.RemoveOne(step.Good!);
        b.Requests.AddRequest(step.Good!);
        job.Village.World.Emit(new BuildingStockChanged(b.Id));
        return StepOutcome.Done;
    }
}

/// <summary>
/// <c>work.step.produce</c>: the step's units into the building's output stock (<see cref="StepBehaviour.Produce"/>), its
/// production event counted once per decay period of the <see cref="JobStepKind.Act"/> ticks in its branch
/// (<see cref="StepBehaviour.ProductivityEvents"/>).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(JobStepKinds.Produce)]
public class CoreGameProduceStep : LibraryStep
{
    /// <inheritdoc/>
    public override StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        StepBehaviour.Produce(job, step.Good!, step.Amount, StepBehaviour.ProductivityEvents(job, state));
        return StepOutcome.Done;
    }
}
