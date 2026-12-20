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
/// [SlotImplementation]
/// public sealed class BannersMatter(IAiGoodPriorityRule below) : AiGoodPriorityLayer(below)
/// {
///     public override int Priority(in AiGoodPriorityQuery q) => q.Good.Key == "hill.banner" ? 40 : base.Priority(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("ai.goodPriority")]
public interface IAiGoodPriorityRule
{
    int Priority(in AiGoodPriorityQuery query);
}

/// <summary>
/// core.game's <c>ai.goodPriority</c>, the original's: S 00554bc0, the good's priority for the tribe, 0 when it has none.
/// </summary>
[SlotImplementation]
public sealed class OriginalAiGoodPriority : IAiGoodPriorityRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiGoodPriority Instance { get; } = new();

    public int Priority(in AiGoodPriorityQuery query)
    {
        // the first entry whose key is the tribe's definition (RefMap's own lookup, no closure), 0 without one
        return query.Tribe is { } tribe && query.Good.Ai.Priority.TryGetValue(tribe, out int priority) ? priority : 0;
    }
}

/// <summary>
/// The good whose producer a computer player looks up (<see cref="IAiProducerRule"/>): the tribe, the good's id, whether
/// the special map is asked (mines, <c>size</c> 8, and fishers, working mode 3) or the normal one (every other type), and the
/// match's building roles (<c>ai.buildingRole</c>, <see cref="AiData.BuildingRoles"/>): a mine is a type of the role
/// <see cref="Economy.AiRoleNames.Mine"/>, the original's <c>size</c> 8 test without them.
/// </summary>
[ModApi]
public readonly record struct AiProducerQuery(TribeDef Tribe, int Good, bool Special, Economy.IAiBuildingRoleRule? Roles = null);

/// <summary>
/// Which building type a computer player builds for a good (<c>NeedsConstruction::RebuildTypeMaps</c> S 005936e0 with
/// <c>NAI_FindProducerBuilding</c> S 00592c40, ai-player.md §3.5), asked for every good of the tribe when the player is
/// activated or loaded: null when it builds none. In the base game the first type of the tribe (script order) that produces
/// the good in its slot 0 or 1, so a mod's second producer of a good is never built unless a rule names it.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class PreferMyMill(IAiProducerRule below) : AiProducerLayer(below)
/// {
///     public override BuildingDef? Producer(in AiProducerQuery q) =>
///         !q.Special && q.Good == Flour.Id ? MyMill : base.Producer(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("ai.producer")]
public interface IAiProducerRule
{
    BuildingDef? Producer(in AiProducerQuery query);
}

/// <summary>
/// core.game's <c>ai.producer</c>, the original's: S 005936e0 and S 00592c40, the first tribe building of the map's kind (normal:
/// <c>size</c> ≠ 8 and working mode ≠ 3) that produces the good in slot 0 or 1.
/// </summary>
[SlotImplementation]
public sealed class OriginalAiProducer : IAiProducerRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiProducer Instance { get; } = new();

    public BuildingDef? Producer(in AiProducerQuery query)
    {
        var roles = query.Roles;
        return query.Special ? AiData.FindProducer(query.Tribe, query.Good, b => !IsNormal(b, roles))
            : AiData.FindProducer(query.Tribe, query.Good, b => IsNormal(b, roles));
    }

    /// <summary>
    /// The normal map's types of S 005936e0: <c>size</c> ≠ 8 and working mode ≠ 3 (fishing).
    /// </summary>
    public static bool IsNormal(BuildingDef b) => b.Size != 8 && b.Production.WorkingMode != BuildingWorkingMode.Fishing;

    /// <summary>
    /// The normal map's types of S 005936e0 by the match's building roles: no mine (the role
    /// <see cref="Economy.AiRoleNames.Mine"/>, the original's <c>size</c> 8) and working mode ≠ 3 (fishing); without
    /// <paramref name="roles"/> the original's test (<see cref="IsNormal(BuildingDef)"/>).
    /// </summary>
    public static bool IsNormal(BuildingDef b, Economy.IAiBuildingRoleRule? roles) => roles is null ? IsNormal(b)
        : !roles.Has(new Economy.AiBuildingRoleQuery(b, Economy.AiRoleNames.Mine)) && b.Production.WorkingMode != BuildingWorkingMode.Fishing;
}
