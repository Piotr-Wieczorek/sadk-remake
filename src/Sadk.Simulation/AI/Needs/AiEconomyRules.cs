using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// The good a computer player weighs for its next construction (<see cref="IAiGoodPriorityRule"/>): the player, its tribe and
/// the good.
/// </summary>
[ModApi]
public readonly record struct AiGoodPriorityQuery(int Player, TribeDef Tribe, GoodDef Good);

/// <summary>
/// How much a computer player wants a good built (<c>GoodProperty::GetAiPriority(tribe)</c> S 00554bc0, the multiplier of the
/// construction score of <c>NeedsConstruction::SelectConstruction</c> S 00593190, ai-player.md §3.5): a good with 0 or less is
/// never chosen. The base game reads the good's <c>gp_setAiPriority</c> weight for the tribe (<see cref="GoodAiSection.Priority"/>);
/// a mod gives its own good a weight, or changes one by the state of its match through the query's player.
/// <code><![CDATA[
/// [Rule]
/// public sealed class BannersMatter(IAiGoodPriorityRule below) : AiGoodPriorityLayer(below)
/// {
///     public override int Priority(in AiGoodPriorityQuery q) => q.Good.Key == "hill.banner" ? 40 : base.Priority(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("ai.goodPriority")]
public interface IAiGoodPriorityRule
{
    int Priority(in AiGoodPriorityQuery query);
}

/// <summary>
/// The base of a layer of <c>ai.goodPriority</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class AiGoodPriorityLayer(IAiGoodPriorityRule below) : StackedRule<IAiGoodPriorityRule>(below), IAiGoodPriorityRule
{
    /// <inheritdoc cref="IAiGoodPriorityRule.Priority"/>
    public virtual int Priority(in AiGoodPriorityQuery query) => Below.Priority(query);
}

/// <summary>
/// core.game's <c>ai.goodPriority</c>, the original's: S 00554bc0, the good's priority for the tribe, 0 when it has none.
/// </summary>
[Rule]
public sealed class OriginalAiGoodPriority : IAiGoodPriorityRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiGoodPriority Instance { get; } = new();

    public int Priority(in AiGoodPriorityQuery query)
    {
        var tribe = query.Tribe;
        return query.Good.Ai.Priority.FirstOrDefault(kv => ReferenceEquals(kv.Key.Entry?.Definition, tribe)).Value;
    }
}

/// <summary>
/// The good whose producer a computer player looks up (<see cref="IAiProducerRule"/>): the tribe, the good's id and whether
/// the special map is asked (mines, <c>size</c> 8, and fishers, working mode 3) or the normal one (every other type).
/// </summary>
[ModApi]
public readonly record struct AiProducerQuery(TribeDef Tribe, int Good, bool Special);

/// <summary>
/// Which building type a computer player builds for a good (<c>NeedsConstruction::RebuildTypeMaps</c> S 005936e0 with
/// <c>NAI_FindProducerBuilding</c> S 00592c40, ai-player.md §3.5), asked for every good of the tribe when the player is
/// activated or loaded: null when it builds none. In the base game the first type of the tribe (script order) that produces
/// the good in its slot 0 or 1, so a mod's second producer of a good is never built unless a rule names it.
/// <code><![CDATA[
/// [Rule]
/// public sealed class PreferMyMill(IAiProducerRule below) : AiProducerLayer(below)
/// {
///     public override BuildingDef? Producer(in AiProducerQuery q) =>
///         !q.Special && q.Good == Flour.Id ? MyMill : base.Producer(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("ai.producer")]
public interface IAiProducerRule
{
    BuildingDef? Producer(in AiProducerQuery query);
}

/// <summary>
/// The base of a layer of <c>ai.producer</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class AiProducerLayer(IAiProducerRule below) : StackedRule<IAiProducerRule>(below), IAiProducerRule
{
    /// <inheritdoc cref="IAiProducerRule.Producer"/>
    public virtual BuildingDef? Producer(in AiProducerQuery query) => Below.Producer(query);
}

/// <summary>
/// core.game's <c>ai.producer</c>, the original's: S 005936e0 and S 00592c40, the first tribe building of the map's kind (normal:
/// <c>size</c> ≠ 8 and working mode ≠ 3) that produces the good in slot 0 or 1.
/// </summary>
[Rule]
public sealed class OriginalAiProducer : IAiProducerRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiProducer Instance { get; } = new();

    public BuildingDef? Producer(in AiProducerQuery query) =>
        query.Special ? AiData.FindProducer(query.Tribe, query.Good, b => !IsNormal(b)) : AiData.FindProducer(query.Tribe, query.Good, IsNormal);

    /// <summary>
    /// The normal map's types of S 005936e0: <c>size</c> ≠ 8 and working mode ≠ 3 (fishing).
    /// </summary>
    public static bool IsNormal(BuildingDef b) => b.Size != 8 && b.Production.WorkingMode != BuildingWorkingMode.Fishing;
}
