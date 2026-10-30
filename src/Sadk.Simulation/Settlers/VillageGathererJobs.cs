using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Core.Game.Village;
using Core.Game.Work;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The gatherers' jobs on the village (working modes 0 foresting, 1 mining, 2 farming, 3 fishing, 7 hunting; settlers-jobs.md
/// §3.5.2, §3.5.3, §3.5.5; map-resources.md §3.8-§3.10), read in Ghidra 2026-10-16, owned by the <see cref="VillageSystem"/>:
/// the calls of the gatherers' movies (<see cref="GathererMovies"/>) into the workplace and the living map: the work animation
/// and its result (<c>NMovie::Working</c>, by the workplace's work behaviour), planting, the deposit and animal links.
/// </summary>
/// <remarks>
/// <para>
/// The start and the work states by working mode are the gatherers' work behaviours (Work/GatheringWork.cs).
/// </para>
/// </remarks>
/// <param name="village">The village: the workplaces, their messages and their work behaviours.</param>
/// <param name="resources">The living map's deposits and animals; null in a world without resources.</param>
public sealed class VillageGathererJobs(VillageSystem village, ResourceSystem? resources)
{
    World World => village.World;

    /// <summary>
    /// The ticks a felled tree's time-to-live runs beyond the work duration (<c>Working::Start</c> S 0077eda0:
    /// <c>trunc(duration) + 5</c>).
    /// </summary>
    public static int FellingTtlMargin => 5;

    Building? WorkplaceOf(Worker w) => village.ById(w.WorkplaceBuilding);

    [ModApi]
    public GathererMovies? GatherersOf(Worker w) => village.WorkerJobs.MoviesOf(w).Gatherers;

    /// <summary>
    /// The deposit the worker's workplace has linked (<c>building +0x50</c>), or null.
    /// </summary>
    [ModApi]
    public Deposit? LinkedDeposit(Worker w) =>
        WorkplaceOf(w) is { Deposit.IsValid: true } b ? resources?.DepositById(b.Deposit) : null;

    /// <summary>
    /// The animal the worker's workplace hunts (<c>building +0x70</c>), or null.
    /// </summary>
    internal Animal? HuntedAnimal(Worker w) =>
        WorkplaceOf(w) is { Animal.IsValid: true } b ? resources?.AnimalById(b.Animal) : null;

    /// <summary>
    /// The workplace's flag (<c>building +0xa0</c>), −1 for none.
    /// </summary>
    internal long WorkplaceFlagId(Worker w) => WorkplaceOf(w) is { EntranceFlag.IsValid: true } b ? b.EntranceFlag.Value : -1;

    /// <summary>
    /// The rule the <c>LookFor*</c> movies share (S 00778d50, S 00778e40, S 0077f670): with production on and the building's
    /// productivity below 0.5 (<c>Statistics::GetProductivity</c> S 005373b0, −1 for a building without an entry,
    /// <see cref="ProductivityTable.Get"/>), <c>!No resources found.</c> (category 3) is posted or refreshed at the building
    /// (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270: type, key, argument and a distance below 1).
    /// </summary>
    internal void PostNoResourcesFound(Building b)
    {
        if (b.Production.Enabled && village.Productivity.Get(VillageSystem.Unique(b)) < ProductivityTable.StartValue)
            village.PostMessage(b.Owner, "!No resources found.", 3, b, refresh: true);
    }

    /// <summary>
    /// <c>VillageLink_LinkDeposit</c>: the building's deposit reference and the deposit's reservation.
    /// </summary>
    void LinkDeposit(Building b, Deposit d)
    {
        b.Deposit = d.Id;
        resources?.Reserve(d, b.Id);
    }

    /// <summary>
    /// <c>VillageLink_UnlinkDeposit</c> S 0053c530: both references cleared.
    /// </summary>
    [ModApi]
    public void UnlinkDeposit(Building b, Deposit d)
    {
        if (b.Deposit == d.Id) b.Deposit = EntityId.None;
        resources?.Release(d);
    }

    /// <summary>
    /// The end of <c>GoAfforest</c> (S 0077be10, step 10): the planted deposit unlinked from the workplace.
    /// </summary>
    internal void UnlinkWorkplaceDeposit(Worker w)
    {
        if (WorkplaceOf(w) is { } b && LinkedDeposit(w) is { } d) UnlinkDeposit(b, d);
    }

    /// <summary>
    /// <c>GoAfforest::StartMoveToDeposit</c> S 0077bc50 when the walk cannot start: the linked deposit is removed from the map
    /// (<c>RemoveResourceAt</c>), which unlinks it.
    /// </summary>
    internal void RemoveWorkplaceDeposit(Worker w)
    {
        if (LinkedDeposit(w) is { } d) resources?.RemoveDepositAt(d.Cell);
    }

    /// <summary>
    /// The planting of <c>GoAfforest::Start</c> S 0077bcb0 at <paramref name="place"/>: the type is the building's planting
    /// type, or, when that has tree types, <c>Afforest_PickRandomDepositForCell</c> (one draw); a previously linked deposit is
    /// unlinked; the deposit is created not full (<c>CreateDeposit</c>, one draw) and linked. Null when there is no type
    /// [the original would create type −1; not reached with the shipped data].
    /// </summary>
    internal Deposit? PlantAt(Building b, MapPos place)
    {
        if (resources is null) return null;
        var type = b.Definition.Production.PlantingDeposit?.Entry;
        if (type?.Definition is DepositDef { TreeTypes.Count: > 0 }) type = resources.PickRandomDepositTypeForCell(place);
        if (type is null) return null;
        if (b.Deposit.IsValid && resources.DepositById(b.Deposit) is { } old) UnlinkDeposit(b, old);
        var d = resources.CreateDeposit(type, place, false);
        LinkDeposit(b, d);
        return d;
    }

    /// <summary>
    /// <c>NMovie::Working::Start</c> S 0077eda0: the duration is the workplace's <c>productionTime</c>; a linked deposit that is
    /// grown (growth ≥ 1), not being removed and whose good is <see cref="GoodRulesDef.TimedWhileWorked"/> (the original's
    /// <c>wood</c>: a tree being felled) gets the time-to-live <c>trunc(duration) + 5</c> first; then the action timer kind 4
    /// (work), or the kind the workplace's work behaviour gives (<see cref="IWorkBehaviour.WorkActionKind"/>: 5 for a farmer,
    /// mode 2, whose deposit is not grown or is being removed, sowing instead of reaping).
    /// </summary>
    internal void StartWorking(Worker w)
    {
        if (WorkplaceOf(w) is not { } b) return;
        float duration = b.Definition.Production.ProductionTime;
        var d = LinkedDeposit(w);
        bool grown = d is { Growth: >= 1.0f, DepletedTicks: 0 };
        if (grown && d!.Definition?.Good?.Entry is { } good && GoodRulesDef.Of(good)?.TimedWhileWorked == true)
            resources!.SetDepositTtl(d, (int)duration + FellingTtlMargin);
        w.Timer.Start(village.WorkOf(b).WorkActionKind(new WorkContext(village, w, b), grown), duration);
    }

    /// <summary>
    /// <c>NMovie::Working::Update</c> S 0077ebf0 when the animation has run out, in a world with resources: the result by
    /// working mode, the workplace's work behaviour's (<see cref="IWorkBehaviour.FinishWorking"/>: 0 sows the linked deposit,
    /// 1 harvests it, 2 harvests or sows it, 3 takes a fish; other modes nothing).
    /// </summary>
    internal void FinishWorking(Worker w)
    {
        if (WorkplaceOf(w) is not { } b || resources is null) return;
        village.WorkOf(b).FinishWorking(new WorkContext(village, w, b));
    }

    /// <summary>
    /// The worker's last work tick (<c>lastWorkTick</c>) set to the current tick.
    /// </summary>
    [ModApi]
    public void Stamp(Worker w) => w.LastWorkTick = unchecked((uint)World.Tick);

    /// <summary>
    /// <c>NLogic::Statistics::RegisterProductionEvent(building)</c>: the productivity statistic's event, <paramref name="events"/>
    /// times (more than once only for a step-list job's long work, <see cref="StepBehaviour"/>).
    /// </summary>
    [ModApi]
    public void RegisterProductionEvent(Building b, int events = 1)
    {
        if (!World.TryGetSystem<StatisticsSystem>(out var statistics)) return;
        for (int i = 0; i < events; i++) statistics.Productivity.RegisterEvent(VillageSystem.Unique(b));
    }

    /// <summary>
    /// States 0x20 and 0x21 of <c>Worker::Update</c>: <c>BringGoodHome</c> or <c>ReturnHome</c> finished →
    /// <see cref="VillageWorkerJobs.RestOrIdleOutside"/>.
    /// </summary>
    internal void UpdateWayHome(Worker w)
    {
        if (GatherersOf(w) is not { } g) return;
        var movie = w.State == SettlerStates.BringGoodHome ? (Movie)g.BringGoodHome : g.ReturnHome;
        if (movie.Update()) village.WorkerJobs.RestOrIdleOutside(w);
    }

    /// <summary>
    /// The gatherers' movies of <c>Worker::StoreUntagged</c> S 0065cb00 in its order, part 1 (before <c>BringGoodOut</c>):
    /// <c>GoMining</c>, <c>GoFishing</c>, <c>BringGoodHome</c>. Without the movies (no transport) the values a fresh worker
    /// holds.
    /// </summary>
    internal static void WriteBeforeBringGoodOut(GathererMovies? g, ChecksumWriter w)
    {
        if (g is null)
        {
            WriteZeros(w, 4);           // GoMining: leave (leg, step), MoveToDeposit state, step
            w.Int32(-1); w.Int32(-1);   // GoFishing: the target
            WriteZeros(w, 3);           // leave (leg, step), step
            WriteZeros(w, 5);           // BringGoodHome: EnterBuilding state, ReturnToWorkingPlace step, Drop phase, PutDown step,
            w.Int32(-1);                // Pickup phase; Pickup good
            WriteZeros(w, 2);           // BringGoodToWorkingPlace step, step
            return;
        }
        g.GoMining.Write(w);
        g.GoFishing.Write(w);
        g.BringGoodHome.Write(w);
    }

    /// <summary>
    /// Part 2 (after <c>BringGoodOut</c>, before <c>ProduceGood</c>): <c>ReturnHome</c>, <c>GoAfforest</c>.
    /// </summary>
    internal static void WriteAfterBringGoodOut(GathererMovies? g, ChecksumWriter w)
    {
        if (g is null)
        {
            WriteZeros(w, 3);           // ReturnHome: ReturnToWorkingPlace step, EnterBuilding state, step
            w.Int32(-1); w.Int32(-1);   // GoAfforest: the place
            WriteZeros(w, 4);           // leave (leg, step), MoveToDeposit state, step
            return;
        }
        g.ReturnHome.Write(w);
        g.GoAfforest.Write(w);
    }

    /// <summary>
    /// Part 3 (after <c>CatapultAttack</c>, before <c>IdleOutside</c>): <c>GoHunting</c>.
    /// </summary>
    internal static void WriteAfterCatapult(GathererMovies? g, ChecksumWriter w)
    {
        if (g is null)
        {
            WriteZeros(w, 4);           // GoHunting: leave (leg, step), MoveToAnimal state, step
            return;
        }
        g.GoHunting.Write(w);
    }

    static void WriteZeros(ChecksumWriter w, int n)
    {
        for (int i = 0; i < n; i++) w.Int32(0);
    }
}
