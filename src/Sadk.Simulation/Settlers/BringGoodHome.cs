using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::BringGoodHome</c> (state 0x20; <c>Start</c> S 0077c720, <c>Update</c> S 0077c740; sub-movies from the ctor
/// S 0077c640): <c>BringGoodToWorkingPlace</c> (4), then <c>EnterBuilding</c> (0x0c), whose update result is the movie's. A
/// step 5 that reports finished exists in the code but is never entered.
/// </summary>
public sealed partial class BringGoodHome : MoviePackage
{
    internal BringGoodHome(Worker worker, VillageSystem village, ICarryWorld carry, HandlingTimes times) : base(worker)
    {
        EnterBuilding = new EnterBuilding(worker, worker.System.Buildings);
        BringGoodToWorkingPlace = new BringGoodToWorkingPlace(worker, village, carry, times);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public EnterBuilding EnterBuilding { get; }

    /// <summary>
    /// <c>+0x18</c>.
    /// </summary>
    public BringGoodToWorkingPlace BringGoodToWorkingPlace { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(BringGoodToWorkingPlace, MovieSteps.BringGoodToWorkingPlace);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.BringGoodToWorkingPlace:
                if (BringGoodToWorkingPlace.Update()) StartStep(EnterBuilding, MovieSteps.EnterHome);
                return false;
            case 5: // exists in the code, never entered
                return true;
            case MovieSteps.EnterHome:
                return EnterBuilding.Update();
        }
        return false;
    }

    /// <summary>
    /// <c>BringGoodHome::Store</c> S 0077c790: <c>EnterBuilding</c> (its state), <c>BringGoodToWorkingPlace</c>, the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        w.Int32(EnterBuilding.State);
        BringGoodToWorkingPlace.Write(w);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>BringGoodHome::Store</c> S 0077c790: the tag <c>Movie BringGoodHome</c> v1, <c>EnterBuilding</c>,
    /// <c>BringGoodToWorkingPlace</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BringGoodHome", 1);
        EnterBuilding.Save(w);
        BringGoodToWorkingPlace.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        int v = r.Section("Movie BringGoodHome", 0, 1);
        OldEnterBuildingAndRest.Load(r, EnterBuilding, v);
        BringGoodToWorkingPlace.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// <c>NMovie::BringGoodToWorkingPlace</c> (<c>Start</c> S 0077f140, <c>Update</c> S 0077f270; sub-movies from the ctor
/// S 0077f300): <c>PickupProduct</c> (0x12) → <c>ReturnToWorkingPlace</c> (2) → <c>PutDownPackage</c> (0x13), started again
/// while the worker still holds a package; finished when the hands are empty.
/// </summary>
public sealed partial class BringGoodToWorkingPlace : MoviePackage
{
    readonly ICarryWorld carry;

    internal BringGoodToWorkingPlace(Worker worker, VillageSystem village, ICarryWorld carry, HandlingTimes times) : base(worker)
    {
        this.carry = carry;
        ReturnToWorkingPlace = new ReturnToWorkingPlace(worker, village, carry);
        PutDownPackage = new PutDownPackage(worker, carry, times);
        PickupProduct = new PickupProduct(worker, carry, village.WorkerJobs, times);
    }

    /// <summary>
    /// The walk to the workplace's flag.
    /// </summary>
    public ReturnToWorkingPlace ReturnToWorkingPlace { get; }

    /// <summary>
    /// <c>+0x30</c>.
    /// </summary>
    public PutDownPackage PutDownPackage { get; }

    /// <summary>
    /// <c>+0x48</c>.
    /// </summary>
    public PickupProduct PickupProduct { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(PickupProduct, MovieSteps.PickUpProduct);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.WalkToWorkingPlace:
                if (ReturnToWorkingPlace.Update()) StartStep(PutDownPackage, MovieSteps.Drop);
                return false;
            case MovieSteps.PickUpProduct:
                if (PickupProduct.Update()) StartStep(ReturnToWorkingPlace, MovieSteps.WalkToWorkingPlace);
                return false;
            case MovieSteps.Drop:
                if (PutDownPackage.Update())
                {
                    if (!carry.HoldsPackage(Owner)) return true;
                    StartStep(PutDownPackage, MovieSteps.Drop);
                }
                return false;
        }
        return false;
    }

    /// <summary>
    /// <c>BringGoodToWorkingPlace::Store</c> S 0077f150: <c>ReturnToWorkingPlace</c>, <c>PutDownPackage</c> (its <c>Drop</c>'s
    /// state and its step), <c>PickupProduct</c> (its <c>Pickup</c>'s state and good), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        ReturnToWorkingPlace.Write(w);
        w.Int32(PutDownPackage.Drop.Phase);
        w.Int32(PutDownPackage.CurrentStep);
        w.Int32(PickupProduct.Pickup.Phase);
        w.Int32(PickupProduct.Pickup.GoodId);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>BringGoodToWorkingPlace::Store</c> S 0077f150: the tag <c>Movie BringGoodToWorkingPlace</c> v0,
    /// <c>ReturnToWorkingPlace</c>, <c>PutDownPackage</c>, <c>PickupProduct</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BringGoodToWorkingPlace", 0);
        ReturnToWorkingPlace.Save(w);
        PutDownPackage.Save(w);
        PickupProduct.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie BringGoodToWorkingPlace", 0);
        ReturnToWorkingPlace.Load(r);
        PutDownPackage.Load(r);
        PickupProduct.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// The version-0 layout of <c>BringGoodHome</c> and <c>ReturnHome</c> (S 0077c810, S 0077c100): in place of the plain
/// <c>EnterBuilding</c>, a section <c>Movie EnterBuildingAndRest</c> with <c>EnterBuilding</c>, a <c>Rest</c> and one int;
/// the rest and the int are discarded.
/// </summary>
static class OldEnterBuildingAndRest
{
    public static void Load(SaveReader r, EnterBuilding enter, int version)
    {
        if (version >= 1)
        {
            enter.Load(r);
            return;
        }
        r.Section("Movie EnterBuildingAndRest");
        enter.Load(r);
        r.Section("Movie Construct", 0);
        r.Int32();
        r.Int32();
    }
}
