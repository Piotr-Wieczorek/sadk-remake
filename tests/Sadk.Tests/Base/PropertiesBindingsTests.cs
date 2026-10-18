using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using static Sadk.Tests.Base.PropertiesHarness;

namespace Sadk.Tests.Base;

/// <summary>
/// The <c>properties.*</c> bindings against the original's semantics (properties-data.md §2, §3; lua.md §3.3).
/// </summary>
public sealed class PropertiesBindingsTests
{
    /// <summary>
    /// lua-surface.md §3.3: the 243 names of <c>Properties_RegisterLuaLibrary</c> S 00550e40.
    /// </summary>
    static readonly string[] OriginalFunctions =
    {
        "tp_create", "tp_setName", "tp_addGood", "tp_addJob", "tp_addBuilding", "tp_setMenuX", "tp_setBuildingsTextureName",
        "tp_addSacrifice", "tp_addAllowedSacrifice", "tp_setSecondCarrierId", "tp_setConstructionGoodId",
        "tp_addStartResources", "tp_addBonusResources", "tp_setSoldierUpgradeGoodId", "tp_setWorkerToolGoodId",
        "tp_setConstructor", "hp_setWaterStreetPosition", "hp_setShipPosition", "hp_create", "hp_setName", "hp_setGfxName",
        "ai_create", "ai_setName", "ai_setStartFrameProducerCount", "ai_setMilitaryMode", "ai_setMaximumSmithies",
        "ai_setMaximumMints", "ai_setFactor", "ai_enableStreetOptimizing", "ai_enableRouteOptimizing", "ai_enableCatapults",
        "ai_enableCoinArrangement", "ai_setBattleCalcRatio", "ai_setRetreatChance", "ai_setDestroyLostBuildingChance",
        "ai_setSwordBowRatio", "ai_setSacrificesStartTime", "ai_setSacrificesLimit", "ai_addFavoritSacrifice",
        "ai_enableWaterStreets", "ai_setSpecialAttackMinFactor", "ai_setSpecialAttackRandomValue",
        "ai_setSpecialAttackBestChance", "ai_setSpecialDefenseFactor", "ai_setSpecialDefenseRandomValue",
        "ai_setBuildCatapultDecreaseFactor", "ai_setCatapultAttackFailedFactor", "ai_setCatapultEnemyThreatFactor",
        "ai_setCatapultFriendThreatFactor", "ai_setConstructCatapultRating", "ai_setCatapultConstructionTime",
        "ai_enableAllocation", "ai_setAttackLimiterDelay", "ai_setAttackLimiterDelayRandom", "ai_setAttackLimiterAttackCount",
        "ai_setAttackLimiterAttackCountRandom", "ai_setConstructionTicker", "cfg_setSettlerSkeletonDoodad",
        "cfg_setSettlerDyingTime", "cfg_setCatapultRotationTimeFactor", "cfg_setCatapultFlightTimeFactor",
        "cfg_setBowFlightTimeFactor", "cfg_setFishingDistance", "cfg_setSettlerSpeed", "cfg_setSpawnPointUpdateTime",
        "cfg_setGameSpeed", "cfg_setBorderPattern", "cfg_setPickupTime", "cfg_setDropTime", "cfg_setBulldozeTime",
        "cfg_setFlagPackageLimit", "cfg_setConstructTime", "cfg_setMaxWaterStreetWaterDepth", "cfg_setChestDoodadId",
        "cfg_setOpenChestDoodadId", "cfg_setChestOwningTime", "cfg_setSacrificeGoodId", "sn_create", "sn_setPercussion",
        "sn_setMusicTribe", "sn_setName", "sn_addFileName", "sn_setType", "sn_setLooping", "sn_setVolume", "sn_setPriority",
        "sn_set3DMinDistance", "sn_set3DMaxDistance", "sn_set2DDistance", "sn_set3DSound", "an_create",
        "an_setAvoidBuildings", "an_setName", "an_setGfxName", "an_setRange", "an_setMoveDistance", "an_setMovementSpeed",
        "an_setIdleTimeFactor", "an_addStackGood", "an_setRespawn", "an_setDyingTime", "an_setDisappearingTime",
        "sh_setSpeed", "sh_setSize", "sh_setConstructTime", "sh_setStockLimit", "sh_setExpeditionBuilding", "sh_setWaitTime",
        "sh_setSinkingTime", "mi_setSoldierId", "mi_setRegenerationRate", "mi_setWaitForTacticTime",
        "mi_setActionsInFightDelayTime", "mi_setHealthExchangeDistance", "sp_create", "sp_setName", "sp_addUniqueId",
        "sp_setRange", "sp_setGfxName", "sp_setParticleName", "sp_setType", "sp_setRate", "gp_create", "gp_setName",
        "gp_setShortName", "gp_enableDeposits", "gp_enableFields", "gp_setType", "gp_addCost", "gp_setValue",
        "gp_setTransportPriority", "gp_setAiPriority", "gp_setPlantable", "gp_setArrangementGoodId", "gp_setGfxGoodId",
        "gp_setSettlerType", "gp_setSoldierType", "gp_setHitDamage", "gp_setHealth", "gp_setAiRandomValue",
        "gp_setBlockingChance", "gp_setArmor", "gp_setAttackWaitTime", "gp_setAttackTime", "gp_setBowRange",
        "gp_setAINoNeedForCosts", "gp_addHitTime", "gp_setProjectileType", "gp_setMiningGood", "bp_create",
        "bp_setProductionTime", "bp_setDepot", "bp_setName", "bp_setCatapult", "bp_setGfxName", "bp_setHealth",
        "bp_setWorkingRadius", "bp_setSize", "bp_setSpawn", "bp_setGoods", "bp_setSecondGoods", "bp_setConstructionTime",
        "bp_setConstructionPosition", "bp_addCost", "bp_addFrameCost", "bp_setStockLimit", "bp_setWorker",
        "bp_setWorkerLimit", "bp_setTerritoryRange", "bp_setSoldierLimit", "bp_setDoorOffsetDirection", "bp_setRemains",
        "bp_setExploreRadius", "bp_setAiScore", "bp_setAiThreat", "bp_setPlantingDeposit", "bp_setCatapultDamage",
        "bp_setRestTime", "bp_setArrangementValue", "bp_setUpgrade", "bp_setIgnoreGoodCosts", "bp_setWorkingMode",
        "bp_setCasern", "bp_setTerritoryBuilding", "bp_setProducedSettler", "bp_setArrangementLocked", "bp_setGfxBreeding",
        "bp_setIdlePosition", "bp_setNoProductivity", "rm_create", "rm_setName", "rm_setGfxName", "rm_setBurningTime",
        "rm_setDoodadAfterFinished", "dd_create", "dd_setBlocking", "dd_setName", "dd_setGfxName", "dd_setLifeTime",
        "dd_setOnWater", "dd_setDeleteByStreet", "dd_setType", "dd_setIndestructable", "dp_create",
        "dp_setNeedForPlantablePattern", "dp_setLifeTime", "dp_addUndergroundPattern", "dp_setName", "dp_setGfxName",
        "dp_setGood", "dp_nextDeposit", "dp_setRandomFinePosOffsetState", "dp_setElevationSize", "dp_setGrowingSpeed",
        "dp_setGrowingStartSize", "dp_setBlocking", "dp_setDoodadAfterDestruction", "dp_addTreeType", "pa_setMiniMapColor",
        "pa_setName", "pa_setGfxName", "pa_create", "pa_setBlocked", "pa_setTreeType", "pa_setForMining",
        "pa_setForBuilding", "pa_setForShip", "pa_setForPlanting", "sf_create", "sf_setName", "sf_setGfxName",
        "sf_setDuration", "sf_addCost", "sf_addEffect", "sf_setAbortable", "sf_setCategory", "sf_setBuffGfxName",
        "sf_setRegenerationDelay", "sf_setTarget", "sf_addBuildingDependence", "sf_setResearchDuration",
        "sf_setForCampaign", "si_addSignDoodadId",
    };

    /// <summary>
    /// properties-data.md §6 / lua-surface.md §3.3: registered but never called by the shipped scripts.
    /// </summary>
    static readonly string[] NeverCalled =
    {
        "ai_setBattleCalcRatio", "ai_setSwordBowRatio", "ai_setSpecialAttackMinFactor", "ai_setSpecialAttackRandomValue",
        "ai_setSpecialAttackBestChance", "ai_setSpecialDefenseFactor", "ai_setSpecialDefenseRandomValue",
        "cfg_setGameSpeed", "cfg_setChestOwningTime", "sn_set3DMaxDistance", "an_setIdleTimeFactor", "sp_setRange",
        "sp_setRate", "gp_setShortName", "gp_setValue", "rm_setDoodadAfterFinished", "dd_setOnWater",
        "dp_setDoodadAfterDestruction", "sf_addBuildingDependence",
    };

    /// <summary>
    /// The remake's additions to the table (lua.md §3.3): <c>X_createNamed</c> beside every <c>X_create</c>, and
    /// <c>sf_addDoubledGood</c> (the goods a sacrifice's <c>CornDoubleProduction</c> doubles, <c>DoubledGoodsDef</c>).
    /// </summary>
    static readonly string[] RemakeFunctions = OriginalFunctions.Where(f => f.EndsWith("_create")).Select(f => f + "Named")
        .Append("sf_addDoubledGood").ToArray();

    [Fact]
    public void EveryFunctionOfTheOriginalTableIsBound()
    {
        Assert.Equal(243, OriginalFunctions.Length);
        Assert.Equal(243, OriginalFunctions.Distinct().Count());
        Assert.Equal(14, RemakeFunctions.Length);
        Assert.Equal(OriginalFunctions.Concat(RemakeFunctions).Order(StringComparer.Ordinal), VocabularyReplay.FunctionNames.Order(StringComparer.Ordinal));
        Assert.Equal("properties", new PropertiesLibrary().TableName);
        Assert.Equal(224, OriginalFunctions.Except(NeverCalled).Count());
        Assert.All(typeof(PropertiesLibrary).GetMethods(), m =>
        {
            var attr = m.GetCustomAttributes(typeof(LuaFunctionAttribute), false).OfType<LuaFunctionAttribute>().SingleOrDefault();
            if (attr is not null) Assert.Equal(BindingClass.Data, attr.Class);
        });
    }

    [Theory]
    [InlineData("b0d378a3", unchecked((int)0xb0d378a3))]   // signed: bavarians is a negative key
    [InlineData("497ffda3", 0x497ffda3)]
    [InlineData("1", 1)]                                    // ai_create("1")
    [InlineData("fade0ff", 0x0fade0ff)]                     // fewer than 8 digits
    [InlineData("F6E26CB3", unchecked((int)0xf6e26cb3))]
    [InlineData("12g4", 0x12)]                              // stops at the first other character
    [InlineData("*", 0xa)]                                  // 0x2a..0x3f give their low nibble
    [InlineData("123456789", 0x23456789)]                   // only the last eight digits count
    [InlineData("", 0)]
    public void HexIdsParseLikeTheOriginal(string text, int id) => Assert.Equal(id, HexId.Parse(text));

    [Fact]
    public void HexIdsReadAtMost32Characters() =>
        Assert.Equal(0x11111111, HexId.Parse(new string('1', 32) + "2"));

    [Fact]
    public void CreateReturnsTheSignedIdAndDefinesTheRecordWithDefaults()
    {
        var h = new PropertiesHarness();
        var r = h.Call("bp_create", "f6e26cb3");
        Assert.Equal(new object?[] { (double)unchecked((int)0xf6e26cb3) }, r);
        var e = h.Registry.GetByOriginalId(BaseKinds.Building, unchecked((int)0xf6e26cb3));
        Assert.Equal("building_f6e26cb3", e.Key);
        Assert.Equal("base", e.Owner);
        var b = e.As<BuildingDef>();
        Assert.Equal(BuildingWorkingMode.Producing, b.Production.WorkingMode);
        Assert.Empty(h.Call("bp_setName", r[0], "Castle"));     // setters return nothing
        Assert.Equal("Castle", b.Name);
    }

    [Fact]
    public void ASetterOnAnIdNeverCreatedIsALuaError()
    {
        var h = new PropertiesHarness();
        var e = Assert.Throws<LuaBindingException>(() => h.Call("bp_setName", 12345, "x"));
        Assert.Contains("building", e.Message);
        // also for the inline tables, where the original silently creates a default record
        Assert.Throws<LuaBindingException>(() => h.Call("dd_setName", 5, "x"));
        Assert.Throws<LuaBindingException>(() => h.Call("sn_setName", 5, "x"));
        // a nil name where the original runs strlen(NULL)
        h.Create("castle", "bp_create", "f6e26cb3");
        Assert.Throws<LuaBindingException>(() => h.Call("bp_setName", G("castle"), null));
        Assert.Throws<LuaBindingException>(() => h.Call("bp_create", new object?[] { null }));
        // outside a data stage
        Assert.Throws<LuaBindingException>(() => new PropertiesLibrary().TpCreate(new LuaArgs(new object?[] { "1" })));
    }

    [Fact]
    public void CreateOverAnExistingIdReplacesPointerRecordsAndKeepsInlineRecords()
    {
        var h = new PropertiesHarness();
        h.Create("pattern_water", "pa_create", "fe6bd1b3");
        h.Call("pa_setBlocked", G("pattern_water"), true);
        var entry = h.Registry.Get(BaseKinds.Pattern, "pattern_water");
        var first = entry.Definition;
        h.Call("pa_create", "fe6bd1b3");
        Assert.NotSame(first, entry.Definition);
        Assert.False(entry.As<PatternDef>().Blocked);            // every earlier value is lost
        Assert.Single(h.Registry.Entries(BaseKinds.Pattern));

        h.Create("doodad_chest", "dd_create", "7a45be74");
        h.Call("dd_setLifeTime", G("doodad_chest"), 30);
        h.Call("dd_create", "7a45be74");
        Assert.Equal(30, h.Get<DoodadDef>(BaseKinds.Doodad, "doodad_chest").LifeTime);

        // the recording keeps every call; an inline table's second create replaces nothing
        Assert.Equal(new[] { false, true, false, false }, h.Db.Creates.Select(c => c.Replaced));
        Assert.Equal(new[] { "pa_create", "pa_create", "dd_create", "dd_create" }, h.Db.Creates.Select(c => c.Function));
    }

    [Fact]
    public void GlobalsNameTheEntries()
    {
        var h = new PropertiesHarness();
        h.Create("brauhaus", "bp_create", "12345678");
        Assert.True(h.Registry.TryGet(BaseKinds.Building, "brauhaus", out _));
        Assert.Empty(h.Db.Unnamed);

        // only the first global names an entry; numbers that name nothing and other values are ignored
        h.Assign("alias", h.Registry.Get(BaseKinds.Building, "brauhaus").OriginalId);
        h.Assign("SizeSmall", 7);
        h.Assign("addBaseStack", new object());
        Assert.Equal("brauhaus", h.Registry.GetByOriginalId(BaseKinds.Building, 0x12345678).Key);

        // a create no global names keeps <kind>_<hex id>
        h.Call("dd_create", "deadbeef");
        Assert.Equal("doodad_deadbeef", h.Registry.GetByOriginalId(BaseKinds.Doodad, unchecked((int)0xdeadbeef)).Key);
        Assert.Single(h.Db.Unnamed);

        // through a local first: the global assignment later still names it
        var id = h.Call("gp_create", "00000abc")[0];
        h.Call("gp_setName", id, "Yeast");
        h.Assign("yeast", id);
        Assert.Equal("Yeast", h.Get<GoodDef>(BaseKinds.Good, "yeast").Name);

        // a key that exists in the kind is a Lua error at the assignment
        h.Call("bp_create", "0000beef");
        Assert.Throws<LuaBindingException>(() => h.Assign("brauhaus", 0xbeef));
    }

    [Fact]
    public void CostListsMergeByGoodAndKeepFirstAppearanceOrder()
    {
        var h = new PropertiesHarness();
        h.Create("bread", "gp_create", "90ab8923");
        h.Create("flour", "gp_create", "e70c72d3");
        h.Create("water", "gp_create", "a9676263");
        h.Call("gp_addCost", G("bread"), G("flour"), 1);
        h.Call("gp_addCost", G("bread"), G("water"), 1);
        h.Call("gp_addCost", G("bread"), G("flour"), 2);
        h.Call("gp_addCost", G("bread"), -1, 1);          // -1 never merges
        h.Call("gp_addCost", G("bread"), -1, 1);
        var costs = h.Get<GoodDef>(BaseKinds.Good, "bread").Costs;
        Assert.Equal(new[] { "flour:3", "water:1", "-:1", "-:1" }, costs.Select(c => $"{c.Good?.Entry?.Key ?? "-"}:{c.Amount}"));

        h.Create("bavarians", "tp_create", "b0d378a3");
        h.Call("tp_addStartResources", G("bavarians"), G("water"), 5);
        h.Call("tp_addStartResources", G("bavarians"), G("water"), 5);
        Assert.Equal(10, h.Get<TribeDef>(BaseKinds.Tribe, "bavarians").StartResources.Single().Amount);

        h.Create("bakery", "bp_create", "00000001");
        h.Call("bp_addCost", G("bakery"), G("water"), 1);
        h.Call("bp_addCost", G("bakery"), G("water"), 1);
        h.Call("bp_addFrameCost", G("bakery"), G("water"), 1);
        var b = h.Get<BuildingDef>(BaseKinds.Building, "bakery");
        Assert.Equal(2, b.Construction.Cost.Single().Amount);
        Assert.Equal(1, b.Construction.FrameCost.Single().Amount);

        // plain append keeps duplicates
        h.Call("tp_addGood", G("bavarians"), G("water"));
        h.Call("tp_addGood", G("bavarians"), G("water"));
        Assert.Equal(2, h.Get<TribeDef>(BaseKinds.Tribe, "bavarians").Goods.Count);
    }

    [Fact]
    public void SacrificeCostsRegisterTheirGoodsInTheSacrificeGood()
    {
        var h = new PropertiesHarness();
        h.Create("sacrificeGood", "gp_create", "00000100");
        h.Create("water", "gp_create", "00000101");
        h.Create("food", "gp_create", "00000102");
        h.Create("bread", "gp_create", "00000103");
        h.Call("gp_setArrangementGoodId", G("bread"), G("food"));
        h.Create("sacrifice_x", "sf_create", "00000200");

        // the sacrifice good must be set first (config.lua loads before sacrifices.lua)
        Assert.Throws<LuaBindingException>(() => h.Call("sf_addCost", G("sacrifice_x"), G("water"), 1));
        h.Call("cfg_setSacrificeGoodId", G("sacrificeGood"));
        h.Call("sf_addCost", G("sacrifice_x"), G("water"), 20);
        h.Call("sf_addCost", G("sacrifice_x"), G("water"), 5);
        h.Call("sf_addCost", G("sacrifice_x"), G("bread"), 2);
        // the cost good must exist
        Assert.Throws<LuaBindingException>(() => h.Call("sf_addCost", G("sacrifice_x"), 0x999, 1));

        Assert.Equal(new[] { "water:25", "bread:2" },
            h.Get<SacrificeDef>(BaseKinds.Sacrifice, "sacrifice_x").Costs.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
        // per call {good, 1}; a good whose arrangement group is another good adds {group, 1}
        Assert.Equal(new[] { "water:2", "bread:1", "food:1" },
            h.Get<GoodDef>(BaseKinds.Good, "sacrificeGood").Costs.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
    }

    [Fact]
    public void TheSoldierTableCachesHealthAtTheCall()
    {
        var h = new PropertiesHarness();
        h.Create("bavarians", "tp_create", "b0d378a3");
        h.Create("good_soldierHalberd0", "gp_create", "00000010");
        h.Create("good_soldierHalberd2", "gp_create", "00000012");
        h.Call("gp_setHealth", G("good_soldierHalberd0"), 100);
        h.Call("gp_setHealth", G("good_soldierHalberd2"), 300);
        h.Call("mi_setSoldierId", G("bavarians"), 0, 2, G("good_soldierHalberd2"));
        h.Call("mi_setSoldierId", G("bavarians"), 0, 0, G("good_soldierHalberd0"));
        h.Call("gp_setHealth", G("good_soldierHalberd0"), 999);      // a later change does not reach the cache

        var m = h.Db.Military;
        var tribe = h.Registry.Get(BaseKinds.Tribe, "bavarians");
        var kind = m.SoldierKinds[(int)SoldierType.Sword];
        Assert.Equal("good_soldierHalberd0", kind.Levels[0].Soldier[Ref<TribeDef>.To(tribe)].Entry!.Key);
        Assert.Equal(100, kind.Levels[0].Health[Ref<TribeDef>.To(tribe)]);
        Assert.Equal(300, kind.Levels[2].Health[Ref<TribeDef>.To(tribe)]);
        Assert.Equal(2, kind.MaxLevel[Ref<TribeDef>.To(tribe)]);      // raised, never lowered
        Assert.False(m.SoldierKinds[1].MaxLevel.ContainsKey(Ref<TribeDef>.To(tribe)));

        // the good is read now, so it must exist; kind and level are checked here (the original writes anywhere)
        Assert.Throws<LuaBindingException>(() => h.Call("mi_setSoldierId", G("bavarians"), 0, 1, 0x777));
        Assert.Throws<LuaBindingException>(() => h.Call("mi_setSoldierId", G("bavarians"), 2, 0, G("good_soldierHalberd0")));
        Assert.Throws<LuaBindingException>(() => h.Call("mi_setSoldierId", G("bavarians"), 0, 5, G("good_soldierHalberd0")));
    }

    [Fact]
    public void ArgumentsConvertAsTheOriginalsHelpers()
    {
        var h = new PropertiesHarness();
        h.Create("b", "bp_create", "00000001");
        h.Create("bavarians", "tp_create", "b0d378a3");
        var b = h.Get<BuildingDef>(BaseKinds.Building, "b");

        h.Call("bp_setCatapult", G("b"), 0);              // Lua_ToBool: the number 0 is true
        Assert.True(b.Military.Catapult);
        h.Call("bp_setCatapult", G("b"), null);
        Assert.False(b.Military.Catapult);
        h.Call("bp_setSpawn", G("b"), 0);                 // reads an integer, stores != 0
        Assert.False(b.Spawn);
        h.Call("bp_setSpawn", G("b"), true);              // a boolean is no number: 0
        Assert.False(b.Spawn);
        h.Call("bp_setDepot", G("b"), 1);
        Assert.True(b.Depot);

        h.Call("bp_setWorkingRadius", G("b"), 4.9);        // float, truncated
        Assert.Equal(4, b.Production.WorkingRadius);
        h.Call("bp_setWorkerLimit", G("b"), -2.7);         // Lua_ToInt truncates toward zero
        Assert.Equal(-2, b.Production.WorkerLimit);
        h.Call("bp_setProductionTime", G("b"), 0.00075);   // stored in single precision
        Assert.Equal(0.00075f, b.Production.ProductionTime);
        h.Call("bp_setConstructionPosition", G("b"), G("bavarians"), 2, -3.7, 1.0);   // integers, as floats; grows to i + 1
        Assert.Equal(new[] { new Position(0, 0), new Position(0, 0), new Position(-3, 1) },
            b.Construction.ConstructionPositions[Ref<TribeDef>.ByKey("bavarians")]);
        h.Call("bp_setNoProductivity", G("b"));
        Assert.False(b.Production.Productivity);

        h.Create("s", "sf_create", "00000002");
        h.Call("sf_addEffect", G("s"), 1, 300, 0, 0.99);   // threshold: float, truncated
        Assert.Equal(new SacrificeEffect(SacrificeEffectType.CarrierSpeed, 300, 0, 0),
            h.Get<SacrificeDef>(BaseKinds.Sacrifice, "s").Effects.Single());

        h.Create("d", "dd_create", "00000003");
        h.Call("dd_setIndestructable", G("d"), false);     // always writes 1
        Assert.True(h.Get<DoodadDef>(BaseKinds.Doodad, "d").Indestructible);

        h.Create("an", "an_create", "00000004");
        h.Call("an_setIdleTimeFactor", G("an"), 1.5);      // max(value, 2.0)
        Assert.Equal(2.0f, h.Get<AnimalDef>(BaseKinds.Animal, "an").IdleTimeFactor);

        h.Create("snd", "sn_create", "00000005");
        h.Call("sn_setType", G("snd"), 1);                  // music clears is3D
        Assert.False(h.Get<SoundDef>(BaseKinds.Sound, "snd").Is3D);
        h.Call("sn_set3DMinDistance", G("snd"), 2);
        Assert.Equal(3600f, h.Get<SoundDef>(BaseKinds.Sound, "snd").MinDistance3DScaledSquared);

        h.Create("p", "pa_create", "00000006");
        h.Call("pa_setMiniMapColor", G("p"), 210, 200, 150);
        Assert.Equal(new Rgba(210, 200, 150, 255), h.Get<PatternDef>(BaseKinds.Pattern, "p").MiniMapColor);
    }

    [Fact]
    public void IndexedSettersRefuseWhatTheOriginalWouldWritePastItsArrays()
    {
        var h = new PropertiesHarness();
        h.Create("harbor_sw", "hp_create", "aaaa1985");
        h.Call("hp_setWaterStreetPosition", G("harbor_sw"), 0, -2, -3);
        h.Call("hp_setShipPosition", G("harbor_sw"), 0, 1, -3, -4);
        var hp = h.Get<HarbourDef>(BaseKinds.Harbour, "harbor_sw");
        Assert.Equal(new Position(-2, -3), hp.WaterStreetPositions[0]);
        Assert.Equal(new Position(-3, -4), hp.ShipPositions[1]);
        Assert.Throws<LuaBindingException>(() => h.Call("hp_setWaterStreetPosition", G("harbor_sw"), 4, 0, 0));
        Assert.Throws<LuaBindingException>(() => h.Call("hp_setShipPosition", G("harbor_sw"), 4, 0, 0, 0));

        h.Create("ai_weak", "ai_create", "1");
        h.Call("ai_setFactor", G("ai_weak"), 1, 0, 0.8);
        Assert.Equal(new[] { 0f, 0f, 0.8f, 0f }, h.Get<AiProfileDef>(BaseKinds.AiProfile, "ai_weak").Battle.Factors);
        Assert.Throws<LuaBindingException>(() => h.Call("ai_setFactor", G("ai_weak"), 2, 0, 1));
    }

    [Fact]
    public void TheSignTableKeepsEachGoodsSignsSortedByThreshold()
    {
        var h = new PropertiesHarness();
        h.Create("coal", "gp_create", "7068dcd3");
        foreach (var (name, hex) in new[] { ("empty", "1"), ("s", "2"), ("m", "3"), ("l", "4"), ("x", "5") })
            h.Create("doodad_" + name, "dd_create", hex);
        h.Call("si_addSignDoodadId", -1, 0, G("doodad_empty"));
        h.Call("si_addSignDoodadId", G("coal"), 6, G("doodad_l"));
        h.Call("si_addSignDoodadId", G("coal"), 1, G("doodad_s"));
        h.Call("si_addSignDoodadId", G("coal"), 1000, G("doodad_x"));
        h.Call("si_addSignDoodadId", G("coal"), 3, G("doodad_m"));

        var signs = h.Db.Signs;
        Assert.Equal(2, signs.Goods.Count);
        Assert.Null(signs.Goods[0].Good);
        Assert.Equal(new[] { 1, 3, 6, 1000 }, signs.Goods[1].Signs.Select(s => s.Threshold));
        h.Registry.Freeze();
        var coal = h.Get<GoodDef>(BaseKinds.Good, "coal");
        Assert.Null(signs.Lookup(coal, 0));
        Assert.Equal("doodad_s", signs.Lookup(coal, 2)!.Entry!.Key);
        Assert.Equal("doodad_l", signs.Lookup(coal, 999)!.Entry!.Key);
        Assert.Equal("doodad_x", signs.Lookup(coal, 5000)!.Entry!.Key);
        Assert.Equal("doodad_empty", signs.Lookup(null, 0)!.Entry!.Key);
    }

    [Fact]
    public void TheProducedSettlerIsAGoodOrAnAnimal()
    {
        var h = new PropertiesHarness();
        h.Create("good_oxen", "gp_create", "00000001");
        h.Create("animal_sheep", "an_create", "00000002");
        h.Create("oxenBreeding", "bp_create", "00000003");
        h.Create("sheepBreeding", "bp_create", "00000004");
        h.Call("bp_setWorkingMode", G("oxenBreeding"), 4);
        h.Call("bp_setProducedSettler", G("oxenBreeding"), G("good_oxen"));
        h.Call("bp_setWorkingMode", G("sheepBreeding"), 10);
        h.Call("bp_setProducedSettler", G("sheepBreeding"), G("animal_sheep"));
        h.Registry.Freeze();
        Assert.IsType<GoodDef>(h.Get<BuildingDef>(BaseKinds.Building, "oxenBreeding").Production.ProducedSettler!.Definition);
        Assert.IsType<AnimalDef>(h.Get<BuildingDef>(BaseKinds.Building, "sheepBreeding").Production.ProducedSettler!.Definition);

        var wrong = new PropertiesHarness();
        wrong.Create("good_oxen", "gp_create", "00000001");
        wrong.Create("sheepBreeding", "bp_create", "00000004");
        wrong.Call("bp_setWorkingMode", G("sheepBreeding"), 10);
        wrong.Call("bp_setProducedSettler", G("sheepBreeding"), G("good_oxen"));
        var e = Assert.Throws<RegistryException>(() => wrong.Registry.Freeze());
        Assert.Contains("not an animal", e.Message);
    }

    [Fact]
    public void ADanglingReferenceFailsAtTheFreezeWithItsField()
    {
        var h = new PropertiesHarness();
        h.Create("bakery", "bp_create", "00000001");
        h.Call("bp_setWorker", G("bakery"), G("good_baker"));   // a nil global: id 0
        var e = Assert.Throws<RegistryException>(() => h.Registry.Freeze());
        Assert.Contains("building 'bakery' (Production.Worker): unknown good with id 00000000", e.Errors.Single());
    }

    [Fact]
    public void AForwardReferenceByIdResolvesAtTheFreeze()
    {
        var h = new PropertiesHarness();
        h.Create("bakery", "bp_create", "00000001");
        h.Call("bp_setWorker", G("bakery"), 0x55);              // the good does not exist yet
        h.Create("good_baker", "gp_create", "00000055");
        h.Registry.Freeze();
        Assert.Equal("good_baker", h.Get<BuildingDef>(BaseKinds.Building, "bakery").Production.Worker!.Entry!.Key);
    }

    [Fact]
    public void AModsCreatesBelongToTheMod()
    {
        var h = new PropertiesHarness();
        h.Create("castle", "bp_create", "f6e26cb3");
        h.Db.Owner = "brewery-yeast";
        h.Create("yeastVat", "bp_create", "0000feed");
        Assert.Equal("base", h.Registry.Get(BaseKinds.Building, "castle").Owner);
        Assert.Equal("brewery-yeast", h.Registry.Get(BaseKinds.Building, "yeastVat").Owner);
    }

    [Fact]
    public void ATribeWithoutShipOrSoldierEntriesIsWarnedAbout()
    {
        var h = new PropertiesHarness();
        h.Create("scots", "tp_create", "497ffda3");
        h.Registry.Freeze();
        Assert.Equal(4, h.Registry.Warnings.Count);
        Assert.Contains(h.Registry.Warnings, w => w.Contains("tribe 'scots' has no ship speed"));
        Assert.Contains(h.Registry.Warnings, w => w.Contains("tribe 'scots' has no level 0 soldier of kind 1"));
    }

    [Fact]
    public void TheGoodIsItsOwnArrangementGroupAfterCreate()
    {
        var h = new PropertiesHarness();
        h.Create("bread", "gp_create", "90ab8923");
        var bread = h.Get<GoodDef>(BaseKinds.Good, "bread");
        Assert.Same(bread, bread.ArrangementGood!.Definition);
        Assert.Null(new GoodDef().ArrangementGood);               // the ctor's -1
    }
}
