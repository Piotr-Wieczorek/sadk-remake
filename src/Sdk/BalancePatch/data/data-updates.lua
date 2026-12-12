-- Barracks
for _, b in ipairs({ casernHalCross, casernClayStone, casernSwordBow }) do
    properties.bp_setProductionTime(b, 100)
    properties.bp_setRestTime(b, 50)
    end

    -- Watch towers: explore radius 16 -> 20
    properties.bp_setExploreRadius(watchTower,     20)
    properties.bp_setExploreRadius(watchTowerBav,  20)
    properties.bp_setExploreRadius(watchTowerClay, 20)

    -- Cost 1 -> 3 (bp_addCost merges, see below): add the 2 that are missing
    properties.bp_addCost(watchTower,     plank, 2)
    properties.bp_addCost(watchTowerBav,  plank, 2)
    properties.bp_addCost(watchTowerClay, clay,  2)

    -- Other nations require both a forester and a woodcutter
    properties.bp_setProductionTime (springClay, 600)
    properties.bp_setRestTime       (springClay, 100)

    -- Clay smithy and farm
    properties.bp_setRestTime(smithyClay, 55)
    properties.bp_setRestTime(farmClay, 650)

    -- Field Egypt
    properties.dp_setGrowingSpeed(field_egypt, 0.00075)

    -- Range disparity and too expensive
    properties.gp_setBowRange			(good_bowSoldierStone0, 6)
    properties.gp_addCost               (good_bowSoldierStone0,stoneScots,-1)

    -- Weakened higher tier units
    properties.gp_setHitDamage          (good_soldierHalberd1,16)
    properties.gp_setHealth             (good_soldierHalberd1,130)
    properties.gp_setAttackWaitTime     (good_soldierHalberd1,19)
    properties.gp_setHealth             (good_soldierHalberd2,180)
    properties.gp_setAttackWaitTime     (good_soldierHalberd2,19)

    properties.gp_setHealth				(good_bowSoldierCrossBow1,85)
    properties.gp_setAttackWaitTime		(good_bowSoldierCrossBow1,3)
    properties.gp_setHitDamage			(good_bowSoldierCrossBow2,19)
    properties.gp_setHealth				(good_bowSoldierCrossBow2,150)
    properties.gp_setAttackWaitTime		(good_bowSoldierCrossBow2,3)
    properties.gp_setArmor				(good_bowSoldierCrossBow2,1)

    properties.gp_setHealth				(good_bowSoldier1,130)
    properties.gp_setAttackWaitTime		(good_bowSoldier1,8)
    properties.gp_setBowRange			(good_bowSoldier1, 7)
    properties.gp_setHitDamage			(good_bowSoldier2,24)
    properties.gp_setHealth				(good_bowSoldier2,200)
    properties.gp_setAttackWaitTime		(good_bowSoldier2,8)
    properties.gp_setBowRange			(good_bowSoldier2, 8)

    properties.gp_setHealth				(good_soldierClaymore1,160)
    properties.gp_setArmor				(good_soldierClaymore1,6)
    properties.gp_setAttackWaitTime		(good_soldierClaymore1,18)
    properties.gp_setHitDamage			(good_soldierClaymore2,23)
    properties.gp_setHealth				(good_soldierClaymore2,240)
    properties.gp_setArmor				(good_soldierClaymore2,7)
    properties.gp_setAttackWaitTime		(good_soldierClaymore2,17)

    properties.gp_setHealth				(good_bowSoldierStone1,130)
    properties.gp_setAttackWaitTime		(good_bowSoldierStone1,12)

    -- Sacrifice balance changes (generated from sacrifices.lua -> sacrifices_adk.lua).
    -- sf_addCost MERGES into the existing cost, so each line adds the DIFFERENCE (negative = reduce).
    -- Costs that disappear completely are NOT here: defs/sacrifice-removals.xml deletes them (the XML runs
    -- before this file in the updates stage, so a negative line here would add a -N entry after the removal).
    -- Put this in data/data-updates.lua of the balance-patch mod.

    -- sacrifice_prodSpeedEgypt
    properties.sf_addCost(sacrifice_prodSpeedEgypt, tool, -3)  -- 5 -> 2
    properties.sf_addCost(sacrifice_prodSpeedEgypt, goatHam, 3)  -- 0 -> 3

    -- sacrifice_workerPause
    properties.sf_addCost(sacrifice_workerPause, coinScots, 1)  -- 1 -> 2
    -- EFFECT: Effect_WorkerPause 300 -> 250: see the snippet at the end of the file (sf_addEffect would ADD a second effect)

    -- sacrifice_minerStarve
    properties.sf_addCost(sacrifice_minerStarve, coinBav, 6)  -- 0 -> 6
    properties.sf_addCost(sacrifice_minerStarve, pretzel, 9)  -- 0 -> 9
    properties.sf_setDuration(sacrifice_minerStarve, 3600)  -- 6000 -> 3600

    -- sacrifice_minerStarveScot
    properties.sf_addCost(sacrifice_minerStarveScot, coinScots, 6)  -- 0 -> 6
    properties.sf_addCost(sacrifice_minerStarveScot, sheepHam, 6)  -- 0 -> 6
    properties.sf_setDuration(sacrifice_minerStarveScot, 3600)  -- 9000 -> 3600

    -- sacrifice_minerStarveEgypt
    properties.sf_addCost(sacrifice_minerStarveEgypt, cheese, -2)  -- 6 -> 4
    properties.sf_addCost(sacrifice_minerStarveEgypt, coin, 4)  -- 0 -> 4
    properties.sf_setDuration(sacrifice_minerStarveEgypt, 3600)  -- 9000 -> 3600

    -- sacrifice_nilfloodEgypt
    properties.sf_addCost(sacrifice_nilfloodEgypt, tool, -1)  -- 4 -> 3

    -- sacrifice_soldierArmorEgypt
    properties.sf_addCost(sacrifice_soldierArmorEgypt, iron, 1)  -- 3 -> 4
    properties.sf_addCost(sacrifice_soldierArmorEgypt, coin, 2)  -- 0 -> 2

    -- sacrifice_soldierArmorBav
    properties.sf_addCost(sacrifice_soldierArmorBav, ironBav, 2)  -- 2 -> 4
    properties.sf_addCost(sacrifice_soldierArmorBav, coinBav, 2)  -- 0 -> 2

    -- sacrifice_soldierHeal
    properties.sf_addCost(sacrifice_soldierHeal, pretzel, 2)  -- 3 -> 5

    -- sacrifice_soldierHealScots
    properties.sf_addCost(sacrifice_soldierHealScots, gemstonesScots, -3)  -- 6 -> 3
    properties.sf_addCost(sacrifice_soldierHealScots, bread, -3)  -- 6 -> 3

    -- sacrifice_archerHitChance  (deliberately made unusable: no map uses it)
    properties.sf_addCost(sacrifice_archerHitChance, coalBav, 90)  -- 10 -> 100
    properties.sf_addCost(sacrifice_archerHitChance, saltBav, 95)  -- 5 -> 100
    properties.sf_setResearchDuration(sacrifice_archerHitChance, 60000)  -- 9000 -> 60000

    -- sacrifice_buildingArmorScots
    properties.sf_addCost(sacrifice_buildingArmorScots, wood, 4)  -- 4 -> 8

    -- sacrifice_peaceTime
    properties.sf_addCost(sacrifice_peaceTime, saltBav, -2)  -- 10 -> 8
    properties.sf_setTarget(sacrifice_peaceTime, Target_Enemies)  -- Target_Owner -> Target_Enemies

    -- sacrifice_peaceTimeScot
    properties.sf_addCost(sacrifice_peaceTimeScot, saltScots, -2)  -- 10 -> 8
    properties.sf_setTarget(sacrifice_peaceTimeScot, Target_Enemies)  -- Target_Owner -> Target_Enemies

    -- sacrifice_peaceTimeEgypt
    properties.sf_addCost(sacrifice_peaceTimeEgypt, salt, -1)  -- 7 -> 6
    properties.sf_setTarget(sacrifice_peaceTimeEgypt, Target_Enemies)  -- Target_Owner -> Target_Enemies

    -- sacrifice_expandTerritoryBav
    properties.sf_addCost(sacrifice_expandTerritoryBav, pretzel, 1)  -- 3 -> 4

    -- sacrifice_expandTerritoryScots
    properties.sf_addCost(sacrifice_expandTerritoryScots, toolScots, -1)  -- 4 -> 3
    properties.sf_addCost(sacrifice_expandTerritoryScots, bread, 1)  -- 2 -> 3

    -- sacrifice_expandTerritory
    properties.sf_addCost(sacrifice_expandTerritory, tool, -2)  -- 5 -> 3
    properties.sf_addCost(sacrifice_expandTerritory, cornBread, 3)  -- 0 -> 3

    -- sacrifice_exploreEnemiesBav
    properties.sf_addCost(sacrifice_exploreEnemiesBav, coinBav, 2)  -- 0 -> 2

    -- sacrifice_exploreEnemiesScots
    properties.sf_addCost(sacrifice_exploreEnemiesScots, coinScots, 2)  -- 0 -> 2

    -- sacrifice_exploreEnemies
    properties.sf_addCost(sacrifice_exploreEnemies, tool, -1)  -- 3 -> 2
    properties.sf_addCost(sacrifice_exploreEnemies, coin, 2)  -- 0 -> 2

    -- sacrifice_destroyShips
    properties.sf_addCost(sacrifice_destroyShips, gemstonesBav, 1)  -- 3 -> 4
    properties.sf_addCost(sacrifice_destroyShips, coalBav, 3)  -- 5 -> 8

    -- sacrifice_destroyShipsScots
    properties.sf_addCost(sacrifice_destroyShipsScots, gemstonesScots, 1)  -- 3 -> 4
    properties.sf_addCost(sacrifice_destroyShipsScots, coalScots, 3)  -- 5 -> 8

    -- sacrifice_destroyShipsEgypt
    properties.sf_addCost(sacrifice_destroyShipsEgypt, gemstones, 1)  -- 3 -> 4
    properties.sf_addCost(sacrifice_destroyShipsEgypt, ironOre, 8)  -- 0 -> 8

    -- sacrifice_shipSpeedDown
    properties.sf_addCost(sacrifice_shipSpeedDown, iron, 2)  -- 4 -> 6

    -- ---------------------------------------------------------------
    -- sacrifice_workerPause: Effect_WorkerPause 300 -> 250 (UNTESTED GUESS: field names not verified)
    -- sf_addEffect appends, so it cannot change an existing effect. SacrificeDef.Effects is documented;
    -- the element's field names (Arg1?) and the list base (1 or 0?) are not. Try:
    --   local e = registry.get("sacrifice", "sacrifice_workerPause").Effects[1]
    --   e.Arg1 = 250
    -- Probe first (shows the value in the load error, then remove the line):
    --   error(tostring(registry.get("sacrifice", "sacrifice_workerPause").Effects[1].Arg1))

    -- Good-exchange sacrifice changes (generated: sacrifices_goodExchange.lua -> sacrifices_goodExchange_adk.lua).
    -- Costs: sf_addCost MERGES, so each line adds the DIFFERENCE (negative = reduce). No good disappears completely,
    -- so no XML removal is needed this time. Regeneration delays are plain overwrites.
    -- Add to data/data-updates.lua of the balance-patch mod.

    -- sacrifice_GE_fishBav
    properties.sf_addCost(sacrifice_GE_fishBav, water, 4)  -- 8 -> 12
    properties.sf_addCost(sacrifice_GE_fishBav, stoneBav, 1)  -- 3 -> 4

    -- sacrifice_GE_fishScots
    properties.sf_addCost(sacrifice_GE_fishScots, water, 6)  -- 6 -> 12
    properties.sf_addCost(sacrifice_GE_fishScots, stoneScots, 1)  -- 3 -> 4

    -- sacrifice_GE_fishEgypt
    properties.sf_addCost(sacrifice_GE_fishEgypt, stone, -2)  -- 6 -> 4

    -- sacrifice_GE_woodBav
    properties.sf_setRegenerationDelay(sacrifice_GE_woodBav, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_woodEgypt
    properties.sf_setRegenerationDelay(sacrifice_GE_woodEgypt, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_woodScots
    properties.sf_setRegenerationDelay(sacrifice_GE_woodScots, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_cornEgypt
    properties.sf_addCost(sacrifice_GE_cornEgypt, water, -1)  -- 5 -> 4

    -- sacrifice_GE_goldScots
    properties.sf_addCost(sacrifice_GE_goldScots,stoneScots,2) -- 8 -> 10

    -- sacrifice_GE_goldEgypt
    properties.sf_addCost(sacrifice_GE_goldEgypt, stone, -1)  -- 13 -> 12

    -- sacrifice_GE_fleshEgypt
    properties.sf_addCost(sacrifice_GE_fleshEgypt, goat, -4)  -- 12 -> 8

    -- sacrifice_GE_gemstonesBav
    properties.sf_addCost(sacrifice_GE_gemstonesBav, plank, -10)  -- 20 -> 10
    properties.sf_setRegenerationDelay(sacrifice_GE_gemstonesBav, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_gemstonesScots
    properties.sf_addCost(sacrifice_GE_gemstonesScots, plank, -10)  -- 20 -> 10
    properties.sf_setRegenerationDelay(sacrifice_GE_gemstonesScots, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_gemstonesEgypt
    properties.sf_addCost(sacrifice_GE_gemstonesEgypt, clay, -10)  -- 20 -> 10
    properties.sf_setRegenerationDelay(sacrifice_GE_gemstonesEgypt, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_stoneBav
    properties.sf_setRegenerationDelay(sacrifice_GE_stoneBav, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_stoneScots
    properties.sf_setRegenerationDelay(sacrifice_GE_stoneScots, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_stoneEgypt
    properties.sf_setRegenerationDelay(sacrifice_GE_stoneEgypt, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_clayEgypt
    properties.sf_setRegenerationDelay(sacrifice_GE_clayEgypt, 3600)  -- 5400 -> 3600

    -- sacrifice_GE_halberdBav
    properties.sf_addCost(sacrifice_GE_halberdBav, goldBav, -2)  -- 5 -> 3

    -- sacrifice_GE_bowEgypt
    properties.sf_addCost(sacrifice_GE_bowEgypt, gold, 1)  -- 3 -> 4

    -- sacrifice_GE_weissbeerBav
    properties.sf_addCost(sacrifice_GE_weissbeerBav, leather, -4)  -- 12 -> 8

    -- sacrifice_GE_milkEgypt
    properties.sf_addCost(sacrifice_GE_milkEgypt, goat, -4)  -- 12 -> 8
    properties.sf_addCost(sacrifice_GE_milkEgypt, clay, 2)  -- 2 -> 4

    -- sacrifice_GE_whiskyScots
    properties.sf_addCost(sacrifice_GE_whiskyScots, fishScots, -2)  -- 10 -> 8
    properties.sf_addCost(sacrifice_GE_whiskyScots, sheep, -2)  -- 10 -> 8

    -- sacrifice_GE_kiltScots
    properties.sf_addCost(sacrifice_GE_kiltScots, saltScots, -3)  -- 6 -> 3

    -- ---------------------------------------------------------------
    -- balance-patch / data/data-updates.lua
    --

    -- REWARD AMOUNTS of the good-exchange (GE) sacrifices: the 'rewardCount' of
    --   sf_addEffect(id, Effect_FunctionGoodExchange, rewardGood, rewardCount, 1)
    -- as written by defaultSacrificeGEProperties in the original sacrifices_goodExchange.lua.
    -- defs/sacrifice-rewards.xml has already removed each sacrifice's old good-exchange effect
    -- (the XML of a stage is read before its Lua file); it is added again here with the new count,
    -- so the effect is built by sf_addEffect itself, good reference included.
    -- Lua 5.0: no '#', no varargs.
    local TAG = "[balance-patch] "

    -- { sacrifice, rewardGood, rewardCount }   (comment: good, old -> new)
    local rewards = {
        { sacrifice_GE_fishBav, fishBav, 6 },  -- fishBav: 3 -> 6
        { sacrifice_GE_fishScots, fishScots, 12 },  -- fishScots: 3 -> 12
        { sacrifice_GE_fishEgypt, fish, 6 },  -- fish: 3 -> 6
        { sacrifice_GE_woodBav, wood, 10 },  -- wood: 11 -> 10
        { sacrifice_GE_woodEgypt, wood, 10 },  -- wood: 11 -> 10
        { sacrifice_GE_woodScots, wood, 10 },  -- wood: 9 -> 10
        { sacrifice_GE_cornBav, corn, 3 },  -- corn: 4 -> 3
        { sacrifice_GE_cornScots, corn, 3 },  -- corn: 4 -> 3
        { sacrifice_GE_cornEgypt, egyptCorn, 6 },  -- egyptCorn: 4 -> 6
        { sacrifice_GE_stoneBav, stoneBav, 10 },  -- stoneBav: 16 -> 10
        { sacrifice_GE_stoneScots, stoneScots, 10 },  -- stoneScots: 11 -> 10
        { sacrifice_GE_stoneEgypt, stone, 10 },  -- stone: 15 -> 10
        { sacrifice_GE_clayEgypt, clay, 10 },  -- clay: 8 -> 10
        { sacrifice_GE_claymoreScots, claymore, 5 },  -- claymore: 4 -> 5
        { sacrifice_GE_bowEgypt, bow, 5 },  -- bow: 7 -> 5
        { sacrifice_GE_weissbeerBav, weissbeer, 12 },  -- weissbeer: 3 -> 12
        { sacrifice_GE_milkEgypt, milk, 8 },  -- milk: 4 -> 8
        { sacrifice_GE_whiskyScots, whisky, 12 },  -- whisky: 3 -> 12
        { sacrifice_GE_kiltScots, kilt, 12 },  -- kilt: 3 -> 12
    }

    local added = 0
    for _, r in ipairs(rewards) do
        if r[1] == nil or r[2] == nil then
            print(TAG .. "reward entry skipped: an id global is not defined (sacrifice or good)")
            else
                properties.sf_addEffect(r[1], Effect_FunctionGoodExchange, r[2], r[3], 1)
                added = added + 1
                end
                end
                print(TAG .. "reward amounts: " .. added .. " effects re-added")
