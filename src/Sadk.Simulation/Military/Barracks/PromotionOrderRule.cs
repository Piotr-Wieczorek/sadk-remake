using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// What <see cref="IPromotionOrderRule"/> is asked for one try of a barracks' promotion: the barracks' owner, the soldier kind
/// the try promotes and the range of target levels the try may make, <see cref="FirstLevel"/> .. <see cref="TopLevel"/>
/// inclusive.
/// </summary>
/// <param name="Player">The barracks' owner.</param>
/// <param name="Kind">The soldier kind of the try: 0 sword, 1 bow.</param>
/// <param name="FirstLevel">The lowest target level: <c>military.soldierUpgrade</c>'s answer
/// (<see cref="ISoldierUpgradeRule.FirstLevel"/>), at least 0.</param>
/// <param name="TopLevel">The highest target level: the highest level of the kind for the owner's tribe
/// (<c>MilitaryConfig::GetMaxSoldierLevel</c> S 005540e0); −1 when the owner has no tribe or the tribe no level of the kind, so
/// the range is empty.</param>
[ModApi]
public readonly record struct PromotionOrderQuery(int Player, int Kind, int FirstLevel, int TopLevel);

/// <summary>
/// <c>military.promotionOrder</c>: the order in which one try of a barracks' promotion (<c>VillageSoldierUpgrade_Finish</c>
/// S 00569970, military.md §3.4) looks at the target levels of its kind. The first level whose soldier good the output stock
/// can pay for is made. core.game's (<see cref="OriginalPromotionOrder"/>) is the original's: <c>FirstLevel .. TopLevel</c>
/// ascending.
/// <para>
/// The rule decides the order only, never which levels are tried. The promotion tries the answer's levels that lie in
/// <c>FirstLevel .. TopLevel</c>, in the answer's order and each once, then every level of that range the answer left out,
/// ascending (<see cref="SoldierUpgrade.LevelsTried"/>). So the candidates stay the ones <c>VillageSoldierUpgrade_CanStart</c>
/// S 00569b60 assumes, and the start and the finish of a promotion cannot come to disagree through this rule. To leave a level
/// out, raise <c>military.soldierUpgrade</c>'s first level; a filter of its own is not opened yet.
/// </para>
/// <para>
/// Asking for the whole order before the search changes no result: a level is made when the output stock can pay its cost
/// (<c>SettlerSpawn::CanAffordGoodCost</c> S 00564320, which only reads the stock, S 00539b90 [known]), and nothing in the try
/// changes the stock before it picks a level.
/// </para>
/// </summary>
[ModApi]
[GameRule("military.promotionOrder")]
public interface IPromotionOrderRule
{
    /// <summary>
    /// The target levels in the order the try looks at them. Levels outside <c>FirstLevel .. TopLevel</c> and repeated levels
    /// are passed over, and the levels the answer leaves out are tried after it, ascending.
    /// </summary>
    IReadOnlyList<int> Levels(in PromotionOrderQuery query);
}

/// <summary>
/// The base of a layer of <c>military.promotionOrder</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class PromotionOrderLayer(IPromotionOrderRule below) : StackedRule<IPromotionOrderRule>(below), IPromotionOrderRule
{
    /// <inheritdoc cref="IPromotionOrderRule.Levels"/>
    public virtual IReadOnlyList<int> Levels(in PromotionOrderQuery query) => Below.Levels(query);
}

/// <summary>
/// core.game's <c>military.promotionOrder</c>, the original's: the levels <c>FirstLevel .. TopLevel</c> ascending, as
/// <c>VillageSoldierUpgrade_Finish</c> S 00569970 scans them; empty when the range is.
/// </summary>
[ModApi]
[Rule]
public class OriginalPromotionOrder : IPromotionOrderRule
{
    /// <inheritdoc/>
    public virtual IReadOnlyList<int> Levels(in PromotionOrderQuery query)
    {
        if (query.TopLevel < query.FirstLevel) return Array.Empty<int>();
        var levels = new int[query.TopLevel - query.FirstLevel + 1];
        for (int i = 0; i < levels.Length; i++) levels[i] = query.FirstLevel + i;
        return levels;
    }
}
