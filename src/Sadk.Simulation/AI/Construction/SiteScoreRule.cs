using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// What <see cref="IAiSiteScoreRule.Score"/> is asked: the site a computer player weighs for a building type, with the
/// original's score of it.
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="Type">the building type</param>
/// <param name="Cell">the site's anchor</param>
/// <param name="Score">the original's score of the site (<see cref="SiteScore.Score"/>, S 00534830)</param>
[ModApi(Since = "0.4")]
public readonly record struct AiSiteScoreQuery(int Player, RegistryEntry Type, MapPos Cell, float Score);

/// <summary>
/// <c>ai.siteScore</c>: how good a site is for a building type in a computer player's eyes (ai-player.md §3.6), the score its
/// construction place search ranks the candidates by (a higher score wins, weighted by the walk from the search's origin,
/// <c>EvaluateCell</c> S 005a9080) and its demolition reads (a building whose site scores 0 or less may go,
/// <c>DestructionSystem::CanDemolishBuilding</c> S 0058dae0). The base game's (core.game, <see cref="CoreGameAiSiteScore"/>)
/// is the original's score, <c>ScoreSite</c> S 00534830, which the query carries.
/// <para>
/// Asked only while a mod layers the rule (<see cref="ComputerPlayerSystem.ScoreSite"/>), after the original's score is
/// computed; a layer over it reads the query alone (a pure function: no draw, no state), so a mod that wants a site near its
/// own building passes that in through its rule's settings or returns its own numbers for its own types.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class HillsForTowers(IAiSiteScoreRule below) : AiSiteScoreLayer(below)
/// {
///     public override float Score(in AiSiteScoreQuery q) =>
///         q.Type.Key == "hill.watchtower" ? base.Score(q) * 2f : base.Score(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.siteScore")]
public interface IAiSiteScoreRule
{
    /// <summary>
    /// The site's score for the type; 0 or less: no site for it.
    /// </summary>
    float Score(in AiSiteScoreQuery q);
}

/// <summary>
/// core.game's <c>ai.siteScore</c> (<see cref="IAiSiteScoreRule"/>): the original's score, S 00534830.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiSiteScore : IAiSiteScoreRule
{
    /// <summary>
    /// The query's score: the original's.
    /// </summary>
    public virtual float Score(in AiSiteScoreQuery q) => q.Score;
}
