using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::GoHunting</c> (mode 7; <c>Start</c> S 0077caa0, <c>Update</c> S 0077cba0; sub-movies from the ctor S 0077c980;
/// map-resources.md §3.10 "Hunter sequence"): step 7 <c>LookForAnimal</c> → <c>LeaveBuilding</c> (8) → <c>MoveToAnimal</c>
/// (9; a walk that cannot start finishes the movie with step 9) → on arrival, with the animal still linked, the animal is
/// killed unless it is dead already (state 5, counter 0) and <c>Working</c> (10) runs; without it the movie ends with step 9
/// → finished with step 10.
/// </summary>
public sealed partial class GoHunting : MoviePackage
{
    readonly Worker worker;
    readonly VillageSystem village;

    internal GoHunting(Worker worker, VillageSystem village) : base(worker)
    {
        this.worker = worker;
        this.village = village;
        (LeaveBuilding, LeaveFromIdle) = GathererMovies.NewLeaveBuilding(worker, village);
        MoveToAnimal = new MoveToAnimal(worker, village);
        Working = new Working(worker, village);
        LookForAnimal = new LookForAnimal(worker, village);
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
    public MoveToAnimal MoveToAnimal { get; }

    /// <summary>
    /// <c>+0x38</c>.
    /// </summary>
    public Working Working { get; }

    /// <summary>
    /// <c>+0x40</c>.
    /// </summary>
    public LookForAnimal LookForAnimal { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(LookForAnimal, MovieSteps.Search);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.Search:
                if (LookForAnimal.Update()) StartStep(LeaveBuilding, MovieSteps.LeaveBuilding);
                break;
            case MovieSteps.LeaveBuilding:
                if (LeaveBuilding.Update() && !StartStep(MoveToAnimal, MovieSteps.MoveToTarget)) return true;
                break;
            case MovieSteps.MoveToTarget:
                if (MoveToAnimal.Update())
                {
                    if (village.GathererJobs.HuntedAnimal(worker) is not { } a) return true;
                    village.World.System<ResourceSystem>().Kill(a);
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
    /// <c>GoHunting::Store</c> S 0077cac0: <c>LeaveBuilding</c>, <c>MoveToAnimal</c> (its state), <c>LookForAnimal</c> and
    /// <c>Working</c> (nothing), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        GathererMovies.Write(w, LeaveBuilding, LeaveFromIdle);
        w.Int32(MoveToAnimal.State);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>GoHunting::Store</c> S 0077cac0: the tag <c>Movie GoHunting</c> v0, <c>LeaveBuilding</c>, <c>MoveToAnimal</c>,
    /// <c>LookForAnimal</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoHunting", 0);
        LeaveBuilding.Save(w);
        MoveToAnimal.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoHunting", 0);
        LeaveBuilding.Load(r);
        MoveToAnimal.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// <c>NMovie::LookForAnimal</c> (<c>Start</c> S 00778e40, <c>Update</c> the constant true S 005e4e90): succeeds when the
/// workplace holds a hunted animal (the building's search links it, village-buildings.md §3.9); otherwise the
/// <c>!No resources found.</c> rule of <see cref="LookForDeposit"/>.
/// </summary>
public sealed class LookForAnimal(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(worker.WorkplaceBuilding) is not { } b) return false;
        if (b.Animal.IsValid) return true;
        village.GathererJobs.PostNoResourcesFound(b);
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;
}

/// <summary>
/// <c>NMovie::MoveToAnimal</c> (<c>Start</c> S 00777a20, <c>Update</c> S 007785f0): <c>Start</c> needs the workplace's animal,
/// walks to the target cell of the animal's walk (<c>animal +0x38</c>, <c>MoveToCell(cell, false)</c>) and, when that started,
/// sets stop distance 1; state 0. <c>Update</c>, once the movement is not busy: the stop distance cleared; in state 0 with the
/// animal still linked, stop distance 2 when the workplace's <c>productionTime</c> is not 0, else 1, a fine walk to the centre
/// of the animal's current cell (<c>+0x30</c>), state 1; otherwise finished.
/// </summary>
public sealed partial class MoveToAnimal(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <summary>
    /// <c>+0x08</c>: 0 walking to the cell, 1 walking to the animal.
    /// </summary>
    public int State { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.GathererJobs.HuntedAnimal(worker) is not { } a) return false;
        State = 0;
        var m = Owner.Movement;
        bool started = m.MoveToCell(MapGrid.Of(a.Target), false);
        if (started) m.SetStopDistance(1);
        return started;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy) return false;
        m.ClearStopDistance();
        if (State == 0 && village.GathererJobs.HuntedAnimal(worker) is { } a)
        {
            bool timed = village.ById(worker.WorkplaceBuilding)?.Definition.Production.ProductionTime != 0f;
            m.SetStopDistance(timed ? 2 : 1);
            m.MoveToFinePos(m.World.Grid.CenterOf(MapGrid.Of(a.Cell)));
            State = 1;
            return false;
        }
        return true;
    }

    /// <summary>
    /// <c>MoveToAnimal::Store</c> S 007786d0: the tag <c>Movie MoveToAnimal</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie MoveToAnimal", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie MoveToAnimal", 0);
        State = r.Int32();
    }
}
