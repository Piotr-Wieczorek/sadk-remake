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
