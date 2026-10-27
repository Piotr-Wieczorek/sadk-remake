using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::GoFishing</c> (mode 3; <c>Start</c> S 0077cda0, <c>Update</c> S 0077cea0): step 7 <c>LookForFishing</c> →
/// <c>LeaveBuilding</c> (8) → in the update in which it finishes: step 9, the look-at set to the hut's field connection and
/// <c>MoveToPosition</c> to the target (a walk that cannot start finishes the movie with step 9) → <c>Working</c> (10) → the
/// look-at cleared; finished with step 10.
/// </summary>
public sealed partial class GoFishing : MoviePackage
{
    readonly Worker worker;
    readonly VillageSystem village;

    internal GoFishing(Worker worker, VillageSystem village) : base(worker)
    {
        this.worker = worker;
        this.village = village;
        LookForFishing = new LookForFishing(worker, village);
        (LeaveBuilding, LeaveFromIdle) = GathererMovies.NewLeaveBuilding(worker, village);
        MoveToPosition = new MoveToPosition(worker);
        Working = new Working(worker, village);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public LookForFishing LookForFishing { get; }

    /// <summary>
    /// <c>+0x1c</c>.
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// The <c>LeaveBuildingFromIdle</c> inside <see cref="LeaveBuilding"/>.
    /// </summary>
    public IdleWalk LeaveFromIdle { get; }

    /// <summary>
    /// <c>+0x3c</c>.
    /// </summary>
    public MoveToPosition MoveToPosition { get; }

    /// <summary>
    /// <c>+0x44</c>.
    /// </summary>
    public Working Working { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(LookForFishing, MovieSteps.Search);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.Search:
                if (LookForFishing.Update()) StartStep(LeaveBuilding, MovieSteps.LeaveBuilding);
                break;
            case MovieSteps.LeaveBuilding:
                if (LeaveBuilding.Update())
                {
                    CurrentStep = MovieSteps.MoveToTarget;
                    worker.LookAt = village.ById(worker.WorkplaceBuilding)?.FieldConnection ?? MapPos.None;
                    if (!MoveToPosition.Start(MapGrid.Of(LookForFishing.Target))) return true;
                }
                break;
            case MovieSteps.MoveToTarget:
                if (MoveToPosition.Update())
                {
                    StartStep(Working, MovieSteps.Work);
                    return false;
                }
                break;
            case MovieSteps.Work:
                if (Working.Update())
                {
                    worker.ClearLookAt();
                    return true;
                }
                break;
        }
        return false;
    }

    /// <summary>
    /// <c>GoFishing::Store</c> S 0077cdc0: <c>LookForFishing</c> (the target), <c>LeaveBuilding</c>, <c>MoveToPosition</c> and
    /// <c>Working</c> (nothing), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        w.Int32(LookForFishing.Target.X);
        w.Int32(LookForFishing.Target.Y);
        GathererMovies.Write(w, LeaveBuilding, LeaveFromIdle);
        w.Int32(CurrentStep);
    }

    /// <summary>
    /// <c>GoFishing::Store</c> S 0077cdc0: the tag <c>Movie GoFishing</c> v0, <c>LookForFishing</c>, <c>LeaveBuilding</c>,
    /// <c>MoveToPosition</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoFishing", 0);
        LookForFishing.Save(w);
        LeaveBuilding.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoFishing", 0);
        LookForFishing.Load(r);
        LeaveBuilding.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// <c>NMovie::LookForFishing</c> (<c>Start</c> S 0077f670, <c>Update</c> the constant true S 005e4e90; map-resources.md §3.8
/// "Fish"): the shore cells next to fish within the working radius of the cell north-east of the hut's anchor
/// (<see cref="GroundResources.FindFishingSpots"/>); with candidates, <b>one draw</b> <c>rnd % count</c> picks the target, and
/// the nearest cell of the product's mining good within <c>cfg FishingDistance</c> of it becomes the hut's field connection
/// (<c>building +0x94</c>), (−1, −1) when none. None: the <c>!No resources found.</c> rule, target (−1, −1), the start fails.
/// </summary>
public sealed partial class LookForFishing(Worker worker, VillageSystem village) : Movie(worker)
{
    readonly List<MapPos> candidates = new();

    /// <summary>
    /// <c>+0x08</c>: the shore cell the fisher walks to, (−1, −1) none.
    /// </summary>
    public MapPos Target { get; private set; } = MapPos.None;

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(worker.WorkplaceBuilding) is not { } b) return false;
        candidates.Clear();
        var map = village.World.System<MapSystem>();
        int distance = village.GameConfig.FishingDistance;
        map.FindFishingSpots(HexGrid.Step(b.Cell, 1), b.Definition.Production.WorkingRadius, distance, candidates);
        if (candidates.Count > 0)
        {
            Target = candidates[(int)(village.World.Random.Next() % (uint)candidates.Count)];
            b.FieldConnection = VillageSystem.ProductMiningGood(b.Definition) is { Id: var type }
                ? map.FindNearestResourceCell(Target, type, distance)
                : MapPos.None;
            return true;
        }
        village.GathererJobs.PostNoResourcesFound(b);
        Target = MapPos.None;
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;

    /// <summary>
    /// <c>LookForFishing::Store</c> S 0077f3b0: the tag <c>Movie LookForFishing</c> v0, the target cell.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LookForFishing", 0);
        w.Cell(Target);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LookForFishing", 0);
        Target = r.Cell();
    }
}
