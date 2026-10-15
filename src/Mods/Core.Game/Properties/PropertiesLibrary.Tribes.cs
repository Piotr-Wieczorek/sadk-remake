using Core.Game.Defs;
using Sadk.Engine.Lua;

namespace Core.Game.Properties;

/// `tp_*` (tribes, properties-data.md §2.3) and `hp_*` (harbours, §2.9).
public partial class PropertiesLibrary
{
    TribeDef Tribe(LuaArgs a) => Rec<TribeDef>(BaseKinds.Tribe, a);

    /// S 0054abb0; `Properties_CreateTribeProperty` S 00549cd0.
    [LuaFunction("tp_create", Class = BindingClass.Data)]
    public LuaResult TpCreate(LuaArgs a) => Create<TribeDef>("tp_create", BaseKinds.Tribe, a, replace: true);

    /// S 0054ae30.
    [LuaFunction("tp_setName", Class = BindingClass.Data)]
    public LuaResult TpSetName(LuaArgs a)
    {
        Tribe(a).Name = a.String(1);
        return Nothing;
    }

    /// S 0054af00: plain append.
    [LuaFunction("tp_addGood", Class = BindingClass.Data)]
    public LuaResult TpAddGood(LuaArgs a)
    {
        Tribe(a).Goods.Add(RefArg<GoodDef>(BaseKinds.Good, a, 1));
        return Nothing;
    }

    /// S 0054af60: plain append.
    [LuaFunction("tp_addJob", Class = BindingClass.Data)]
    public LuaResult TpAddJob(LuaArgs a)
    {
        Tribe(a).Jobs.Add(RefArg<GoodDef>(BaseKinds.Good, a, 1));
        return Nothing;
    }

    /// S 0054afc0: plain append.
    [LuaFunction("tp_addBuilding", Class = BindingClass.Data)]
    public LuaResult TpAddBuilding(LuaArgs a)
    {
        Tribe(a).Buildings.Add(RefArg<BuildingDef>(BaseKinds.Building, a, 1));
        return Nothing;
    }

    /// S 0054b020.
    [LuaFunction("tp_setMenuX", Class = BindingClass.Data)]
    public LuaResult TpSetMenuX(LuaArgs a)
    {
        Tribe(a).MenuX = a.Int(1);
        return Nothing;
    }

    /// S 0054aae0.
    [LuaFunction("tp_setBuildingsTextureName", Class = BindingClass.Data)]
    public LuaResult TpSetBuildingsTextureName(LuaArgs a)
    {
        Tribe(a).BuildingsTextureName = a.String(1);
        return Nothing;
    }

    /// S 0054b070 → `TribeProperty::AddSacrifice` S 00556400, which looks the sacrifice up first: it must exist.
    [LuaFunction("tp_addSacrifice", Class = BindingClass.Data)]
    public LuaResult TpAddSacrifice(LuaArgs a)
    {
        var tribe = Tribe(a);
        Db.Record<SacrificeDef>(BaseKinds.Sacrifice, a.Int(1));
        tribe.Sacrifices.Add(RefArg<SacrificeDef>(BaseKinds.Sacrifice, a, 1));
        return Nothing;
    }

    /// S 0054b0c0: plain append.
    [LuaFunction("tp_addAllowedSacrifice", Class = BindingClass.Data)]
    public LuaResult TpAddAllowedSacrifice(LuaArgs a)
    {
        Tribe(a).AllowedSacrifices.Add(RefArg<SacrificeDef>(BaseKinds.Sacrifice, a, 1));
        return Nothing;
    }

    /// S 0054ad40.
    [LuaFunction("tp_setSecondCarrierId", Class = BindingClass.Data)]
    public LuaResult TpSetSecondCarrierId(LuaArgs a)
    {
        Tribe(a).SecondCarrier = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// S 0054aca0.
    [LuaFunction("tp_setConstructionGoodId", Class = BindingClass.Data)]
    public LuaResult TpSetConstructionGoodId(LuaArgs a)
    {
        Tribe(a).ConstructionGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// S 0054aa30: `GoodAmountList_AddAmount` (merging append, §3.2).
    [LuaFunction("tp_addStartResources", Class = BindingClass.Data)]
    public LuaResult TpAddStartResources(LuaArgs a)
    {
        Tribe(a).StartResources.AddAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// S 0054a980: `GoodAmountList_AddAmount` (merging append, §3.2).
    [LuaFunction("tp_addBonusResources", Class = BindingClass.Data)]
    public LuaResult TpAddBonusResources(LuaArgs a)
    {
        Tribe(a).BonusResources.AddAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// S 0054ade0.
    [LuaFunction("tp_setSoldierUpgradeGoodId", Class = BindingClass.Data)]
    public LuaResult TpSetSoldierUpgradeGoodId(LuaArgs a)
    {
        Tribe(a).SoldierUpgradeGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// S 0054ad90.
    [LuaFunction("tp_setWorkerToolGoodId", Class = BindingClass.Data)]
    public LuaResult TpSetWorkerToolGoodId(LuaArgs a)
    {
        Tribe(a).WorkerToolGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// S 0054acf0.
    [LuaFunction("tp_setConstructor", Class = BindingClass.Data)]
    public LuaResult TpSetConstructor(LuaArgs a)
    {
        Tribe(a).Constructor = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    // ---- harbours ----

    HarbourDef Harbour(LuaArgs a) => Rec<HarbourDef>(BaseKinds.Harbour, a);

    /// S 0054b120: `(h, index, x, y)`; `x`, `y` read as integers and stored as floats. The original has no bounds
    /// check; an index outside 0..3 is a Lua error here.
    [LuaFunction("hp_setWaterStreetPosition", Class = BindingClass.Data)]
    public LuaResult HpSetWaterStreetPosition(LuaArgs a)
    {
        var h = Harbour(a);
        h.WaterStreetPositions[Index(a, 1, h.WaterStreetPositions.Count, "water street position")] = new Position(a.Int(2), a.Int(3));
        return Nothing;
    }

    /// S 0054b1a0: `(h, row, col, x, y)` → `[row * 2 + col]` of eight; integers stored as floats. Only the combined
    /// index is checked (outside 0..7 the original writes past the array).
    [LuaFunction("hp_setShipPosition", Class = BindingClass.Data)]
    public LuaResult HpSetShipPosition(LuaArgs a)
    {
        var h = Harbour(a);
        int i = unchecked(a.Int(1) * 2 + a.Int(2));
        if ((uint)i >= (uint)h.ShipPositions.Count) throw new LuaBindingException($"properties: ship position {i} outside 0..7");
        h.ShipPositions[i] = new Position(a.Int(3), a.Int(4));
        return Nothing;
    }

    /// S 0054b240; `Properties_CreateHarbourProperty` S 00549c50.
    [LuaFunction("hp_create", Class = BindingClass.Data)]
    public LuaResult HpCreate(LuaArgs a) => Create<HarbourDef>("hp_create", BaseKinds.Harbour, a, replace: true);

    /// S 0054b330.
    [LuaFunction("hp_setName", Class = BindingClass.Data)]
    public LuaResult HpSetName(LuaArgs a)
    {
        Harbour(a).Name = a.String(1);
        return Nothing;
    }

    /// S 0054b400.
    [LuaFunction("hp_setGfxName", Class = BindingClass.Data)]
    public LuaResult HpSetGfxName(LuaArgs a)
    {
        Harbour(a).GfxName = a.String(1);
        return Nothing;
    }
}
