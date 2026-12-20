using System.Text;
using Core.Game.Military;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Registry
{
    using Registry = Sadk.Engine.Registry.Registry;

    /// <summary>
    /// The executable's constants as data (docs/remake/mod-api.md M1, "defaults as data"; api-19): each section holds the value the
    /// code held as a constant before, with its address in the field's doc comment; a section at the executable's values is left out of
    /// the registry checksum (<see cref="OmitWhenDefaultAttribute"/>), so the base game's checksum stays as it was, and a mod's change
    /// enters it; a mod's XML update reaches the game's reads.
    /// </summary>
    public sealed class DefaultsAsDataTests
    {
        static string Checksum(Def definition)
        {
            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.DefineKind<Def>("thing", "test");
            r.Define(definition switch { MilitaryConfigDef => BaseKinds.Config, AnimalDef => BaseKinds.Animal, AiProfileDef => BaseKinds.AiProfile, _ => "thing" },
                "t", definition,
                "test", 1);
            r.Freeze();
            return r.Checksum;
        }

        /// <summary>
        /// The old constants, value for value: <c>Garrisons.NearLimit</c> 19, <c>MediumLimit</c> 24, <c>ReleaseCooldown</c> 10,
        /// <c>UpkeepPeriod</c> 20, <c>UnconnectedPeriod</c> 600, <c>FlagSoldierCap</c> 10, the replacement's <c>max / 2</c>,
        /// <c>EnemyDistances.Period</c> 10, <c>GarrisonAllocation.Period</c> 20, <c>PathLengthCache.Lifetime</c> 111,
        /// <c>FightAssigner.ScoreHealth</c> 100, <c>ScoreDistance</c> 50, <c>ScoreInBuilding</c> 100, <c>AttackDispatch.SeaReach</c> 24,
        /// <c>SoldierJobs.StrikePauseRandom</c> 10; the gatherers' 5, 80, 10, 7, 5, 11, 4; the strays' 0x1a and 1; the buildings' 100,
        /// 10, 30; the animals' 2, 0x13, 4 and per type 4, 2, 2, 2, 4, 10, 1, 2, 100.
        /// </summary>
        [Fact]
        public void TheSectionsHoldTheExecutablesValues()
        {
            var m = new MilitaryConfigDef().Limits;
            Assert.Equal((19, 24, 10, 20, 600, 10, 2), (m.NearZone, m.MediumZone, m.ReleaseCooldown, m.UpkeepPeriod, m.UnconnectedMessagePeriod,
                m.FlagSoldierCap, m.ReplacementHealthDivisor));
            Assert.Equal((10, 20, 111), (m.EnemyDistancePeriod, m.GarrisonAllocationPeriod, m.PathLengthLifetime));
            Assert.Equal((100, 50, 100, 24, 10), (m.TargetScoreHealth, m.TargetScoreDistance, m.TargetScoreInBuilding, m.SeaReach, m.StrikePauseRandom));
            var game = new GameConfigDef();
            var g = game.Gatherers;
            Assert.Equal((5, 80.0f, 10, 7, 5, 11, 4), (g.DigSearchRadius, g.DigDuration, g.DigsPerStart, g.FoundResourceMessageDistance,
                g.FellingTtlMargin, g.PlantingCandidates, g.PlantingOverreach));
            Assert.Equal((26, 1), (game.Settlers.StrayRetries, game.Settlers.StrayDamage));
            Assert.Equal((20, 10, 200), (game.Settlers.CarrierLookPeriod, game.Settlers.CarrierRetryPeriod, game.Settlers.CarrierSwapPeriod));
            Assert.Equal(20, g.DepletedRemovalTicks);
            Assert.Equal((100, 10, 30), (game.Buildings.WorkerTickerPeriod, game.Buildings.SpawnCooldown, game.Buildings.StockKeepingPeriod));
            Assert.Equal((2, 19, 4), (game.Animals.RoamSearchesPerTick, game.Animals.BreedingBlockLimit, game.Animals.SpawnBlockLimit));
            var a = new AnimalDef().Limits;
            Assert.Equal((4, 2, 2, 2, 4, 10, 1, 2, 100), (a.MiningStepCost, a.StreetStepCost, a.OccupiedStepCost, a.FlagStepCost,
                a.BareStreetStepCost, a.BuildingStepCost, a.BuildingStepRadius, a.RoamBuildingRadius, a.RoamRetryTicks));
        }

        [Fact]
        public void ASectionAtTheExecutablesValuesLeavesTheChecksumAsItWasAndAChangeEntersIt()
        {
            var before = Checksum(new Before.ConfigDef { Speed = 3 });
            Assert.Equal(before, Checksum(new After.ConfigDef { Speed = 3 }));
            var changed = new After.ConfigDef { Speed = 3 };
            changed.Limits.Period = 21;
            Assert.NotEqual(before, Checksum(changed));
            var back = new After.ConfigDef { Speed = 3 };
            back.Limits.Period = 21;
            back.Limits.Period = 20;
            Assert.Equal(before, Checksum(back));
            // the real sections: a changed field enters, the executable's values leave it out
            var plain = Checksum(new MilitaryConfigDef());
            var upkeep = new MilitaryConfigDef();
            upkeep.Limits.UpkeepPeriod = 10;
            Assert.NotEqual(plain, Checksum(upkeep));
            var animal = new AnimalDef();
            animal.Limits.StreetStepCost = 0;
            Assert.NotEqual(Checksum(new AnimalDef()), Checksum(animal));
        }

        [Fact]
        public void AModsXmlUpdateReachesTheSections()
        {
            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.Config, BaseKinds.MilitaryConfigKey, new MilitaryConfigDef(), "core.game", null);
            r.Define(BaseKinds.Config, BaseKinds.GameConfigKey, new GameConfigDef(), "core.game", null);
            r.Define(BaseKinds.Animal, "deer", new AnimalDef(), "core.game", 0x401);
            var errors = XmlDefinitions.Apply(r, "tuning", DataSubStage.Updates, new[] { ("defs/tuning.xml", Encoding.UTF8.GetBytes("""
                <Defs>
                  <Update kind="config" key="military"><Limits NearZone="10" MediumZone="30" UpkeepPeriod="5"/></Update>
                  <Update kind="config" key="game"><Gatherers DigSearchRadius="8" DepletedRemovalTicks="5"/><Animals BreedingBlockLimit="40"/>
                    <Settlers CarrierLookPeriod="5" CarrierSwapPeriod="50"/></Update>
                  <Update kind="animal" key="deer"><Limits StreetStepCost="0" RoamRetryTicks="50"/></Update>
                </Defs>
                """)) }, _ => null).Select(d => d.Message).ToList();
            Assert.Empty(errors);
            r.Freeze();
            var limits = r.Get(BaseKinds.Config, BaseKinds.MilitaryConfigKey).As<MilitaryConfigDef>().Limits;
            Assert.Equal((10, 30, 5), (limits.NearZone, limits.MediumZone, limits.UpkeepPeriod));
            Assert.Equal(new[] { 2, 1, 1, 0 }, new[] { 9, 10, 30, 31 }.Select(d => Garrisons.Zone(limits, d)));
            var game = r.Get(BaseKinds.Config, BaseKinds.GameConfigKey).As<GameConfigDef>();
            Assert.Equal((8, 40), (game.Gatherers.DigSearchRadius, game.Animals.BreedingBlockLimit));
            Assert.Equal((5, 5, 10, 50), (game.Gatherers.DepletedRemovalTicks, game.Settlers.CarrierLookPeriod, game.Settlers.CarrierRetryPeriod,
                game.Settlers.CarrierSwapPeriod));
            var deer = r.Get(BaseKinds.Animal, "deer").As<AnimalDef>().Limits;
            Assert.Equal((0, 50, 4), (deer.StreetStepCost, deer.RoamRetryTicks, deer.MiningStepCost));
        }

        /// <summary>
        /// The computer players' periods and build-order stages, value for value as the code held them (<c>Player::Update</c>
        /// S 00582af0, <c>CellSystem::Update</c> S 0058aac0, the military system S 00585380, the construction system S 00592210, the
        /// expansion S 00590fd0, the destruction S 0058de80, <c>NeedCreation::Update</c> S 0058d370); a profile's update reaches
        /// them, a period of 0 turns the work off and a negative one is a load error.
        /// </summary>
        [Fact]
        public void TheComputerPlayersPeriodsAreTheExecutablesAndAProfileChangesThem()
        {
            var p = new AiProfileDef().Periods;
            Assert.Equal(new[] { 13, 17, 47, 647, 23, 1323, 337, 643, 67 }, new[] { p.Arrangement, p.Selection, p.NeedCreation, p.Sacrifices,
                p.ExpansionTarget, p.Conquered, p.LockSmith, p.Arrangements, p.ProductionControl });
            Assert.Equal(new[] { 37, 19, 1423, 5, 53 }, new[] { p.CellFullMarks, p.CellExpansion, p.DepotCreation, p.Validator, p.Clearing });
            Assert.Equal(new[] { 311, 53, 141, 409, 5, 141, 631, 647, 37, 3, 127, 53 }, new[] { p.MilitaryCreation, p.Allocation, p.AttackSystem,
                p.Soldiers, p.Catapults, p.CatapultProduction, p.Weapons, p.Coins, p.Upgrade, p.Casern, p.AttackWatches, p.Limiter });
            Assert.Equal(new[] { 50, 600, 7, 67, 37, 3, 673, 389, 29, 211, 41, 59 }, new[] { p.Construction, p.ConstructionBackoffReset, p.Streets,
                p.StreetOptimizer, p.RouteOptimizer, p.Forester, p.Ships, p.SacrificeSite, p.Expansion, p.ShipRoutes, p.Demolition, p.CellDemolition });
            var order = new AiProfileDef().BuildOrder;
            Assert.Equal((300f, 800f, 1200f, 600f), (order.SecondStageAfter, order.ThirdStageAfter, order.FourthStageAfter, order.RestockPeriod));
            var profile = new AiProfileDef();
            profile.Periods.Casern = 4;
            Assert.NotEqual(Checksum(new AiProfileDef()), Checksum(profile));

            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.AiProfile, "ai_strong", new AiProfileDef { Name = "strong" }, "core.game", 3);
            var errors = XmlDefinitions.Apply(r, "tuning", DataSubStage.Updates, new[] { ("defs/ai.xml", Encoding.UTF8.GetBytes("""
                <Defs>
                  <Update kind="aiProfile" key="ai_strong"><Periods Casern="0" MilitaryCreation="100"/><BuildOrder SecondStageAfter="120"/></Update>
                </Defs>
                """)) }, _ => null).Select(d => d.Message).ToList();
            Assert.Empty(errors);
            r.Freeze();
            var strong = r.Get(BaseKinds.AiProfile, "ai_strong").As<AiProfileDef>();
            Assert.Equal((0, 100, 120f, 13), (strong.Periods.Casern, strong.Periods.MilitaryCreation, strong.BuildOrder.SecondStageAfter,
                strong.Periods.Arrangement));

            var bad = new AiProfileDef();
            bad.Periods.Streets = -1;
            var r2 = new Registry();
            BaseKinds.Register(r2, "engine");
            r2.Define(BaseKinds.AiProfile, "bad", bad, "core.game", 7);
            Assert.Contains(Assert.Throws<RegistryException>(r2.Freeze).Errors, d => d.Message.Contains("Periods.Streets is -1"));
        }

        [Fact]
        public void AValueTheGameCannotUseIsALoadError()
        {
            var config = new MilitaryConfigDef();
            config.Limits.UpkeepPeriod = 0;
            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.Config, BaseKinds.MilitaryConfigKey, config, "core.game", null);
            var e = Assert.Throws<RegistryException>(r.Freeze);
            Assert.Contains(e.Errors, d => d.Message.Contains("Limits.UpkeepPeriod is 0"));
        }
    }
}

namespace Sadk.Tests.Registry.Before
{
    public class ConfigDef : Def
    {
        int speed;

        public int Speed { get => speed; set => Set(ref speed, value); }
    }
}

namespace Sadk.Tests.Registry.After
{
    public class ConfigDef : Def
    {
        int speed;

        public int Speed { get => speed; set => Set(ref speed, value); }

        [OmitWhenDefault]
        public LimitsSection Limits { get; } = new();
    }

    public class LimitsSection : DefSection
    {
        int period = 20;

        public int Period { get => period; set => Set(ref period, value); }
    }
}
