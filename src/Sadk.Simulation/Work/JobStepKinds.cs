using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The step kinds a mod adds to the step library (docs/remake/mods.md §14.4): the registry of <see cref="IJobStepKind"/>.
/// </summary>
[ModApi]
public static class JobStepKinds
{
    /// <summary>
    /// The registry of the step kinds.
    /// </summary>
    public const string Registry = "jobStep";
}

/// <summary>
/// What a step did this tick (<see cref="IJobStepKind"/>): it runs on next tick, it is done (the next step follows in the same
/// tick), or it cannot be done (the job's next branch runs, <see cref="Job.Otherwise"/>, or the job ends after the last).
/// </summary>
[ModApi]
public enum StepOutcome { Running, Done, Failed }

/// <summary>
/// A kind of job step a mod adds to the step library, beside its own (<see cref="JobStepKind"/>): a step list names it as its
/// element (<c>&lt;guild.pray ticks="40"/&gt;</c>, the element's attributes its parameters) and a step behaviour appends it
/// with <see cref="Job.Do"/>. <see cref="Begin"/> runs when the step is reached; a step that takes time sets the job's
/// <see cref="JobState.Phase"/> (not 0), and <see cref="Continue"/> runs every tick after until it is done or fails. The step
/// keeps its progress in the job's <see cref="JobState.Phase"/>, <see cref="JobState.Timer"/> and <see cref="JobState.Cost"/>,
/// which the save keeps, and reads its parameters from <see cref="JobStep.Parameters"/>; one object serves every match, so it
/// holds no state of its own. <see cref="ISlotUseCheck.CheckParameters"/> checks a step list's use of it when the mods load.
/// <code><![CDATA[
/// [SlotImplementation("guild.pray")]
/// public sealed class Pray : IJobStepKind
/// {
///     public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
///         use.Int("ticks", 0) < 1 ? new[] { "ticks must be 1 or more" } : Array.Empty<string>();
///
///     public StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
///     {
///         job.Worker.State = SettlerStates.Rest;
///         state.Cost = state.Timer = step.Parameters!.Int("ticks", 0);
///         state.Phase = 1;
///         return StepOutcome.Running;
///     }
///
///     public StepOutcome Continue(in WorkContext job, JobState state, JobStep step) =>
///         --state.Timer > 0 ? StepOutcome.Running : StepOutcome.Done;
///
///     public int Cost(in WorkContext job, JobStep step) => step.Parameters!.Int("ticks", 0);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot(JobStepKinds.Registry, Pieces = true)]
public interface IJobStepKind : ISlotUseCheck
{
    /// <summary>
    /// The step is reached: done at once, failed, or running (with <see cref="JobState.Phase"/> set to a value other than 0).
    /// </summary>
    StepOutcome Begin(in WorkContext job, JobState state, JobStep step);

    /// <summary>
    /// A tick of a running step (its <see cref="JobState.Phase"/> as <see cref="Begin"/> or the last call set it).
    /// </summary>
    StepOutcome Continue(in WorkContext job, JobState state, JobStep step) => StepOutcome.Done;

    /// <summary>
    /// The step's share of the job's cycle time before it begins, in the job's measure (ticks of acts, cells of walks): what the
    /// building's progress counts for it ahead. Once it runs, its progress is <see cref="JobState.Cost"/> less
    /// <see cref="JobState.Timer"/>.
    /// </summary>
    int Cost(in WorkContext job, JobStep step) => 0;
}

/// <summary>
/// Registers a step kind (<see cref="IJobStepKind"/>) under its name, which a step list writes as the step's element; a later
/// mod's class under the same name replaces it.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class JobStepKindAttribute(string name) : NamedAttribute(name);
