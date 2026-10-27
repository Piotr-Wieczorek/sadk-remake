using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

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
        if (village.GathererJobs.PlantAt(b, LookForEmptyPlace.Result) is not { } deposit) return false;
        if (!village.WorkerJobs.IsAtIdlePosition(worker) && worker.Movement.Cell != MapGrid.Of(b.Entrance))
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
                    village.GathererJobs.UnlinkWorkplaceDeposit(worker);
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
        village.GathererJobs.RemoveWorkplaceDeposit(worker);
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

    /// <summary>
    /// <c>GoAfforest::Store</c> S 0077bb70: the tag <c>Movie GoAfforest</c> v0, <c>LookForEmptyPlace</c>,
    /// <c>LeaveBuilding</c>, <c>MoveToDeposit</c>, <c>Working</c> (nothing), the step (the remake's
    /// <c>ReturnToLogicGridAt</c> is a leaf walk and keeps nothing).
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoAfforest", 0);
        LookForEmptyPlace.Save(w);
        LeaveBuilding.Save(w);
        MoveToDeposit.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoAfforest", 0);
        LookForEmptyPlace.Load(r);
        LeaveBuilding.Load(r);
        MoveToDeposit.Load(r);
        LoadStep(r);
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

    /// <summary>
    /// <c>LookForEmptyPlace::Store</c> S 00777b50: the tag <c>Movie LookForEmptyPlace</c> v0, the result cell. The candidate
    /// list is scratch.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LookForEmptyPlace", 0);
        w.Cell(Result);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LookForEmptyPlace", 0);
        Result = r.Cell();
    }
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
