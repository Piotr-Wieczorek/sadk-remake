using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The shipped mods' game rules build on the rule below them (src/Sdk/README.md "Game rules"): each is put over a stand-in for
/// a mod loaded before it, whose change must survive, and over core.game's rule, where it answers as before.
/// </summary>
public class RuleCompositionTests
{
    // ── ScotsRoadsMod ───────────────────────────────────────────────────────────────────────────────────────────────────

    // a mod below: every busy street upgrades from an average of 50, and the carriers order nobody
    sealed class EarlyUpgradeNoOrders : IStreetUpgradeRule
    {
        public bool Upgrades(in StreetUpgradeQuery q) => q.Type == StreetType.Land && q.AverageTraffic > 50f;

        public StreetOrder Order(in StreetUpgradeQuery q) => StreetOrder.None;
    }

    [Fact]
    public void TheScotsUpgradeAddsToTheRuleBelow()
    {
        if (!MatchKit.Available) return;
        var scots = MatchKit.Registry.Get<TribeDef>("tribe", "scots");
        var busy = new StreetUpgradeQuery(0, scots, StreetType.Land, 60f, null, true, false, false);
        IStreetUpgradeRule over = new ScotsRoadsMod.ScotsUpgradeTheirStreets(new EarlyUpgradeNoOrders());
        Assert.True(over.Upgrades(busy));                                                    // the mod below's threshold
        var lostCarrier = busy with { Type = StreetType.Upgraded, FirstCarrierValid = false };
        Assert.Equal(StreetOrder.None, over.Order(lostCarrier));                            // the mod below orders nobody

        IStreetUpgradeRule overCore = new ScotsRoadsMod.ScotsUpgradeTheirStreets(new OriginalStreetUpgrade());
        Assert.False(overCore.Upgrades(busy));
        Assert.True(overCore.Upgrades(busy with { AverageTraffic = 131f }));
        Assert.Equal(StreetOrder.FirstCarrier, overCore.Order(lostCarrier));               // in place of a second carrier
        Assert.Equal(StreetOrder.None, overCore.Order(lostCarrier with { HasOpenOrders = true }));
        Assert.Equal(StreetOrder.FirstCarrier, overCore.Order(busy with { FirstCarrierValid = false }));   // a land street's own
    }

    // a mod below: mud, the slope counting half again and everyone a tenth slower
    sealed class Mud : IStepSpeedRule
    {
        public StepSpeed Step(in StepSpeedQuery q) => new(q.SlopeFactor * 0.5f, q.Speed * 0.9f);
    }

    [Fact]
    public void TheScotsCarriersRunFasterThanTheRuleBelowAndIgnoreOnlyTheSlope()
    {
        if (!MatchKit.Available) return;
        var scots = MatchKit.Registry.Get<TribeDef>("tribe", "scots");
        var on = new StepSpeedQuery(0, scots, SettlerType.Carrier, scots.Entry!, false, 0.6f, 0.058f, StreetType.Upgraded);
        var below = new Mud().Step(on);
        Assert.Equal(new StepSpeed(below.SlopeFactor / 0.6f, below.Speed * 1.2f), new ScotsRoadsMod.ScotsCarriersRun(new Mud()).Step(on));
        Assert.Equal(below, new ScotsRoadsMod.ScotsCarriersRun(new Mud()).Step(on with { OwnStreet = StreetType.Land }));
        // over core.game's rule: the slope ignored, a fifth faster
        Assert.Equal(new StepSpeed(1f, 0.058f * 1.2f), new ScotsRoadsMod.ScotsCarriersRun(new OriginalStepSpeed()).Step(on));
    }

    // ── AntiStallMod ────────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class TwoPlaces : IFlagOverflowRule
    {
        public int Capacity(in FlagOverflowQuery query) => 2;
    }

    [Fact]
    public void TheOverflowPlaceIsOneMoreThanTheRuleBelows()
    {
        Assert.Equal(3, new AntiStallMod.OneOverflowPlace(new TwoPlaces()).Capacity(new FlagOverflowQuery(0)));
        Assert.Equal(1, new AntiStallMod.OneOverflowPlace(new OriginalFlagOverflow()).Capacity(new FlagOverflowQuery(0)));
    }

    // ── refined ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    // a mod below: a nature reserve at (10, 10) takes no water street
    sealed class Reserve : OriginalWaterStreet
    {
        public override bool AllowsCell(in WaterStreetCellQuery q) => q.Cell != new MapPos(10, 10) && base.AllowsCell(q);
    }

    [Fact]
    public void RefinedWaterStreetsKeepTheCellTestsOfTheRuleBelow()
    {
        var refined = new Refined.WaterStreetsByLength(new Reserve());
        var deep = new WaterStreetCellQuery(0, new MapPos(11, 10), 150, 100);
        Assert.True(refined.AllowsCell(deep));
        Assert.False(refined.AllowsCell(deep with { Cell = new MapPos(10, 10) }));
        Assert.False(refined.AllowsCell(deep with { Depth = 0 }));
    }

    // a mod below: a split paved street gives water halves (any type other than land)
    sealed class WaterHalves : IStreetSplitRule
    {
        public StreetType HalfType(in StreetSplitQuery query) => StreetType.Water;
    }

    [Fact]
    public void RefinedPavedSplitsTurnOnlyTheLandHalfPaved()
    {
        var paved = new StreetSplitQuery(0, StreetType.Upgraded, 150f);
        Assert.Equal(StreetType.Water, new Refined.PavedHalvesStayPaved(new WaterHalves()).HalfType(paved));
        Assert.Equal(StreetType.Upgraded, new Refined.PavedHalvesStayPaved(new OriginalStreetSplit()).HalfType(paved));
        Assert.Equal(StreetType.Land, new Refined.PavedHalvesStayPaved(new OriginalStreetSplit()).HalfType(paved with { Type = StreetType.Land }));
    }

    // a mod below: every building gets a weight of 0.5 in every group
    sealed class HalfWeight : IGroupMembershipRule
    {
        public float? Admit(in GroupMembershipQuery query) => 0.5f;
    }

    [Fact]
    public void RefinedGroupsTakeTheWeightOfTheRuleBelowFirst()
    {
        if (!MatchKit.Available) return;
        var building = MatchKit.Registry.Get("building", "guardHouseBav");
        var q = new GroupMembershipQuery(0, MatchKit.Registry.Get("good", "milk"), building, false);
        Assert.Equal(0.5f, new Refined.GroupsAdmitEveryNeed(new HalfWeight()).Admit(q));
        Assert.Equal(((BuildingDef)building.Definition!).Production.ArrangementValue,
            new Refined.GroupsAdmitEveryNeed(new Core.Game.Rules.OriginalGroupMembership()).Admit(q));
    }
}
