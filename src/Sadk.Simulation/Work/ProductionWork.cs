using Sadk.Engine;
using Sadk.Engine.Simulation;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;

namespace Core.Game.Work;

/// <summary>
/// The working modes whose worker works inside the building: 4 settler breeding, 6 producing, 10 animal breeding
/// (settlers-jobs.md §3.5; <c>Worker::ChooseNextWork</c> S 0065d660, <c>Worker::Update</c> S 0065d7f0).
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork, modes 4, 6, 10</term><description>S 0065d660, complete (<see cref="Start"/>)</description></item>
/// <item><term>Worker::Update 0x1d, modes 4, 6, 10</term><description>S 0065d7f0, complete (<see cref="UpdateWork"/>)</description></item>
/// <item><term>Worker::Update 0x24, modes 4, 10</term><description>S 0065d7f0, complete (<see cref="SettlerBreedingWork.Release"/>,
/// <see cref="AnimalBreedingWork.Release"/>)</description></item>
/// <item><term>GetWorkProgress, modes 4, 6, 10</term><description>S 0065ce80, complete (<see cref="Progress"/>)</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ProductionWork : WorkBehaviour
{
    /// <summary>
    /// Step 3 of <c>ChooseNextWork</c> S 0065d660 for modes 4, 6 and 10: when <c>CanStartProduction</c> holds,
    /// <c>ReturnFromIdle</c> at the idle position, else <c>ProduceGood</c> (0x1d).
    /// </summary>
    public override bool Start(in WorkContext job)
    {
        var (village, worker, b) = job;
        var movies = village.WorkerJobs.MoviesOf(worker);
        if (!village.CanStartProduction(b)) return false;
        if (village.WorkerJobs.IsAtIdlePosition(worker)) return worker.SetStateAndStartMovie(movies.ReturnFromIdle, SettlerStates.CarrierEnterOrReturnFromIdle);
        return worker.SetStateAndStartMovie(movies.ProduceGood, SettlerStates.Work);
    }

    /// <summary>
    /// State 0x1d of <c>Worker::Update</c> S 0065d7f0: <c>ProduceGood</c> finished → stamp <c>lastWorkTick</c>, then
    /// <see cref="Produced"/>.
    /// </summary>
    public override void UpdateWork(in WorkContext job)
    {
        if (!job.Village.WorkerJobs.MoviesOf(job.Worker).ProduceGood.Update()) return;
        job.Worker.LastWorkTick = unchecked((uint)job.Village.World.Tick);
        Produced(job);
    }

    /// <summary>
    /// What follows a finished <c>ProduceGood</c>: mode 6 brings the product out, 4 and 10 go to 0x24.
    /// </summary>
    protected virtual void Produced(in WorkContext job) => job.Worker.State = SettlerStates.ReleaseProduct;

    /// <summary>
    /// <c>GetWorkProgress</c> S 0065ce80 for modes 4, 6 and 10: in state 0x1d the <c>ProduceGood</c> progress of the action
    /// timer (<see cref="Worker.ProduceGoodProgress"/>), else 1.0.
    /// </summary>
    public override float Progress(in WorkContext job) =>
        job.Worker.State == SettlerStates.Work ? Worker.ProduceGoodProgress(job.Worker.Timer.Total, job.Worker.Timer.Remaining) : 1f;
}

/// <summary>
/// Working mode 6 (<c>BuildingWorkingMode_Producing</c>): the product brought out after each cycle; the production time
/// scaled by the production-speed factor; a mine when the type's size is 8.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Producing)]
public class ProducingWork : ProductionWork
{
    /// <summary>
    /// State 0x1d of S 0065d7f0, mode 6: <c>BringGoodOut</c> when the worker has the movie, else rest.
    /// </summary>
    protected override void Produced(in WorkContext job)
    {
        if (job.Village.WorkerJobs.MoviesOf(job.Worker).BringGoodOut is { } bringOut) job.Worker.SetStateAndStartMovie(bringOut, SettlerStates.BringGoodOut);
        else job.Village.WorkerJobs.RestOrIdleOutside(job.Worker);
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;

    /// <summary>
    /// <c>size == 8</c> (<see cref="MineRules.MineSize"/>) with working mode 6.
    /// </summary>
    public override bool IsMine(BuildingDef type) => type.Size == MineRules.MineSize;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 4 (<c>BuildingWorkingMode_SettlerBreeding</c>): the produced settler good released after the cycle.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.SettlerBreeding)]
public class SettlerBreedingWork : ProductionWork
{
    /// <summary>
    /// State 0x24 of S 0065d7f0, mode 4: the produced settler good released one per spawn cooldown while the building can
    /// supply it, each release counted in the owner's statistics (<c>Statistics::AddGoodAmount(owner, good, 1)</c>); rest
    /// when there is none or the building cannot supply it.
    /// </summary>
    public override void Release(in WorkContext job)
    {
        var (village, worker, b) = job;
        var produced = b.Definition.Production.ProducedSettler?.Entry;
        if (produced is null || !VillageSystem.CanSupplyGood(b, produced))
        {
            village.WorkerJobs.RestOrIdleOutside(worker);
            return;
        }
        if (b.SpawnCooldown == 0)
        {
            village.SpawnSettlerOfGood(b, produced);
            if (village.World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(worker.Owner, produced, 1);
        }
    }

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 10 (<c>BuildingWorkingMode_AnimalBreeding</c>): the produced animal released after the cycle; no start with
/// more than 19 animals in the block, unless fewer than 5 of them are of the bred type; the production time scaled by the production-speed factor.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.AnimalBreeding)]
public class AnimalBreedingWork : ProductionWork
{
    /// <summary>
    /// State 0x24 of S 0065d7f0, mode 10: with a produced animal, entry 0 of the goods list taken from the output stock and
    /// the animal spawned walking at the building cell; then rest.
    /// </summary>
    public override void Release(in WorkContext job)
    {
        var (village, worker, b) = job;
        if (b.Definition.Production.ProducedSettler?.Entry is { } produced)
        {
            var slot = b.Definition.Production.Product;
            if (slot.Good?.Entry is { } good) b.OutputStock.RemoveEntry(good, slot.Amount);
            village.ResourceSys?.SpawnAnimalWalking(produced, b.Cell);
        }
        village.WorkerJobs.RestOrIdleOutside(worker);
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;

    /// <inheritdoc/>
    public override bool LimitsAnimalsInBlock => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}
