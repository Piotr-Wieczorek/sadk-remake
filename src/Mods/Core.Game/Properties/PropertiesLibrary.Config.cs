using Core.Game.Defs;
using Sadk.Engine.Lua;

namespace Core.Game.Properties;

/// The singleton blocks (properties-data.md §2.10): `cfg_*` (`GameConfig`), `mi_*` (`MilitaryConfig`), `sh_*`
/// (`ShipConfig`) and `si_addSignDoodadId` (the sign table). They take no record id; `mi_*` and several `sh_*` take a
/// tribe first.
public partial class PropertiesLibrary
{
    GameConfigDef Cfg => Db.GameConfig;

    /// S 0054c220.
    [LuaFunction("cfg_setSettlerSkeletonDoodad", Class = BindingClass.Data)]
    public LuaResult CfgSetSettlerSkeletonDoodad(LuaArgs a)
    {
        Cfg.SettlerSkeletonDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);
        return Nothing;
    }

    /// S 0054c250.
    [LuaFunction("cfg_setSettlerDyingTime", Class = BindingClass.Data)]
    public LuaResult CfgSetSettlerDyingTime(LuaArgs a)
    {
        Cfg.SettlerDyingTime = a.Float(0);
        return Nothing;
    }

    /// S 0054c280.
    [LuaFunction("cfg_setCatapultRotationTimeFactor", Class = BindingClass.Data)]
    public LuaResult CfgSetCatapultRotationTimeFactor(LuaArgs a)
    {
        Cfg.CatapultRotationTimeFactor = a.Float(0);
        return Nothing;
    }

    /// S 0054c2d0.
    [LuaFunction("cfg_setCatapultFlightTimeFactor", Class = BindingClass.Data)]
    public LuaResult CfgSetCatapultFlightTimeFactor(LuaArgs a)
    {
        Cfg.CatapultFlightTimeFactor = a.Float(0);
        return Nothing;
    }

    /// S 0054c2b0.
    [LuaFunction("cfg_setBowFlightTimeFactor", Class = BindingClass.Data)]
    public LuaResult CfgSetBowFlightTimeFactor(LuaArgs a)
    {
        Cfg.BowFlightTimeFactor = a.Float(0);
        return Nothing;
    }

    /// S 0054c300.
    [LuaFunction("cfg_setFishingDistance", Class = BindingClass.Data)]
    public LuaResult CfgSetFishingDistance(LuaArgs a)
    {
        Cfg.FishingDistance = a.Int(0);
        return Nothing;
    }

    /// S 0054c330: rounded to single precision (`config.lua` 0.058 is not exact, §8).
    [LuaFunction("cfg_setSettlerSpeed", Class = BindingClass.Data)]
    public LuaResult CfgSetSettlerSpeed(LuaArgs a)
    {
        Cfg.SettlerSpeed = a.Float(0);
        return Nothing;
    }

    /// S 0054c360.
    [LuaFunction("cfg_setSpawnPointUpdateTime", Class = BindingClass.Data)]
    public LuaResult CfgSetSpawnPointUpdateTime(LuaArgs a)
    {
        Cfg.SpawnPointUpdateTime = a.Int(0);
        return Nothing;
    }

    /// S 0054c380; never called by the shipped scripts.
    [LuaFunction("cfg_setGameSpeed", Class = BindingClass.Data)]
    public LuaResult CfgSetGameSpeed(LuaArgs a)
    {
        Cfg.GameSpeed = a.Float(0);
        return Nothing;
    }

    /// S 0054c3b0 (called from `patterns.lua`).
    [LuaFunction("cfg_setBorderPattern", Class = BindingClass.Data)]
    public LuaResult CfgSetBorderPattern(LuaArgs a)
    {
        Cfg.BorderPattern = OptRefArg<PatternDef>(BaseKinds.Pattern, a, 0);
        return Nothing;
    }

    /// S 0054c410.
    [LuaFunction("cfg_setPickupTime", Class = BindingClass.Data)]
    public LuaResult CfgSetPickupTime(LuaArgs a)
    {
        Cfg.PickupTime = a.Float(0);
        return Nothing;
    }

    /// S 0054c440.
    [LuaFunction("cfg_setDropTime", Class = BindingClass.Data)]
    public LuaResult CfgSetDropTime(LuaArgs a)
    {
        Cfg.DropTime = a.Float(0);
        return Nothing;
    }

    /// S 0054c470.
    [LuaFunction("cfg_setBulldozeTime", Class = BindingClass.Data)]
    public LuaResult CfgSetBulldozeTime(LuaArgs a)
    {
        Cfg.BulldozeTime = a.Float(0);
        return Nothing;
    }

    /// S 0054c4a0.
    [LuaFunction("cfg_setFlagPackageLimit", Class = BindingClass.Data)]
    public LuaResult CfgSetFlagPackageLimit(LuaArgs a)
    {
        Cfg.FlagPackageLimit = a.Int(0);
        return Nothing;
    }

    /// S 0054c3e0.
    [LuaFunction("cfg_setConstructTime", Class = BindingClass.Data)]
    public LuaResult CfgSetConstructTime(LuaArgs a)
    {
        Cfg.ConstructTime = a.Float(0);
        return Nothing;
    }

    /// S 0054c200.
    [LuaFunction("cfg_setMaxWaterStreetWaterDepth", Class = BindingClass.Data)]
    public LuaResult CfgSetMaxWaterStreetWaterDepth(LuaArgs a)
    {
        Cfg.MaxWaterStreetWaterDepth = a.Int(0);
        return Nothing;
    }

    /// S 0054c1c0.
    [LuaFunction("cfg_setChestDoodadId", Class = BindingClass.Data)]
    public LuaResult CfgSetChestDoodadId(LuaArgs a)
    {
        Cfg.ChestDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);
        return Nothing;
    }

    /// S 0054c1a0.
    [LuaFunction("cfg_setOpenChestDoodadId", Class = BindingClass.Data)]
    public LuaResult CfgSetOpenChestDoodadId(LuaArgs a)
    {
        Cfg.OpenChestDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);
        return Nothing;
    }

    /// S 0054c1e0; never called by the shipped scripts.
    [LuaFunction("cfg_setChestOwningTime", Class = BindingClass.Data)]
    public LuaResult CfgSetChestOwningTime(LuaArgs a)
    {
        Cfg.ChestOwningTime = a.Int(0);
        return Nothing;
    }

    /// S 0054c180: must run before the first `sf_addCost` (§3.2; `config.lua` loads before `sacrifices.lua`).
    [LuaFunction("cfg_setSacrificeGoodId", Class = BindingClass.Data)]
    public LuaResult CfgSetSacrificeGoodId(LuaArgs a)
    {
        Cfg.SacrificeGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 0);
        return Nothing;
    }

    // ---- military ----

    /// S 0054cb60 → `MilitaryConfig::SetSoldierId` S 00554290 (§3.3): `(tribe, kind, level, good)`. The good's health
    /// is read now, so the good must exist (unchecked getter in the original). The original checks neither kind nor
    /// level (kind 0..1 and level 0..4 index member maps); outside them it is a Lua error here.
    [LuaFunction("mi_setSoldierId", Class = BindingClass.Data)]
    public LuaResult MiSetSoldierId(LuaArgs a)
    {
        var m = Db.Military;
        int kind = Index(a, 1, m.SoldierKinds.Count, "soldier kind");
        int level = Index(a, 2, m.SoldierKinds[kind].Levels.Count, "soldier level");
        var good = Db.Record<GoodDef>(BaseKinds.Good, a.Int(3));
        m.SetSoldier(RefArg<TribeDef>(BaseKinds.Tribe, a, 0), kind, level, RefArg<GoodDef>(BaseKinds.Good, a, 3), good.Soldier.Health);
        return Nothing;
    }

    /// S 0054cbf0.
    [LuaFunction("mi_setRegenerationRate", Class = BindingClass.Data)]
    public LuaResult MiSetRegenerationRate(LuaArgs a)
    {
        Db.Military.RegenerationRate = a.Int(0);
        return Nothing;
    }

    /// S 0054cc20.
    [LuaFunction("mi_setWaitForTacticTime", Class = BindingClass.Data)]
    public LuaResult MiSetWaitForTacticTime(LuaArgs a)
    {
        Db.Military.WaitForTacticTime = a.Int(0);
        return Nothing;
    }

    /// S 0054cbc0.
    [LuaFunction("mi_setActionsInFightDelayTime", Class = BindingClass.Data)]
    public LuaResult MiSetActionsInFightDelayTime(LuaArgs a)
    {
        Db.Military.ActionsInFightDelayTime = a.Int(0);
        return Nothing;
    }

    /// S 0054cc50.
    [LuaFunction("mi_setHealthExchangeDistance", Class = BindingClass.Data)]
    public LuaResult MiSetHealthExchangeDistance(LuaArgs a)
    {
        Db.Military.HealthExchangeDistance = a.Int(0);
        return Nothing;
    }

    // ---- ships ----

    /// S 0054caa0: `(tribe, v)`.
    [LuaFunction("sh_setSpeed", Class = BindingClass.Data)]
    public LuaResult ShSetSpeed(LuaArgs a)
    {
        Db.Ship.Speed[RefArg<TribeDef>(BaseKinds.Tribe, a, 0)] = a.Float(1);
        return Nothing;
    }

    /// S 0054cae0.
    [LuaFunction("sh_setSize", Class = BindingClass.Data)]
    public LuaResult ShSetSize(LuaArgs a)
    {
        Db.Ship.Size = a.Int(0);
        return Nothing;
    }

    /// S 0054cb10.
    [LuaFunction("sh_setConstructTime", Class = BindingClass.Data)]
    public LuaResult ShSetConstructTime(LuaArgs a)
    {
        Db.Ship.ConstructTime = a.Float(0);
        return Nothing;
    }

    /// S 0054ca70.
    [LuaFunction("sh_setStockLimit", Class = BindingClass.Data)]
    public LuaResult ShSetStockLimit(LuaArgs a)
    {
        Db.Ship.StockLimit = a.Int(0);
        return Nothing;
    }

    /// S 0054ca30: `(tribe, building)`.
    [LuaFunction("sh_setExpeditionBuilding", Class = BindingClass.Data)]
    public LuaResult ShSetExpeditionBuilding(LuaArgs a)
    {
        Db.Ship.ExpeditionBuilding[RefArg<TribeDef>(BaseKinds.Tribe, a, 0)] = RefArg<BuildingDef>(BaseKinds.Building, a, 1);
        return Nothing;
    }

    /// S 0054ca10.
    [LuaFunction("sh_setWaitTime", Class = BindingClass.Data)]
    public LuaResult ShSetWaitTime(LuaArgs a)
    {
        Db.Ship.WaitTime = a.Int(0);
        return Nothing;
    }

    /// S 0054cb40.
    [LuaFunction("sh_setSinkingTime", Class = BindingClass.Data)]
    public LuaResult ShSetSinkingTime(LuaArgs a)
    {
        Db.Ship.SinkingTime = a.Int(0);
        return Nothing;
    }

    // ---- signs ----

    /// S 0054cc80 → `SignDoodadTable::Add` S 005574f0: `(good, threshold, doodad)`, sorted insert by threshold; good
    /// -1 is the "nothing found" sign's key.
    [LuaFunction("si_addSignDoodadId", Class = BindingClass.Data)]
    public LuaResult SiAddSignDoodadId(LuaArgs a)
    {
        Db.Signs.Add(OptRefArg<GoodDef>(BaseKinds.Good, a, 0), a.Int(1), OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 2));
        return Nothing;
    }
}
