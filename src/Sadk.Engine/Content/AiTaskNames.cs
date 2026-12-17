using Sadk.Engine.Simulation;

namespace Sadk.Engine.Content;

/// <summary>
/// The names of the computer players' tasks (docs/remake/mods.md §14.4): what a computer player does each AI tick is a list
/// of tasks in the registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is core.game's
/// <c>IAiTask</c>). core.game registers the original's steps of <c>Player::Update</c> S 00582af0 under the names below and
/// runs them in <see cref="Base"/>'s order for every computer player; a mod wraps or replaces one by its name, and adds tasks
/// of its own that a profile runs by naming them in its <see cref="AiProfileDef.Tasks"/>, with parameters as its preferences.
/// </summary>
[ModApi]
public static class AiTaskNames
{
    /// <summary>
    /// The registry of the tasks.
    /// </summary>
    public const string Registry = "aiTask";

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

    /// <summary>
    /// The base tasks in the order a computer player runs them (<c>Player::Update</c> S 00582af0).
    /// </summary>
    public static IReadOnlyList<string> Base { get; } =
        new[] { Arrangement, Selection, Cells, Expansion, Military, Construction, Destruction, NeedCreation, Economy, Conquered, Sacrifices };

    /// <summary>
    /// The load's check of the profiles' tasks: each names a task some mod of the set registers, once per profile, the base
    /// task it runs after is one (<see cref="IAiTaskOrder.After"/>), and the task accepts its parameters
    /// (<see cref="ISlotUseCheck.CheckParameters"/>); a base task is not named (it runs for every player). A set without the registry (no core.game) runs no computer players, so it checks nothing.
    /// </summary>
    public static void Check(Registry.Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is null || !registry.TryGetKind(BaseKinds.AiProfile, out _)) return;
        foreach (var e in registry.Entries(BaseKinds.AiProfile))
        {
            if (e.Definition is not AiProfileDef profile) continue;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var use in profile.Tasks)
            {
                if (Base.Contains(use.Use))
                {
                    diagnostics.Error(e.Owner, $"the task {use.Use} runs for every computer player; a profile names only added tasks", e.ToString());
                    continue;
                }
                if (!seen.Add(use.Use))
                {
                    diagnostics.Error(e.Owner, $"the task {use.Use} is listed twice", e.ToString());
                    continue;
                }
                if (!named.TryGet<ISlotUseCheck>(Registry, use.Use, out var task))
                {
                    diagnostics.Error(e.Owner, $"unknown computer player task '{use.Use}'", e.ToString());
                    continue;
                }
                // the base task an added task runs after (IAiTaskOrder, core.game's AiTaskAttribute) is one of Base
                if (named.Registry(Registry)!.TryGet(use.Use, out var registered)
                    && registered.Type.GetCustomAttributes(false).OfType<IAiTaskOrder>().FirstOrDefault()?.After is { } after && !Base.Contains(after))
                    diagnostics.Error(e.Owner, $"the computer player task '{use.Use}' runs after '{after}', which is no base task ({string.Join(", ", Base)})", e.ToString());
                IEnumerable<string> problems;
                try { problems = task.CheckParameters(use, registry).ToList(); }
                catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
                foreach (var p in problems) diagnostics.Error(e.Owner, $"task {use}: {p}", e.ToString());
            }
        }
    }
}

/// <summary>
/// Where an added computer player task runs (core.game's <c>AiTaskAttribute</c>): after the base task <see cref="After"/>
/// names (<see cref="AiTaskNames.Base"/>), after the last when null. The load checks it (<see cref="AiTaskNames.Check"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IAiTaskOrder
{
    /// <summary>
    /// The base task after which the task runs; null: after the last.
    /// </summary>
    string? After { get; }
}
