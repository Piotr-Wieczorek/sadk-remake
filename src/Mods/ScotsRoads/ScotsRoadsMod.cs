using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace ScotsRoadsMod;

/// <summary>
/// The tribe whose streets the mod upgrades, and how much faster their carrier runs on an upgraded street.
/// </summary>
public static class ScotsRoads
{
    public const string Tribe = "scots";

    public const float SpeedFactor = 1.2f;

    public static bool IsScots(TribeDef? tribe) => tribe?.Entry?.Key == Tribe;

    /// <summary>
    /// A street of a Scots player while the Scots have no second carrier (a mod may give them one: then the rules below decide).
    /// </summary>
    public static bool Concerns(in StreetUpgradeQuery q) => IsScots(q.Tribe) && q.SecondCarrier is null;
}

/// <summary>
/// <c>net.streetUpgrade</c> for the Scots, who have no second carrier. It adds to the rule below: a busy land street of theirs
/// is upgraded too (by the original's threshold), and an upgraded street orders its first carrier where the rule below asks for
/// a second one (they have none to order). Everything else the rule below decides, so a mod below that upgrades or orders
/// differently keeps its answers.
/// </summary>
[SlotImplementation]
public sealed class ScotsUpgradeTheirStreets(IStreetUpgradeRule below) : StreetUpgradeLayer(below)
{
    public override bool Upgrades(in StreetUpgradeQuery q) =>
        base.Upgrades(q)
        || ScotsRoads.Concerns(q) && q.Type == StreetType.Land && q.AverageTraffic > StreetTraffic.UpgradeThreshold;

    public override StreetOrder Order(in StreetUpgradeQuery q)
    {
        var order = base.Order(q);
        if (order != StreetOrder.SecondCarrier || !ScotsRoads.Concerns(q)) return order;
        return !q.FirstCarrierValid && !q.HasOpenOrders ? StreetOrder.FirstCarrier : StreetOrder.None;
    }
}

/// <summary>
/// <c>movement.stepSpeed</c>: a Scots carrier on his upgraded street runs a fifth faster than the rule below has him run and
/// ignores the slope. Only the terrain's slope factor (the query's) is taken out of the answer below; a change a mod below
/// makes to the factor or the speed stays.
/// </summary>
[SlotImplementation]
public sealed class ScotsCarriersRun(IStepSpeedRule below) : StepSpeedLayer(below)
{
    public override StepSpeed Step(in StepSpeedQuery q)
    {
        var step = base.Step(q);
        if (q.OwnStreet != StreetType.Upgraded || !ScotsRoads.IsScots(q.Tribe)) return step;
        // the original's slope factor is 0.4 to 1.0, never 0 (SlopeRules.SpeedFactor)
        return new StepSpeed(step.SlopeFactor / q.SlopeFactor, step.Speed * ScotsRoads.SpeedFactor);
    }
}
