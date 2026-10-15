using Core.Game.Defs;
using Sadk.Engine.Lua;

namespace Core.Game.Properties;

/// <summary>
/// <c>rm_*</c> (remains), <c>dd_*</c> (doodads), <c>dp_*</c> (deposits), <c>pa_*</c> (patterns) (properties-data.md §2.6).
/// </summary>
public partial class PropertiesLibrary
{
    RemainsDef Remains(LuaArgs a) => Rec<RemainsDef>(BaseKinds.Remains, a);

    /// <summary>
    /// S 0054fa80: an inline table; a second create of an id keeps the record (§3.1 item 2).
    /// </summary>
    [LuaFunction("rm_create", Class = BindingClass.Data)]
    public LuaResult RmCreate(LuaArgs a) => Create<RemainsDef>("rm_create", BaseKinds.Remains, a, replace: false);

    /// <summary>
    /// <c>rm_createNamed(name)</c>: <c>rm_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("rm_createNamed", Class = BindingClass.Data)]
    public LuaResult RmCreateNamed(LuaArgs a) => CreateNamed<RemainsDef>("rm_createNamed", BaseKinds.Remains, a, replace: false);

    /// <summary>
    /// S 0054fb80.
    /// </summary>
    [LuaFunction("rm_setName", Class = BindingClass.Data)]
    public LuaResult RmSetName(LuaArgs a)
    {
        Remains(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054fc50.
    /// </summary>
    [LuaFunction("rm_setGfxName", Class = BindingClass.Data)]
    public LuaResult RmSetGfxName(LuaArgs a)
    {
        Remains(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054fd20.
    /// </summary>
    [LuaFunction("rm_setBurningTime", Class = BindingClass.Data)]
    public LuaResult RmSetBurningTime(LuaArgs a)
    {
        Remains(a).BurningTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054fd70; the shipped calls are commented out.
    /// </summary>
    [LuaFunction("rm_setDoodadAfterFinished", Class = BindingClass.Data)]
    public LuaResult RmSetDoodadAfterFinished(LuaArgs a)
    {
        Remains(a).DoodadAfterFinished = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 1);
        return Nothing;
    }

    // ---- doodads ----

    DoodadDef Doodad(LuaArgs a) => Rec<DoodadDef>(BaseKinds.Doodad, a);

    /// <summary>
    /// S 0054fe10: an inline table; a second create of an id keeps the record and its values (§3.1 item 2).
    /// </summary>
    [LuaFunction("dd_create", Class = BindingClass.Data)]
    public LuaResult DdCreate(LuaArgs a) => Create<DoodadDef>("dd_create", BaseKinds.Doodad, a, replace: false);

    /// <summary>
    /// <c>dd_createNamed(name)</c>: <c>dd_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("dd_createNamed", Class = BindingClass.Data)]
    public LuaResult DdCreateNamed(LuaArgs a) => CreateNamed<DoodadDef>("dd_createNamed", BaseKinds.Doodad, a, replace: false);

    /// <summary>
    /// S 0054fdc0.
    /// </summary>
    [LuaFunction("dd_setBlocking", Class = BindingClass.Data)]
    public LuaResult DdSetBlocking(LuaArgs a)
    {
        Doodad(a).Blocking = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ff10.
    /// </summary>
    [LuaFunction("dd_setName", Class = BindingClass.Data)]
    public LuaResult DdSetName(LuaArgs a)
    {
        Doodad(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ffe0.
    /// </summary>
    [LuaFunction("dd_setGfxName", Class = BindingClass.Data)]
    public LuaResult DdSetGfxName(LuaArgs a)
    {
        Doodad(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550100.
    /// </summary>
    [LuaFunction("dd_setLifeTime", Class = BindingClass.Data)]
    public LuaResult DdSetLifeTime(LuaArgs a)
    {
        Doodad(a).LifeTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 005500b0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("dd_setOnWater", Class = BindingClass.Data)]
    public LuaResult DdSetOnWater(LuaArgs a)
    {
        Doodad(a).OnWater = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550150.
    /// </summary>
    [LuaFunction("dd_setDeleteByStreet", Class = BindingClass.Data)]
    public LuaResult DdSetDeleteByStreet(LuaArgs a)
    {
        Doodad(a).DeleteByStreet = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 005501a0.
    /// </summary>
    [LuaFunction("dd_setType", Class = BindingClass.Data)]
    public LuaResult DdSetType(LuaArgs a)
    {
        Doodad(a).Type = (DoodadType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 005501f0: <c>(d)</c>, always writes 1 and ignores further arguments.
    /// </summary>
    [LuaFunction("dd_setIndestructable", Class = BindingClass.Data)]
    public LuaResult DdSetIndestructable(LuaArgs a)
    {
        Doodad(a).Indestructible = true;
        return Nothing;
    }

    // ---- deposits ----

    DepositDef Deposit(LuaArgs a) => Rec<DepositDef>(BaseKinds.Deposit, a);

    /// <summary>
    /// S 0054e150; <c>Properties_CreateDepositProperty</c> S 005499d0.
    /// </summary>
    [LuaFunction("dp_create", Class = BindingClass.Data)]
    public LuaResult DpCreate(LuaArgs a) => Create<DepositDef>("dp_create", BaseKinds.Deposit, a, replace: true);

    /// <summary>
    /// <c>dp_createNamed(name)</c>: <c>dp_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("dp_createNamed", Class = BindingClass.Data)]
    public LuaResult DpCreateNamed(LuaArgs a) => CreateNamed<DepositDef>("dp_createNamed", BaseKinds.Deposit, a, replace: true);

    /// <summary>
    /// S 0054dc60.
    /// </summary>
    [LuaFunction("dp_setNeedForPlantablePattern", Class = BindingClass.Data)]
    public LuaResult DpSetNeedForPlantablePattern(LuaArgs a)
    {
        Deposit(a).NeedForPlantablePattern = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dcb0.
    /// </summary>
    [LuaFunction("dp_setLifeTime", Class = BindingClass.Data)]
    public LuaResult DpSetLifeTime(LuaArgs a)
    {
        Deposit(a).LifeTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dd00: plain append.
    /// </summary>
    [LuaFunction("dp_addUndergroundPattern", Class = BindingClass.Data)]
    public LuaResult DpAddUndergroundPattern(LuaArgs a)
    {
        Deposit(a).UndergroundPatterns.Add(RefArg<PatternDef>(BaseKinds.Pattern, a, 1));
        return Nothing;
    }

    /// <summary>
    /// S 0054dd50.
    /// </summary>
    [LuaFunction("dp_setName", Class = BindingClass.Data)]
    public LuaResult DpSetName(LuaArgs a)
    {
        Deposit(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054df10: <c>(d, name, 0)</c>; the third argument is not read.
    /// </summary>
    [LuaFunction("dp_setGfxName", Class = BindingClass.Data)]
    public LuaResult DpSetGfxName(LuaArgs a)
    {
        Deposit(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dfe0.
    /// </summary>
    [LuaFunction("dp_setGood", Class = BindingClass.Data)]
    public LuaResult DpSetGood(LuaArgs a)
    {
        Deposit(a).Good = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dec0.
    /// </summary>
    [LuaFunction("dp_nextDeposit", Class = BindingClass.Data)]
    public LuaResult DpNextDeposit(LuaArgs a)
    {
        Deposit(a).NextDeposit = OptRefArg<DepositDef>(BaseKinds.Deposit, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e0b0.
    /// </summary>
    [LuaFunction("dp_setRandomFinePosOffsetState", Class = BindingClass.Data)]
    public LuaResult DpSetRandomFinePosOffsetState(LuaArgs a)
    {
        Deposit(a).RandomFinePosOffsetState = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e100.
    /// </summary>
    [LuaFunction("dp_setElevationSize", Class = BindingClass.Data)]
    public LuaResult DpSetElevationSize(LuaArgs a)
    {
        Deposit(a).ElevationSize = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e030: single precision.
    /// </summary>
    [LuaFunction("dp_setGrowingSpeed", Class = BindingClass.Data)]
    public LuaResult DpSetGrowingSpeed(LuaArgs a)
    {
        Deposit(a).GrowingSpeed = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054e070.
    /// </summary>
    [LuaFunction("dp_setGrowingStartSize", Class = BindingClass.Data)]
    public LuaResult DpSetGrowingStartSize(LuaArgs a)
    {
        Deposit(a).GrowingStartSize = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054de20.
    /// </summary>
    [LuaFunction("dp_setBlocking", Class = BindingClass.Data)]
    public LuaResult DpSetBlocking(LuaArgs a)
    {
        Deposit(a).Blocking = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054de70; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("dp_setDoodadAfterDestruction", Class = BindingClass.Data)]
    public LuaResult DpSetDoodadAfterDestruction(LuaArgs a)
    {
        Deposit(a).DoodadAfterDestruction = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dc10: plain append.
    /// </summary>
    [LuaFunction("dp_addTreeType", Class = BindingClass.Data)]
    public LuaResult DpAddTreeType(LuaArgs a)
    {
        Deposit(a).TreeTypes.Add(a.Int(1));
        return Nothing;
    }

    // ---- patterns ----

    PatternDef Pattern(LuaArgs a) => Rec<PatternDef>(BaseKinds.Pattern, a);

    /// <summary>
    /// S 0054eef0: <c>(p, r, g, b)</c>, alpha 255; each component stored as a byte.
    /// </summary>
    [LuaFunction("pa_setMiniMapColor", Class = BindingClass.Data)]
    public LuaResult PaSetMiniMapColor(LuaArgs a)
    {
        Pattern(a).MiniMapColor = new Rgba(unchecked((byte)a.Int(1)), unchecked((byte)a.Int(2)), unchecked((byte)a.Int(3)), 255);
        return Nothing;
    }

    /// <summary>
    /// S 0054eca0.
    /// </summary>
    [LuaFunction("pa_setName", Class = BindingClass.Data)]
    public LuaResult PaSetName(LuaArgs a)
    {
        Pattern(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f050.
    /// </summary>
    [LuaFunction("pa_setGfxName", Class = BindingClass.Data)]
    public LuaResult PaSetGfxName(LuaArgs a)
    {
        Pattern(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ef60; <c>Properties_CreatePatternProperty</c> S 00549ad0: over an existing id a new record replaces the old
    /// one and every value set before is lost (data-loading.md §1).
    /// </summary>
    [LuaFunction("pa_create", Class = BindingClass.Data)]
    public LuaResult PaCreate(LuaArgs a) => Create<PatternDef>("pa_create", BaseKinds.Pattern, a, replace: true);

    /// <summary>
    /// <c>pa_createNamed(name)</c>: <c>pa_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("pa_createNamed", Class = BindingClass.Data)]
    public LuaResult PaCreateNamed(LuaArgs a) => CreateNamed<PatternDef>("pa_createNamed", BaseKinds.Pattern, a, replace: true);

    /// <summary>
    /// S 0054edb0.
    /// </summary>
    [LuaFunction("pa_setBlocked", Class = BindingClass.Data)]
    public LuaResult PaSetBlocked(LuaArgs a)
    {
        Pattern(a).Blocked = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054edf0.
    /// </summary>
    [LuaFunction("pa_setTreeType", Class = BindingClass.Data)]
    public LuaResult PaSetTreeType(LuaArgs a)
    {
        Pattern(a).TreeType = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ee70.
    /// </summary>
    [LuaFunction("pa_setForMining", Class = BindingClass.Data)]
    public LuaResult PaSetForMining(LuaArgs a)
    {
        Pattern(a).ForMining = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054eeb0.
    /// </summary>
    [LuaFunction("pa_setForBuilding", Class = BindingClass.Data)]
    public LuaResult PaSetForBuilding(LuaArgs a)
    {
        Pattern(a).ForBuilding = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ee30.
    /// </summary>
    [LuaFunction("pa_setForShip", Class = BindingClass.Data)]
    public LuaResult PaSetForShip(LuaArgs a)
    {
        Pattern(a).ForShip = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ed70.
    /// </summary>
    [LuaFunction("pa_setForPlanting", Class = BindingClass.Data)]
    public LuaResult PaSetForPlanting(LuaArgs a)
    {
        Pattern(a).ForPlanting = a.Bool(1);
        return Nothing;
    }
}
