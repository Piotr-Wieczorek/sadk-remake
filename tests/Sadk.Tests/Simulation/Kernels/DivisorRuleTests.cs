using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The rules that divide by a value a mod can set to 0, each with the meaning a 0 has (the values with none are refused when
/// the data loads, <c>DivisorDataTests</c>): no infinity or NaN reaches a result or a mod's rule unless it is the original's
/// value made explicit.
/// </summary>
public sealed class DivisorRuleTests
{
    [Fact]
    public void AStrikerWithoutHitDamageKeepsTheGroupFactor()
    {
        // three standing: f = (max(2 × 0.2, 0) + 1) / 3; the armor term (a + (d − a) × f) / d has no meaning at d = 0
        float f = (float)((Math.Max(2 * 0.2, 0) + 1) / 3);
        Assert.Equal(f, StrikeRules.StrikeMultiplier(false, 3, 0, 10, true, 0.2));
        Assert.True(float.IsFinite(StrikeRules.StrikeMultiplier(false, 1, 0, 0, true, 0.2)));
        // a striker with hit damage keeps the original's formula
        Assert.Equal((float)((10.0 + (20.0 - 10.0) * f) / 20.0), StrikeRules.StrikeMultiplier(false, 3, 20, 10, true, 0.2));
    }

    [Fact]
    public void AListWithoutUnitsOrConstructionTimeIsBuiltByOneStrokeThatReportsTheCompletion()
    {
        Assert.Equal(1f / 4 / (30f * ConstructWork.PositionCount), ConstructWork.ComputeWorkPerStroke(4, 30f));
        Assert.Equal(float.PositiveInfinity, ConstructWork.ComputeWorkPerStroke(0, 30f));
        Assert.Equal(float.PositiveInfinity, ConstructWork.ComputeWorkPerStroke(4, 0f));

        var site = new ConstructionSite { RemainingB = 0f, RemainingA = 1f };
        Assert.True(site.AdvanceWork(ConstructWork.ComputeWorkPerStroke(0, 30f)));
        Assert.Equal(0f, site.RemainingA);
    }

    [Fact]
    public void AListWithoutUnitsHasNoneBuiltIn()
    {
        Assert.Equal(2, ConstructionSite.SkipCount(0.5f, 4));
        Assert.Equal(0, ConstructionSite.SkipCount(0.5f, 0));
    }

    [Fact]
    public void AShipWithoutUnitsOrConstructionTimeIsBuiltByOneStroke()
    {
        Assert.Equal(1f / (6 * 30f), ShipConstruct.ComputeWorkPerStroke(6, 30f));
        Assert.Equal(float.PositiveInfinity, ShipConstruct.ComputeWorkPerStroke(0, 30f));
        Assert.Equal(float.PositiveInfinity, ShipConstruct.ComputeWorkPerStroke(6, 0f));
    }

    [Fact]
    public void AProductionWithoutDurationSpeedsTheWorkAnimationUpNot()
    {
        Assert.Equal(2f, VillageWorkerJobs.WorkAnimSpeedFactor(30f, 15f));
        Assert.Equal(1f, VillageWorkerJobs.WorkAnimSpeedFactor(30f, 40f));
        Assert.Equal(1f, VillageWorkerJobs.WorkAnimSpeedFactor(30f, 0f));
        Assert.Equal(1f, VillageWorkerJobs.WorkAnimSpeedFactor(30f, -5f));
    }

    [Fact]
    public void AnArmorFactorNotAboveZeroDividesNothing()
    {
        Assert.Equal(25, Catapults.DamageAfterArmor(100, 4f));
        Assert.Equal(100, Catapults.DamageAfterArmor(100, 0f));
        Assert.Equal(100, Catapults.DamageAfterArmor(100, -2f));
        Assert.Equal(100, Catapults.DamageAfterArmor(100, float.NaN));

        var tower = new KernelContent().Tower;
        var e = Enumerable.Repeat(1f, 15).ToArray();
        var named = SimKit.Catalog(SimKit.CoreGame).Named;
        var at = new BuffInputs(Core.Game.Sacrifices.SacrificeModifierSet.Resolve(named), t => e[t], _ => 0, activeMilitary: true);
        Assert.True(named.TryGet<IBuildingBuff>(BuildingBuffNames.Registry, BuildingBuffNames.Armor, out var armor));
        foreach (float factor in new[] { 0f, -1f, float.NaN })
        {
            e[(int)SacrificeEffectType.BuildingArmor] = factor;
            Assert.Equal(false, armor.Runs(tower, SimKit.WorkOf(tower), at));
        }
    }

    [Fact]
    public void WithoutSoldiersOnASideThereIsNoGroup()
    {
        Assert.Equal(new FightGroupSizePlan(1, 1, 0, 0), FightGroupSizePlan.Create(0, 5, 0));
        Assert.Equal(new FightGroupSizePlan(1, 1, 0, 0), FightGroupSizePlan.Create(6, 0, 3));
        // both sides: 7 bows against 3, ratio 2.33: one group of 3 and two of 2
        Assert.Equal(new FightGroupSizePlan(2, 3, 1, 2), FightGroupSizePlan.Create(0, 7, 3));
    }

    [Fact]
    public void AScriptsNaNTakesTheFallbackAndAnInfinitySaturates()
    {
        var ui = new ScriptUi(0, "f", [double.NaN, float.NaN, double.PositiveInfinity, -2.7, "x"]);
        Assert.Equal(7, ui.Int(0, 7));
        Assert.Equal(7, ui.Int(1, 7));
        Assert.Equal(int.MaxValue, ui.Int(2));
        Assert.Equal(-2, ui.Int(3));
        Assert.Equal(7, ui.Int(4, 7));
    }

    [Fact]
    public void ABuildingWithoutPlacesHasNoThreat()
    {
        // the castle of the shipped data sets no soldier limit: asked for its threat, the rule answers 0 (an integer division
        // by its limit threw before)
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var castle = world.System<VillageSystem>().Buildings.First(b => VillageSystem.IsHeadquartersType(b.Definition));
        Assert.Equal(0, castle.Definition.Military.SoldierLimit);
        Assert.Equal(0, world.System<MilitarySystem>().Garrisons.ThreatOf(castle, 100));
    }
}
