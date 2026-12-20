using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// What <see cref="IAiConstructionScoreRule.Score"/> is asked: a good a computer player has placed needs for, whose production
/// it wants and can staff, as its needs construction chooses the good to build a producer of
/// (<c>NeedsConstruction::SelectConstruction</c> S 00593190).
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="Good">the good</param>
/// <param name="Planned">the placed needs of the good (with a cell)</param>
/// <param name="Existing">the player's productions of the good</param>
/// <param name="Priority">the good's priority (<c>ai.goodPriority</c>, <see cref="IAiGoodPriorityRule"/>)</param>
/// <param name="Stock">the good's stock, the mobile stock included</param>
/// <param name="Productivity">the mean productivity of the good's productions (<see cref="NeedsConstruction.AverageProductivity"/>)</param>
[ModApi(Since = "0.4")]
public readonly record struct AiConstructionScoreQuery(int Player, GoodDef Good, int Planned, int Existing, int Priority, int Stock,
    float Productivity);

/// <summary>
/// <c>ai.constructionScore</c>: how much a computer player wants another producer of a good (mod-surface.md A8;
/// <c>NeedsConstruction::SelectConstruction</c> S 00593190, ai-player.md §3.5): the good with the highest score above 0 wins
/// (strictly; ties keep the lower good id), its first placed need becomes the construction request. The base game's
/// (<see cref="CoreGameAiConstructionScore"/>) is the original's, every operation in single precision:
/// <code><![CDATA[
/// score = (Planned - Existing) * Priority
///       * max((100 - max(Stock, 1)) / 100, 0.001) / max(Existing, 0.2) * max(Productivity, 0.1)
/// ]]></code>
/// A pure function of its query.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class FoodFirst(IAiConstructionScoreRule below) : AiConstructionScoreLayer(below)
/// {
///     public override float Score(in AiConstructionScoreQuery q) =>
///         q.Good.Type == GoodType.Food ? base.Score(q) * 2f : base.Score(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.constructionScore")]
public interface IAiConstructionScoreRule
{
    /// <summary>
    /// The good's score; 0 or less: no producer of it.
    /// </summary>
    float Score(in AiConstructionScoreQuery q);
}

/// <summary>
/// core.game's <c>ai.constructionScore</c> (<see cref="IAiConstructionScoreRule"/>): the original's, S 00593190.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiConstructionScore : IAiConstructionScoreRule
{
    /// <summary>
    /// The original's score over the query.
    /// </summary>
    public virtual float Score(in AiConstructionScoreQuery q) => Original(q);

    /// <summary>
    /// The original's score, S 00593190 (what the base game asks while no mod layers the rule).
    /// </summary>
    public static float Original(in AiConstructionScoreQuery q)
    {
        float score = (q.Planned - q.Existing) * q.Priority;
        float s = 1.0f < q.Stock ? q.Stock : 1.0f;
        float f = (100.0f - s) / 100.0f;
        if (f <= 0.001f) f = 0.001f;
        float exf = q.Existing;
        if (exf < 0.2f) exf = 0.2f;
        score = f * score / exf;
        return (0.1f <= q.Productivity ? q.Productivity : 0.1f) * score;
    }
}
