using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

// The gatherers' movies (settlers-jobs.md §3.5.5; read in Ghidra 2026-10-16): GoMining (modes 1, 2), GoAfforest (0, 2),
// GoFishing (3), GoHunting (7), and the way home with a product (BringGoodHome) or without one (ReturnHome). Each package
// keeps the original's sub-movies, step numbers and Store fields; the calls into the workplace and the living map are the
// village's (GathererJobs.cs). The leaf walks are the kernel's (WalkMovies.cs), the carrying the transport's (CarryMovies.cs).

/// <summary>
/// The gatherers' job movies of one worker (<c>NSettlers::Worker</c> ctor S 0065d080: <c>GoMining</c> <c>+0x168</c>,
/// <c>GoFishing</c> <c>+0x1b0</c>, <c>GoHunting</c> <c>+0x1fc</c>, <c>BringGoodHome</c> <c>+0x244</c>, <c>ReturnHome</c>
/// <c>+0x32c</c>, <c>GoAfforest</c> <c>+0x368</c>), made with the worker's other movies when the world has a transport.
/// </summary>
public sealed class GathererMovies
{
    internal GathererMovies(Worker worker, VillageSystem village, ICarryWorld carry)
    {
        var times = HandlingTimes.From(worker.System.Config);
        GoMining = new GoMining(worker, village);
        GoFishing = new GoFishing(worker, village);
        BringGoodHome = new BringGoodHome(worker, village, carry, times);
        ReturnHome = new ReturnHome(worker, village, carry);
        GoAfforest = new GoAfforest(worker, village);
        GoHunting = new GoHunting(worker, village);
        var (leave, fromIdle) = NewLeaveBuilding(worker, village);
        GoDigging = new GoDigging(worker, leave, fromIdle);
    }

    /// <summary>
    /// <c>GoMining</c> (state 0x1d of modes 1 and 2).
    /// </summary>
    public GoMining GoMining { get; }

    /// <summary>
    /// <c>GoFishing</c> (state 0x1d of mode 3).
    /// </summary>
    public GoFishing GoFishing { get; }

    /// <summary>
    /// <c>BringGoodHome</c> (state 0x20).
    /// </summary>
    public BringGoodHome BringGoodHome { get; }

    /// <summary>
    /// <c>ReturnHome</c> (state 0x21).
    /// </summary>
    public ReturnHome ReturnHome { get; }

    /// <summary>
    /// <c>GoAfforest</c> (state 0x1d of mode 0, 0x1e of mode 2).
    /// </summary>
    public GoAfforest GoAfforest { get; }

    /// <summary>
    /// <c>GoHunting</c> (state 0x1d of mode 7).
    /// </summary>
    public GoHunting GoHunting { get; }

    /// <summary>
    /// <c>GoDigging</c> (<c>+0x3f8</c>; state 0x1d of mode 11, the scholar hut, DiggingJobs.cs).
    /// </summary>
    public GoDigging GoDigging { get; }

    /// <summary>
    /// The worker's <c>LeaveBuilding</c> of a package: its own <c>LeaveBuildingFromIdle</c> (an <see cref="IdleWalk"/>) for a
    /// worker standing at its idle position (S 00776f40).
    /// </summary>
    internal static (LeaveBuilding Leave, IdleWalk FromIdle) NewLeaveBuilding(Worker worker, VillageSystem village)
    {
        var fromIdle = (IdleWalk)village.CreateLeaveFromIdle(worker);
        return (new LeaveBuilding(worker, worker.System.Flags, fromIdle, () => village.IsAtIdlePosition(worker)), fromIdle);
    }

    /// <summary>
    /// <c>LeaveBuilding::Store</c> S 00776e30 as the checksum writes it: its <c>LeaveBuildingFromIdle</c> (S 0077e490: the
    /// fine walk keeps nothing, then its step, <see cref="IdleWalk.Step"/>), then its own step.
    /// </summary>
    internal static void Write(ChecksumWriter w, LeaveBuilding leave, IdleWalk fromIdle)
    {
        w.Int32(fromIdle.Step);
        w.Int32(leave.CurrentStep);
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
        village.PostNoResourcesFound(b);
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;
}

/// <summary>
/// <c>NMovie::MoveToDeposit</c> (<c>Start</c> S 00777990, <c>Update</c> S 007778f0): <c>Start</c> needs a linked deposit, walks
/// to its cell (<c>MoveToCell(cell, false)</c>) and, when that started or the worker already stands there, sets stop distance
/// 1; state 0. <c>Update</c>, once the movement is not busy: state 0 — the stop distance cleared, then set to the deposit
/// type's <c>elevationSize</c> (<c>DepositProperty +0x50</c>, read through <c>deposit +0x1c</c>) and a fine walk to the
/// deposit's fine position, state 1; state 1 — the stop distance cleared, finished.
/// </summary>
public sealed partial class MoveToDeposit(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <summary>
    /// <c>+0x08</c>: 0 walking to the cell, 1 walking to the fine position.
    /// </summary>
    public int State { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.LinkedDeposit(worker) is not { } d) return false;
        var m = Owner.Movement;
        bool started = m.MoveToCell(MapGrid.Of(d.Cell), false);
        if (started) m.SetStopDistance(1);
        State = 0;
        return started;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy) return false;
        m.ClearStopDistance();
        if (State != 0) return true;
        // [known] the original dereferences null here (S 007778f0, Generic_GetDword18 of building+0x50) when a reserved deposit
        // is destroyed during the walk: Lua map_killDeposits S 005afc80 / KillDepositAt S 00540e60 (MarkDepleted S 00542de0, no
        // reservation test; removed at depletedTicks 20 by S 00540340), or a chest placed on the cell (S 0052d110 ->
        // RemoveResourceAt S 0053f790); Deposit::dtor S 005430a0 clears the building's reference (VillageLink_UnlinkDeposit
        // S 0053c530). Only the TTL expiry (Deposit::Update S 005431a0) respects the reservation. [deviation: crash] S 007778f0:
        // the remake ends the walk.
        if (village.LinkedDeposit(worker) is not { } d) return true;
        m.SetStopDistance(d.Definition?.ElevationSize ?? 0);
        m.MoveToFinePos(MapGrid.Of(d.FinePos));
        State = 1;
        return false;
    }
}

/// <summary>
/// <c>NMovie::Working</c> (<c>Start</c> S 0077eda0, <c>Update</c> S 0077ebf0): the work animation of the gatherers (kind 4, or
/// kind 5 for a farmer whose deposit is not available), then the work result by working mode (sow, harvest, catch); see
/// <see cref="VillageSystem.StartWorking"/> and <see cref="VillageSystem.FinishWorking"/>. It keeps nothing of its own.
/// </summary>
public sealed class Working(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        village.StartWorking(worker);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (!Owner.Timer.RanOut) return false;
        village.FinishWorking(worker);
        return true;
    }
}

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
}

/// <summary>
/// <c>NMovie::LookForEmptyPlace</c> (<c>Start</c> S 00779330, <c>Update</c> the constant true S 005e4e90): the flood fill of
/// <see cref="ResourceSystem.FindEmptyPlaces"/> around the workplace's anchor for the building's planting type; when it was
/// stopped with candidates, <b>one draw</b> <c>rnd % count</c> picks the place. Otherwise the place is (−1, −1) and the start
/// fails, without a draw.
/// </summary>
public sealed partial class LookForEmptyPlace(Worker worker, VillageSystem village) : Movie(worker)
{
    readonly List<MapPos> candidates = new();

    /// <summary>
    /// <c>+0x08</c>: the place found, (−1, −1) none.
    /// </summary>
    public MapPos Result { get; private set; } = MapPos.None;

    /// <inheritdoc/>
    public override bool Start()
    {
        candidates.Clear();
        if (village.ById(worker.WorkplaceBuilding) is { } b && b.Definition.Production.PlantingDeposit?.Entry?.Definition is DepositDef type
            && village.World.TryGetSystem<ResourceSystem>(out var resources)
            && resources.FindEmptyPlaces(b.Cell, b.Definition.Production.WorkingRadius, type, b.Owner, candidates) && candidates.Count > 0)
        {
            Result = candidates[(int)(village.World.Random.Next() % (uint)candidates.Count)];
            return true;
        }
        Result = MapPos.None;
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;
}

/// <summary>
/// <c>NMovie::ReturnToLogicGrid</c> started with a cell (slot 5, <c>SetTarget</c> S 00778880; <c>Update</c> S 00777c50): a set
/// stop distance cleared; within 4 fine units of the cell's centre a fine walk there. Farther away, of the up to three pattern
/// vertices nearest to the fine position (<see cref="NearestPatternVertices"/>) the walkable one nearest to the target, the
/// first on a tie (the first vertex when none is walkable); finished when the movement is not busy.
/// </summary>
public sealed class ReturnToLogicGridAt(SettlerCore owner) : Movie(owner), IArgMovie<GridCell>
{
    /// <summary>
    /// The fine distance up to which the walk goes straight to the centre (S 00778880).
    /// </summary>
    public static int DirectDistance => 4;

    /// <summary>
    /// Starts the walk toward <paramref name="cell"/>.
    /// </summary>
    public bool Start(GridCell cell)
    {
        var m = Owner.Movement;
        var grid = m.World.Grid;
        if (m.HasStopDistance) m.ClearStopDistance();
        var target = grid.CenterOf(cell);
        if (grid.Distance(target, m.FinePos) <= DirectDistance) return m.MoveToFinePos(target);
        Span<FinePoint> near = stackalloc FinePoint[3];
        int count = NearestPatternVertices(grid, m.FinePos, near);
        int best = 0, bestDistance = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var c = grid.CellOf(near[i]);
            if (!grid.InMap(c) || !m.World.Terrain.IsWalkable(c)) continue;
            int d = grid.Distance(near[i], target);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }
        return m.MoveToFinePos(count > 0 ? near[best] : new FinePoint(-1, -1));
    }

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;

    /// <summary>
    /// <c>FinePos::GetNearestPatternVertices</c> S 006753f0 over <c>CollectNearPatternCells</c> S 00675240: of the cell centres
    /// in the 5 × 5 cells around the fine position (rows from two below to two above, columns from two right to two left, in
    /// the map) those closer than 5 fine units, at most three, by increasing distance and in scan order on a tie; an exact hit
    /// alone. Returns how many were written.
    /// </summary>
    public static int NearestPatternVertices(IHexGrid grid, FinePoint p, Span<FinePoint> into)
    {
        Span<FinePoint> cand = stackalloc FinePoint[25];
        Span<int> dist = stackalloc int[25];
        int n = 0, min = 1000;
        int cellY = p.Y / 4;
        int baseX = (p.X - 2 * (cellY & 1)) / 4;
        for (int block = 0; block < 25; block++)
        {
            int cx = 2 - block % 5 + baseX, cy = cellY - block / 5 + 2;
            if (cx < 0 || cy < 0 || cx >= grid.Width || cy >= grid.Height) continue;
            int fx = cx * 4 + ((cy & 1) != 0 ? 2 : 0), fy = cy * 4;
            int dx = fx - p.X, ax = Math.Abs(dx), ay = Math.Abs(fy - p.Y);
            if ((ay & 1) != 0 && dx > 0) ax--;
            int d = ay / 2 < ax ? ay - ay / 2 + ax : ay;
            if (d >= 5) continue;
            if (d == 0)
            {
                into[0] = new FinePoint(fx, fy);
                return 1;
            }
            cand[n] = new FinePoint(fx, fy);
            dist[n++] = d;
            if (d < min) min = d;
        }
        int written = 0;
        for (int current = min; written < n && written < into.Length && current < 1000;)
        {
            int next = 1000;
            for (int i = 0; i < n && written < into.Length; i++)
                if (dist[i] == current) into[written++] = cand[i];
                else if (dist[i] > current && dist[i] < next) next = dist[i];
            current = next;
        }
        return written;
    }
}

/// <summary>
/// <c>NMovie::GoAfforest</c> (modes 0, 2; <c>Start</c> S 0077bcb0, <c>Update</c> S 0077be10; map-resources.md §3.9
/// "Planting"). <c>Start</c> needs production on and, for a building whose production makes goods
/// (<c>Production::ProducesGoods</c> S 00565550), <c>CanStartProduction</c>; step 7 <c>LookForEmptyPlace</c>; with a place:
/// the planting type, or for a type with tree types a random one for the cell (<c>Afforest_PickRandomDepositForCell</c>, one
/// draw); a previously linked deposit unlinked; the new deposit created (not full) and linked. Then a worker neither at its
/// idle position nor on its work cell walks back onto the grid first (0x0e); otherwise the production cycle starts (when it
/// makes goods) and <c>LeaveBuilding</c> (8). Steps 8 and 0x0e finished → <c>MoveToDeposit</c> (9; when it cannot start the
/// new deposit is removed again, S 0077bc50, and the movie ends) → <c>Working</c> (10; it sows) → the deposit unlinked;
/// finished.
/// </summary>
public sealed partial class GoAfforest : MoviePackage
{
    readonly Worker worker;
    readonly VillageSystem village;

    internal GoAfforest(Worker worker, VillageSystem village) : base(worker)
    {
        this.worker = worker;
        this.village = village;
        LookForEmptyPlace = new LookForEmptyPlace(worker, village);
        (LeaveBuilding, LeaveFromIdle) = GathererMovies.NewLeaveBuilding(worker, village);
        MoveToDeposit = new MoveToDeposit(worker, village);
        Working = new Working(worker, village);
        ReturnToLogicGrid = new ReturnToLogicGridAt(worker);
    }

    /// <summary>
    /// The place search.
    /// </summary>
    public LookForEmptyPlace LookForEmptyPlace { get; }

    /// <summary>
    /// Leaving the building.
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// The <c>LeaveBuildingFromIdle</c> inside <see cref="LeaveBuilding"/>.
    /// </summary>
    public IdleWalk LeaveFromIdle { get; }

    /// <summary>
    /// The walk to the new deposit.
    /// </summary>
    public MoveToDeposit MoveToDeposit { get; }

    /// <summary>
    /// The planting.
    /// </summary>
    public Working Working { get; }

    /// <summary>
    /// Back onto the grid (step 0x0e).
    /// </summary>
    public ReturnToLogicGridAt ReturnToLogicGrid { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(worker.WorkplaceBuilding) is not { } b || !b.Production.Enabled) return false;
        if (VillageSystem.ProducesGoods(b.Definition) && !village.CanStartProduction(b)) return false;
        if (!StartStep(LookForEmptyPlace, MovieSteps.Search)) return false;
        if (village.PlantAt(b, LookForEmptyPlace.Result) is not { } deposit) return false;
        if (!village.IsAtIdlePosition(worker) && worker.Movement.Cell != MapGrid.Of(b.Entrance))
            return StartStep(ReturnToLogicGrid, MovieSteps.ReturnToLogicGrid, MapGrid.Of(deposit.Cell));
        if (VillageSystem.ProducesGoods(b.Definition)) village.StartProductionCycle(b);
        return StartStep(LeaveBuilding, MovieSteps.LeaveBuilding);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.LeaveBuilding:
                if (LeaveBuilding.Update()) return !StartMoveToDeposit();
                break;
            case MovieSteps.ReturnToLogicGrid:
                if (ReturnToLogicGrid.Update()) return !StartMoveToDeposit();
                break;
            case MovieSteps.MoveToTarget:
                if (MoveToDeposit.Update()) StartStep(Working, MovieSteps.Work);
                break;
            case MovieSteps.Work:
                if (Working.Update())
                {
                    village.UnlinkWorkplaceDeposit(worker);
                    return true;
                }
                break;
        }
        return false;
    }

    // GoAfforest::StartMoveToDeposit S 0077bc50
    bool StartMoveToDeposit()
    {
        if (StartStep(MoveToDeposit, MovieSteps.MoveToTarget)) return true;
        village.RemoveWorkplaceDeposit(worker);
        return false;
    }

    /// <summary>
    /// <c>GoAfforest::Store</c> S 0077bb70: <c>LookForEmptyPlace</c> (the place), <c>LeaveBuilding</c>, <c>MoveToDeposit</c>
    /// (its state), <c>Working</c> (nothing), the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        w.Int32(LookForEmptyPlace.Result.X);
        w.Int32(LookForEmptyPlace.Result.Y);
        GathererMovies.Write(w, LeaveBuilding, LeaveFromIdle);
        w.Int32(MoveToDeposit.State);
        w.Int32(CurrentStep);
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
        village.PostNoResourcesFound(b);
        Target = MapPos.None;
        return false;
    }

    /// <inheritdoc/>
    public override bool Update() => true;
}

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
        village.PostNoResourcesFound(b);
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
        if (village.HuntedAnimal(worker) is not { } a) return false;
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
        if (State == 0 && village.HuntedAnimal(worker) is { } a)
        {
            bool timed = village.ById(worker.WorkplaceBuilding)?.Definition.Production.ProductionTime != 0f;
            m.SetStopDistance(timed ? 2 : 1);
            m.MoveToFinePos(m.World.Grid.CenterOf(MapGrid.Of(a.Cell)));
            State = 1;
            return false;
        }
        return true;
    }
}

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
                    if (village.HuntedAnimal(worker) is not { } a) return true;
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
        if (carry.HoldsPackage(Owner) && !carry.TryPlacePackageOnFlag(Owner, village.WorkplaceFlagId(worker))
            && rough == MapGrid.Of(village.WorkplaceFlagCell(worker)))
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
        var flagCell = MapGrid.Of(village.WorkplaceFlagCell(worker));
        if (carry.HoldsPackage(Owner) && m.World.Grid.Distance(m.Cell, flagCell) == 1
            && !carry.TryPlacePackageOnFlag(Owner, village.WorkplaceFlagId(worker)))
            return false;
        return m.MoveToCell(flagCell, false) || m.MoveToCell(flagCell, true);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy)
        {
            if (!carry.HoldsPackage(Owner) || carry.TryPlacePackageOnFlag(Owner, village.WorkplaceFlagId(worker)))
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
        WaitForFreeFlag = new WaitForFreeFlag(worker, carry, village);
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
                    if (worker.Cell == village.WorkplaceFlagCell(worker)) return true;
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
        PickupProduct = new PickupProduct(worker, carry, village, times);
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
}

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
}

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
}
