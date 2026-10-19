using Core.Game.Logic;
using Core.Game.Village.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class WorkerMovies
{
    /// <summary>
    /// The gatherers' movies (<see cref="GathererMovies"/>); null in a world without a transport system.
    /// </summary>
    public GathererMovies? Gatherers { get; }
}

// The gatherers' jobs (working modes 0 foresting, 1 mining, 2 farming, 3 fishing, 7 hunting; settlers-jobs.md §3.5.2,
// §3.5.3, §3.5.5; map-resources.md §3.8-§3.10), read in Ghidra 2026-10-16: the start by working mode in ChooseNextWork
// (S 0065d660, StartMiningOrAfforestJob S 0065c490), the per-mode handling of the work states in Worker::Update (S 0065d7f0:
// UpdateAfforestJob S 0065c430, UpdateMiningJob S 0065c590, UpdateMiningOrAfforestJob S 0065c4e0, UpdateFishingJob S 0065c370,
// UpdateHuntingJob S 0065c610), and the calls of the gatherers' movies (GathererMovies.cs) into the workplace and the living
// map: the work animation and its result (NMovie::Working), planting, the deposit and animal links.
public sealed partial class VillageSystem
{
    /// <summary>
    /// The states of the way home: <c>BringGoodHome</c> 0x20, <c>ReturnHome</c> 0x21 (<c>Worker::Update</c> S 0065d7f0: when
    /// either finishes, <see cref="RestOrIdleOutside"/>).
    /// </summary>
    public const int BringGoodHomeState = 0x20, ReturnHomeState = 0x21;

    /// <summary>
    /// The ticks a felled tree's time-to-live runs beyond the work duration (<c>Working::Start</c> S 0077eda0:
    /// <c>trunc(duration) + 5</c>).
    /// </summary>
    public static int FellingTtlMargin => 5;

    /// <summary>
    /// The working modes whose worker gathers outside: 0 foresting, 1 mining, 2 farming, 3 fishing, 7 hunting.
    /// </summary>
    public static bool IsGathering(BuildingWorkingMode mode) =>
        mode is BuildingWorkingMode.Foresting or BuildingWorkingMode.Mining or BuildingWorkingMode.Farming or BuildingWorkingMode.Fishing
            or BuildingWorkingMode.Hunting;

    /// <summary>
    /// <c>NVillage::Production::ProducesGoods</c> S 00565550: product slot 0 is set and the type is not a catapult (whose slot 0
    /// is its ammunition).
    /// </summary>
    public static bool ProducesGoods(BuildingDef d) => d.Production.Product.Good is not null && !d.Military.Catapult;

    /// <summary>
    /// The mining good of the type's product (<c>GoodProperty +0xbc</c>, S 00553070): the ground resource or deposit good its
    /// gatherer or mine takes.
    /// </summary>
    public static RegistryEntry? ProductMiningGood(BuildingDef d) => MiningGoodOf(d);

    GathererMovies? GatherersOf(Worker w) => MoviesOf(w).Gatherers;

    /// <summary>
    /// The deposit the worker's workplace has linked (<c>building +0x50</c>), or null.
    /// </summary>
    internal Deposit? LinkedDeposit(Worker w) =>
        WorkplaceOf(w) is { Deposit.IsValid: true } b ? ResourceSys?.DepositById(b.Deposit) : null;

    /// <summary>
    /// The animal the worker's workplace hunts (<c>building +0x70</c>), or null.
    /// </summary>
    internal Animal? HuntedAnimal(Worker w) =>
        WorkplaceOf(w) is { Animal.IsValid: true } b ? ResourceSys?.AnimalById(b.Animal) : null;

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
        if (b.Production.Enabled && Productivity.Get(Unique(b)) < ProductivityTable.StartValue)
            PostMessage(b.Owner, "!No resources found.", 3, b, refresh: true);
    }

    /// <summary>
    /// <c>VillageLink_LinkDeposit</c>: the building's deposit reference and the deposit's reservation.
    /// </summary>
    void LinkDeposit(Building b, Deposit d)
    {
        b.Deposit = d.Id;
        ResourceSys?.Reserve(d, b.Id);
    }

    /// <summary>
    /// <c>VillageLink_UnlinkDeposit</c> S 0053c530: both references cleared.
    /// </summary>
    void UnlinkDeposit(Building b, Deposit d)
    {
        if (b.Deposit == d.Id) b.Deposit = EntityId.None;
        ResourceSys?.Release(d);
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
        if (LinkedDeposit(w) is { } d) ResourceSys?.RemoveDepositAt(d.Cell);
    }

    /// <summary>
    /// The planting of <c>GoAfforest::Start</c> S 0077bcb0 at <paramref name="place"/>: the type is the building's planting
    /// type, or, when that has tree types, <c>Afforest_PickRandomDepositForCell</c> (one draw); a previously linked deposit is
    /// unlinked; the deposit is created not full (<c>CreateDeposit</c>, one draw) and linked. Null when there is no type
    /// [the original would create type −1; not reached with the shipped data].
    /// </summary>
    internal Deposit? PlantAt(Building b, MapPos place)
    {
        if (ResourceSys is not { } resources) return null;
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
    /// (work), or kind 5 for a farmer (mode 2) whose deposit is not grown or is being removed (sowing instead of reaping).
    /// </summary>
    internal void StartWorking(Worker w)
    {
        if (WorkplaceOf(w) is not { } b) return;
        float duration = b.Definition.Production.ProductionTime;
        var d = LinkedDeposit(w);
        bool grown = d is { Growth: >= 1.0f, DepletedTicks: 0 };
        if (grown && d!.Definition?.Good?.Entry is { } good && GoodRulesDef.Of(good)?.TimedWhileWorked == true)
            ResourceSys!.SetDepositTtl(d, (int)duration + FellingTtlMargin);
        int kind = b.Definition.Production.WorkingMode == BuildingWorkingMode.Farming && !grown ? ActionKinds.AlternativeWork : ActionKinds.Work;
        w.Timer.Start(kind, duration);
    }

    /// <summary>
    /// <c>NMovie::Working::Update</c> S 0077ebf0 when the animation has run out, by working mode: 0 sows the linked deposit
    /// (<see cref="ResourceSystem.Sow"/>); 1 unlinks and harvests it (<see cref="ResourceSystem.HarvestDepositAt"/>); 2 harvests
    /// an available deposit, else sows it; 3 takes one unit of the field connection (<c>FieldConnection::ConsumeFieldResource</c>
    /// S 0055c860: the link is dropped when the cell is or becomes empty), or without one, one unit of the product's mining good
    /// within <c>cfg FishingDistance</c> of the worker's cell (<c>ConsumeResourceNear</c>); other modes nothing.
    /// </summary>
    internal void FinishWorking(Worker w)
    {
        if (WorkplaceOf(w) is not { } b || ResourceSys is not { } resources) return;
        var d = LinkedDeposit(w);
        switch (b.Definition.Production.WorkingMode)
        {
            case BuildingWorkingMode.Foresting:
                if (d is not null) resources.Sow(d);
                return;
            case BuildingWorkingMode.Mining:
                if (d is null) return;
                UnlinkDeposit(b, d);
                resources.HarvestDepositAt(d.Cell);
                return;
            case BuildingWorkingMode.Farming:
                if (d is null) return;
                if (d.IsAvailable)
                {
                    UnlinkDeposit(b, d);
                    resources.HarvestDepositAt(d.Cell);
                }
                else resources.Sow(d);
                return;
            case BuildingWorkingMode.Fishing:
                var map = World.System<MapSystem>();
                if (!b.FieldConnection.IsNone)
                {
                    if (!map.InMap(b.FieldConnection) || !map.ConsumeAnyResourceAt(b.FieldConnection)) b.FieldConnection = MapPos.None;
                }
                else if (MiningGoodOf(b.Definition) is { OriginalId: { } type })
                    map.ConsumeResourceNear(w.Cell, GameConfig.FishingDistance, type);
                return;
        }
    }

    /// <summary>
    /// Step 3 of <c>ChooseNextWork</c> S 0065d660 for the gatherers: 0 <c>GoAfforest</c> (0x1d), 1 <c>GoMining</c> (0x1d), 2 with
    /// a linked deposit <c>GoMining</c> (0x1d) else <c>GoAfforest</c> (0x1e) (<c>StartMiningOrAfforestJob</c> S 0065c490),
    /// 3 <c>GoFishing</c> (0x1d), 7 <c>GoHunting</c> (0x1d); the start result (false: rest). The worker's own
    /// <c>LeaveBuilding</c> handles a start at the idle position.
    /// </summary>
    bool StartGathering(Worker w, Building b)
    {
        if (GatherersOf(w) is not { } g) return false;
        return b.Definition.Production.WorkingMode switch
        {
            BuildingWorkingMode.Foresting => w.SetStateAndStartMovie(g.GoAfforest, WorkState),
            BuildingWorkingMode.Mining => w.SetStateAndStartMovie(g.GoMining, WorkState),
            BuildingWorkingMode.Farming => b.Deposit.IsValid
                ? w.SetStateAndStartMovie(g.GoMining, WorkState)
                : w.SetStateAndStartMovie(g.GoAfforest, SecondWorkState),
            BuildingWorkingMode.Fishing => w.SetStateAndStartMovie(g.GoFishing, WorkState),
            BuildingWorkingMode.Hunting => w.SetStateAndStartMovie(g.GoHunting, WorkState),
            _ => false,
        };
    }

    /// <summary>
    /// The per-mode work states of <c>Worker::Update</c> for the gatherers; true when the state was the job's. "Stamp" sets
    /// <c>lastWorkTick</c>, "count" registers a production event of the workplace (<c>Statistics::RegisterProductionEvent</c>):
    /// <list type="bullet">
    /// <item>0x1d of mode 0: <c>GoAfforest</c> finished → stamp, count, <c>ReturnHome</c> (0x21).</item>
    /// <item>0x1d of modes 1, 2 (<c>GoMining</c>), 3 (<c>GoFishing</c>): finished → stamp; with step 10 count and
    /// <c>BringGoodHome</c> (0x20), else <c>ReturnHome</c>.</item>
    /// <item>0x1e of mode 2: <c>GoAfforest</c> finished → stamp, <c>ReturnHome</c> (no count).</item>
    /// <item>0x1d of mode 7 (<c>GoHunting</c>): finished → stamp; with step 10 count and <c>BringGoodHome</c>; else a still
    /// linked animal is unlinked with erasing (<c>VillageLink_UnlinkHuntedAnimal(b, a, true)</c>) and <c>ReturnHome</c>.</item>
    /// </list>
    /// </summary>
    bool UpdateGathering(Worker w, Building b, BuildingWorkingMode mode)
    {
        if (mode == BuildingWorkingMode.Scholar) return UpdateDigging(w);
        if (!IsGathering(mode) || GatherersOf(w) is not { } g) return false;
        if (w.State == SecondWorkState && mode == BuildingWorkingMode.Farming)
        {
            if (!g.GoAfforest.Update()) return true;
            Stamp(w);
            w.SetStateAndStartMovie(g.ReturnHome, ReturnHomeState);
            return true;
        }
        if (w.State != WorkState) return false;
        switch (mode)
        {
            case BuildingWorkingMode.Foresting:
                if (!g.GoAfforest.Update()) return true;
                Stamp(w);
                RegisterProductionEvent(b);
                w.SetStateAndStartMovie(g.ReturnHome, ReturnHomeState);
                return true;
            case BuildingWorkingMode.Mining or BuildingWorkingMode.Farming:
                if (g.GoMining.Update()) BringHomeOrReturn(w, b, g, g.GoMining.CurrentStep == MovieSteps.Work);
                return true;
            case BuildingWorkingMode.Fishing:
                if (g.GoFishing.Update()) BringHomeOrReturn(w, b, g, g.GoFishing.CurrentStep == MovieSteps.Work);
                return true;
            default:
                if (!g.GoHunting.Update()) return true;
                if (g.GoHunting.CurrentStep != MovieSteps.Work)
                {
                    Stamp(w);
                    if (b.Animal.IsValid && ResourceSys?.AnimalById(b.Animal) is { } a) ResourceSys.UnlinkHunter(b.Id, a, true);
                    w.SetStateAndStartMovie(g.ReturnHome, ReturnHomeState);
                }
                else BringHomeOrReturn(w, b, g, true);
                return true;
        }
    }

    void BringHomeOrReturn(Worker w, Building b, GathererMovies g, bool caught)
    {
        Stamp(w);
        if (!caught)
        {
            w.SetStateAndStartMovie(g.ReturnHome, ReturnHomeState);
            return;
        }
        RegisterProductionEvent(b);
        w.SetStateAndStartMovie(g.BringGoodHome, BringGoodHomeState);
    }

    void Stamp(Worker w) => w.LastWorkTick = unchecked((uint)World.Tick);

    /// <summary>
    /// <c>NLogic::Statistics::RegisterProductionEvent(building)</c>: the productivity statistic's event.
    /// </summary>
    void RegisterProductionEvent(Building b)
    {
        if (World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.Productivity.RegisterEvent(Unique(b));
    }

    /// <summary>
    /// States 0x20 and 0x21 of <c>Worker::Update</c>: <c>BringGoodHome</c> or <c>ReturnHome</c> finished →
    /// <see cref="RestOrIdleOutside"/>.
    /// </summary>
    void UpdateWayHome(Worker w)
    {
        if (GatherersOf(w) is not { } g) return;
        var movie = w.State == BringGoodHomeState ? (Movie)g.BringGoodHome : g.ReturnHome;
        if (movie.Update()) RestOrIdleOutside(w);
    }

    /// <summary>
    /// The gatherers' movies of <c>Worker::StoreUntagged</c> S 0065cb00 in its order, part 1 (before <c>BringGoodOut</c>):
    /// <c>GoMining</c>, <c>GoFishing</c>, <c>BringGoodHome</c>. Without the movies (no transport) the values a fresh worker
    /// holds.
    /// </summary>
    static void WriteGatherersBeforeBringGoodOut(GathererMovies? g, ChecksumWriter w)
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
    static void WriteGatherersAfterBringGoodOut(GathererMovies? g, ChecksumWriter w)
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
    static void WriteGatherersAfterCatapult(GathererMovies? g, ChecksumWriter w)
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
