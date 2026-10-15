using Sadk.Engine.Content;

namespace Sadk.Tests.Base;

/// <summary>
/// The ctor defaults of properties-data.md §2 (every record relies on them for the keys its script does not set, §9).
/// </summary>
public sealed class DefaultsTests
{
    [Fact]
    public void Building()
    {
        var b = new BuildingDef();
        Assert.Equal(("unknown", "unknown", 1, false, false, 0), (b.Name, b.GfxName, b.Size, b.Spawn, b.Depot, b.Health));
        var p = b.Production;
        Assert.Equal(new GoodAmount(null, 0), p.Product);
        Assert.Equal(new GoodAmount(null, 0), p.SecondProduct);
        Assert.Equal((BuildingWorkingMode.Producing, 4, 1, -1, 0f, 0, -1.0f, true), (p.WorkingMode, p.WorkingRadius, p.WorkerLimit,
            p.StockLimit, p.ProductionTime, p.RestTime, p.ArrangementValue, p.Productivity));
        Assert.Null(p.Worker);
        Assert.Null(p.ProducedSettler);
        Assert.Equal(500, b.Construction.ConstructionTime);
        Assert.Equal((0, 20), (b.Ai.Threat, b.Ai.Score));
        Assert.Equal((0, 0, 0, 0, false), (b.Military.TerritoryRange, b.Military.SoldierLimit, b.Military.ExploreRadius,
            b.Military.CatapultDamage, b.Military.Casern));
        Assert.Null(b.Remains);
    }

    [Fact]
    public void Good()
    {
        var g = new GoodDef();
        Assert.Equal((GoodType.Ware, "unknown", "?", 1.0f, SettlerType.None), (g.Type, g.Name, g.ShortName, g.Value, g.SettlerType));
        var s = g.Soldier;
        Assert.Equal((SoldierType.Sword, 0, 0, 17, 6, ProjectileType.None), (s.SoldierType, s.HitDamage, s.Health, s.AttackTime, s.BowRange, s.ProjectileType));
        Assert.True(g.Ai.NeedsCosts);
        Assert.Equal(0, g.Ai.RandomValue);
        Assert.Empty(g.Costs);
    }

    [Fact]
    public void TribeAndMapObjects()
    {
        var t = new TribeDef();
        Assert.Equal(("Unknown", "Unknown", 0), (t.Name, t.BuildingsTextureName, t.MenuX));

        var d = new DepositDef();
        Assert.Equal((0.1f, 0.0009f, true, 1, false, -1, false), (d.GrowingStartSize, d.GrowingSpeed, d.RandomFinePosOffsetState,
            d.ElevationSize, d.Blocking, d.LifeTime, d.NeedForPlantablePattern));

        var p = new PatternDef();
        Assert.Equal(("unknown", "?", -1, new Rgba(100, 255, 60, 255)), (p.Name, p.GfxName, p.TreeType, p.MiniMapColor));

        var dd = new DoodadDef();
        Assert.Equal((-1, false, true, DoodadType.Landscape, false, false), (dd.LifeTime, dd.OnWater, dd.DeleteByStreet, dd.Type, dd.Blocking, dd.Indestructible));

        Assert.Equal(500, new RemainsDef().BurningTime);

        var a = new AnimalDef();
        Assert.Equal((-1, 3, 0.1f, true, 3.0f, true, 55, 20), (a.Range, a.MoveDistance, a.MovementSpeed, a.AvoidBuildings,
            a.IdleTimeFactor, a.Respawn, a.DyingTime, a.DisappearingTime));

        var sp = new SpawnPointTypeDef();
        Assert.Equal(("unknown", "", 3, SpawnType.None, 1), (sp.Name, sp.ParticleName, sp.Range, sp.Type, sp.Rate));

        var h = new HarbourDef();
        Assert.Equal(4, h.WaterStreetPositions.Count);
        Assert.Equal(8, h.ShipPositions.Count);
        Assert.All(h.ShipPositions, x => Assert.Equal(new Position(0, 0), x));
    }

    [Fact]
    public void SacrificeAiAndSound()
    {
        var s = new SacrificeDef();
        Assert.Equal((1, true, SacrificeCategory.Economic, 0, 1, false, SacrificeTarget.Owner), (s.Duration, s.Abortable, s.Category,
            s.ResearchDuration, s.RegenerationDelay, s.ForCampaign, s.Target));

        var ai = new AiProfileDef();
        Assert.Equal((AiMilitaryMode.Normal, 100, 100, 1, 1), (ai.MilitaryMode, ai.MaximumSmithies, ai.MaximumMints,
            ai.StartFrameProducerCount, ai.ConstructionTicker));
        Assert.True(ai.StreetOptimizing && ai.RouteOptimizing && ai.CoinArrangement && ai.WaterStreets && ai.Allocation && ai.Catapult.Enabled);
        Assert.Equal(new[] { 0.5f, 0.3f, 0.2f }, ai.Battle.BattleCalcRatio);
        Assert.Equal(new[] { 0f, 0f, 0f, 0f }, ai.Battle.Factors);
        Assert.Equal((50, 50, 0.5f), (ai.Battle.RetreatChance, ai.Battle.DestroyLostBuildingChance, ai.Battle.SwordBowRatio));
        Assert.Equal((float.MaxValue, 1), (ai.Sacrifices.StartTime, ai.Sacrifices.Limit));
        Assert.Equal((0.1f, 90, 0.1f, 0.1f, 50), (ai.Special.AttackMinFactor, ai.Special.AttackRandomValue, ai.Special.AttackBestChance,
            ai.Special.DefenseFactor, ai.Special.DefenseRandomValue));
        Assert.Equal((600f, 2f, 2f, 10f, 1f, 3000), (ai.Catapult.ConstructRating, ai.Catapult.EnemyThreatFactor,
            ai.Catapult.FriendThreatFactor, ai.Catapult.AttackFailedFactor, ai.Catapult.BuildDecreaseFactor, ai.Catapult.ConstructionTime));
        Assert.Equal((0, 0, 0, 0), (ai.AttackLimiter.Delay, ai.AttackLimiter.DelayRandom, ai.AttackLimiter.AttackCount, ai.AttackLimiter.AttackCountRandom));

        var sn = new SoundDef();
        Assert.Equal((SoundType.Sound, 255, 0, 1.0f, 1e9f, true, 10f, 1.0f, false), (sn.Type, sn.Volume, sn.Priority, sn.MinDistance3D,
            sn.MaxDistance3D, sn.Is3D, sn.Distance2D, sn.MinDistance3DScaledSquared, sn.Looping));
    }

    [Fact]
    public void SingletonBlocks()
    {
        var c = new GameConfigDef();
        Assert.Equal((0.1f, 0.1f, 10f, 10f, 10f, 10f), (c.SettlerSpeed, c.GameSpeed, c.PickupTime, c.DropTime, c.BulldozeTime, c.ConstructTime));
        Assert.Equal((3, 6, 10f, 10f, 50f, 30, 1.0f), (c.FishingDistance, c.FlagPackageLimit, c.CatapultRotationTimeFactor,
            c.CatapultFlightTimeFactor, c.SettlerDyingTime, c.HomeSearchRadius, c.BowFlightTimeFactor));
        Assert.Equal((100, 600, 600u, 3000), (c.MaxWaterStreetWaterDepth, c.SpawnPointUpdateTime, c.IdleOutsideDelay, c.ChestOwningTime));
        Assert.Null(c.BorderPattern);
        Assert.Null(c.SacrificeGood);

        var m = new MilitaryConfigDef();
        Assert.Equal((0, 100, 300, 200), (m.RegenerationRate, m.WaitForTacticTime, m.ActionsInFightDelayTime, m.HealthExchangeDistance));
        Assert.Equal(2, m.SoldierKinds.Count);
        Assert.All(m.SoldierKinds, k => Assert.Equal(5, k.Levels.Count));

        var s = new ShipConfigDef();
        Assert.Equal((1, 50f, 12, 40, 30), (s.Size, s.ConstructTime, s.StockLimit, s.WaitTime, s.SinkingTime));
        Assert.Empty(s.Speed);
    }
}
