using Sadk.Engine;
using Sadk.Engine.Simulation;
using Core.Game.Settlers;
using Sadk.Engine.Content;

namespace Core.Game.Work;

/// <summary>
/// Working mode 5 (<c>BuildingWorkingMode_Catapult</c>): the catapult's worker shoots at a target and rests in 0x1e (its
/// movie in CatapultMovies.cs, the catapult in Catapult.cs).
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork mode 5, TryStartCatapultAttack</term><description>S 0065d660, S 0065d410, complete</description></item>
/// <item><term>Worker::Update 0x1d and 0x1e, mode 5</term><description>S 0065d7f0, complete</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Catapult)]
public class CatapultWork : WorkBehaviour
{
    /// <summary>
    /// <c>Worker::TryStartCatapultAttack</c> S 0065d410 (<see cref="Settlers.VillageWorkerJobs.TryStartCatapultAttack"/>).
    /// </summary>
    public override bool Start(in WorkContext job) =>
        job.Village.WorkerJobs.TryStartCatapultAttack(job.Worker, job.Building, job.Village.WorkerJobs.MoviesOf(job.Worker));

    /// <summary>
    /// State 0x1d of S 0065d7f0, mode 5: the attack finished → stamp, <c>Rest</c> in state 0x1e.
    /// </summary>
    public override void UpdateWork(in WorkContext job)
    {
        var movies = job.Village.WorkerJobs.MoviesOf(job.Worker);
        if (movies.CatapultAttack?.Update() != true) return;
        job.Worker.LastWorkTick = unchecked((uint)job.Village.World.Tick);
        job.Worker.SetStateAndStartMovie(movies.Rest, SettlerStates.SecondWork);
    }

    /// <summary>
    /// State 0x1e of S 0065d7f0, mode 5: the rest finished → <see cref="Settlers.VillageWorkerJobs.ChooseNextWork"/>.
    /// </summary>
    public override void UpdateSecondWork(in WorkContext job)
    {
        if (job.Village.WorkerJobs.MoviesOf(job.Worker).Rest.Update()) job.Village.WorkerJobs.ChooseNextWork(job.Worker);
    }

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 11 (<c>BuildingWorkingMode_Scholar</c>): the scholar digs (DiggingJobs.cs).
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork mode 11, the dig start</term><description>S 0065d660, complete (<see cref="Settlers.VillageScholarJobs.TryStartDigging"/>)</description></item>
/// <item><term>Worker::UpdateDiggingJob</term><description>S 0065ccc0, complete (<see cref="Settlers.VillageScholarJobs.UpdateDigging"/>)</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Scholar)]
public class ScholarWork : WorkBehaviour
{
    /// <inheritdoc/>
    public override bool Start(in WorkContext job) => job.Village.ScholarJobs.TryStartDigging(job.Worker);

    /// <inheritdoc/>
    public override bool UpdateJob(in WorkContext job) => job.Village.ScholarJobs.UpdateDigging(job.Worker);

    /// <inheritdoc/>
    public override bool IsScholar => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 8 (<c>BuildingWorkingMode_Idling</c>): the worker stands in state 0x1d without a job (a watch tower's).
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork mode 8</term><description>S 0065d660, complete: state 0x1d, no rest</description></item>
/// <item><term>Worker::Update BringGoodOut finished, mode 8</term><description>S 0065d7f0, complete: the next work</description></item>
/// <item><term>Worker::SetInitialStateInBuilding</term><description>S 0065c710, complete (<see cref="StartsInWork"/>)</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Idling)]
public class IdlingWork : WorkBehaviour
{
    /// <summary>
    /// State 0x1d, and no rest.
    /// </summary>
    public override bool Start(in WorkContext job)
    {
        job.Worker.State = SettlerStates.Work;
        return true;
    }

    /// <inheritdoc/>
    public override void BringOutFinished(in WorkContext job) => job.Village.WorkerJobs.ChooseNextWork(job.Worker);

    /// <inheritdoc/>
    public override bool StartsInWork => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 9 (<c>BuildingWorkingMode_Sacrifice</c>): the worker of a sacrifice building has no job; the building has the
/// sacrifice part (Sacrifices/).
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork mode 9</term><description>S 0065d660, complete: nothing, no rest</description></item>
/// <item><term>Worker::Update BringGoodOut finished, mode 9</term><description>S 0065d7f0, complete: the next work</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Sacrifice)]
public class SacrificeWork : WorkBehaviour
{
    /// <summary>
    /// Nothing, and no rest.
    /// </summary>
    public override bool Start(in WorkContext job) => true;

    /// <inheritdoc/>
    public override void BringOutFinished(in WorkContext job) => job.Village.WorkerJobs.ChooseNextWork(job.Worker);

    /// <inheritdoc/>
    public override bool IsSacrifice => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}
