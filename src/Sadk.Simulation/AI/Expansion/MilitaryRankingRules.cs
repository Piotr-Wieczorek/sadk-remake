using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// What <see cref="IAiMilitaryRankingRule.Key"/> is asked: a building type of a computer player's tribe, in script order,
/// as its ranking of military buildings is built.
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="Type">the building type</param>
/// <param name="TerritoryBuilding">whether the type claims territory (<c>MilitarySection.TerritoryBuilding</c>)</param>
/// <param name="SoldierLimit">the type's soldier limit (<c>MilitarySection.SoldierLimit</c>)</param>
[ModApi(Since = "0.4")]
public readonly record struct AiMilitaryRankingQuery(int Player, RegistryEntry Type, bool TerritoryBuilding, int SoldierLimit);

/// <summary>
/// <c>ai.militaryRanking</c>: which building types a computer player ranks as its military buildings and in which order
/// (mod-surface.md A8; <c>MilitaryBuildingRanking::Build</c> S 005a8310). The answer is the key the type ranks by: the types
/// are ranked in ascending key, an equal key gives its place to the later type in script order, and a negative key leaves the
/// type out. The ranks are what the military creation builds by a site's rank (<see cref="IAiSiteRankRule"/>) and what the
/// upgrade compares a building's type with. The base game's (<see cref="CoreGameAiMilitaryRanking"/>) is the original's: a
/// territory building with a soldier limit above 0, keyed by the limit.
/// <para>
/// Asked for each type of the tribe when a computer player starts or is loaded; a pure function of its query.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class NoWatchtowers(IAiMilitaryRankingRule below) : AiMilitaryRankingLayer(below)
/// {
///     public override int Key(in AiMilitaryRankingQuery q) => q.Type.Key.EndsWith("watchtower") ? -1 : base.Key(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.militaryRanking")]
public interface IAiMilitaryRankingRule
{
    /// <summary>
    /// The key the type ranks by (ascending); negative: not ranked.
    /// </summary>
    int Key(in AiMilitaryRankingQuery q);
}

/// <summary>
/// core.game's <c>ai.militaryRanking</c> (<see cref="IAiMilitaryRankingRule"/>): the original's, S 005a8310.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiMilitaryRanking : IAiMilitaryRankingRule
{
    /// <summary>
    /// The soldier limit of a territory building whose limit is above 0; −1 for any other type.
    /// </summary>
    public virtual int Key(in AiMilitaryRankingQuery q) => Original(q);

    /// <summary>
    /// The original's key, S 005a8310 (what the base game asks while no mod layers the rule).
    /// </summary>
    public static int Original(in AiMilitaryRankingQuery q) => q.TerritoryBuilding && q.SoldierLimit > 0 ? q.SoldierLimit : -1;
}

/// <summary>
/// What <see cref="IAiSiteRankRule.Rank"/> is asked: the rank of military building a computer player wants at a site, with
/// the facts the original weighs (<c>MilitaryBuildingRanking::ComputeSiteRank</c> S 005a8040).
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="Pos">the site</param>
/// <param name="Aggressive">whether the military's upgrade asks (the creation asks without)</param>
/// <param name="Bias">the ranks taken off (the creation's attempt index)</param>
/// <param name="EnemyDistance">the distance to the nearest enemy military building (<c>MinDistanceToEnemyMilitaryBuilding</c>)</param>
/// <param name="StockedSoldiers">the player's stocked soldiers of both kinds (<see cref="AiPlayer.StockedSoldiers"/>)</param>
/// <param name="ResourceNear">whether a map-table resource lies within 4 resource cells of the site</param>
/// <param name="StoreNear">whether an own depot lies within 4 or a casern-list building within less than 5 (tested only when
/// <paramref name="Aggressive"/>, as the original does; false otherwise)</param>
/// <param name="LastInputStock">the stock of the tribe's construction good's last input (0 without one)</param>
/// <param name="Tick">the world's tick</param>
/// <param name="SpottedEnemy">whether the player has spotted an enemy (<see cref="AiPlayer.HasSpottedEnemy"/>)</param>
[ModApi(Since = "0.4")]
public readonly record struct AiSiteRankQuery(int Player, MapPos Pos, bool Aggressive, int Bias, int EnemyDistance, int StockedSoldiers,
    bool ResourceNear, bool StoreNear, int LastInputStock, int Tick, bool SpottedEnemy);

/// <summary>
/// <c>ai.siteRank</c>: the rank of military building (<see cref="IAiMilitaryRankingRule"/>) a computer player wants at a site
/// (mod-surface.md A8; <c>MilitaryBuildingRanking::ComputeSiteRank</c> S 005a8040, ai-player.md §3.8 step 5): its military
/// creation orders the type of that rank there, its upgrade compares a building's rank with it. The base game's
/// (<see cref="CoreGameAiSiteRank"/>) is the original's sum of the facts, its limits as properties a derived class changes:
/// <code><![CDATA[
/// r = EnemyDistance < NearDistance ? (Aggressive ? +1 : -1) : (EnemyDistance == MediumDistance ? +1 : -1)
/// Aggressive and StockedSoldiers > SoldierStockLimit:   r += 1
/// ResourceNear:                                          r += 1
/// Aggressive and StoreNear:                              r += 1
/// LastInputStock > InputStockLimit:                      r += 1
/// (uint)Tick < EarlyTicks and not SpottedEnemy:          r -= 1
/// rank = max(r, 0) - Bias
/// ]]></code>
/// A pure function of its query.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class BoldTowers : CoreGameAiSiteRank
/// {
///     public override int NearDistance => 30;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.siteRank")]
public interface IAiSiteRankRule
{
    /// <summary>
    /// The wanted rank (the ranking's types from 0; above the highest: the highest).
    /// </summary>
    int Rank(in AiSiteRankQuery q);
}

/// <summary>
/// core.game's <c>ai.siteRank</c> (<see cref="IAiSiteRankRule"/>): the original's, S 005a8040.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiSiteRank : IAiSiteRankRule
{
    internal const int Near = 19, Medium = 24, Soldiers = 30, Inputs = 40, Early = 18000;

    /// <summary>
    /// An enemy closer than this counts as near: 19 (<c>CMP 0x12; JG</c> at S 005a8088).
    /// </summary>
    public virtual int NearDistance => Near;

    /// <summary>
    /// The enemy distance that adds a rank: 24 (<c>CMP 0x18; SETZ</c> at S 005a80a7).
    /// </summary>
    public virtual int MediumDistance => Medium;

    /// <summary>
    /// More stocked soldiers than this add a rank when aggressive: 30 (S 005a80c7).
    /// </summary>
    public virtual int SoldierStockLimit => Soldiers;

    /// <summary>
    /// More of the construction good's last input than this adds a rank: 40 (S 005a81b8).
    /// </summary>
    public virtual int InputStockLimit => Inputs;

    /// <summary>
    /// Before this tick a player that has spotted no enemy takes a rank off: 18000 (S 005a8040).
    /// </summary>
    public virtual int EarlyTicks => Early;

    /// <summary>
    /// The original's sum over the query with this class's limits.
    /// </summary>
    public virtual int Rank(in AiSiteRankQuery q) => Original(q, NearDistance, MediumDistance, SoldierStockLimit, InputStockLimit, EarlyTicks);

    /// <summary>
    /// The original's sum, S 005a8040, with the limits given (what the base game asks with its own while no mod layers the rule).
    /// </summary>
    public static int Original(in AiSiteRankQuery q, int near, int medium, int soldierStock, int inputStock, int earlyTicks)
    {
        int r = q.EnemyDistance < near ? (q.Aggressive ? 1 : -1) : (q.EnemyDistance == medium ? 1 : -1);
        if (q.Aggressive && q.StockedSoldiers > soldierStock) r++;
        if (q.ResourceNear) r++;
        if (q.Aggressive && q.StoreNear) r++;
        if (q.LastInputStock > inputStock) r++;
        if ((uint)q.Tick < (uint)earlyTicks && !q.SpottedEnemy) r--;
        return Math.Max(r, 0) - q.Bias;
    }
}
