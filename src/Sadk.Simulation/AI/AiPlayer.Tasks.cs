using System.Reflection;
using Core.Game.Village;
using Sadk.Engine.Content;

namespace Core.Game.AI;

public sealed partial class AiPlayer
{
    // the tasks of an AI tick: the base tasks in their order, and after each the profile's tasks anchored there
    sealed record TaskSchedule(AiProfileDef? Profile, IAiTask[] Base, (IAiTask Task, SlotUse Use)[][] After);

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
    /// The base tasks (<see cref="AiTaskNames.Base"/>) as the mod set registers them, and the tasks the profile adds
    /// (<see cref="AiProfileDef.Tasks"/>) after the base task each names (<see cref="AiTaskAttribute.After"/>; the last
    /// without one). The load checked the profile's names and anchors (<see cref="AiTaskNames.Check"/>), so a mod's
    /// misconfiguration stops the load, not the match; a task the load knew that this match does not register (its match
    /// setting switched it off) does not run.
    /// </summary>
    TaskSchedule Schedule() =>
        schedule is not null && ReferenceEquals(schedule.Profile, Profile) ? schedule : schedule = BuildSchedule();

    // the schedule built (its own method: the lambdas' captures would otherwise be allocated at every call of Schedule)
    TaskSchedule BuildSchedule()
    {
        var named = World.Named;
        var registry = named.Registry(AiTaskNames.Registry);
        var tasks = AiTaskNames.Base.Select(name => named.TryGet<IAiTask>(AiTaskNames.Registry, name, out var task) ? task : BaseTask(name)).ToArray();
        var after = AiTaskNames.Base.Select(_ => new List<(IAiTask, SlotUse)>()).ToArray();
        foreach (var use in Profile?.Tasks ?? (IEnumerable<SlotUse>)Array.Empty<SlotUse>())
        {
            // switched off for this match (the load checked that the set registers it)
            if (registry is null || !registry.TryGet(use.Use, out var registered) || registered.Instance is not IAiTask task) continue;
            var anchor = registered.Type.GetCustomAttributes(false).OfType<IAiTaskOrder>().FirstOrDefault()?.After ?? AiTaskNames.Base[^1];
            int at = IndexOf(anchor);
            // the load refuses an anchor that is no base task; a catalog built past the load (a test's) is a programming error
            if (at < 0)
                throw new InvalidOperationException($"the computer player task '{use.Use}' runs after '{anchor}', which is no base task ({string.Join(", ", AiTaskNames.Base)})");
            after[at].Add((task, use));
        }
        return new TaskSchedule(Profile, tasks, after.Select(l => l.ToArray()).ToArray());
    }

    // the base task when the set registers none under its name (a catalog built without core.game's registrations)
    static IAiTask BaseTask(string name) => name switch
    {
        AiTaskNames.Arrangement => new ArrangementTask(),
        AiTaskNames.Selection => new SelectionTask(),
        AiTaskNames.Cells => new CellsTask(),
        AiTaskNames.Expansion => new ExpansionTask(),
        AiTaskNames.Military => new MilitaryTask(),
        AiTaskNames.Construction => new ConstructionTask(),
        AiTaskNames.Destruction => new DestructionTask(),
        AiTaskNames.NeedCreation => new NeedCreationTask(),
        AiTaskNames.Economy => new EconomyTask(),
        AiTaskNames.Conquered => new ConqueredTask(),
        _ => new SacrificesTask(),
    };

    /// <summary>
    /// Upgrades one of the player's territory buildings as the computer player's expansion does when it finds no site
    /// (<c>TryUpgradeNearbyBuilding</c> S 0059adc0's per-building test): the building is the player's own territory building
    /// whose upgrade can start (<c>Upgrade::GetBlockReason</c> 0) and the stock holds the upgrade type's frame cost and cost
    /// once; then the upgrade starts (<see cref="VillageSystem.StartUpgrade"/>). Whether it started. A task of a mod upgrades with
    /// the same test (<see cref="IAiTask"/>).
    /// </summary>
    [Sadk.Engine.ModApi]
    public bool TryUpgrade(Building b)
    {
        if (b.Owner != GamePlayer.Index || !b.Definition.Military.TerritoryBuilding || Village.UpgradeBlockReason(b) != 0) return false;
        if (b.Definition.Military.Upgrade?.Entry?.Definition is not BuildingDef target) return false;
        if (!StockHasAll(AiData.CostSet(target, 1))) return false;
        Village.StartUpgrade(b);
        return true;
    }

    /// <summary>
    /// <c>Player::Update(tick)</c> S 00582af0 (§4): nothing while not enabled; with <c>t = tick + 5 · index</c> (unsigned) the
    /// tasks in their order (<see cref="AiTaskNames.Base"/>, each a row of the original's: arrangement (13), selection (17),
    /// the cells (every tick), then, only with at least one cell: resource system (23), expansion, military, construction,
    /// destruction (every tick), need creation (47), locksmith (337), food and goods arrangement (643), production control
    /// (67), conquered continents (1323), sacrifices (647, with the switch)), each followed by the tasks the profile adds after
    /// it.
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
