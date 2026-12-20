using Core.Game.AI.Construction;
using Core.Game.AI.Streets;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Computer player rules for AiRuleTests (ai.siteScore, ai.streetKind), as a mod brings them.

/// <summary>
/// A mod's <c>ai.siteScore</c>: no site is good for a woodcutter (a type whose key starts with <c>woodCutter</c>), every other
/// type keeps the original's score.
/// </summary>
[SlotImplementation]
public sealed class NoWoodcutterSites(IAiSiteScoreRule below) : AiSiteScoreLayer(below)
{
    public override float Score(in AiSiteScoreQuery q) =>
        q.Type.Key.StartsWith("woodCutter", StringComparison.Ordinal) ? 0f : base.Score(q);
}

/// <summary>
/// A mod's <c>ai.streetKind</c>: the computer players lay their land streets as upgraded streets.
/// </summary>
[SlotImplementation]
public sealed class UpgradedAiStreets(IAiStreetKindRule below) : AiStreetKindLayer(below)
{
    public override StreetType Kind(in AiStreetKindQuery q) => q.Type == StreetType.Land ? StreetType.Upgraded : base.Kind(q);
}

/// <summary>
/// A mod's <c>ai.buildingRole</c>: no building type is the computer players' hunter.
/// </summary>
[SlotImplementation]
public sealed class NoAiHunters(Core.Game.AI.Economy.IAiBuildingRoleRule below) : Core.Game.AI.Economy.AiBuildingRoleLayer(below)
{
    public override bool Has(in Core.Game.AI.Economy.AiBuildingRoleQuery q) =>
        q.Role != Core.Game.AI.Economy.AiRoleNames.Hunter && base.Has(q);
}

/// <summary>
/// <c>ai.profile</c> over core.game's: the set-up's choice per slot (the layer's slot setting <c>profiles.chosen</c>), else the
/// strong profile at every level.
/// </summary>
[Sadk.Engine.Simulation.SlotImplementation]
public sealed class ChosenOrStrongProfile(Core.Game.AI.IAiProfileRule below) : Core.Game.AI.AiProfileLayer(below)
{
    [SlotSetting("chosen", Default = "")]
    public IReadOnlyList<string> Chosen { get; set; } = Array.Empty<string>();

    public override string Profile(in Core.Game.AI.AiProfileQuery q) =>
        q.Slot < Chosen.Count && Chosen[q.Slot].Length > 0 ? Chosen[q.Slot] : q.Level == 0 ? "ai_strong" : base.Profile(q);
}

/// <summary>
/// <c>ai.militaryRanking</c> over core.game's: the tribe's military buildings ranked in descending soldier limit.
/// </summary>
[SlotImplementation]
public sealed class DescendingRanking(Core.Game.AI.Expansion.IAiMilitaryRankingRule below) : Core.Game.AI.Expansion.AiMilitaryRankingLayer(below)
{
    public override int Key(in Core.Game.AI.Expansion.AiMilitaryRankingQuery q) { int k = base.Key(q); return k >= 0 ? 1000 - k : k; }
}

/// <summary>
/// <c>ai.siteRank</c> derived from core.game's: an enemy at any distance below 1000 counts as near.
/// </summary>
[SlotImplementation]
public sealed class FarSightedSiteRank : Core.Game.AI.Expansion.CoreGameAiSiteRank
{
    public override int NearDistance => 1000;
}

/// <summary>
/// <c>ai.soldierKind</c> over core.game's: every building holds bowmen.
/// </summary>
[SlotImplementation]
public sealed class BowmenEverywhere(Core.Game.AI.Military.IAiSoldierKindRule below) : Core.Game.AI.Military.AiSoldierKindLayer(below)
{
    public override int Kind(in Core.Game.AI.Military.AiSoldierKindQuery q) => 1;
}

/// <summary>
/// <c>ai.constructionScore</c> over core.game's: no good is worth a producer.
/// </summary>
[SlotImplementation]
public sealed class NothingWorthBuilding(Core.Game.AI.Needs.IAiConstructionScoreRule below) : Core.Game.AI.Needs.AiConstructionScoreLayer(below)
{
    public override float Score(in Core.Game.AI.Needs.AiConstructionScoreQuery q) => 0f;
}

/// <summary>
/// A mod's <c>ai.buildingRole</c>: every building type is the computer players' mine, so the producer rule's normal map holds
/// none (its mine test asks the role, not the size).
/// </summary>
[SlotImplementation]
public sealed class EveryTypeAMine(Core.Game.AI.Economy.IAiBuildingRoleRule below) : Core.Game.AI.Economy.AiBuildingRoleLayer(below)
{
    public override bool Has(in Core.Game.AI.Economy.AiBuildingRoleQuery q) =>
        q.Role == Core.Game.AI.Economy.AiRoleNames.Mine || base.Has(q);
}

/// <summary>
/// <c>ai.buildOrder</c> over core.game's: the smithy's stage at 60 s without the production test, and the growth tested ten
/// times as often.
/// </summary>
[SlotImplementation(Core.Game.AI.Needs.AiBuildOrderNames.BuildOrder)]
public sealed class HastyBuildOrder(Core.Game.AI.Needs.IAiBuildOrder below) : Core.Game.AI.Needs.AiBuildOrder(below)
{
    public override bool Advances(Core.Game.AI.AiPlayer player, int stage, float now) => stage == 1 ? now > 60f : base.Advances(player, stage, now);

    public override float GrowthPeriod(Core.Game.AI.AiPlayer player, int multiplier) => base.GrowthPeriod(player, multiplier) / 10f;
}

/// <summary>
/// <c>ai.attackTargeting</c> over core.game's: every area of a target player is a candidate, the first in the walk wins, with
/// the radius 20.
/// </summary>
[SlotImplementation(Core.Game.AI.Military.AiAttackTargetingNames.AttackTargeting)]
public sealed class FirstAreaTargeting(Core.Game.AI.Military.IAiAttackTargeting below) : Core.Game.AI.Military.AiAttackTargeting(below)
{
    public override float AreaValue(Core.Game.AI.AiPlayer player, Core.Game.AI.GridPos cell, int enemy) => 1000f - cell.X - cell.Y;

    public override int Radius(Core.Game.AI.AiPlayer player, Core.Game.AI.GridPos cell, int enemy) => 20;
}

/// <summary>
/// <c>ai.sacrificePolicy</c> over core.game's: no sacrifice is usable, and every one would be aimed at the player itself.
/// </summary>
[SlotImplementation(Core.Game.AI.Sacrifices.AiSacrificePolicyNames.SacrificePolicy)]
public sealed class NoAiSacrifices(Core.Game.AI.Sacrifices.IAiSacrificePolicy below) : Core.Game.AI.Sacrifices.AiSacrificePolicy(below)
{
    public override bool CanUse(Core.Game.AI.Sacrifices.AiSacrificeState state, Sadk.Engine.Content.SacrificeDef def) => false;

    public override void TargetCandidates(Core.Game.AI.Sacrifices.AiSacrificeState state, Sadk.Engine.Content.SacrificeDef def, List<int> candidates) =>
        candidates.Add(state.Player.Slot);
}
