using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The worker's job movies (<c>NSettlers::Worker</c>, ctor S 0065d080) that the producing modes use: <c>ProduceGood</c>,
/// <c>Rest</c>, <c>BringGoodOut</c> (when a transport carries packages), <c>IdleOutside</c> and <c>ReturnFromIdle</c>; the
/// gatherers' and the scholar's movies (<see cref="Gatherers"/>, GathererJobs.cs, DiggingJobs.cs); the catapult's
/// <see cref="CatapultAttack"/> (CatapultMovies.cs).
/// </summary>
public sealed partial class WorkerMovies
{
    internal WorkerMovies(Worker worker, VillageSystem village, ICarryWorld? carry, MilitarySystem? military)
    {
        ProduceGood = new ProduceGood(worker, village);
        Rest = new Rest(worker, village);
        IdleOutside = IdleWalk.Outside(worker, () => village.IdlePosition(worker, 0), () => village.IdlePosition(worker, 1),
            () => worker.LookAt = village.WorkplaceFlagCell(worker));
        ReturnFromIdle = IdleWalk.Return(worker, () => village.IdlePosition(worker, 0), () => village.WorkCellCentre(worker));
        if (carry is not null)
            BringGoodOut = new BringGoodOut(worker, carry, worker.System.Buildings, village, HandlingTimes.From(worker.System.Config), worker.LeaveBuilding);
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
    Func<FinePoint> first, Func<FinePoint> second, bool clearLookAt, Action? atEnd) : Movie(owner)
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
}

// The worker's job (IWorkerJobs; Worker::Update S 0065d7f0, ChooseNextWork S 0065d660, RestOrIdleOutside S 0065d3b0;
// settlers-jobs.md §3.5) for the modes that work inside the building (4 settler breeding, 6 producing, 10 animal breeding)
// and the idle modes 8 and 9, with the movies' calls into the production (IWorkplaceWorld). The gatherers (modes 0, 1, 2, 3,
// 7) are in GathererJobs.cs, the scholar (11) in DiggingJobs.cs; the catapult (5) is here, its movie in CatapultMovies.cs and its
// catapult in Catapult.cs.
public sealed partial class VillageSystem : IWorkerJobs, IWorkplaceWorld
{
    /// <summary>
    /// The worker's state while its work movie runs (0x1d), the second work state (0x1e), the breeders' release state (0x24).
    /// </summary>
    public const int WorkState = 0x1d, SecondWorkState = 0x1e, ReleaseState = 0x24;

    /// <summary>
    /// The states of the idle movies and the delivery: <c>IdleOutside</c> 0x0c, <c>ReturnFromIdle</c> 0x13, <c>Rest</c> 0x23,
    /// <c>BringGoodOut</c> 0x35.
    /// </summary>
    public const int IdleOutsideState = 0x0c, ReturnFromIdleState = 0x13, RestState = 0x23, BringGoodOutState = 0x35;

    ICarryWorld? CarryWorld => TransportSys?.Carry;

    WorkerMovies MoviesOf(Worker w) => w.Movies ??= new WorkerMovies(w, this, CarryWorld, MilitarySys);

    Building? WorkplaceOf(SettlerCore s) => s is Worker w ? ById(w.WorkplaceBuilding) : null;

    /// <summary>
    /// The cell of the workplace's flag (slot 11, S 0065cca0).
    /// </summary>
    public MapPos WorkplaceFlagCell(Worker worker) => WorkplaceOf(worker) is { } b ? EntranceFlagCell(b) : MapPos.None;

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
        float duration = ProductionDuration(b);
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
        if (OwnerTribeDef(b) is { } tribe && b.Definition.Construction.IdlePositions.TryGetValue(tribe, out var positions) && i < positions.Count)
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
    /// catapult's target cleared, rest; (3) by working mode: 4, 6, 10 produce when <c>CanStartProduction</c> holds
    /// (<c>ReturnFromIdle</c> at the idle position, else <c>ProduceGood</c>), 5 attacks (<see cref="TryStartCatapultAttack"/>), 8
    /// sets 0x1d, 9 nothing; (4) a work movie that does not start → <see cref="RestOrIdleOutside"/>. The packages are the
    /// transport's (<see cref="TransportSystem.Carry"/>); in a world without a transport system step 1 is passed over.
    /// </summary>
    public void ChooseNextWork(Worker worker)
    {
        if (WorkplaceOf(worker) is not { } b) return;
        var movies = MoviesOf(worker);
        if (movies.BringGoodOut is { } bringOut && DepotHasAnyWare(b))
        {
            MilitarySystem.ClearCatapultTarget(b);
            if (IsAtIdlePosition(worker)) worker.SetStateAndStartMovie(movies.ReturnFromIdle, ReturnFromIdleState);
            else worker.SetStateAndStartMovie(bringOut, BringGoodOutState);
            return;
        }
        if (!b.ProductionEnabled)
        {
            MilitarySystem.ClearCatapultTarget(b);
            RestOrIdleOutside(worker);
            return;
        }
        bool started;
        switch (b.Definition.Production.WorkingMode)
        {
            case BuildingWorkingMode.SettlerBreeding or BuildingWorkingMode.Producing or BuildingWorkingMode.AnimalBreeding:
                if (!CanStartProduction(b)) started = false;
                else if (IsAtIdlePosition(worker)) started = worker.SetStateAndStartMovie(movies.ReturnFromIdle, ReturnFromIdleState);
                else started = worker.SetStateAndStartMovie(movies.ProduceGood, WorkState);
                break;
            case BuildingWorkingMode.Foresting or BuildingWorkingMode.Mining or BuildingWorkingMode.Farming or BuildingWorkingMode.Fishing
                or BuildingWorkingMode.Hunting:
                started = StartGathering(worker, b);
                break;
            case BuildingWorkingMode.Catapult:
                started = TryStartCatapultAttack(worker, b, movies);
                break;
            case BuildingWorkingMode.Scholar:
                started = TryStartDigging(worker);
                break;
            case BuildingWorkingMode.Idling:
                worker.State = WorkState;
                return;
            case BuildingWorkingMode.Sacrifice:
                return;
            default:
                started = false;
                break;
        }
        if (!started) RestOrIdleOutside(worker);
    }

    /// <summary>
    /// <c>Worker::TryStartCatapultAttack</c> S 0065d410: the catapult selects a target
    /// (<see cref="MilitarySystem.SelectCatapultTarget"/>); with the ammunition in the input stock and a target cell,
    /// <c>ReturnFromIdle</c> (0x13) at the idle position, else <c>CatapultAttack</c> (0x1d); otherwise false. Without a military
    /// system nothing starts.
    /// </summary>
    bool TryStartCatapultAttack(Worker worker, Building b, WorkerMovies movies)
    {
        if (MilitarySys is not { } military || movies.CatapultAttack is not { } attack) return false;
        military.SelectCatapultTarget(b);
        if (!MilitarySystem.HasCatapultAmmo(b) || b.Military.Catapult.Target.X == -1) return false;
        if (IsAtIdlePosition(worker)) return worker.SetStateAndStartMovie(movies.ReturnFromIdle, ReturnFromIdleState);
        return worker.SetStateAndStartMovie(attack, WorkState);
    }

    /// <summary>
    /// <c>Worker::RestOrIdleOutside</c> S 0065d3b0: <c>IdleOutside</c> (0x0c) when <c>tick − lastWorkTick</c> (unsigned) is above
    /// <c>cfg IdleOutsideDelay</c> and the worker is not at its idle position; else <c>Rest</c> (0x23).
    /// </summary>
    public void RestOrIdleOutside(Worker worker)
    {
        var movies = MoviesOf(worker);
        if (unchecked((uint)World.Tick - worker.LastWorkTick) > GameConfig.IdleOutsideDelay && !IsAtIdlePosition(worker))
            worker.SetStateAndStartMovie(movies.IdleOutside, IdleOutsideState);
        else worker.SetStateAndStartMovie(movies.Rest, RestState);
    }

    /// <summary>
    /// The states of <c>Worker::Update</c> S 0065d7f0 after 1 and 4: the idle movies and <c>Rest</c> finished →
    /// <see cref="ChooseNextWork"/>; <c>BringGoodOut</c> finished → <see cref="ChooseNextWork"/> for modes 8 and 9, else rest;
    /// 0x1d (the work movie finished) by mode: 6 stamps and brings the product out, 4 and 10 stamp and go to 0x24, 5 stamps and
    /// rests in 0x1e; 0x24 releases a bred settler (mode 4) or an animal (mode 10); 0x1e of mode 5 (the rest finished) →
    /// <see cref="ChooseNextWork"/>.
    /// </summary>
    public void Update(Worker worker)
    {
        if (WorkplaceOf(worker) is not { } b) return;
        var movies = MoviesOf(worker);
        var mode = b.Definition.Production.WorkingMode;
        if (UpdateGathering(worker, b, mode)) return;
        switch (worker.State)
        {
            case BringGoodHomeState or ReturnHomeState:
                UpdateWayHome(worker);
                return;
            case IdleOutsideState:
                if (movies.IdleOutside.Update()) ChooseNextWork(worker);
                return;
            case ReturnFromIdleState:
                if (movies.ReturnFromIdle.Update()) ChooseNextWork(worker);
                return;
            case RestState:
                if (movies.Rest.Update()) ChooseNextWork(worker);
                return;
            case BringGoodOutState:
                if (movies.BringGoodOut?.Update() != false)
                {
                    if (mode is BuildingWorkingMode.Idling or BuildingWorkingMode.Sacrifice) ChooseNextWork(worker);
                    else RestOrIdleOutside(worker);
                }
                return;
            case WorkState:
                UpdateWorkState(worker, b, movies, mode);
                return;
            case SecondWorkState when mode == BuildingWorkingMode.Catapult:
                if (movies.Rest.Update()) ChooseNextWork(worker);
                return;
            case ReleaseState:
                UpdateRelease(worker, b, mode);
                return;
        }
    }

    void UpdateWorkState(Worker worker, Building b, WorkerMovies movies, BuildingWorkingMode mode)
    {
        if (mode == BuildingWorkingMode.Catapult)
        {
            // S 0065d7f0 mode 5: the attack finished → stamp, Rest in state 0x1e
            if (movies.CatapultAttack?.Update() != true) return;
            worker.LastWorkTick = unchecked((uint)World.Tick);
            worker.SetStateAndStartMovie(movies.Rest, SecondWorkState);
            return;
        }
        if (mode is not (BuildingWorkingMode.SettlerBreeding or BuildingWorkingMode.Producing or BuildingWorkingMode.AnimalBreeding)) return;
        if (!movies.ProduceGood.Update()) return;
        worker.LastWorkTick = unchecked((uint)World.Tick);
        if (mode != BuildingWorkingMode.Producing)
        {
            worker.State = ReleaseState;
            return;
        }
        if (movies.BringGoodOut is { } bringOut) worker.SetStateAndStartMovie(bringOut, BringGoodOutState);
        else RestOrIdleOutside(worker);
    }

    /// <summary>
    /// State 0x24 (S 0065d7f0): mode 4, the produced settler good released one per spawn cooldown while the building can supply
    /// it, each release counted in the owner's statistics (<c>Statistics::AddGoodAmount(owner, good, 1)</c>), then rest; mode 10, entry 0 of the goods list taken from the stock and the produced animal spawned walking at the
    /// building cell, then rest.
    /// </summary>
    void UpdateRelease(Worker worker, Building b, BuildingWorkingMode mode)
    {
        var produced = b.Definition.Production.ProducedSettler?.Entry;
        if (mode == BuildingWorkingMode.SettlerBreeding)
        {
            if (produced is null || !CanSupplyGood(b, produced))
            {
                RestOrIdleOutside(worker);
                return;
            }
            if (b.SpawnCooldown == 0)
            {
                SpawnSettlerOfGood(b, produced);
                if (World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(worker.Owner, produced, 1);
            }
            return;
        }
        if (mode == BuildingWorkingMode.AnimalBreeding && produced is not null)
        {
            var slot = b.Definition.Production.Product;
            if (slot.Good?.Entry is { } good) b.OutputStock.RemoveEntry(good, slot.Amount);
            ResourceSys?.SpawnAnimalWalking(produced, b.Cell);
        }
        RestOrIdleOutside(worker);
    }

    /// <summary>
    /// <c>Worker::ReleaseLinks</c> S 0065cd60 (virtual slot 14): the dig cell of its <c>GoDigging</c> released.
    /// </summary>
    public void ReleaseLinks(Worker worker) => worker.Movies?.Gatherers?.GoDigging.ReleaseDigPosition();

    /// <summary>
    /// The job movies of <c>Worker::StoreUntagged</c> S 0065cb00 that exist, in its order: <c>GoMining</c>, <c>GoFishing</c>,
    /// <c>BringGoodHome</c> (GathererJobs.cs), <c>BringGoodOut</c> (its step), <c>ReturnHome</c>, <c>GoAfforest</c>,
    /// <c>ProduceGood</c> and <c>SearchCatapultTarget</c> (nothing), <c>CatapultAttack</c> (its step), <c>GoHunting</c>, <c>IdleOutside</c> and
    /// <c>ReturnFromIdle</c> (their legs), <c>Rest</c> (its ticks left), <c>GoDigging</c> (DiggingJobs.cs).
    /// </summary>
    public void WriteMovies(Worker worker, ChecksumWriter w)
    {
        var m = worker.Movies;
        WriteGatherersBeforeBringGoodOut(m?.Gatherers, w);
        w.Int32(m?.BringGoodOut?.CurrentStep ?? 0);
        WriteGatherersAfterBringGoodOut(m?.Gatherers, w);
        // ProduceGood and SearchCatapultTarget write nothing; CatapultAttack its step (rotate and shoot write nothing)
        w.Int32(m?.CatapultAttack?.CurrentStep ?? 0);
        WriteGatherersAfterCatapult(m?.Gatherers, w);
        w.Int32(m?.IdleOutside.Step ?? 0);
        w.Int32(m?.ReturnFromIdle.Step ?? 0);
        w.Int32(m?.Rest.TicksLeft ?? 0);
        if (m?.Gatherers is { } g) g.GoDigging.Write(w);
        else WriteFreshDigging(w);
    }

    // IWorkplaceWorld: the production calls of the worker's movies on its workplace

    /// <summary>
    /// <c>Depot::HasAnyWare</c> S 0055b1b0: the output stock holds a plain ware.
    /// </summary>
    public static bool DepotHasAnyWare(Building b) => b.OutputStock.Entries.Any(e => e.Key.Definition is GoodDef { Type: GoodType.Ware } && e.Value > 0);

    bool IWorkplaceWorld.DepotHasAnyWare(SettlerCore worker) => WorkplaceOf(worker) is { } b && DepotHasAnyWare(b);

    /// <summary>
    /// <c>PickupProduct::Start</c> S 00777f80's good: one ware taken from the depot (<c>Depot::TakeOneWare</c>, the first plain
    /// ware of the output stock in ascending good order) when it has any, else entry 0 of the goods list; for a hunter (mode 7)
    /// with a linked animal, while the animal's stack for the owner's tribe is not exhausted, the good popped from it
    /// (<c>PopStackGood</c>) instead, and an animal whose stack is then exhausted starts disappearing (state 8); −1 without a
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
                return good.OriginalId ?? -1;
            }
        int product = b.Definition.Production.Product.Good?.Entry?.OriginalId ?? -1;
        if (b.Definition.Production.WorkingMode != BuildingWorkingMode.Hunting || !b.Animal.IsValid
            || ResourceSys?.AnimalById(b.Animal) is not { } animal) return product;
        var tribe = OwnerTribe(b);
        if (!ResourceSystem.IsStackFull(animal, tribe)) product = ResourceSys.PopStackGood(animal, tribe)?.OriginalId ?? -1;
        if (ResourceSystem.IsStackFull(animal, tribe)) ResourceSys.StartDisappearing(animal);
        return product;
    }

    long IWorkplaceWorld.WorkplaceFlag(SettlerCore worker) => WorkplaceOf(worker) is { EntranceFlag.IsValid: true } b ? b.EntranceFlag.Value : -1;

    void IWorkplaceWorld.StartProductionCycle(SettlerCore worker)
    {
        if (WorkplaceOf(worker) is { } b) StartProductionCycle(b);
    }

    float IWorkplaceWorld.ProductionDuration(SettlerCore worker) => WorkplaceOf(worker) is { } b ? ProductionDuration(b) : 0f;

    void IWorkplaceWorld.OnProductionFinished(SettlerCore worker)
    {
        if (WorkplaceOf(worker) is { } b) OnProductionFinished(b);
    }

    /// <summary>
    /// <c>Rest::Start</c> S 0077b6d0: <c>trunc(restTime × effective[13])</c> of the workplace's owner (float32).
    /// </summary>
    int IWorkplaceWorld.RestTicks(SettlerCore worker) =>
        WorkplaceOf(worker) is { } b ? (int)(b.Definition.Production.RestTime * (Sacrifices?.WorkerPauseFactor(b.Owner) ?? 1f)) : 0;
}
