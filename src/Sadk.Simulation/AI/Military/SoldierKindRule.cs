using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// What <see cref="IAiSoldierKindRule.Kind"/> is asked: a computer player's military building whose soldier kind may be
/// toggled, with the facts and the draw of <c>AiMilitary_ChooseSoldierKind</c> S 0059f370.
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="Building">the building's cell</param>
/// <param name="CurrentKind">the building's soldier kind (0 swordsmen, 1 bowmen)</param>
/// <param name="CellBuildings">the military buildings of the building's AI cell (1 or more)</param>
/// <param name="BuildingShare">the share of swordsmen buildings among them</param>
/// <param name="StockShare">the share of swordsmen among the stocked soldiers (<paramref name="BuildingShare"/> without any)</param>
/// <param name="SwordBowRatio">the profile's <c>Battle.SwordBowRatio</c></param>
/// <param name="StockWeight">the profile's <c>Battle.BattleCalcRatio[1]</c>, the stock share's weight</param>
/// <param name="RatioWeight">the profile's <c>Battle.BattleCalcRatio[0]</c>, the sword-bow ratio's weight</param>
/// <param name="DrawWeight">the profile's <c>Battle.BattleCalcRatio[2]</c>, the draw's weight</param>
/// <param name="Draw">the draw, <c>(r % 50 + 25) / 100</c> of the world's generator: drawn before the rule is asked, once per
/// building, whatever the rule answers</param>
[ModApi(Since = "0.4")]
public readonly record struct AiSoldierKindQuery(int Player, MapPos Building, int CurrentKind, int CellBuildings, float BuildingShare,
    float StockShare, float SwordBowRatio, float StockWeight, float RatioWeight, float DrawWeight, float Draw);

/// <summary>
/// <c>ai.soldierKind</c>: which soldier kind a computer player's military building should hold (mod-surface.md A8;
/// <c>AiMilitary_ChooseSoldierKind</c> S 0059f370): the military's upgrade toggles a building to the kind answered when it
/// differs and the building can toggle. The base game's (<see cref="CoreGameAiSoldierKind"/>) is the original's, every
/// operation in single precision:
/// <code><![CDATA[
/// score = DrawWeight · Draw + (RatioWeight · SwordBowRatio + StockWeight · StockShare)
/// score > BuildingShare + 1/CellBuildings: 0 (swordsmen); score >= BuildingShare - 1/CellBuildings: CurrentKind; else 1
/// ]]></code>
/// The draw is passed in (the generator advances whatever a layer answers); a pure function of its query. The kinds are the
/// two of the base data (the decision "two soldier kinds"); a mod's kind of soldier answers its own number.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class ArchersOnly(IAiSoldierKindRule below) : AiSoldierKindLayer(below)
/// {
///     public override int Kind(in AiSoldierKindQuery q) => 1;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.soldierKind")]
public interface IAiSoldierKindRule
{
    /// <summary>
    /// The soldier kind the building should hold.
    /// </summary>
    int Kind(in AiSoldierKindQuery q);
}

/// <summary>
/// core.game's <c>ai.soldierKind</c> (<see cref="IAiSoldierKindRule"/>): the original's, S 0059f370.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiSoldierKind : IAiSoldierKindRule
{
    /// <summary>
    /// The original's choice over the query.
    /// </summary>
    public virtual int Kind(in AiSoldierKindQuery q) => Original(q);

    /// <summary>
    /// The original's choice, S 0059f370 (what the base game asks while no mod layers the rule).
    /// </summary>
    public static int Original(in AiSoldierKindQuery q)
    {
        float a = q.StockWeight * q.StockShare;
        float sum = q.RatioWeight * q.SwordBowRatio + a;
        float score = q.DrawWeight * q.Draw + sum;
        float step = 1f / q.CellBuildings;
        if (score > q.BuildingShare + step) return 0;
        if (q.BuildingShare - step <= score) return q.CurrentKind;
        return 1;
    }
}
