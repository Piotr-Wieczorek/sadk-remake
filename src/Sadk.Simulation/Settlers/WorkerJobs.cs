using Core.Game.Map.Kernels;
using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The worker's job movies (<c>NSettlers::Worker</c>, ctor S 0065d080) that the producing modes use: <c>ProduceGood</c>,
/// <c>Rest</c>, <c>BringGoodOut</c> (when a transport carries packages), <c>IdleOutside</c> and <c>ReturnFromIdle</c>; the
/// gatherers' and the scholar's movies (<see cref="Gatherers"/>, <see cref="VillageGathererJobs"/>, <see cref="VillageScholarJobs"/>); the catapult's
/// <see cref="CatapultAttack"/> (CatapultMovies.cs).
/// </summary>
public sealed partial class WorkerMovies
{
    internal WorkerMovies(Worker worker, VillageWorkerJobs jobs, VillageSystem village, ICarryWorld? carry, MilitarySystem? military)
    {
        ProduceGood = new ProduceGood(worker, jobs);
        Rest = new Rest(worker, jobs);
        IdleOutside = IdleWalk.Outside(worker, () => jobs.IdlePosition(worker, 0), () => jobs.IdlePosition(worker, 1),
            () => worker.LookAt = jobs.WorkplaceFlagCell(worker));
        ReturnFromIdle = IdleWalk.Return(worker, () => jobs.IdlePosition(worker, 0), () => jobs.WorkCellCentre(worker));
        if (carry is not null)
            BringGoodOut = new BringGoodOut(worker, carry, worker.System.Buildings, jobs, HandlingTimes.From(worker.System.Config),
                GathererMovies.NewLeaveBuilding(worker, village).Leave);
        if (carry is not null) Gatherers = new GathererMovies(worker, village, carry);
        if (military is not null) CatapultAttack = new CatapultAttack(worker, military, () => village.ById(worker.WorkplaceBuilding));
    }

    /// <summary>
    /// <c>CatapultAttack</c> (state 0x1d of mode 5) over the military; null in a world without a military system.
    /// </summary>
    public CatapultAttack? CatapultAttack { get; }

    /// <summary>
    /// <c>ProduceGood</c> (state 0x1d of modes 4, 6, 10).
    /// </summary>
    public ProduceGood ProduceGood { get; }

    /// <summary>
    /// <c>Rest</c> (state 0x23).
    /// </summary>
    public Rest Rest { get; }

    /// <summary>
    /// <c>IdleOutside</c> (state 0x0c).
    /// </summary>
    public IdleWalk IdleOutside { get; }

    /// <summary>
    /// <c>ReturnFromIdle</c> (state 0x13).
    /// </summary>
    public IdleWalk ReturnFromIdle { get; }

    /// <summary>
    /// <c>BringGoodOut</c> (state 0x35) over the transport's packages (<see cref="TransportSystem.Carry"/>); null in a world
    /// without a transport system.
    /// </summary>
    public BringGoodOut? BringGoodOut { get; }
}

/// <summary>
/// A two-leg fine walk of the idle movies (settlers-jobs.md §3.5.4, §3.5.5), a <c>NMovie::Package</c> of one
/// <c>MoveToFinePosition</c> whose step (<c>+0x08</c>, 0 from the constructor) names the leg:
/// <list type="bullet">
/// <item><c>IdleOutside</c> (S 0077ae80, S 0077aec0): step 1 to idle position 0, step 0x16 to idle position 1, then the
/// look-at set to the workplace's flag; the start of leg 2 returns false (no finished test in that call);</item>
/// <item><c>ReturnFromIdle</c> (S 0077d3d0, S 0077d420): look-at cleared, step 0x16 to idle position 0, step 0x0c to the fine
/// centre of the work cell;</item>
/// <item><c>LeaveBuildingFromIdle</c> (the same start, S 0077e510): step 0x16 to idle position 0, step 1 to the fine centre of
/// the cell one step in direction 1 from the building.</item>
/// </list>
/// A leg ends when the sub-movie is finished (the movement not busy). <c>ReturnFromIdle</c> and <c>LeaveBuildingFromIdle</c>
/// fall through to the sub-movie's finished test in the call that starts leg 2, so a walker already on the second point
/// finishes in that tick. Any other step returns false.
/// </summary>
public sealed partial class IdleWalk(SettlerCore owner, int firstStep, int secondStep, bool finishOnSecondStart,
    Func<FinePoint> first, Func<FinePoint> second, bool clearLookAt, Action? atEnd) : Movie(owner), ISavedIdleWalk
{
    /// <summary>
    /// <c>IdleOutside</c>: steps 1 and 0x16, no finished test when leg 2 starts.
    /// </summary>
    public static IdleWalk Outside(SettlerCore owner, Func<FinePoint> first, Func<FinePoint> second, Action atEnd) =>
        new(owner, 1, 0x16, false, first, second, false, atEnd);

    /// <summary>
    /// <c>ReturnFromIdle</c>: steps 0x16 and 0x0c.
    /// </summary>
    public static IdleWalk Return(SettlerCore owner, Func<FinePoint> first, Func<FinePoint> second) =>
        new(owner, 0x16, 0x0c, true, first, second, true, null);

    /// <summary>
    /// <c>LeaveBuildingFromIdle</c>: steps 0x16 and 1.
    /// </summary>
    public static IdleWalk LeaveFrom(SettlerCore owner, Func<FinePoint> first, Func<FinePoint> second) =>
        new(owner, 0x16, 1, true, first, second, true, null);

    /// <summary>
    /// <c>Package+0x08</c> <c>currentStep</c>: 0 before the start, then the first or the second leg's step; saved and hashed
    /// (<c>NMovie::Package::Store</c> S 0077dee0).
    /// </summary>
    public int Step { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (clearLookAt && Owner is Settler s) s.ClearLookAt();
        Step = firstStep;
        Owner.Movement.MoveToFinePos(first());
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (Step == firstStep)
        {
            if (!Owner.Movement.IsBusy)
            {
                Step = secondStep;
                Owner.Movement.MoveToFinePos(second());
            }
            if (!finishOnSecondStart) return false;
            if (Step != secondStep) return false;
        }
        else if (Step != secondStep) return false;
        if (Owner.Movement.IsBusy) return false;
        atEnd?.Invoke();
        return true;
    }

    /// <summary>
    /// The original's idle walks (<c>IdleOutside</c> S 0077ae00, <c>ReturnFromIdle</c> S 0077d350,
    /// <c>LeaveBuildingFromIdle</c> S 0077e490): the tag, <c>MoveToFinePosition</c> (nothing), the step
    /// (<c>NMovie::Package::Store</c> S 0077dee0: 0 not started, else the running leg's step).
    /// </summary>
    public void Save(SaveWriter w, string tag)
    {
        w.Section(tag, 0);
        w.Int32(Step);
    }

    public void Load(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        Step = r.Int32();
    }
}
