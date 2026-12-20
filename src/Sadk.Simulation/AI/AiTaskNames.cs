using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The names of the computer players' tasks (docs/remake/mods.md §14.4): what a computer player does each AI tick is a list
/// of tasks in the registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is
/// <see cref="IAiTask"/>). core.game registers the original's steps of <c>Player::Update</c> S 00582af0 under the names below and
/// runs them in <see cref="Base"/>'s order for every computer player; a row that calls several of the original's functions
/// runs them as named steps of its own (<see cref="StepsOf"/>: the cells, the expansion, the military, the construction, the
/// economy). A mod wraps or replaces a task or a step by its name, and adds tasks of its own that a profile runs by naming
/// them in its <see cref="AiProfileDef.Tasks"/>, with parameters as its preferences, after the base task or step they name.
/// </summary>
[ModApi]
public static class AiTaskNames
{
    /// <summary>
    /// The registry of the tasks.
    /// </summary>
    public const string Registry = SlotRegistries.AiTask;

    /// <summary>The needs' arrangement (every 13 ticks).</summary>
    public const string Arrangement = "ai.arrangement";

    /// <summary>The choice of the next construction (every 17 ticks).</summary>
    public const string Selection = "ai.selection";

    /// <summary>The cells; a player without cells does nothing after them.</summary>
    public const string Cells = "ai.cells";

    /// <summary>The resource target (every 23 ticks) and the expansion.</summary>
    public const string Expansion = "ai.expansion";

    /// <summary>The military.</summary>
    public const string Military = "ai.military";

    /// <summary>The construction pipeline.</summary>
    public const string Construction = "ai.construction";

    /// <summary>The destruction of buildings.</summary>
    public const string Destruction = "ai.destruction";

    /// <summary>The creation of needs (every 47 ticks).</summary>
    public const string NeedCreation = "ai.needCreation";

    /// <summary>The economy controls (lock smith, food and goods arrangement, production control).</summary>
    public const string Economy = "ai.economy";

    /// <summary>The conquered continents (every 1323 ticks).</summary>
    public const string Conquered = "ai.conquered";

    /// <summary>The sacrifices (every 647 ticks while the player's sacrifices are switched on).</summary>
    public const string Sacrifices = "ai.sacrifices";

    // ── The steps of the base tasks that bundle several of the original's functions ───────────────────────────────────────

    /// <summary>The cells' full marks expiring (<c>Cell::ExpireFullMarks</c>, every 37 ticks of <c>CellSystem::Update</c> S 0058aac0).</summary>
    public const string CellFullMarks = "ai.cells.fullMarks";

    /// <summary>The cells' expansion triggers (<c>Cells::UpdateExpansion</c>, every 19 ticks, S 0058aac0).</summary>
    public const string CellExpansion = "ai.cells.expansion";

    /// <summary>The cells' depot creation (<c>CellDepotCreation::Update</c>, every 1423 ticks, S 0058aac0).</summary>
    public const string CellDepotCreation = "ai.cells.depotCreation";

    /// <summary>The cells' validator (<c>CellValidator::Update</c> S 0059df90, every 5 ticks, S 0058aac0).</summary>
    public const string CellValidator = "ai.cells.validator";

    /// <summary>The cells' clearing (<c>CellClearing::Update</c>, every 53 ticks, S 0058aac0).</summary>
    public const string CellClearing = "ai.cells.clearing";

    /// <summary>The resource system's expansion target (every 23 ticks; row 4 of <c>Player::Update</c> S 00582af0).</summary>
    public const string ExpansionResourceTarget = "ai.expansion.resourceTarget";

    /// <summary>
    /// The expansion requests (<c>ExpansionSystem::Update</c> S 00590fd0; row 5 of S 00582af0): the expedition's ship routes,
    /// the producers' oldest request taken as the candidate, a candidate promoted.
    /// </summary>
    public const string ExpansionRequests = "ai.expansion.requests";

    /// <summary>The military building creation (<c>MilitaryBuildingCreation::Update</c>, every 311 ticks of <c>MilitarySystem::Update</c> S 00585380).</summary>
    public const string MilitaryCreation = "ai.military.creation";

    /// <summary>The military settings' allocation (every 53 ticks, S 00585380).</summary>
    public const string MilitaryAllocation = "ai.military.allocation";

    /// <summary>The attack system (every 141 ticks, S 00585380).</summary>
    public const string MilitaryAttack = "ai.military.attack";

    /// <summary>The soldier creation (every 409 ticks, S 00585380).</summary>
    public const string MilitarySoldiers = "ai.military.soldiers";

    /// <summary>The catapult construction (every 5 ticks, S 00585380).</summary>
    public const string MilitaryCatapults = "ai.military.catapults";

    /// <summary>The catapult production switch (every 141 ticks, S 00585380).</summary>
    public const string MilitaryCatapultProduction = "ai.military.catapultProduction";

    /// <summary>The weapon production (every 631 ticks, S 00585380).</summary>
    public const string MilitaryWeapons = "ai.military.weapons";

    /// <summary>The coin production (every 647 ticks, S 00585380).</summary>
    public const string MilitaryCoins = "ai.military.coins";

    /// <summary>The military upgrade (every 37 ticks, S 00585380).</summary>
    public const string MilitaryUpgrade = "ai.military.upgrade";

    /// <summary>The casern placement (every 3 ticks, S 00585380).</summary>
    public const string MilitaryCasern = "ai.military.casern";

    /// <summary>The attack watches (every 127 ticks, S 00585380).</summary>
    public const string MilitaryAttackWatches = "ai.military.attackWatches";

    /// <summary>The military limiter (every 53 ticks, S 00585380).</summary>
    public const string MilitaryLimiter = "ai.military.limiter";

    /// <summary>The street construction (every 7 ticks of <c>ConstructionSystem::Tick</c> S 00592210).</summary>
    public const string ConstructionStreets = "ai.construction.streets";

    /// <summary>The street optimiser (every 67 ticks, S 00592210).</summary>
    public const string ConstructionStreetOptimizer = "ai.construction.streetOptimizer";

    /// <summary>The route optimiser (every 37 ticks, S 00592210).</summary>
    public const string ConstructionRouteOptimizer = "ai.construction.routeOptimizer";

    /// <summary>The forester construction (every 3 ticks, S 00592210).</summary>
    public const string ConstructionForester = "ai.construction.forester";

    /// <summary>The ship construction (every 673 ticks, S 00592210).</summary>
    public const string ConstructionShips = "ai.construction.ships";

    /// <summary>The sacrifice site construction (every 389 ticks, S 00592210).</summary>
    public const string ConstructionSacrificeSite = "ai.construction.sacrificeSite";

    /// <summary>
    /// The construction orders: the back-off reset (every 600 ticks) and the order machine (the owners polled every 50
    /// ticks, the active order stepped every <c>constructionTicker</c>), the rest of S 00592210.
    /// </summary>
    public const string ConstructionOrders = "ai.construction.orders";

    /// <summary>The lock smith (<c>NAI::LockSmith::Update</c> S 0058d130, every 337 ticks; row 10 of S 00582af0).</summary>
    public const string EconomyLockSmith = "ai.economy.lockSmith";

    /// <summary>The food arrangement (every 643 ticks; row 11 of S 00582af0).</summary>
    public const string EconomyFoodArrangement = "ai.economy.foodArrangement";

    /// <summary>The goods arrangement (every 643 ticks, after the food arrangement; row 11 of S 00582af0).</summary>
    public const string EconomyGoodsArrangement = "ai.economy.goodsArrangement";

    /// <summary>The production control (every 67 ticks; row 12 of S 00582af0).</summary>
    public const string EconomyProductionControl = "ai.economy.productionControl";

    /// <summary>
    /// The base tasks in the order a computer player runs them (<c>Player::Update</c> S 00582af0).
    /// </summary>
    public static IReadOnlyList<string> Base { get; } =
        new[] { Arrangement, Selection, Cells, Expansion, Military, Construction, Destruction, NeedCreation, Economy, Conquered, Sacrifices };

    static readonly string[] NoSteps = Array.Empty<string>();

    static readonly (string Task, string[] Steps)[] StepTable =
    {
        (Cells, new[] { CellFullMarks, CellExpansion, CellDepotCreation, CellValidator, CellClearing }),
        (Expansion, new[] { ExpansionResourceTarget, ExpansionRequests }),
        (Military, new[]
        {
            MilitaryCreation, MilitaryAllocation, MilitaryAttack, MilitarySoldiers, MilitaryCatapults, MilitaryCatapultProduction,
            MilitaryWeapons, MilitaryCoins, MilitaryUpgrade, MilitaryCasern, MilitaryAttackWatches, MilitaryLimiter,
        }),
        (Construction, new[]
        {
            ConstructionStreets, ConstructionStreetOptimizer, ConstructionRouteOptimizer, ConstructionForester, ConstructionShips,
            ConstructionSacrificeSite, ConstructionOrders,
        }),
        (Economy, new[] { EconomyLockSmith, EconomyFoodArrangement, EconomyGoodsArrangement, EconomyProductionControl }),
    };

    /// <summary>
    /// The steps of a base task in the order its base implementation runs them (<see cref="AiPlayer.RunSteps"/>): the
    /// original's functions a row of <c>Player::Update</c> S 00582af0 calls, each a task of its own in <see cref="Registry"/>
    /// with its period from the profile (<see cref="AiProfileDef.Periods"/>). A mod wraps or replaces one step by its name,
    /// and a profile's task may run after a step (<see cref="IAiTaskOrder.After"/>); a task that replaces its whole base task
    /// runs the steps only when it calls <see cref="AiPlayer.RunSteps"/>. Empty for a base task that is one function of the
    /// original, and for a name that is no base task.
    /// </summary>
    public static IReadOnlyList<string> StepsOf(string task)
    {
        foreach (var (owner, steps) in StepTable)
            if (owner == task) return steps;
        return NoSteps;
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a step of a base task (<see cref="StepsOf"/>).
    /// </summary>
    public static bool IsStep(string name) => StepOwner(name) is not null;

    /// <summary>
    /// The base task whose step <paramref name="name"/> is (<see cref="StepsOf"/>); null for a name that is no step.
    /// </summary>
    public static string? StepOwner(string name)
    {
        foreach (var (task, steps) in StepTable)
            if (Array.IndexOf(steps, name) >= 0) return task;
        return null;
    }

    /// <summary>
    /// core.game's load check of the profiles' tasks (<see cref="CoreGameLoadCheck"/>), beside the engine's check that each
    /// is registered, listed once and accepts its parameters (<see cref="SlotUses.Check"/>): a profile names no base task or
    /// step (each runs for every player), and the task an added task runs after is a base task or a step
    /// (<see cref="IAiTaskOrder.After"/>).
    /// </summary>
    public static void Check(Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is not { } tasks || !registry.TryGetKind(BaseKinds.AiProfile, out _)) return;
        foreach (var e in registry.Entries(BaseKinds.AiProfile))
        {
            if (e.Definition is not AiProfileDef profile) continue;
            foreach (var use in profile.Tasks)
            {
                if (Base.Contains(use.Use) || IsStep(use.Use))
                    diagnostics.Error(e.Owner, $"the task {use.Use} runs for every computer player; a profile names only added tasks", e.ToString());
                else if (tasks.TryGet(use.Use, out var registered)
                    && registered.Type.GetCustomAttributes(false).OfType<IAiTaskOrder>().FirstOrDefault()?.After is { } after
                    && !Base.Contains(after) && !IsStep(after))
                    diagnostics.Error(e.Owner, $"the computer player task '{use.Use}' runs after '{after}', which is no base task ({string.Join(", ", Base)}) or step of one", e.ToString());
            }
        }
    }
}

/// <summary>
/// Where an added computer player task runs (<see cref="AiTaskAfterAttribute"/>): after the base task or step
/// <see cref="After"/> names (<see cref="AiTaskNames.Base"/>, <see cref="AiTaskNames.StepsOf"/>), after the last base task
/// when null. The load checks it (<see cref="AiTaskNames.Check"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IAiTaskOrder
{
    /// <summary>
    /// The base task or step after which the task runs; null: after the last base task.
    /// </summary>
    string? After { get; }
}
