using Core.Game.AI.Needs;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// The names of the expansion producers (<see cref="IExpansionProducer"/>): the registry and the base game's four, the
/// producers <c>ExpansionSystem::Update</c> S 00590fd0 asks in this order.
/// </summary>
[ModApi(Since = "0.4")]
public static class ExpansionProducerNames
{
    /// <summary>
    /// The registry of the expansion producers.
    /// </summary>
    public const string Registry = "ai.expansionProducer";

    /// <summary>
    /// 1: the resource system's request (<see cref="AiResourceSystem.Target"/>).
    /// </summary>
    public const string Resources = "ai.expansion.resources";

    /// <summary>
    /// 2: the cells' request (<see cref="CellSystem.CellExpansionTarget"/>).
    /// </summary>
    public const string Cells = "ai.expansion.cells";

    /// <summary>
    /// 3: the need arrangement's request (<see cref="Needs.NeedsArrangement.Target"/>).
    /// </summary>
    public const string NeedsArrangement = "ai.expansion.needsArrangement";

    /// <summary>
    /// 4: the attack execution's fallback (<see cref="Military.AiMilitarySystem.AttackExpansionTarget"/>).
    /// </summary>
    public const string AttackFallback = "ai.expansion.attackFallback";
}

/// <summary>
/// An expansion producer, a kind of the computer players (docs/remake/mods.md §14.6): a source of a computer player's
/// expansion requests. Every 29 ticks without a request in work, <c>ExpansionSystem::Update</c> S 00590fd0 makes the oldest
/// set request of the producers (<see cref="TargetOf"/>, strictly older, the producers in the order of their ids) the
/// candidate and remembers its producer (<see cref="ExpansionSystem.Source"/>, saved as the id); the military building
/// creation works on it and reports the result, and the producer drops its request (<see cref="Finish"/>). The base game's
/// four are the original's (<see cref="ExpansionProducerNames"/>, ids 1..4); a mod adds one under a name of its own with an
/// id of 5 or more, and keeps its request per player where it likes (a component of the player, a mod state):
/// <code><![CDATA[
/// [SlotImplementation("frontier.coastProducer")]
/// public sealed class CoastProducer : IExpansionProducer
/// {
///     public int Id => 5;
///     public ExpansionTarget TargetOf(AiPlayer player) => player.World.Components.Get<CoastRequest>(...).Target;
///     public void Finish(AiPlayer player, bool succeeded) => TargetOf(player).Kind = 0;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(ExpansionProducerNames.Registry, Pieces = true)]
public interface IExpansionProducer
{
    /// <summary>
    /// The producer's number (<see cref="ExpansionSystem.Source"/>, the save's): the original's 1..4 for the base game's,
    /// 5 or more for a mod's. Unique in the mod set; 0 is no producer.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The player's request of this producer (kind 0: none). The same object on every call for a player.
    /// </summary>
    ExpansionTarget TargetOf(AiPlayer player);

    /// <summary>
    /// The request this producer gave was carried out (<paramref name="succeeded"/>) or given up: the producer drops it
    /// (<c>ExpansionSystem::OnExpansionSucceeded</c> S 00590c30, <c>OnExpansionFailed</c> S 00590cd0).
    /// </summary>
    void Finish(AiPlayer player, bool succeeded);
}

/// <summary>
/// 1: the resource system: its failure counter of the request's low-res resource cell halved on success, raised on failure,
/// and its request dropped (<see cref="AiResourceSystem.ClearTarget"/>).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ExpansionProducerNames.Resources)]
public sealed class CoreGameResourcesProducer : IExpansionProducer
{
    /// <inheritdoc/>
    public int Id => 1;

    /// <inheritdoc/>
    public ExpansionTarget TargetOf(AiPlayer player) => player.ResourceAi.Target;

    /// <inheritdoc/>
    public void Finish(AiPlayer player, bool succeeded) => player.ResourceAi.ClearTarget(succeeded);
}

/// <summary>
/// 2: the cells' CellExpansion: the request's kind 0.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ExpansionProducerNames.Cells)]
public sealed class CoreGameCellsProducer : IExpansionProducer
{
    /// <inheritdoc/>
    public int Id => 2;

    /// <inheritdoc/>
    public ExpansionTarget TargetOf(AiPlayer player) => player.Cells.CellExpansionTarget;

    /// <inheritdoc/>
    public void Finish(AiPlayer player, bool succeeded) => player.Cells.CellExpansionTarget.Kind = 0;
}

/// <summary>
/// 3: the need arrangement: the request's kind 0.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ExpansionProducerNames.NeedsArrangement)]
public sealed class CoreGameNeedsArrangementProducer : IExpansionProducer
{
    /// <inheritdoc/>
    public int Id => 3;

    /// <inheritdoc/>
    public ExpansionTarget TargetOf(AiPlayer player) => player.NeedsArrangement.Target;

    /// <inheritdoc/>
    public void Finish(AiPlayer player, bool succeeded) => player.NeedsArrangement.Target.Kind = 0;
}

/// <summary>
/// 4: the attack execution's fallback: the request's kind 0.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ExpansionProducerNames.AttackFallback)]
public sealed class CoreGameAttackFallbackProducer : IExpansionProducer
{
    /// <inheritdoc/>
    public int Id => 4;

    /// <inheritdoc/>
    public ExpansionTarget TargetOf(AiPlayer player) => player.Military.AttackExpansionTarget;

    /// <inheritdoc/>
    public void Finish(AiPlayer player, bool succeeded) => player.Military.AttackExpansionTarget.Kind = 0;
}

