using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::ReturnHome</c> (state 0x21; <c>Start</c> S 0077bf10, <c>Update</c> S 0077bed0): <c>ReturnToWorkingPlace</c>
/// (0x18), then <c>EnterBuilding</c> (0x0c), whose update result is the movie's.
/// </summary>
public sealed partial class ReturnHome : MoviePackage
{
    internal ReturnHome(Worker worker, VillageSystem village, ICarryWorld carry) : base(worker)
    {
        ReturnToWorkingPlace = new ReturnToWorkingPlace(worker, village, carry);
        EnterBuilding = new EnterBuilding(worker, worker.System.Buildings);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public ReturnToWorkingPlace ReturnToWorkingPlace { get; }

    /// <summary>
    /// <c>+0x30</c>.
    /// </summary>
    public EnterBuilding EnterBuilding { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(ReturnToWorkingPlace, MovieSteps.PackageSpecific);

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.EnterHome) return EnterBuilding.Update();
        if (CurrentStep == MovieSteps.PackageSpecific && ReturnToWorkingPlace.Update()) StartStep(EnterBuilding, MovieSteps.EnterHome);
        return false;
    }

    /// <summary>
    /// <c>ReturnHome::Store</c> S 0077bf20: <c>ReturnToWorkingPlace</c>, <c>EnterBuilding</c> (its state), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        ReturnToWorkingPlace.Write(w);
        w.Int32(EnterBuilding.State);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>ReturnHome::Store</c> S 0077bf20: the tag <c>Movie ReturnHome</c> v1, <c>ReturnToWorkingPlace</c>,
    /// <c>EnterBuilding</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ReturnHome", 1);
        ReturnToWorkingPlace.Save(w);
        EnterBuilding.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        int v = r.Section("Movie ReturnHome", 0, 1);
        ReturnToWorkingPlace.Load(r);
        OldEnterBuildingAndRest.Load(r, EnterBuilding, v);
        LoadStep(r);
    }
}
