using Core.Game.Work;

namespace Core.Game.Settlers;

public sealed partial class Worker
{
    /// <summary>
    /// The job a step-built work behaviour runs (<see cref="StepBehaviour"/>, docs/remake/mods.md §14.1), null without one:
    /// the remake's own, never set for a type of the original. Saved and checksummed by the village's remake state
    /// (<c>VillageRemakeStateSystem</c>), not by the worker's record, whose layout is the original's.
    /// </summary>
    public JobState? StepJob { get; internal set; }
}
