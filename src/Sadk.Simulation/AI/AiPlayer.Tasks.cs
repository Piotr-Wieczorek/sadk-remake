using System.Reflection;
using Core.Game.Village;
using Sadk.Engine.Content;

namespace Core.Game.AI;

public sealed partial class AiPlayer
{
    // the tasks of an AI tick: the base tasks in their order, and after each the profile's tasks anchored there; per base task its
    // steps (none for a task that is one function of the original) and after each step the profile's tasks anchored there
    sealed record TaskSchedule(AiProfileDef? Profile, IAiTask[] Base, (IAiTask Task, SlotUse Use)[][] After, IAiTask[][] Steps,
        (IAiTask Task, SlotUse Use)[][][] AfterSteps);

    static readonly SlotUse NoParameters = new();
    static readonly int CellsIndex = IndexOf(AiTaskNames.Cells);

    TaskSchedule? schedule;

    static int IndexOf(string task)
    {
        for (int i = 0; i < AiTaskNames.Base.Count; i++)
            if (AiTaskNames.Base[i] == task) return i;
        return -1;
    }

    /// <summary>
    /// The base tasks (<see cref="AiTaskNames.Base"/>) and their steps (<see cref="AiTaskNames.StepsOf"/>) as the mod set
    /// registers them, and the tasks the profile adds (<see cref="AiProfileDef.Tasks"/>) after the base task or step each
    /// names (<see cref="IAiTaskOrder.After"/>; the last base task without one). The load checked the profile's names and
    /// anchors (<see cref="AiTaskNames.Check"/>), so a mod's misconfiguration stops the load, not the match; a task the load
    /// knew that this match does not register (its match setting switched it off) does not run.
    /// </summary>
    TaskSchedule Schedule() =>
        schedule is not null && ReferenceEquals(schedule.Profile, Profile) ? schedule : schedule = BuildSchedule();

    // the schedule built (its own method: the lambdas' captures would otherwise be allocated at every call of Schedule)
    TaskSchedule BuildSchedule()
    {
        var named = World.Named;
        var registry = named.Registry(AiTaskNames.Registry);
        IAiTask Resolve(string name) => named.TryGet<IAiTask>(AiTaskNames.Registry, name, out var task) ? task : BaseTask(name);
        var tasks = AiTaskNames.Base.Select(Resolve).ToArray();
        var steps = AiTaskNames.Base.Select(b => AiTaskNames.StepsOf(b).Select(Resolve).ToArray()).ToArray();
        var after = AiTaskNames.Base.Select(_ => new List<(IAiTask, SlotUse)>()).ToArray();
        var afterSteps = AiTaskNames.Base.Select(b => AiTaskNames.StepsOf(b).Select(_ => new List<(IAiTask, SlotUse)>()).ToArray()).ToArray();
        foreach (var use in Profile?.Tasks ?? (IEnumerable<SlotUse>)Array.Empty<SlotUse>())
        {
            // switched off for this match (the load checked that the set registers it)
            if (registry is null || !registry.TryGet(use.Use, out var registered) || registered.Instance is not IAiTask task) continue;
            var anchor = registered.Type.GetCustomAttributes(false).OfType<IAiTaskOrder>().FirstOrDefault()?.After ?? AiTaskNames.Base[^1];
            int at = IndexOf(anchor);
            if (at >= 0)
            {
                after[at].Add((task, use));
                continue;
            }
            // the load refuses an anchor that is no base task or step; a catalog built past the load (a test's) is a programming error
            int owner = AiTaskNames.StepOwner(anchor) is { } o ? IndexOf(o) : -1;
            int step = owner >= 0 ? IndexOfStep(AiTaskNames.StepsOf(AiTaskNames.Base[owner]), anchor) : -1;
            if (step < 0)
                throw new InvalidOperationException($"the computer player task '{use.Use}' runs after '{anchor}', which is no base task ({string.Join(", ", AiTaskNames.Base)}) or step of one");
            afterSteps[owner][step].Add((task, use));
        }
        return new TaskSchedule(Profile, tasks, after.Select(l => l.ToArray()).ToArray(), steps,
            afterSteps.Select(a => a.Select(l => l.ToArray()).ToArray()).ToArray());
    }

    static int IndexOfStep(IReadOnlyList<string> steps, string name)
    {
        for (int i = 0; i < steps.Count; i++)
            if (steps[i] == name) return i;
        return -1;
    }

    /// <summary>
    /// The base implementations by name, for a catalog built without core.game's registrations (a test's): each base task
    /// and step's class.
    /// </summary>
    static readonly Dictionary<string, Func<IAiTask>> BaseTasks = new()
    {
        [AiTaskNames.Arrangement] = () => new ArrangementTask(),
        [AiTaskNames.Selection] = () => new SelectionTask(),
        [AiTaskNames.Cells] = () => new CellsTask(),
        [AiTaskNames.Expansion] = () => new ExpansionTask(),
        [AiTaskNames.Military] = () => new MilitaryTask(),
        [AiTaskNames.Construction] = () => new ConstructionTask(),
        [AiTaskNames.Destruction] = () => new DestructionTask(),
        [AiTaskNames.NeedCreation] = () => new NeedCreationTask(),
        [AiTaskNames.Economy] = () => new EconomyTask(),
        [AiTaskNames.Conquered] = () => new ConqueredTask(),
        [AiTaskNames.Sacrifices] = () => new SacrificesTask(),
        [AiTaskNames.CellFullMarks] = () => new CoreGameCellFullMarksStep(),
        [AiTaskNames.CellExpansion] = () => new CoreGameCellExpansionStep(),
        [AiTaskNames.CellDepotCreation] = () => new CoreGameCellDepotCreationStep(),
        [AiTaskNames.CellValidator] = () => new CoreGameCellValidatorStep(),
        [AiTaskNames.CellClearing] = () => new CoreGameCellClearingStep(),
        [AiTaskNames.ExpansionResourceTarget] = () => new CoreGameExpansionResourceTargetStep(),
        [AiTaskNames.ExpansionRequests] = () => new CoreGameExpansionRequestsStep(),
        [AiTaskNames.MilitaryCreation] = () => new CoreGameMilitaryCreationStep(),
        [AiTaskNames.MilitaryAllocation] = () => new CoreGameMilitaryAllocationStep(),
        [AiTaskNames.MilitaryAttack] = () => new CoreGameMilitaryAttackStep(),
        [AiTaskNames.MilitarySoldiers] = () => new CoreGameMilitarySoldiersStep(),
        [AiTaskNames.MilitaryCatapults] = () => new CoreGameMilitaryCatapultsStep(),
        [AiTaskNames.MilitaryCatapultProduction] = () => new CoreGameMilitaryCatapultProductionStep(),
        [AiTaskNames.MilitaryWeapons] = () => new CoreGameMilitaryWeaponsStep(),
        [AiTaskNames.MilitaryCoins] = () => new CoreGameMilitaryCoinsStep(),
        [AiTaskNames.MilitaryUpgrade] = () => new CoreGameMilitaryUpgradeStep(),
        [AiTaskNames.MilitaryCasern] = () => new CoreGameMilitaryCasernStep(),
        [AiTaskNames.MilitaryAttackWatches] = () => new CoreGameMilitaryAttackWatchesStep(),
        [AiTaskNames.MilitaryLimiter] = () => new CoreGameMilitaryLimiterStep(),
        [AiTaskNames.ConstructionStreets] = () => new CoreGameConstructionStreetsStep(),
        [AiTaskNames.ConstructionStreetOptimizer] = () => new CoreGameConstructionStreetOptimizerStep(),
        [AiTaskNames.ConstructionRouteOptimizer] = () => new CoreGameConstructionRouteOptimizerStep(),
        [AiTaskNames.ConstructionForester] = () => new CoreGameConstructionForesterStep(),
        [AiTaskNames.ConstructionShips] = () => new CoreGameConstructionShipsStep(),
        [AiTaskNames.ConstructionSacrificeSite] = () => new CoreGameConstructionSacrificeSiteStep(),
        [AiTaskNames.ConstructionOrders] = () => new CoreGameConstructionOrdersStep(),
        [AiTaskNames.EconomyLockSmith] = () => new CoreGameLockSmithStep(),
        [AiTaskNames.EconomyFoodArrangement] = () => new CoreGameFoodArrangementStep(),
        [AiTaskNames.EconomyGoodsArrangement] = () => new CoreGameGoodsArrangementStep(),
        [AiTaskNames.EconomyProductionControl] = () => new CoreGameProductionControlStep(),
    };

    // the base task or step when the set registers none under its name (a catalog built without core.game's registrations)
    static IAiTask BaseTask(string name) =>
        BaseTasks.TryGetValue(name, out var make) ? make() : throw new InvalidOperationException($"no base computer player task '{name}'");

    /// <summary>
    /// Runs the steps of the base task <paramref name="task"/> (<see cref="AiTaskNames.StepsOf"/>) in their order, each as the
    /// mod set registers it and followed by the tasks the profile adds after it (<see cref="IAiTaskOrder.After"/>), with the
    /// tick of <paramref name="c"/>. The base implementations of the bundled tasks are this call; a mod's task that replaces
    /// one of them calls it to keep the steps (for example on some ticks only). Nothing for a task without steps.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public void RunSteps(string task, in AiTaskContext c)
    {
        int i = IndexOf(task);
        if (i < 0) return;
        var s = Schedule();
        var steps = s.Steps[i];
        var after = s.AfterSteps[i];
        for (int j = 0; j < steps.Length; j++)
        {
            steps[j].Run(new AiTaskContext(this, c.Tick, NoParameters));
            foreach (var (added, use) in after[j]) added.Run(new AiTaskContext(this, c.Tick, use));
        }
    }

    /// <summary>
    /// Upgrades one of the player's territory buildings as the computer player's expansion does when it finds no site
    /// (<c>TryUpgradeNearbyBuilding</c> S 0059adc0's per-building test): the building is the player's own territory building
    /// whose upgrade can start (<c>Upgrade::GetBlockReason</c> 0) and the stock holds the upgrade type's frame cost and cost
    /// once; then the upgrade starts (<see cref="VillageSystem.StartUpgrade"/>). The upgrade type is the village's answer
    /// (<see cref="VillageSystem.UpgradeTargetOf"/>, the rule <c>village.upgradeTarget</c>; the type's <c>upgrade</c> in the
    /// base game). Whether it started. A task of a mod upgrades with the same test (<see cref="IAiTask"/>).
    /// </summary>
    [Sadk.Engine.ModApi]
    public bool TryUpgrade(Building b)
    {
        if (b.Owner != GamePlayer.Index || !b.Definition.Military.TerritoryBuilding || Village.UpgradeBlockReason(b) != 0) return false;
        if (Village.UpgradeTargetOf(b)?.Definition is not BuildingDef target) return false;
        if (!StockHasCost(target, 1)) return false;
        Village.StartUpgrade(b);
        return true;
    }

    /// <summary>
    /// <c>Player::Update(tick)</c> S 00582af0 (§4): nothing while not enabled; with <c>t = tick + 5 · index</c> (unsigned) the
    /// tasks in their order (<see cref="AiTaskNames.Base"/>, each a row of the original's: arrangement (13), selection (17),
    /// the cells (every tick), then, only with at least one cell: resource system (23), expansion, military, construction,
    /// destruction (every tick), need creation (47), locksmith (337), food and goods arrangement (643), production control
    /// (67), conquered continents (1323), sacrifices (647, with the switch)), each followed by the tasks the profile adds after
    /// it; a row that calls several of the original's functions runs them as its steps (<see cref="RunSteps"/>).
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Update(int tick)
    {
        if (!Enabled) return;
        uint t = unchecked((uint)(tick + GamePlayer.Index * 5));
        var s = Schedule();
        for (int i = 0; i < s.Base.Length; i++)
        {
            s.Base[i].Run(new AiTaskContext(this, t, NoParameters));
            if (i == CellsIndex && Cells.All.Count == 0) return;
            foreach (var (task, use) in s.After[i]) task.Run(new AiTaskContext(this, t, use));
        }
    }
}
