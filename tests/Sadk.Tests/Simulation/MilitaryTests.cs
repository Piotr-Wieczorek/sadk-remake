using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The field military (military.md §3; the spec's §6 tests for agent A) against the original's numbers: zones, wanted garrison,
/// HP-scaled capacity, falloff and dispatch counts, the group size plan, strike values, the hit chance, flight ticks; then a
/// garrison and an attack on MP_2P_steinfjord.
/// </summary>
public sealed class MilitaryTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(18, 2)]
    [InlineData(19, 1)]
    [InlineData(24, 1)]
    [InlineData(25, 0)]
    [InlineData(-1, 2)]
    [InlineData(1000, 0)]
    public void ZonesFollowTheLimits19And24(int distance, int zone)
    {
        var world = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0, 1 } });
        Assert.Equal(zone, world.System<MilitarySystem>().Garrisons.Zone(distance));
    }

    [Fact]
    public void WantedGarrisonWithTheDefaultFractionsMatchesTheTable()
    {
        int[] capacities = { 2, 3, 4, 6, 8, 9, 12 };
        Assert.Equal(new[] { 0, 0, 0, 1, 1, 1, 1 }, capacities.Select(c => Garrisons.WantedGarrison(c, 0.1f, true)));
        Assert.Equal(new[] { 1, 1, 1, 2, 2, 3, 4 }, capacities.Select(c => Garrisons.WantedGarrison(c, 0.3f, true)));
        Assert.Equal(capacities, capacities.Select(c => Garrisons.WantedGarrison(c, 1.0f, true)));
        Assert.Equal(1, Garrisons.WantedGarrison(2, 0.1f, false));
    }

    [Theory]
    [InlineData(60, 3)]
    [InlineData(59, 2)]
    [InlineData(40, 2)]
    [InlineData(30, 1)]
    [InlineData(1, 1)]
    public void CapacityScalesWithTheHitPointsOfABavarianGuardHouse(int hitpoints, int capacity) =>
        Assert.Equal(capacity, Garrisons.Capacity((float)hitpoints / 60, 3));

    [Fact]
    public void FalloffAndDispatchCounts()
    {
        for (int d = 0; d <= 12; d++) Assert.Equal(1f, AttackDispatch.Falloff(d));
        Assert.Equal(0.75f, AttackDispatch.Falloff(18));
        Assert.Equal(13f / 24f, AttackDispatch.Falloff(23));
        Assert.Equal(0f, AttackDispatch.Falloff(24));
        Assert.Equal(0f, AttackDispatch.Falloff(30));
        // 6 available at 18 cells: trunc(6 × 0.75) = 4; at fraction 0.5: trunc(4 × 0.5 + 0.5) = 2
        int available = (int)(6f * AttackDispatch.Falloff(18));
        Assert.Equal(4, available);
        Assert.Equal(2, (int)(available * (double)0.5f + 0.5));
        // the live check: at 50 % a helping building in full reach sends 1 of 2, 2 of 4, 3 of 6
        Assert.Equal(new[] { 1, 2, 3 }, new[] { 2, 4, 6 }.Select(n => (int)(n * (double)0.5f + 0.5)));
        // the menu's minimum with a best building of 4: 1 / (2 × 4)
        Assert.Equal(0.125f, 1f / (2f * 4));
    }

    [Fact]
    public void GroupSizePlansSpreadTheSoldiersEvenly()
    {
        Assert.Equal(new FightGroupSizePlan(2, 3, 1, 1), FightGroupSizePlan.Create(6, 5, 2));
        Assert.Equal(new FightGroupSizePlan(6, 6, 2, 0), FightGroupSizePlan.Create(6, 13, 2));
        Assert.Equal(new FightGroupSizePlan(1, 1, 0, 1), FightGroupSizePlan.Create(6, 1, 3));
    }

    [Fact]
    public void StrikeValuesOfABavarianHalberd0()
    {
        // alone: trunc(10 × 1 + 0.99) = 10, net 10 − 5 = 5: 20 hits kill a halberd 0 of 100 life points
        Assert.Equal(10, StrikeRules.StrikeValue(10, 1f));
        // a group of two standing swords against a valid target: f = 1.2 / 2, m = (5 + 5 × 0.6) / 10 = 0.8, trunc(8 + 0.99) = 8
        float m = StrikeRules.StrikeMultiplier(false, 2, 10, 5, true);
        Assert.Equal(0.8f, m, 5);
        Assert.Equal(8, StrikeRules.StrikeValue(10, m));
        // a bow soldier's value is its base
        Assert.Equal(1f, StrikeRules.StrikeMultiplier(true, 3, 10, 5, true));
    }

    // military.strike: core.game's rule answers as the original's formulas; a mod's wrapper loaded in a match changes what the
    // strike rules ask (the hit threshold against a moving opponent, the damage)
    [Fact]
    public void TheStrikeIsAGameRuleAModBuildsOn()
    {
        var original = CoreGameStrike.Instance;
        Assert.Equal(StrikeRules.HitThreshold(30, true, false, 1f), original.HitThreshold(new HitThresholdQuery(0, 2, 30, true, false, 1f)));
        Assert.Equal(StrikeRules.StrikeValue(10, 0.8f), original.StrikeValue(new StrikeValueQuery(0, 10, 0.8f, false, 2)));
        Assert.Equal(5, original.Damage(new DamageQuery(0, 1, 10, 5)));
        Assert.Equal(1, original.Damage(new DamageQuery(0, 1, 3, 5)));
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.HeavyBlows))));
        var strike = world.System<MilitarySystem>().StrikeRules;
        Assert.IsType<SimTestTypes.HeavyBlows>(strike.StrikeRule);
        Assert.Equal(10, strike.DamageOf(new DamageQuery(0, 1, 10, 5)));
        Assert.Equal(30, strike.HitThresholdOf(new HitThresholdQuery(0, 2, 30, true, false, 1f)));
        Assert.Equal(8, strike.StrikeValueOf(new StrikeValueQuery(0, 10, 0.8f, false, 2)));
    }

    [Fact]
    public void HitChanceIsTheStrikersOwnBlockingChance()
    {
        int Hits(int threshold) => Enumerable.Range(0, 100).Count(roll => threshold < roll);
        Assert.Equal(97, Hits(StrikeRules.HitThreshold(2, false, false, 1f)));
        Assert.Equal(47, Hits(StrikeRules.HitThreshold(2, true, false, 1f)));
        Assert.Equal(99, Hits(StrikeRules.HitThreshold(0, false, true, 1f)));
        Assert.Equal(49, Hits(StrikeRules.HitThreshold(0, true, true, 1f)));
        // Effect_ArcherHitChance 2: every shot hits
        Assert.Equal(100, Hits(StrikeRules.HitThreshold(0, true, true, 2f)));
    }

    [Fact]
    public void FlightTicksTruncate()
    {
        Assert.Equal(10, ProjectileList.BowFlightTicks(5, 2f));
        Assert.Equal(60, ProjectileList.BowFlightTicks(12, 5f));
        Assert.Equal(2, ProjectileList.BowFlightTicks(1, 2.9f));
    }

    [Fact]
    public void AGuardHouseIsGarrisonedAndAnAttackOnTheEnemyCastleEndsInAFight()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var guardHouse = world.Registry!.Get(BaseKinds.Building, "guardHouse");
        Assert.True(world.Execute(new PlaceBuilding(guardHouse.OriginalId!.Value, 52, 56), 0).Accepted);
        Assert.True(world.Execute(new StartStreet(52, 55, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(46, 55), 0).Accepted);
        var site = village.BuildingAt(new MapPos(52, 56))!;
        var events = new List<(int Tick, SimEvent Event)>();
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                foreach (var e in world.TakeEvents()) events.Add((world.Tick, e));
            }
        }
        Run(1500);
        Assert.False(site.UnderConstruction);
        Assert.True(site.TerritoryActive);
        Assert.Equal(2, site.Military.Garrison.Count);
        Assert.All(site.Military.Garrison, id => Assert.True(military.IsPresentInBuilding(military.SoldierById(id)!, true)));
        int completed = events.First(e => e.Event is BuildingCompleted c && c.Id == site.Id).Tick;
        int occupied = events.First(e => e.Event is GarrisonChanged { FlagSoldiers: 1 } g && g.Building == site.Id).Tick;
        output.WriteLine($"completed at {completed}, first soldier present at {occupied}");

        var enemyCastle = village.Buildings.First(b => b.Owner == 1);
        Assert.Equal(0, military.AttackDispatch.AttackTargetState(enemyCastle));
        Assert.True(world.Execute(new StartAttack(enemyCastle.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(military.Fights);
        Assert.Single(fight.Sides[0].Soldiers);                 // trunc(trunc(2 × 20/24) × 1 + 0.5) = 1
        Assert.Equal(10, fight.StartCountdown);
        Run(1200);
        Assert.Contains(events, e => e.Event is MessagePosted { MessageKey: "!attack failed", Player: 0 });
        Assert.Contains(events, e => e.Event is StrikeLanded);
        Assert.Empty(military.Fights);
        output.WriteLine($"first strike at {events.First(e => e.Event is StrikeLanded).Tick}, attack failed at " +
                         $"{events.First(e => e.Event is MessagePosted { MessageKey: "!attack failed" }).Tick}");
    }

    /// <summary>
    /// <c>Fight::ReleaseTargetBuilding</c> S 00571720 from <c>Military::dtor</c> S 005606f0: the target building, still reached
    /// through the fight's target reference, gives the phase Fighting (<c>GetPhase</c> S 005708a0); with an engageable defender
    /// left the fight ends after <c>actionsInFightDelayTime / 10</c>, and the target is cleared.
    /// </summary>
    [Fact]
    public void RemovingTheTargetDuringTheFightStartsTheEnding()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var guardHouse = world.Registry!.Get(BaseKinds.Building, "guardHouse");
        Assert.True(world.Execute(new PlaceBuilding(guardHouse.OriginalId!.Value, 52, 56), 0).Accepted);
        Assert.True(world.Execute(new StartStreet(52, 55, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(46, 55), 0).Accepted);
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                world.TakeEvents();
            }
        }
        Run(1500);
        var enemyCastle = village.Buildings.First(b => b.Owner == 1);
        Assert.True(world.Execute(new StartAttack(enemyCastle.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(military.Fights);
        bool Engageable() => fight.Sides[1].Soldiers.Any(id => military.SoldierById(id) is { } s && !s.FightState.LeftFight);
        for (int t = 0; t < 400 && !(military.FightController.PhaseOf(fight) == FightPhase.Fighting && Engageable()); t++) Run(1);
        Assert.Equal(FightPhase.Fighting, military.FightController.PhaseOf(fight));
        Assert.True(Engageable());
        Assert.False(fight.Ending);
        output.WriteLine($"fighting at tick {world.Tick}, defenders {fight.Sides[1].Soldiers.Count}");

        village.RemoveBuilding(enemyCastle, false);
        Assert.True(fight.Ending);
        Assert.Equal(military.Config.ActionsInFightDelayTime / 10, fight.EndCountdown);
        Assert.False(fight.Target.IsValid);
    }
}
