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
}

/// <summary>
/// <c>net.streetUpgrade</c> for the Scots, who have no second carrier: a busy land street is upgraded as the others' are, and an
/// upgraded street keeps ordering its first carrier (it has no second one to order).
/// </summary>
[Rule]
public sealed class ScotsUpgradeTheirStreets(IStreetUpgradeRule below) : IStreetUpgradeRule
{
    public bool Upgrades(in StreetUpgradeQuery q) =>
        ScotsRoads.IsScots(q.Tribe) && q.SecondCarrier is null
            ? q.Type == StreetType.Land && q.AverageTraffic > StreetTraffic.UpgradeThreshold
            : below.Upgrades(q);

    public StreetOrder Order(in StreetUpgradeQuery q) =>
        ScotsRoads.IsScots(q.Tribe) && q.SecondCarrier is null && q.Type == StreetType.Upgraded
            ? !q.FirstCarrierValid && !q.HasOpenOrders ? StreetOrder.FirstCarrier : StreetOrder.None
            : below.Order(q);
}

/// <summary>
/// <c>movement.stepSpeed</c>: a Scots carrier on his upgraded street runs a fifth faster and ignores the slope.
/// </summary>
[Rule]
public sealed class ScotsCarriersRun(IStepSpeedRule below) : IStepSpeedRule
{
    public StepSpeed Step(in StepSpeedQuery q) =>
        q.OwnStreet == StreetType.Upgraded && ScotsRoads.IsScots(q.Tribe) ? new StepSpeed(1f, q.Speed * ScotsRoads.SpeedFactor) : below.Step(q);
}
