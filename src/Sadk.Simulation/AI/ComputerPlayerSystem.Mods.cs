using Core.Game.AI.Needs;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The computer players' rules a mod changes (docs/remake/mods.md §14.4, round 2): what a good is worth to build
/// (<c>ai.goodPriority</c>) and which type builds it (<c>ai.producer</c>); the attack decision and the strength estimate are
/// the military half's (<see cref="Military.AiMilitarySystem.AttackRule"/>, <see cref="Military.AiMilitarySystem.StrengthRule"/>).
/// </summary>
public sealed partial class ComputerPlayerSystem
{
    IAiGoodPriorityRule? goodPriorityRule;
    IAiProducerRule? producerRule;

    /// <summary>
    /// The world's <c>ai.goodPriority</c> rule (<see cref="IAiGoodPriorityRule"/>).
    /// </summary>
    [ModApi]
    public IAiGoodPriorityRule GoodPriorityRule => goodPriorityRule ??=
        World.Rules.TryGet<IAiGoodPriorityRule>(out var r) ? r : OriginalAiGoodPriority.Instance;

    /// <summary>
    /// The world's <c>ai.producer</c> rule (<see cref="IAiProducerRule"/>).
    /// </summary>
    [ModApi]
    public IAiProducerRule ProducerRule => producerRule ??=
        World.Rules.TryGet<IAiProducerRule>(out var r) ? r : OriginalAiProducer.Instance;

    /// <summary>
    /// The computer player of a slot, null for a slot outside 0..7 or one no computer plays (not activated).
    /// </summary>
    [ModApi]
    public AiPlayer? Of(int player) => PlayerTable.IsSlot(player) && player < players.Length && players[player].Active ? players[player] : null;
}

/// <summary>
/// The friendly forms of the computer players' operations (<see cref="ComputerPlayerSystem"/>, <see cref="AiPlayer"/>).
/// </summary>
[ModApi]
public static class ComputerPlayerExtensions
{
    /// <summary>
    /// The computer player of a slot (<see cref="ComputerPlayerSystem.Of"/>): null without one.
    /// </summary>
    public static AiPlayer? ComputerPlayer(this World world, int player) =>
        world.TryGetSystem<ComputerPlayerSystem>(out var ai) ? ai.Of(player) : null;

    /// <summary>
    /// The computer player wants a unit of the good (<see cref="AiPlayer.Want(int)"/>).
    /// </summary>
    public static AiNeed? Want(this AiPlayer ai, RegistryEntry good) => ai.Want(good.Id);

    /// <summary>
    /// The computer player wants a unit of the good (<see cref="AiPlayer.Want(int)"/>); null for a good outside the registry.
    /// </summary>
    public static AiNeed? Want(this AiPlayer ai, Sadk.Engine.Content.GoodDef good) => good.Entry is { } e ? ai.Want(e.Id) : null;
}

public sealed partial class AiPlayer
{
    /// <summary>
    /// The computer player wants one more unit of production of the good, as its build order asks for one
    /// (<c>NeedCreation::Update</c> S 0058d370: <c>Player::AddNeed</c> S 005841e0, the need attached to the player's first
    /// depot): the need is placed on a cell (<c>NeedsArrangement</c>), weighed by <c>ai.goodPriority</c> and, when it wins,
    /// built by the type <c>ai.producer</c> names, whose inputs become needs in turn. Inside a tick or a command only (it takes
    /// an id); null when the player is not active or has no needs enabled (<c>Player::SetNeedsEnabled</c>).
    /// </summary>
    [ModApi]
    public AiNeed? Want(int good)
    {
        if (!Active || !NeedsEnabled) return null;
        var depot = Buildings.Values.FirstOrDefault(b => b.IsDepot);
        var n = AddNeed(good);
        if (depot is not null) LinkBuildingNeed(depot, n);
        return n;
    }
}
