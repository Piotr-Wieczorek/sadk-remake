using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The step kinds of the step library (docs/remake/mods.md §14.4): the registry of <see cref="IJobStepKind"/>. The library's
/// own steps are core.game's pieces under the names below (<see cref="LibrarySteps"/>), one per <see cref="JobStepKind"/>
/// but <see cref="JobStepKind.Custom"/>; a mod registers a class under one of them to replace or wrap that step for every
/// job (a step list's element and a coded behaviour's <see cref="Job"/> alike), and a step of its own under a name of its
/// own.
/// </summary>
[ModApi]
public static class JobStepKinds
{
    /// <summary>
    /// The registry of the step kinds.
    /// </summary>
    public const string Registry = "jobStep";

    /// <summary><see cref="JobStepKind.Find"/>: <c>&lt;Find/&gt;</c>, <see cref="Job.Find"/>.</summary>
    public const string Find = "work.step.find";

    /// <summary><see cref="JobStepKind.WalkTo"/>: <c>&lt;WalkTo/&gt;</c>, <see cref="Job.WalkTo"/>.</summary>
    public const string WalkTo = "work.step.walkTo";

    /// <summary><see cref="JobStepKind.Act"/>: <c>&lt;Act/&gt;</c>, <see cref="Job.Act"/>.</summary>
    public const string Act = "work.step.act";

    /// <summary><see cref="JobStepKind.Carry"/>: <c>&lt;Carry/&gt;</c>, <see cref="Job.Carry"/>.</summary>
    public const string Carry = "work.step.carry";

    /// <summary><see cref="JobStepKind.Deliver"/>: <c>&lt;Deliver/&gt;</c>, <see cref="Job.Deliver"/>.</summary>
    public const string Deliver = "work.step.deliver";

    /// <summary><see cref="JobStepKind.Produce"/>: <c>&lt;Produce/&gt;</c>, <see cref="Job.Produce(RegistryEntry, int)"/>.</summary>
    public const string Produce = "work.step.produce";

    /// <summary><see cref="JobStepKind.Rest"/>: <c>&lt;Rest/&gt;</c>, <see cref="Job.Rest"/>.</summary>
    public const string Rest = "work.step.rest";

    /// <summary><see cref="JobStepKind.Consume"/>: <c>&lt;Consume/&gt;</c>, <see cref="Job.Consume"/>.</summary>
    public const string Consume = "work.step.consume";

    /// <summary><see cref="JobStepKind.Take"/>: <c>&lt;Take/&gt;</c>, <see cref="Job.Take"/>.</summary>
    public const string Take = "work.step.take";

    /// <summary>
    /// The name of a library step's piece; null for <see cref="JobStepKind.Custom"/> (a step names its kind itself,
    /// <see cref="JobStep.Custom"/>).
    /// </summary>
    public static string? NameOf(JobStepKind kind) => kind switch
    {
        JobStepKind.Find => Find,
        JobStepKind.WalkTo => WalkTo,
        JobStepKind.Act => Act,
        JobStepKind.Carry => Carry,
        JobStepKind.Deliver => Deliver,
        JobStepKind.Produce => Produce,
        JobStepKind.Rest => Rest,
        JobStepKind.Consume => Consume,
        JobStepKind.Take => Take,
        _ => null,
    };

    /// <summary>
    /// Whether <paramref name="name"/> is one of the library's step names (a step list writes those steps by their element,
    /// <c>&lt;Act/&gt;</c>, never by the piece's name).
    /// </summary>
    public static bool IsLibraryStep(string name)
    {
        for (var k = JobStepKind.Find; k < JobStepKind.Custom; k++)
            if (NameOf(k) == name) return true;
        return false;
    }
}

/// <summary>
/// The step kinds a world's jobs run by (<see cref="Village.VillageSystem.StepKinds"/>): each library step's piece as the
/// match's named implementations hold it (core.game's <see cref="LibrarySteps"/> unless a mod registers one under its name),
/// resolved once per world, and a mod's own kind as its step names it. One array read per step, no lookup.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class JobStepKindSet
{
    readonly IJobStepKind[] kinds;

    JobStepKindSet(IJobStepKind[] kinds) => this.kinds = kinds;

    /// <summary>
    /// The kind of a library step (<see cref="JobStepKind.Custom"/> has none: a mod's step names its own).
    /// </summary>
    public IJobStepKind this[JobStepKind kind] => kinds[(int)kind];

    /// <summary>
    /// The kind that runs <paramref name="step"/>: its own for a mod's step, else the library step's.
    /// </summary>
    public IJobStepKind Of(JobStep step) => step.Kind == JobStepKind.Custom ? step.Custom! : kinds[(int)step.Kind];

    /// <summary>
    /// The library's steps as core.game's pieces run them: what a world without a mod set's names uses.
    /// </summary>
    public static JobStepKindSet Base { get; } = new(LibrarySteps.All());

    /// <summary>
    /// The library's steps from <paramref name="named"/>: each name's top piece, core.game's where nothing is registered
    /// under it.
    /// </summary>
    public static JobStepKindSet Resolve(NamedImplementations? named)
    {
        if (named is null) return Base;
        var kinds = LibrarySteps.All();
        for (var k = JobStepKind.Find; k < JobStepKind.Custom; k++)
            if (named.TryGet<IJobStepKind>(JobStepKinds.Registry, JobStepKinds.NameOf(k)!, out var piece)) kinds[(int)k] = piece;
        return new JobStepKindSet(kinds);
    }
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
