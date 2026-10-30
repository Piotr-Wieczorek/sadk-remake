using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The worker's job on the village (<see cref="IWorkerJobs"/>; <c>Worker::Update</c> S 0065d7f0, <c>ChooseNextWork</c>
/// S 0065d660, <c>RestOrIdleOutside</c> S 0065d3b0; settlers-jobs.md §3.5), owned by the <see cref="VillageSystem"/>, which
/// serves it to the settlers: the worker's own states, and where the original branches on the working mode the workplace's work
/// behaviour (Work/, <see cref="IWorkBehaviour"/>; docs/remake/mods.md §14.1), with the movies' calls into the production
/// (<see cref="IWorkplaceWorld"/>).
/// </summary>
/// <remarks>
/// <para>
/// The gatherers' movie calls are in <see cref="VillageGathererJobs"/>, the scholar's in <see cref="VillageScholarJobs"/>; the
/// catapult's attack start is here, its movie in CatapultMovies.cs and its catapult in Catapult.cs.
/// </para>
/// </remarks>
/// <param name="village">The village: the workplaces, their production and their work behaviours.</param>
/// <param name="transport">The transport whose packages a worker carries out (<see cref="TransportSystem.Carry"/>); null
/// without one.</param>
/// <param name="military">The military the catapult's attack asks; null without one.</param>
/// <param name="sacrifices">The sacrifices' worker pause factor; null for the defaults.</param>
public sealed class VillageWorkerJobs(VillageSystem village, TransportSystem? transport, MilitarySystem? military,
    IVillageSacrifices? sacrifices) : IWorkerJobs, IWorkplaceWorld
{
    ICarryWorld? CarryWorld => transport?.Carry;

    World World => village.World;

    [ModApi]
    public WorkerMovies MoviesOf(Worker w) => w.Movies ??= new WorkerMovies(w, this, village, CarryWorld, military);

    internal Building? WorkplaceOf(SettlerCore s) => s is Worker w ? village.ById(w.WorkplaceBuilding) : null;

    /// <summary>
    /// The cell of the workplace's flag (slot 11, S 0065cca0).
    /// </summary>
    public MapPos WorkplaceFlagCell(Worker worker) => WorkplaceOf(worker) is { } b ? village.EntranceFlagCell(b) : MapPos.None;

    /// <summary>
    /// The workplace's work cell, its entrance (<c>building +0xf8</c>).
    /// </summary>
    public MapPos WorkCell(Worker worker) => WorkplaceOf(worker)?.Entrance ?? MapPos.None;

    /// <summary>
    /// The speed of the workplace's work animation (<c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0): 1, unless
    /// <c>Worker::ShouldSpeedUpWorkAnim</c> S 0065cdc0 holds (in a work cycle, not away from the workplace, and the production
    /// duration, <c>GetProductionDuration</c> S 00565ed0, shorter than the property's <c>productionTime</c>), then
    /// <c>Worker::GetWorkAnimSpeedFactor</c> S 0065ce30: <c>productionTime / duration</c> (float32), so the animation fits a
    /// production sped up by a sacrifice. Read only by the presentation.
    /// </summary>
    public float WorkAnimSpeedFactor(Worker worker)
    {
        if (!worker.IsInWorkCycle || worker.IsAwayFromWorkplace || WorkplaceOf(worker) is not { } b) return 1f;
        float time = b.Definition.Production.ProductionTime;
        float duration = village.ProductionDuration(b);
        return duration < time ? time / duration : 1f;
    }

    /// <summary>
    /// <c>Building_GetIdleFinePosition(workplace, i)</c> S 0052ddb0: the fine centre of the cell one step in direction 1 from
    /// the anchor plus the truncated idle offset <c>i</c> of the owner player's current tribe (<c>building +8 → player +0x44</c>,
    /// <c>BuildingProperty::GetIdlePosition</c> S 00553340, <c>bp_setIdlePosition</c>), not the building's variant tribe; a
    /// missing offset adds nothing.
    /// </summary>
    public FinePoint IdlePosition(Worker worker, int i)
    {
        var grid = worker.Movement.World.Grid;
        if (WorkplaceOf(worker) is not { } b) return grid.CenterOf(worker.Movement.Cell);
        var centre = grid.CenterOf(MapGrid.Of(HexGrid.Step(b.Cell, 1)));
        if (village.OwnerTribeDef(b) is { } tribe && b.Definition.Construction.IdlePositions.TryGetValue(tribe, out var positions) && i < positions.Count)
            return new FinePoint(centre.X + (int)positions[i].X, centre.Y + (int)positions[i].Y);
        return centre;
    }

    /// <summary>
    /// The fine centre of the workplace's work cell (the end of <c>ReturnFromIdle</c>).
    /// </summary>
    public FinePoint WorkCellCentre(Worker worker) =>
        worker.Movement.World.Grid.CenterOf(MapGrid.Of(WorkplaceOf(worker)?.Entrance is { IsNone: false } e ? e : worker.Cell));

    /// <summary>
    /// <c>Worker::IsAtIdlePosition</c> S 0065c740: a fine move is active and the fine position is idle position 1.
    /// </summary>
    public bool IsAtIdlePosition(Worker worker) =>
        WorkplaceOf(worker) is not null && worker.Movement.FineMode && worker.Movement.FinePos == IdlePosition(worker, 1);

    /// <summary>
    /// <c>LeaveBuildingFromIdle</c> (S 0077d3d0 / S 0077e510): idle position 0, then the fine centre of the cell one step in
    /// direction 1 from the building.
    /// </summary>
    public Movie CreateLeaveFromIdle(Worker worker) =>
        IdleWalk.LeaveFrom(worker, () => IdlePosition(worker, 0),
            () => worker.Movement.World.Grid.CenterOf(MapGrid.Of(WorkplaceOf(worker) is { } b ? HexGrid.Step(b.Cell, 1) : worker.Cell)));

    /// <summary>
    /// <c>Worker::ChooseNextWork</c> S 0065d660: (1) a depot ware goes out first (<c>TryStartBringGoodOut</c> S 0065cc40: the
    /// catapult's target cleared, <c>ReturnFromIdle</c> at the idle position, else <c>BringGoodOut</c>); (2) production off → the
    /// catapult's target cleared, rest; (3) by working mode, the workplace's work behaviour starts the next work
    /// (<see cref="IWorkBehaviour.Start"/>); (4) a work that does not start → <see cref="RestOrIdleOutside"/>. The packages are
    /// the transport's (<see cref="TransportSystem.Carry"/>); in a world without a transport system step 1 is passed over.
    /// </summary>
    public void ChooseNextWork(Worker worker)
    {
        if (WorkplaceOf(worker) is not { } b) return;
        var movies = MoviesOf(worker);
        if (movies.BringGoodOut is { } bringOut && DepotHasAnyWare(b))
        {
            Catapults.ClearCatapultTarget(b);
            if (IsAtIdlePosition(worker)) worker.SetStateAndStartMovie(movies.ReturnFromIdle, SettlerStates.CarrierEnterOrReturnFromIdle);
            else worker.SetStateAndStartMovie(bringOut, SettlerStates.BringGoodOut);
            return;
        }
        if (!b.ProductionEnabled)
        {
            Catapults.ClearCatapultTarget(b);
            RestOrIdleOutside(worker);
            return;
        }
        if (!village.WorkOf(b).Start(new WorkContext(village, worker, b))) RestOrIdleOutside(worker);
    }

    /// <summary>
    /// <c>Worker::TryStartCatapultAttack</c> S 0065d410: the catapult selects a target
    /// (<see cref="Catapults.SelectCatapultTarget"/>); with the ammunition in the input stock and a target cell,
    /// <c>ReturnFromIdle</c> (0x13) at the idle position, else <c>CatapultAttack</c> (0x1d); otherwise false. Without a military
    /// system nothing starts.
    /// </summary>
    [ModApi]
    public bool TryStartCatapultAttack(Worker worker, Building b, WorkerMovies movies)
    {
        if (military is null || movies.CatapultAttack is not { } attack) return false;
        military.Catapults.SelectCatapultTarget(b);
        if (!Catapults.HasCatapultAmmo(b) || b.Military.Catapult.Target.X == -1) return false;
        if (IsAtIdlePosition(worker)) return worker.SetStateAndStartMovie(movies.ReturnFromIdle, SettlerStates.CarrierEnterOrReturnFromIdle);
        return worker.SetStateAndStartMovie(attack, SettlerStates.Work);
    }

    /// <summary>
    /// <c>Worker::RestOrIdleOutside</c> S 0065d3b0: <c>IdleOutside</c> (0x0c) when <c>tick − lastWorkTick</c> (unsigned) is above
    /// <c>cfg IdleOutsideDelay</c> and the worker is not at its idle position; else <c>Rest</c> (0x23).
    /// </summary>
    public void RestOrIdleOutside(Worker worker)
    {
        var movies = MoviesOf(worker);
        if (unchecked((uint)World.Tick - worker.LastWorkTick) > village.GameConfig.IdleOutsideDelay && !IsAtIdlePosition(worker))
            worker.SetStateAndStartMovie(movies.IdleOutside, SettlerStates.IdleOutside);
        else worker.SetStateAndStartMovie(movies.Rest, SettlerStates.Rest);
    }

    /// <summary>
    /// The states of <c>Worker::Update</c> S 0065d7f0 after 1 and 4: first the job's own states (the work behaviour's
    /// <see cref="IWorkBehaviour.UpdateJob"/>: the gatherers', the scholar's); the way home finished → rest; the idle movies and
    /// <c>Rest</c> finished → <see cref="ChooseNextWork"/>; <c>BringGoodOut</c> finished → the behaviour's
    /// <see cref="IWorkBehaviour.BringOutFinished"/> (modes 8 and 9 the next work, else rest); 0x1d, 0x1e and 0x24 by the
    /// behaviour (<see cref="IWorkBehaviour.UpdateWork"/>, <see cref="IWorkBehaviour.UpdateSecondWork"/>,
    /// <see cref="IWorkBehaviour.Release"/>).
    /// </summary>
    public void Update(Worker worker)
    {
        if (WorkplaceOf(worker) is not { } b) return;
        var movies = MoviesOf(worker);
        var work = village.WorkOf(b);
        var job = new WorkContext(village, worker, b);
        if (work.UpdateJob(job)) return;
        switch (worker.State)
        {
            case SettlerStates.BringGoodHome or SettlerStates.ReturnHome:
                village.GathererJobs.UpdateWayHome(worker);
                return;
            case SettlerStates.IdleOutside:
                if (movies.IdleOutside.Update()) ChooseNextWork(worker);
                return;
            case SettlerStates.CarrierEnterOrReturnFromIdle:
                if (movies.ReturnFromIdle.Update()) ChooseNextWork(worker);
                return;
            case SettlerStates.Rest:
                if (movies.Rest.Update()) ChooseNextWork(worker);
                return;
            case SettlerStates.BringGoodOut:
                if (movies.BringGoodOut?.Update() != false) work.BringOutFinished(job);
                return;
            case SettlerStates.Work:
                work.UpdateWork(job);
                return;
            case SettlerStates.SecondWork:
                work.UpdateSecondWork(job);
                return;
            case SettlerStates.ReleaseProduct:
                work.Release(job);
                return;
        }
    }

    /// <summary>
    /// <c>Worker::ReleaseLinks</c> S 0065cd60 (virtual slot 14): the dig cell of its <c>GoDigging</c> released.
    /// </summary>
    public void ReleaseLinks(Worker worker) => worker.Movies?.Gatherers?.GoDigging.ReleaseDigPosition();

    /// <summary>
    /// The job movies of <c>Worker::StoreUntagged</c> S 0065cb00 that exist, in its order: <c>GoMining</c>, <c>GoFishing</c>,
    /// <c>BringGoodHome</c> (<see cref="VillageGathererJobs"/>), <c>BringGoodOut</c> (its step), <c>ReturnHome</c>,
    /// <c>GoAfforest</c>, <c>ProduceGood</c> and <c>SearchCatapultTarget</c> (nothing), <c>CatapultAttack</c> (its step),
    /// <c>GoHunting</c>, <c>IdleOutside</c> and <c>ReturnFromIdle</c> (their legs), <c>Rest</c> (its ticks left),
    /// <c>GoDigging</c> (<see cref="VillageScholarJobs"/>).
    /// </summary>
    public void WriteMovies(Worker worker, ChecksumWriter w)
    {
        var m = worker.Movies;
        VillageGathererJobs.WriteBeforeBringGoodOut(m?.Gatherers, w);
        w.Int32(m?.BringGoodOut?.CurrentStep ?? 0);
        VillageGathererJobs.WriteAfterBringGoodOut(m?.Gatherers, w);
        // ProduceGood and SearchCatapultTarget write nothing; CatapultAttack its step (rotate and shoot write nothing)
        w.Int32(m?.CatapultAttack?.CurrentStep ?? 0);
        VillageGathererJobs.WriteAfterCatapult(m?.Gatherers, w);
        w.Int32(m?.IdleOutside.Step ?? 0);
        w.Int32(m?.ReturnFromIdle.Step ?? 0);
        w.Int32(m?.Rest.TicksLeft ?? 0);
        if (m?.Gatherers is { } g) g.GoDigging.Write(w);
        else VillageScholarJobs.WriteFreshDigging(w);
    }

    // IWorkplaceWorld: the production calls of the worker's movies on its workplace

    /// <summary>
    /// <c>Depot::HasAnyWare</c> S 0055b1b0: the output stock holds a plain ware.
    /// </summary>
    public static bool DepotHasAnyWare(Building b) => b.OutputStock.Entries.Any(e => e.Key.Definition is GoodDef { Type: GoodType.Ware } && e.Value > 0);

    bool IWorkplaceWorld.DepotHasAnyWare(SettlerCore worker) => WorkplaceOf(worker) is { } b && DepotHasAnyWare(b);

    /// <summary>
    /// <c>PickupProduct::Start</c> S 00777f80's good: one ware taken from the depot (<c>Depot::TakeOneWare</c>, the first plain
    /// ware of the output stock in ascending good order) when it has any, else entry 0 of the goods list as the workplace's
    /// work behaviour takes it (<see cref="IWorkBehaviour.ProductGood"/>: a hunter's, the linked animal's stack); −1 without a
    /// good.
    /// </summary>
    int IWorkplaceWorld.ChooseProductGood(SettlerCore worker)
    {
        if (WorkplaceOf(worker) is not { } b) return -1;
        foreach (var (good, n) in b.OutputStock.Entries)
            if (good.Definition is GoodDef { Type: GoodType.Ware } && n > 0)
            {
                b.OutputStock.RemoveOne(good);
                World.Emit(new BuildingStockChanged(b.Id));
                return good.Id;
            }
        int product = b.Definition.Production.Product.Good?.Entry?.Id ?? -1;
        return village.WorkOf(b).ProductGood(new WorkContext(village, (Worker)worker, b), product);
    }

    long IWorkplaceWorld.WorkplaceFlag(SettlerCore worker) => WorkplaceOf(worker) is { EntranceFlag.IsValid: true } b ? b.EntranceFlag.Value : -1;

    void IWorkplaceWorld.StartProductionCycle(SettlerCore worker)
    {
        if (WorkplaceOf(worker) is { } b) village.StartProductionCycle(b);
    }

    float IWorkplaceWorld.ProductionDuration(SettlerCore worker) => WorkplaceOf(worker) is { } b ? village.ProductionDuration(b) : 0f;

    void IWorkplaceWorld.OnProductionFinished(SettlerCore worker)
    {
        if (WorkplaceOf(worker) is { } b) village.OnProductionFinished(b);
    }

    /// <summary>
    /// <c>Rest::Start</c> S 0077b6d0: <c>trunc(restTime × effective[13])</c> of the workplace's owner (float32).
    /// </summary>
    int IWorkplaceWorld.RestTicks(SettlerCore worker) =>
        WorkplaceOf(worker) is { } b ? (int)(b.Definition.Production.RestTime * (sacrifices?.WorkerPauseFactor(b.Owner) ?? 1f)) : 0;
}
