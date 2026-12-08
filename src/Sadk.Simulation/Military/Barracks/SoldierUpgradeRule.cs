using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// What <see cref="ISoldierUpgradeRule"/> is asked: the barracks' owner and the soldier kind a promotion tries (0 sword, 1 bow).
/// </summary>
[ModApi]
public readonly record struct SoldierUpgradeQuery(int Player, int Kind);

/// <summary>
/// <c>military.soldierUpgrade</c>: the lowest level a barracks' promotion may make (<c>VillageSoldierUpgrade_Finish</c> S 00569970,
/// military.md §3.4): the promotion makes the first level from this one up, in the order <c>military.promotionOrder</c> gives
/// (<see cref="IPromotionOrderRule"/>; the original's ascending), whose soldier good the output stock can pay for. A level
/// above 0 costs the soldier one level below and the promotion's coin; level 0 costs a weapon and a drink. core.game's
/// (<see cref="OriginalSoldierUpgrade"/>) is the original's.
/// </summary>
[ModApi]
[GameRule("military.soldierUpgrade")]
public interface ISoldierUpgradeRule
{
    /// <summary>
    /// The level the promotion's search starts at.
    /// </summary>
    int FirstLevel(in SoldierUpgradeQuery query);
}

/// <summary>
/// The base of a layer of <c>military.soldierUpgrade</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class SoldierUpgradeLayer(ISoldierUpgradeRule below) : StackedRule<ISoldierUpgradeRule>(below), ISoldierUpgradeRule
{
    /// <inheritdoc cref="ISoldierUpgradeRule.FirstLevel"/>
    public virtual int FirstLevel(in SoldierUpgradeQuery query) => Below.FirstLevel(query);
}

/// <summary>
/// core.game's <c>military.soldierUpgrade</c>, the original's: the search starts at level 0, so with a weapon and a drink in the
/// <b>output</b> stock a promotion makes a level-0 soldier from them and its coin stays in the output stock ([original-bug]
/// S 00569970; the Refined mod's <c>Refined.PromoteOnlySoldiers</c> starts at level 1).
/// </summary>
[ModApi]
[Rule]
public class OriginalSoldierUpgrade : ISoldierUpgradeRule
{
    /// <inheritdoc/>
    public virtual int FirstLevel(in SoldierUpgradeQuery query) => 0;
}
