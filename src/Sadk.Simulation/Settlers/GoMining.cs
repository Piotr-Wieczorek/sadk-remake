using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::GoMining</c> (modes 1, 2; <c>Start</c> S 0077d250, <c>Update</c> S 0077d090; sub-movies from the ctor S 0077cf70):
/// <c>Start</c> fails with production off, else step 7 with <c>LookForDeposit</c>'s result. 7 → <c>LeaveBuilding</c> (8) →
/// <c>MoveToDeposit</c> (9; a walk that cannot start finishes the movie with step 9) → <c>Working</c> (10) → finished with
/// step 10 = success. <c>LookForDeposit</c> finishes at once, so step 7 lasts one tick.
/// </summary>
public sealed partial class GoMining : MoviePackage
{
    readonly Worker worker;
    readonly VillageSystem village;

    internal GoMining(Worker worker, VillageSystem village) : base(worker)
    {
        this.worker = worker;
        this.village = village;
        (LeaveBuilding, LeaveFromIdle) = GathererMovies.NewLeaveBuilding(worker, village);
        MoveToDeposit = new MoveToDeposit(worker, village);
        Working = new Working(worker, village);
        LookForDeposit = new LookForDeposit(worker, village);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// The <c>LeaveBuildingFromIdle</c> inside <see cref="LeaveBuilding"/>.
    /// </summary>
    public IdleWalk LeaveFromIdle { get; }

    /// <summary>
    /// <c>+0x2c</c>.
    /// </summary>
    public MoveToDeposit MoveToDeposit { get; }

    /// <summary>
    /// <c>+0x38</c>.
    /// </summary>
    public Working Working { get; }

    /// <summary>
    /// <c>+0x40</c>.
    /// </summary>
    public LookForDeposit LookForDeposit { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(worker.WorkplaceBuilding) is not { Production.Enabled: true }) return false;
        return StartStep(LookForDeposit, MovieSteps.Search);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.Search:
                if (LookForDeposit.Update()) StartStep(LeaveBuilding, MovieSteps.LeaveBuilding);
                break;
            case MovieSteps.LeaveBuilding:
                if (LeaveBuilding.Update() && !StartStep(MoveToDeposit, MovieSteps.MoveToTarget)) return true;
                break;
            case MovieSteps.MoveToTarget:
                if (MoveToDeposit.Update())
                {
                    StartStep(Working, MovieSteps.Work);
                    return false;
                }
                break;
            case MovieSteps.Work:
                if (Working.Update()) return true;
                break;
        }
        return false;
    }

    /// <summary>
    /// <c>GoMining::Store</c> S 0077d130: <c>LeaveBuilding</c>, <c>MoveToDeposit</c> (its state), <c>LookForDeposit</c> and
    /// <c>Working</c> (nothing), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        GathererMovies.Write(w, LeaveBuilding, LeaveFromIdle);
        w.Int32(MoveToDeposit.State);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>GoMining::Store</c> S 0077d130: the tag <c>Movie GoMining</c> v0, <c>LeaveBuilding</c>, <c>MoveToDeposit</c>,
    /// <c>LookForDeposit</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoMining", 0);
        LeaveBuilding.Save(w);
        MoveToDeposit.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoMining", 0);
        LeaveBuilding.Load(r);
        MoveToDeposit.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// <c>NMovie::LookForDeposit</c> (<c>Start</c> S 00778d50, <c>Update</c> the constant true S 005e4e90): succeeds when the
/// workplace already holds a deposit (the building's search links it, village-buildings.md §3.9); otherwise, with production
/// on and the productivity below 0.5, <c>!No resources found.</c> (category 3) is posted or refreshed at the building.
/// </summary>
public sealed class LookForDeposit(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(worker.WorkplaceBuilding) is not { } b) return false;
        if (b.Deposit.IsValid) return true;
        village.GathererJobs.PostNoResourcesFound(b);
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;
}
