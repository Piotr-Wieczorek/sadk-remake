using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::ReturnToWorkingPlace</c> (<c>Start</c> S 0077eeb0, <c>Update</c> S 0077f020; sub-movies from the ctor S 0077ef80):
/// <c>Start</c> = <c>MoveAwayFromDeposit</c> (0x17), or <c>WaitForFreeFlag</c> (0x10) when that cannot start. 0x17 finished →
/// <c>MoveOnMapToWorkingPlace</c> (2), or 0x10 when that cannot start. 0x10 finished → halt (<c>StopAndIsCellCentered</c>): not
/// centred → 0x17; centred → 2, and when that cannot start <c>astarMode</c> is set and it is started once more. 2 finished →
/// finished on the workplace's flag cell, else 0x10.
/// </summary>
public sealed partial class ReturnToWorkingPlace : MoviePackage
{
    readonly Worker worker;
    readonly VillageSystem village;

    internal ReturnToWorkingPlace(Worker worker, VillageSystem village, ICarryWorld carry) : base(worker)
    {
        this.worker = worker;
        this.village = village;
        WaitForFreeFlag = new WaitForFreeFlag(worker, carry, village.WorkerJobs);
        MoveAwayFromDeposit = new MoveAwayFromDeposit(worker, village, carry);
        MoveOnMapToWorkingPlace = new MoveOnMapToWorkingPlace(worker, village, carry);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public WaitForFreeFlag WaitForFreeFlag { get; }

    /// <summary>
    /// <c>+0x14</c>.
    /// </summary>
    public MoveAwayFromDeposit MoveAwayFromDeposit { get; }

    /// <summary>
    /// <c>+0x1c</c>.
    /// </summary>
    public MoveOnMapToWorkingPlace MoveOnMapToWorkingPlace { get; }

    /// <inheritdoc/>
    public override bool Start() =>
        StartStep(MoveAwayFromDeposit, MovieSteps.MoveAwayFromDeposit) || StartStep(WaitForFreeFlag, MovieSteps.WaitForFreeFlag);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.WalkToWorkingPlace:
                if (MoveOnMapToWorkingPlace.Update())
                {
                    if (worker.Cell == village.WorkerJobs.WorkplaceFlagCell(worker)) return true;
                    StartStep(WaitForFreeFlag, MovieSteps.WaitForFreeFlag);
                }
                break;
            case MovieSteps.WaitForFreeFlag:
                if (WaitForFreeFlag.Update())
                {
                    if (!Owner.Movement.StopAndIsCellCentered())
                    {
                        StartStep(MoveAwayFromDeposit, MovieSteps.MoveAwayFromDeposit);
                        return false;
                    }
                    if (!StartStep(MoveOnMapToWorkingPlace, MovieSteps.WalkToWorkingPlace))
                    {
                        Owner.Movement.Rough.Path.Free.AstarMode = true;
                        StartStep(MoveOnMapToWorkingPlace, MovieSteps.WalkToWorkingPlace);
                        return false;
                    }
                }
                break;
            case MovieSteps.MoveAwayFromDeposit:
                if (MoveAwayFromDeposit.Update() && !StartStep(MoveOnMapToWorkingPlace, MovieSteps.WalkToWorkingPlace))
                {
                    StartStep(WaitForFreeFlag, MovieSteps.WaitForFreeFlag);
                    return false;
                }
                break;
        }
        return false;
    }

    /// <summary>
    /// <c>ReturnToWorkingPlace::Store</c> S 0077eee0: its three walks keep nothing; the step.
    /// </summary>
    public void Write(ChecksumWriter w) => w.Int32(CurrentStep);

    /// <summary>
    /// <c>ReturnToWorkingPlace::Store</c> S 0077eee0: the tag <c>Movie ReturnToWorkingPlace</c> v0, its three walks
    /// (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie ReturnToWorkingPlace");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie ReturnToWorkingPlace");
}

/// <summary>
/// <c>NMovie::MoveAwayFromDeposit</c> (<c>Start</c> S 00780240, <c>Update</c> S 00777c50): <c>Start</c> fails only when the
/// worker holds a package, the workplace's flag refuses it (the flag test with its side effects) and the rough mover's current
/// cell (the cell of the last cell-grid walk) is the flag's cell; otherwise a fine walk to the centre of that cell, and its
/// result. Finished when the movement is not busy.
/// </summary>
public sealed class MoveAwayFromDeposit(Worker worker, VillageSystem village, ICarryWorld carry) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        var m = Owner.Movement;
        var rough = m.Rough.CurrentCell;
        if (carry.HoldsPackage(Owner) && !carry.TryPlacePackageOnFlag(Owner, village.GathererJobs.WorkplaceFlagId(worker))
            && rough == MapGrid.Of(village.WorkerJobs.WorkplaceFlagCell(worker)))
            return false;
        return m.MoveToCellCenter(rough);
    }

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// <c>NMovie::MoveOnMapToWorkingPlace</c> (<c>Start</c> S 00780090, <c>Update</c> S 00780150), the worker's branch: <c>Start</c>
/// fails when the worker holds a package, stands next to the workplace's flag and the flag refuses it; else a free walk to the
/// flag's cell, retried with <c>astarMode</c> when it cannot start. <c>Update</c> while busy: holding a package the flag refuses
/// → stop distance 1 (set once); otherwise a set stop distance is cleared (the flag test runs on every such tick). Not busy:
/// a set stop distance cleared; finished.
/// </summary>
public sealed class MoveOnMapToWorkingPlace(Worker worker, VillageSystem village, ICarryWorld carry) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        var m = Owner.Movement;
        var flagCell = MapGrid.Of(village.WorkerJobs.WorkplaceFlagCell(worker));
        if (carry.HoldsPackage(Owner) && m.World.Grid.Distance(m.Cell, flagCell) == 1
            && !carry.TryPlacePackageOnFlag(Owner, village.GathererJobs.WorkplaceFlagId(worker)))
            return false;
        return m.MoveToCell(flagCell, false) || m.MoveToCell(flagCell, true);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy)
        {
            if (!carry.HoldsPackage(Owner) || carry.TryPlacePackageOnFlag(Owner, village.GathererJobs.WorkplaceFlagId(worker)))
            {
                if (m.HasStopDistance) m.ClearStopDistance();
            }
            else if (!m.HasStopDistance) m.SetStopDistance(1);
            return false;
        }
        if (m.HasStopDistance) m.ClearStopDistance();
        return true;
    }
}
