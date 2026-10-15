using Core.Game.Defs;
using Sadk.Engine.Lua;

namespace Core.Game.Properties;

/// <summary>
/// <c>ai_*</c>: computer-player profiles (properties-data.md §2.8).
/// </summary>
public partial class PropertiesLibrary
{
    AiProfileDef Ai(LuaArgs a) => Rec<AiProfileDef>(BaseKinds.AiProfile, a);

    /// <summary>
    /// S 0054b4d0; <c>Properties_CreateAiProperty</c> S 00549bd0. <c>ai_create("1")</c> = 1.
    /// </summary>
    [LuaFunction("ai_create", Class = BindingClass.Data)]
    public LuaResult AiCreate(LuaArgs a) => Create<AiProfileDef>("ai_create", BaseKinds.AiProfile, a, replace: true);

    /// <summary>
    /// <c>ai_createNamed(name)</c>: <c>ai_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("ai_createNamed", Class = BindingClass.Data)]
    public LuaResult AiCreateNamed(LuaArgs a) => CreateNamed<AiProfileDef>("ai_createNamed", BaseKinds.AiProfile, a, replace: true);

    /// <summary>
    /// S 0054b610.
    /// </summary>
    [LuaFunction("ai_setName", Class = BindingClass.Data)]
    public LuaResult AiSetName(LuaArgs a)
    {
        Ai(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b5c0.
    /// </summary>
    [LuaFunction("ai_setStartFrameProducerCount", Class = BindingClass.Data)]
    public LuaResult AiSetStartFrameProducerCount(LuaArgs a)
    {
        Ai(a).StartFrameProducerCount = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b6e0.
    /// </summary>
    [LuaFunction("ai_setMilitaryMode", Class = BindingClass.Data)]
    public LuaResult AiSetMilitaryMode(LuaArgs a)
    {
        Ai(a).MilitaryMode = (AiMilitaryMode)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b730.
    /// </summary>
    [LuaFunction("ai_setMaximumSmithies", Class = BindingClass.Data)]
    public LuaResult AiSetMaximumSmithies(LuaArgs a)
    {
        Ai(a).MaximumSmithies = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b780.
    /// </summary>
    [LuaFunction("ai_setMaximumMints", Class = BindingClass.Data)]
    public LuaResult AiSetMaximumMints(LuaArgs a)
    {
        Ai(a).MaximumMints = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b8a0: <c>(ai, battleMode, valueOf, v)</c> → <c>factors[battleMode * 2 + valueOf]</c>; only the combined index is
    /// checked (outside 0..3 the original writes past the array).
    /// </summary>
    [LuaFunction("ai_setFactor", Class = BindingClass.Data)]
    public LuaResult AiSetFactor(LuaArgs a)
    {
        var ai = Ai(a);
        int i = unchecked(a.Int(1) * 2 + a.Int(2));
        if ((uint)i >= (uint)ai.Battle.Factors.Count) throw new LuaBindingException($"properties: ai factor {i} outside 0..3");
        ai.Battle.Factors[i] = a.Float(3);
        return Nothing;
    }

    /// <summary>
    /// S 0054b910.
    /// </summary>
    [LuaFunction("ai_enableStreetOptimizing", Class = BindingClass.Data)]
    public LuaResult AiEnableStreetOptimizing(LuaArgs a)
    {
        Ai(a).StreetOptimizing = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b960.
    /// </summary>
    [LuaFunction("ai_enableRouteOptimizing", Class = BindingClass.Data)]
    public LuaResult AiEnableRouteOptimizing(LuaArgs a)
    {
        Ai(a).RouteOptimizing = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b9b0.
    /// </summary>
    [LuaFunction("ai_enableCatapults", Class = BindingClass.Data)]
    public LuaResult AiEnableCatapults(LuaArgs a)
    {
        Ai(a).Catapult.Enabled = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bf50.
    /// </summary>
    [LuaFunction("ai_enableCoinArrangement", Class = BindingClass.Data)]
    public LuaResult AiEnableCoinArrangement(LuaArgs a)
    {
        Ai(a).CoinArrangement = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b830: <c>(ai, a, b, c)</c>; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setBattleCalcRatio", Class = BindingClass.Data)]
    public LuaResult AiSetBattleCalcRatio(LuaArgs a)
    {
        var r = Ai(a).Battle.BattleCalcRatio;
        r[0] = a.Float(1);
        r[1] = a.Float(2);
        r[2] = a.Float(3);
        return Nothing;
    }

    /// <summary>
    /// S 0054ba00.
    /// </summary>
    [LuaFunction("ai_setRetreatChance", Class = BindingClass.Data)]
    public LuaResult AiSetRetreatChance(LuaArgs a)
    {
        Ai(a).Battle.RetreatChance = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ba50.
    /// </summary>
    [LuaFunction("ai_setDestroyLostBuildingChance", Class = BindingClass.Data)]
    public LuaResult AiSetDestroyLostBuildingChance(LuaArgs a)
    {
        Ai(a).Battle.DestroyLostBuildingChance = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054baa0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSwordBowRatio", Class = BindingClass.Data)]
    public LuaResult AiSetSwordBowRatio(LuaArgs a)
    {
        Ai(a).Battle.SwordBowRatio = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054baf0.
    /// </summary>
    [LuaFunction("ai_setSacrificesStartTime", Class = BindingClass.Data)]
    public LuaResult AiSetSacrificesStartTime(LuaArgs a)
    {
        Ai(a).Sacrifices.StartTime = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bd20.
    /// </summary>
    [LuaFunction("ai_setSacrificesLimit", Class = BindingClass.Data)]
    public LuaResult AiSetSacrificesLimit(LuaArgs a)
    {
        Ai(a).Sacrifices.Limit = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054b7d0: <c>(ai, sacrifice, weight)</c>; plain append to the two parallel vectors.
    /// </summary>
    [LuaFunction("ai_addFavoritSacrifice", Class = BindingClass.Data)]
    public LuaResult AiAddFavoritSacrifice(LuaArgs a)
    {
        Ai(a).Sacrifices.Favorites.Add(new FavoriteSacrifice(RefArg<SacrificeDef>(BaseKinds.Sacrifice, a, 1), a.Int(2)));
        return Nothing;
    }

    /// <summary>
    /// S 0054bfa0.
    /// </summary>
    [LuaFunction("ai_enableWaterStreets", Class = BindingClass.Data)]
    public LuaResult AiEnableWaterStreets(LuaArgs a)
    {
        Ai(a).WaterStreets = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bff0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSpecialAttackMinFactor", Class = BindingClass.Data)]
    public LuaResult AiSetSpecialAttackMinFactor(LuaArgs a)
    {
        Ai(a).Special.AttackMinFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c040; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSpecialAttackRandomValue", Class = BindingClass.Data)]
    public LuaResult AiSetSpecialAttackRandomValue(LuaArgs a)
    {
        Ai(a).Special.AttackRandomValue = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c090; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSpecialAttackBestChance", Class = BindingClass.Data)]
    public LuaResult AiSetSpecialAttackBestChance(LuaArgs a)
    {
        Ai(a).Special.AttackBestChance = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c0e0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSpecialDefenseFactor", Class = BindingClass.Data)]
    public LuaResult AiSetSpecialDefenseFactor(LuaArgs a)
    {
        Ai(a).Special.DefenseFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c130; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("ai_setSpecialDefenseRandomValue", Class = BindingClass.Data)]
    public LuaResult AiSetSpecialDefenseRandomValue(LuaArgs a)
    {
        Ai(a).Special.DefenseRandomValue = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bd70.
    /// </summary>
    [LuaFunction("ai_setBuildCatapultDecreaseFactor", Class = BindingClass.Data)]
    public LuaResult AiSetBuildCatapultDecreaseFactor(LuaArgs a)
    {
        Ai(a).Catapult.BuildDecreaseFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bdc0.
    /// </summary>
    [LuaFunction("ai_setCatapultAttackFailedFactor", Class = BindingClass.Data)]
    public LuaResult AiSetCatapultAttackFailedFactor(LuaArgs a)
    {
        Ai(a).Catapult.AttackFailedFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054be60.
    /// </summary>
    [LuaFunction("ai_setCatapultEnemyThreatFactor", Class = BindingClass.Data)]
    public LuaResult AiSetCatapultEnemyThreatFactor(LuaArgs a)
    {
        Ai(a).Catapult.EnemyThreatFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054be10.
    /// </summary>
    [LuaFunction("ai_setCatapultFriendThreatFactor", Class = BindingClass.Data)]
    public LuaResult AiSetCatapultFriendThreatFactor(LuaArgs a)
    {
        Ai(a).Catapult.FriendThreatFactor = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054beb0.
    /// </summary>
    [LuaFunction("ai_setConstructCatapultRating", Class = BindingClass.Data)]
    public LuaResult AiSetConstructCatapultRating(LuaArgs a)
    {
        Ai(a).Catapult.ConstructRating = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bb40.
    /// </summary>
    [LuaFunction("ai_setCatapultConstructionTime", Class = BindingClass.Data)]
    public LuaResult AiSetCatapultConstructionTime(LuaArgs a)
    {
        Ai(a).Catapult.ConstructionTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bf00.
    /// </summary>
    [LuaFunction("ai_enableAllocation", Class = BindingClass.Data)]
    public LuaResult AiEnableAllocation(LuaArgs a)
    {
        Ai(a).Allocation = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bbe0.
    /// </summary>
    [LuaFunction("ai_setAttackLimiterDelay", Class = BindingClass.Data)]
    public LuaResult AiSetAttackLimiterDelay(LuaArgs a)
    {
        Ai(a).AttackLimiter.Delay = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bc30.
    /// </summary>
    [LuaFunction("ai_setAttackLimiterDelayRandom", Class = BindingClass.Data)]
    public LuaResult AiSetAttackLimiterDelayRandom(LuaArgs a)
    {
        Ai(a).AttackLimiter.DelayRandom = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bc80.
    /// </summary>
    [LuaFunction("ai_setAttackLimiterAttackCount", Class = BindingClass.Data)]
    public LuaResult AiSetAttackLimiterAttackCount(LuaArgs a)
    {
        Ai(a).AttackLimiter.AttackCount = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bcd0.
    /// </summary>
    [LuaFunction("ai_setAttackLimiterAttackCountRandom", Class = BindingClass.Data)]
    public LuaResult AiSetAttackLimiterAttackCountRandom(LuaArgs a)
    {
        Ai(a).AttackLimiter.AttackCountRandom = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054bb90.
    /// </summary>
    [LuaFunction("ai_setConstructionTicker", Class = BindingClass.Data)]
    public LuaResult AiSetConstructionTicker(LuaArgs a)
    {
        Ai(a).ConstructionTicker = a.Int(1);
        return Nothing;
    }
}
