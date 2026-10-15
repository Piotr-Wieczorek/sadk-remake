using Core.Game.Defs;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Core.Game.Properties;

/// <summary>
/// <c>gp_*</c>: goods, professions and soldier ranks (properties-data.md §2.4).
/// </summary>
public partial class PropertiesLibrary
{
    GoodDef Good(LuaArgs a) => Rec<GoodDef>(BaseKinds.Good, a);

    /// <summary>
    /// S 0054ea60; <c>Properties_CreateGoodProperty</c> S 00549a50 also stores the id as the good's own arrangement group
    /// (<c>GoodProperty::SetId</c> S 00554a40).
    /// </summary>
    [LuaFunction("gp_create", Class = BindingClass.Data)]
    public LuaResult GpCreate(LuaArgs a) =>
        Create<GoodDef>("gp_create", BaseKinds.Good, a, replace: true, (good, entry) => good.ArrangementGood = Ref<GoodDef>.To(entry));

    /// <summary>
    /// <c>gp_createNamed(name)</c>: <c>gp_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("gp_createNamed", Class = BindingClass.Data)]
    public LuaResult GpCreateNamed(LuaArgs a) =>
        CreateNamed<GoodDef>("gp_createNamed", BaseKinds.Good, a, replace: true, (good, entry) => good.ArrangementGood = Ref<GoodDef>.To(entry));

    /// <summary>
    /// S 0054e6d0.
    /// </summary>
    [LuaFunction("gp_setName", Class = BindingClass.Data)]
    public LuaResult GpSetName(LuaArgs a)
    {
        Good(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e7a0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("gp_setShortName", Class = BindingClass.Data)]
    public LuaResult GpSetShortName(LuaArgs a)
    {
        Good(a).ShortName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e870: reads an integer and stores <c>!= 0</c> (§3.1 item 4).
    /// </summary>
    [LuaFunction("gp_enableDeposits", Class = BindingClass.Data)]
    public LuaResult GpEnableDeposits(LuaArgs a)
    {
        Good(a).EnableDeposits = a.Int(1) != 0;
        return Nothing;
    }

    /// <summary>
    /// S 0054e8c0: reads an integer and stores <c>!= 0</c> (§3.1 item 4).
    /// </summary>
    [LuaFunction("gp_enableFields", Class = BindingClass.Data)]
    public LuaResult GpEnableFields(LuaArgs a)
    {
        Good(a).EnableFields = a.Int(1) != 0;
        return Nothing;
    }

    /// <summary>
    /// S 0054e960.
    /// </summary>
    [LuaFunction("gp_setType", Class = BindingClass.Data)]
    public LuaResult GpSetType(LuaArgs a)
    {
        Good(a).Type = (GoodType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e9b0: <c>(good, input, n)</c>, <c>GoodAmountList_AddAmount</c> (merging append, §3.2).
    /// </summary>
    [LuaFunction("gp_addCost", Class = BindingClass.Data)]
    public LuaResult GpAddCost(LuaArgs a)
    {
        Good(a).Costs.AddAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// <summary>
    /// S 0054e910; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("gp_setValue", Class = BindingClass.Data)]
    public LuaResult GpSetValue(LuaArgs a)
    {
        Good(a).Value = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e670: <c>(good, tribe, rank)</c>.
    /// </summary>
    [LuaFunction("gp_setTransportPriority", Class = BindingClass.Data)]
    public LuaResult GpSetTransportPriority(LuaArgs a)
    {
        Good(a).TransportPriority[RefArg<TribeDef>(BaseKinds.Tribe, a, 1)] = a.Int(2);
        return Nothing;
    }

    /// <summary>
    /// S 0054e610: <c>(good, tribe, weight)</c>.
    /// </summary>
    [LuaFunction("gp_setAiPriority", Class = BindingClass.Data)]
    public LuaResult GpSetAiPriority(LuaArgs a)
    {
        Good(a).Ai.Priority[RefArg<TribeDef>(BaseKinds.Tribe, a, 1)] = a.Int(2);
        return Nothing;
    }

    /// <summary>
    /// S 0054e5c0.
    /// </summary>
    [LuaFunction("gp_setPlantable", Class = BindingClass.Data)]
    public LuaResult GpSetPlantable(LuaArgs a)
    {
        Good(a).Plantable = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e580.
    /// </summary>
    [LuaFunction("gp_setArrangementGoodId", Class = BindingClass.Data)]
    public LuaResult GpSetArrangementGoodId(LuaArgs a)
    {
        Good(a).ArrangementGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e4f0.
    /// </summary>
    [LuaFunction("gp_setGfxGoodId", Class = BindingClass.Data)]
    public LuaResult GpSetGfxGoodId(LuaArgs a)
    {
        Good(a).GfxGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e4b0.
    /// </summary>
    [LuaFunction("gp_setSettlerType", Class = BindingClass.Data)]
    public LuaResult GpSetSettlerType(LuaArgs a)
    {
        Good(a).SettlerType = (SettlerType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e460.
    /// </summary>
    [LuaFunction("gp_setSoldierType", Class = BindingClass.Data)]
    public LuaResult GpSetSoldierType(LuaArgs a)
    {
        Good(a).Soldier.SoldierType = (SoldierType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ec00.
    /// </summary>
    [LuaFunction("gp_setHitDamage", Class = BindingClass.Data)]
    public LuaResult GpSetHitDamage(LuaArgs a)
    {
        Good(a).Soldier.HitDamage = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e410: <c>mi_setSoldierId</c> caches the value at its own call (§3.3).
    /// </summary>
    [LuaFunction("gp_setHealth", Class = BindingClass.Data)]
    public LuaResult GpSetHealth(LuaArgs a)
    {
        Good(a).Soldier.Health = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ec50.
    /// </summary>
    [LuaFunction("gp_setAiRandomValue", Class = BindingClass.Data)]
    public LuaResult GpSetAiRandomValue(LuaArgs a)
    {
        Good(a).Ai.RandomValue = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e320.
    /// </summary>
    [LuaFunction("gp_setBlockingChance", Class = BindingClass.Data)]
    public LuaResult GpSetBlockingChance(LuaArgs a)
    {
        Good(a).Soldier.BlockingChance = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e370.
    /// </summary>
    [LuaFunction("gp_setArmor", Class = BindingClass.Data)]
    public LuaResult GpSetArmor(LuaArgs a)
    {
        Good(a).Soldier.Armor = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e3c0.
    /// </summary>
    [LuaFunction("gp_setAttackWaitTime", Class = BindingClass.Data)]
    public LuaResult GpSetAttackWaitTime(LuaArgs a)
    {
        Good(a).Soldier.AttackWaitTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e2d0.
    /// </summary>
    [LuaFunction("gp_setAttackTime", Class = BindingClass.Data)]
    public LuaResult GpSetAttackTime(LuaArgs a)
    {
        Good(a).Soldier.AttackTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e280.
    /// </summary>
    [LuaFunction("gp_setBowRange", Class = BindingClass.Data)]
    public LuaResult GpSetBowRange(LuaArgs a)
    {
        Good(a).Soldier.BowRange = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e240: <c>(good)</c>, takes no value and clears <c>aiNeedsCosts</c>.
    /// </summary>
    [LuaFunction("gp_setAINoNeedForCosts", Class = BindingClass.Data)]
    public LuaResult GpSetAiNoNeedForCosts(LuaArgs a)
    {
        Good(a).Ai.NeedsCosts = false;
        return Nothing;
    }

    /// <summary>
    /// S 0054eba0: plain append.
    /// </summary>
    [LuaFunction("gp_addHitTime", Class = BindingClass.Data)]
    public LuaResult GpAddHitTime(LuaArgs a)
    {
        Good(a).Soldier.HitTimes.Add(a.Int(1));
        return Nothing;
    }

    /// <summary>
    /// S 0054eb50.
    /// </summary>
    [LuaFunction("gp_setProjectileType", Class = BindingClass.Data)]
    public LuaResult GpSetProjectileType(LuaArgs a)
    {
        Good(a).Soldier.ProjectileType = (ProjectileType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e530.
    /// </summary>
    [LuaFunction("gp_setMiningGood", Class = BindingClass.Data)]
    public LuaResult GpSetMiningGood(LuaArgs a)
    {
        Good(a).MiningGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }
}
