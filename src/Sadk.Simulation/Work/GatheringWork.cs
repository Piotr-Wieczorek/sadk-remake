using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The gatherers, whose worker works outside: working modes 0 foresting, 1 mining, 2 farming, 3 fishing, 7 hunting
/// (settlers-jobs.md §3.5.2, §3.5.3, §3.5.5; map-resources.md §3.8-§3.10). Their movies are <see cref="GathererMovies"/>;
/// a worker without them (a world without a transport) starts nothing and has no job state.
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>ChooseNextWork, modes 0, 1, 2, 3, 7; StartMiningOrAfforestJob</term><description>S 0065d660, S 0065c490,
/// complete (<see cref="Start(in WorkContext, GathererMovies)"/>)</description></item>
/// <item><term>UpdateAfforestJob, UpdateMiningJob, UpdateMiningOrAfforestJob, UpdateFishingJob, UpdateHuntingJob</term>
/// <description>S 0065c430, S 0065c590, S 0065c4e0, S 0065c370, S 0065c610, complete
/// (<see cref="UpdateJob(in WorkContext, GathererMovies)"/>)</description></item>
/// <item><term>NMovie::Working::Start, ::Update by mode</term><description>S 0077eda0, S 0077ebf0, complete
/// (<see cref="WorkBehaviour.WorkActionKind"/>, <see cref="WorkBehaviour.FinishWorking"/>)</description></item>
/// <item><term>PickupProduct::Start, the hunter's good</term><description>S 00777f80, complete (<see cref="HuntingWork.ProductGood"/>)</description></item>
/// <item><term>GetWorkProgress, modes 0, 1, 2, 3, 7</term><description>S 0065ce80, complete (<see cref="WorkBehaviour.Progress"/>)</description></item>
/// <item><term>UpdateWorkplaceWork, the work's reference</term><description>S 006c88c0, complete (<see cref="WorkBehaviour.WorkTarget"/>)</description></item>
/// </list>
/// "Stamp" sets <c>lastWorkTick</c>, "count" registers a production event of the workplace
/// (<c>Statistics::RegisterProductionEvent</c>).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class GatheringWork : WorkBehaviour
{
    /// <summary>
    /// Step 3 of <c>ChooseNextWork</c> S 0065d660 for a gatherer, with its movies; the start result (false: rest). The
    /// worker's own <c>LeaveBuilding</c> handles a start at the idle position.
    /// </summary>
    public sealed override bool Start(in WorkContext job) => job.Village.GathererJobs.GatherersOf(job.Worker) is { } g && Start(job, g);

    /// <summary>
    /// The start of the gatherer's job.
    /// </summary>
    protected abstract bool Start(in WorkContext job, GathererMovies g);

    /// <summary>
    /// The gatherer's work states of <c>Worker::Update</c> S 0065d7f0; true when the state was the job's.
    /// </summary>
    public sealed override bool UpdateJob(in WorkContext job) => job.Village.GathererJobs.GatherersOf(job.Worker) is { } g && UpdateJob(job, g);

    /// <summary>
    /// The gatherer's work states, with its movies.
    /// </summary>
    protected abstract bool UpdateJob(in WorkContext job, GathererMovies g);

    /// <summary>
    /// <c>NMovie::GetProgressFromStep8to10</c> S 0077d1f0 of the job's movie × 0.75 in state 0x1d (<see cref="Worker.StepProgress"/>);
    /// on the way back 0.75 + 0.25 × the way's progress (<see cref="WayBackProgress"/>); else 1.0. The movies are read as the
    /// worker has them, never created.
    /// </summary>
    public sealed override float Progress(in WorkContext job)
    {
        if (job.Worker.Movies?.Gatherers is not { } g) return 1f;
        if (job.Worker.State == SettlerStates.Work) return Worker.StepProgress(JobMovie(g).CurrentStep) * 0.75f;
        return WayBackProgress(job.Worker, g) is { } back ? back * 0.25f + 0.75f : 1f;
    }

    /// <summary>
    /// The job's movie in state 0x1d (<c>GoAfforest</c>, <c>GoMining</c>, <c>GoFishing</c>, <c>GoHunting</c>).
    /// </summary>
    protected abstract MoviePackage JobMovie(GathererMovies g);

    /// <summary>
    /// In state 0x20 the <c>BringGoodHome</c> progress (S 0077c7d0, <see cref="Worker.BringGoodHomeProgress"/>); null in any
    /// other state.
    /// </summary>
    protected virtual float? WayBackProgress(Worker worker, GathererMovies g) =>
        worker.State == SettlerStates.BringGoodHome ? Worker.BringGoodHomeProgress(g.BringGoodHome.CurrentStep) : null;

    /// <summary>
    /// The centre of the linked deposit's cell (<c>+0x20</c>), null without one.
    /// </summary>
    protected static FinePos? DepositCell(in WorkContext job) =>
        job.Building.Deposit.IsValid && job.Village.ResourceSys?.DepositById(job.Building.Deposit) is { } d ? HexGrid.SampleVertex(d.Cell) : null;

    /// <summary>
    /// Stamp, then with the work done (<paramref name="caught"/>) count and <c>BringGoodHome</c> (0x20), else <c>ReturnHome</c>
    /// (0x21).
    /// </summary>
    protected static void BringHomeOrReturn(in WorkContext job, GathererMovies g, bool caught)
    {
        job.Village.GathererJobs.Stamp(job.Worker);
        if (!caught)
        {
            job.Worker.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
            return;
        }
        job.Village.GathererJobs.RegisterProductionEvent(job.Building);
        job.Worker.SetStateAndStartMovie(g.BringGoodHome, SettlerStates.BringGoodHome);
    }
}

/// <summary>
/// Working mode 0 (<c>BuildingWorkingMode_Foresting</c>): the forester plants and sows.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Foresting)]
public class ForestingWork : GatheringWork
{
    /// <summary>
    /// <c>GoAfforest</c> (0x1d).
    /// </summary>
    protected override bool Start(in WorkContext job, GathererMovies g) => job.Worker.SetStateAndStartMovie(g.GoAfforest, SettlerStates.Work);

    /// <summary>
    /// 0x1d: <c>GoAfforest</c> finished → stamp, count, <c>ReturnHome</c> (0x21).
    /// </summary>
    protected override bool UpdateJob(in WorkContext job, GathererMovies g)
    {
        if (job.Worker.State != SettlerStates.Work) return false;
        if (!g.GoAfforest.Update()) return true;
        job.Village.GathererJobs.Stamp(job.Worker);
        job.Village.GathererJobs.RegisterProductionEvent(job.Building);
        job.Worker.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
        return true;
    }

    /// <summary>
    /// The linked deposit sown (<see cref="ResourceSystem.Sow"/>).
    /// </summary>
    public override void FinishWorking(in WorkContext job)
    {
        if (job.Village.GathererJobs.LinkedDeposit(job.Worker) is { } d) job.Village.ResourceSys!.Sow(d, job.Building.Id);
    }

    protected override MoviePackage JobMovie(GathererMovies g) => g.GoAfforest;

    /// <summary>
    /// In state 0x21 the <c>ReturnHome</c> progress (S 0077bf60, <see cref="Worker.ReturnHomeProgress"/>).
    /// </summary>
    protected override float? WayBackProgress(Worker worker, GathererMovies g) =>
        worker.State == SettlerStates.ReturnHome ? Worker.ReturnHomeProgress(g.ReturnHome.CurrentStep) : null;

    /// <inheritdoc/>
    public override FinePos? WorkTarget(in WorkContext job) => DepositCell(job);

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 1 (<c>BuildingWorkingMode_Mining</c>): the woodcutter and the stone pit harvest the linked deposit.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Mining)]
public class MiningWork : GatheringWork
{
    /// <summary>
    /// <c>GoMining</c> (0x1d).
    /// </summary>
    protected override bool Start(in WorkContext job, GathererMovies g) => job.Worker.SetStateAndStartMovie(g.GoMining, SettlerStates.Work);

    /// <summary>
    /// 0x1d: <c>GoMining</c> finished → stamp; with step 10 count and <c>BringGoodHome</c>, else <c>ReturnHome</c>.
    /// </summary>
    protected override bool UpdateJob(in WorkContext job, GathererMovies g)
    {
        if (job.Worker.State != SettlerStates.Work) return false;
        if (g.GoMining.Update()) BringHomeOrReturn(job, g, g.GoMining.CurrentStep == MovieSteps.Work);
        return true;
    }

    /// <summary>
    /// The linked deposit unlinked and harvested (<see cref="ResourceSystem.HarvestDepositAt"/>).
    /// </summary>
    public override void FinishWorking(in WorkContext job)
    {
        if (job.Village.GathererJobs.LinkedDeposit(job.Worker) is not { } d) return;
        job.Village.GathererJobs.UnlinkDeposit(job.Building, d);
        job.Village.ResourceSys!.HarvestDepositAt(d.Cell, job.Building.Id);
    }

    protected override MoviePackage JobMovie(GathererMovies g) => g.GoMining;

    /// <summary>
    /// The linked deposit's fine position (the mining work object, <c>FindWorkObject</c> S 006c8650), null without one.
    /// </summary>
    public override FinePos? WorkTarget(in WorkContext job) =>
        job.Building.Deposit.IsValid && job.Village.ResourceSys?.DepositById(job.Building.Deposit) is { } work ? work.FinePos : null;

    /// <inheritdoc/>
    public override bool LinksDeposit => true;

    /// <inheritdoc/>
    public override bool PutsDownExtraUnits => true;

    /// <inheritdoc/>
    public override bool WorksAtDeposit => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 2 (<c>BuildingWorkingMode_Farming</c>): the farmer reaps a linked deposit, or sows a field.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Farming)]
public class FarmingWork : GatheringWork
{
    /// <summary>
    /// <c>StartMiningOrAfforestJob</c> S 0065c490: with a linked deposit <c>GoMining</c> (0x1d), else <c>GoAfforest</c> (0x1e).
    /// </summary>
    protected override bool Start(in WorkContext job, GathererMovies g) => job.Building.Deposit.IsValid
        ? job.Worker.SetStateAndStartMovie(g.GoMining, SettlerStates.Work)
        : job.Worker.SetStateAndStartMovie(g.GoAfforest, SettlerStates.SecondWork);

    /// <summary>
    /// 0x1e: <c>GoAfforest</c> finished → stamp, <c>ReturnHome</c> (no count); 0x1d as mining's.
    /// </summary>
    protected override bool UpdateJob(in WorkContext job, GathererMovies g)
    {
        if (job.Worker.State == SettlerStates.SecondWork)
        {
            if (!g.GoAfforest.Update()) return true;
            job.Village.GathererJobs.Stamp(job.Worker);
            job.Worker.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
            return true;
        }
        if (job.Worker.State != SettlerStates.Work) return false;
        if (g.GoMining.Update()) BringHomeOrReturn(job, g, g.GoMining.CurrentStep == MovieSteps.Work);
        return true;
    }

    /// <summary>
    /// Kind 5 (sowing instead of reaping) when the deposit is not grown or is being removed.
    /// </summary>
    public override int WorkActionKind(in WorkContext job, bool grown) => grown ? ActionKinds.Work : ActionKinds.AlternativeWork;

    /// <summary>
    /// An available deposit unlinked and harvested, else sown.
    /// </summary>
    public override void FinishWorking(in WorkContext job)
    {
        if (job.Village.GathererJobs.LinkedDeposit(job.Worker) is not { } d) return;
        var resources = job.Village.ResourceSys!;
        if (d.IsAvailable)
        {
            job.Village.GathererJobs.UnlinkDeposit(job.Building, d);
            resources.HarvestDepositAt(d.Cell, job.Building.Id);
        }
        else resources.Sow(d, job.Building.Id);
    }

    protected override MoviePackage JobMovie(GathererMovies g) => g.GoMining;

    /// <inheritdoc/>
    public override FinePos? WorkTarget(in WorkContext job) => DepositCell(job);

    /// <inheritdoc/>
    public override bool LinksDeposit => true;

    /// <inheritdoc/>
    public override bool PutsDownExtraUnits => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 3 (<c>BuildingWorkingMode_Fishing</c>): the fisher takes from a fishing spot.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Fishing)]
public class FishingWork : GatheringWork
{
    /// <summary>
    /// <c>GoFishing</c> (0x1d).
    /// </summary>
    protected override bool Start(in WorkContext job, GathererMovies g) => job.Worker.SetStateAndStartMovie(g.GoFishing, SettlerStates.Work);

    /// <summary>
    /// 0x1d: <c>GoFishing</c> finished → stamp; with step 10 count and <c>BringGoodHome</c>, else <c>ReturnHome</c>.
    /// </summary>
    protected override bool UpdateJob(in WorkContext job, GathererMovies g)
    {
        if (job.Worker.State != SettlerStates.Work) return false;
        if (g.GoFishing.Update()) BringHomeOrReturn(job, g, g.GoFishing.CurrentStep == MovieSteps.Work);
        return true;
    }

    /// <summary>
    /// One unit of the field connection (<c>FieldConnection::ConsumeFieldResource</c> S 0055c860: the link is dropped when
    /// the cell is or becomes empty), or without one, one unit of the product's mining good within <c>cfg FishingDistance</c>
    /// of the worker's cell (<c>ConsumeResourceNear</c>).
    /// </summary>
    public override void FinishWorking(in WorkContext job)
    {
        var (village, worker, b) = job;
        var map = village.World.System<MapSystem>();
        if (!b.FieldConnection.IsNone)
        {
            if (!map.InMap(b.FieldConnection) || !map.ConsumeAnyResourceAt(b.FieldConnection)) b.FieldConnection = MapPos.None;
        }
        else if (VillageSystem.ProductMiningGood(b.Definition) is { Id: var type })
            map.ConsumeResourceNear(worker.Cell, village.GameConfig.FishingDistance, type);
    }

    protected override MoviePackage JobMovie(GathererMovies g) => g.GoFishing;

    /// <summary>
    /// The centre of the field connection's cell, null without one.
    /// </summary>
    public override FinePos? WorkTarget(in WorkContext job) =>
        job.Building.FieldConnection.IsNone ? null : HexGrid.SampleVertex(job.Building.FieldConnection);

    /// <inheritdoc/>
    public override bool PutsDownExtraUnits => true;

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}

/// <summary>
/// Working mode 7 (<c>BuildingWorkingMode_Hunting</c>): the hunter hunts the linked animal.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(WorkBehaviourNames.Hunting)]
public class HuntingWork : GatheringWork
{
    /// <summary>
    /// <c>GoHunting</c> (0x1d).
    /// </summary>
    protected override bool Start(in WorkContext job, GathererMovies g) => job.Worker.SetStateAndStartMovie(g.GoHunting, SettlerStates.Work);

    /// <summary>
    /// 0x1d: <c>GoHunting</c> finished → stamp; with step 10 count and <c>BringGoodHome</c>; else a still linked animal is
    /// unlinked with erasing (<c>VillageLink_UnlinkHuntedAnimal(b, a, true)</c>) and <c>ReturnHome</c>.
    /// </summary>
    protected override bool UpdateJob(in WorkContext job, GathererMovies g)
    {
        if (job.Worker.State != SettlerStates.Work) return false;
        if (!g.GoHunting.Update()) return true;
        if (g.GoHunting.CurrentStep != MovieSteps.Work)
        {
            job.Village.GathererJobs.Stamp(job.Worker);
            var b = job.Building;
            if (b.Animal.IsValid && job.Village.ResourceSys?.AnimalById(b.Animal) is { } a) job.Village.ResourceSys.UnlinkHunter(b.Id, a, true);
            job.Worker.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
        }
        else BringHomeOrReturn(job, g, true);
        return true;
    }

    /// <summary>
    /// With a linked animal, while the animal's stack for the owner's tribe is not exhausted, the good popped from it
    /// (<c>PopStackGood</c>) instead of <paramref name="product"/>; an animal whose stack is then exhausted starts
    /// disappearing (state 8).
    /// </summary>
    public override int ProductGood(in WorkContext job, int product)
    {
        var (village, _, b) = job;
        if (!b.Animal.IsValid || village.ResourceSys?.AnimalById(b.Animal) is not { } animal) return product;
        var tribe = village.OwnerTribe(b);
        if (!ResourceSystem.IsStackFull(animal, tribe)) product = village.ResourceSys.PopStackGood(animal, tribe)?.Id ?? -1;
        if (ResourceSystem.IsStackFull(animal, tribe)) village.ResourceSys.StartDisappearing(animal);
        return product;
    }

    protected override MoviePackage JobMovie(GathererMovies g) => g.GoHunting;

    /// <summary>
    /// The centre of the hunted animal's current cell, null without one.
    /// </summary>
    public override FinePos? WorkTarget(in WorkContext job) =>
        job.Building.Animal.IsValid && job.Village.ResourceSys?.AnimalById(job.Building.Animal) is { } a ? HexGrid.SampleVertex(a.Cell) : null;

    /// <summary>
    /// While an animal is linked: it walks (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => job.Building.Animal.IsValid;

    /// <inheritdoc/>
    public override bool HuntsAnimal => true;

    /// <inheritdoc/>
    public override bool PutsDownExtraUnits => true;
}
