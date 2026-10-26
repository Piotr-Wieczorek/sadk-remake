using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// <c>bp_*</c>: building types (properties-data.md §2.5; village-buildings.md §6).
/// </summary>
public partial class PropertiesLibrary
{
    BuildingDef Building(LuaArgs a) => Rec<BuildingDef>(BaseKinds.Building, a);

    /// <summary>
    /// S 0054da80; <c>Properties_CreateBuildingProperty</c> S 005498d0.
    /// </summary>
    [LuaFunction("bp_create", Class = BindingClass.Data)]
    public LuaResult BpCreate(LuaArgs a) => Create<BuildingDef>("bp_create", BaseKinds.Building, a, replace: true);

    /// <summary>
    /// <c>bp_createNamed(name)</c>: <c>bp_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("bp_createNamed", Class = BindingClass.Data)]
    public LuaResult BpCreateNamed(LuaArgs a) => CreateNamed<BuildingDef>("bp_createNamed", BaseKinds.Building, a, replace: true);

    /// <summary>
    /// S 0054cf00: single precision.
    /// </summary>
    [LuaFunction("bp_setProductionTime", Class = BindingClass.Data)]
    public LuaResult BpSetProductionTime(LuaArgs a)
    {
        Building(a).Production.ProductionTime = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d320: reads an integer and stores <c>!= 0</c> (§3.1 item 4).
    /// </summary>
    [LuaFunction("bp_setDepot", Class = BindingClass.Data)]
    public LuaResult BpSetDepot(LuaArgs a)
    {
        Building(a).Depot = a.Int(1) != 0;
        return Nothing;
    }

    /// <summary>
    /// S 0054d090.
    /// </summary>
    [LuaFunction("bp_setName", Class = BindingClass.Data)]
    public LuaResult BpSetName(LuaArgs a)
    {
        Building(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d040.
    /// </summary>
    [LuaFunction("bp_setCatapult", Class = BindingClass.Data)]
    public LuaResult BpSetCatapult(LuaArgs a)
    {
        Building(a).Military.Catapult = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d160.
    /// </summary>
    [LuaFunction("bp_setGfxName", Class = BindingClass.Data)]
    public LuaResult BpSetGfxName(LuaArgs a)
    {
        Building(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d280.
    /// </summary>
    [LuaFunction("bp_setHealth", Class = BindingClass.Data)]
    public LuaResult BpSetHealth(LuaArgs a)
    {
        Building(a).Health = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d410: reads a float and truncates it (§3.1 item 4).
    /// </summary>
    [LuaFunction("bp_setWorkingRadius", Class = BindingClass.Data)]
    public LuaResult BpSetWorkingRadius(LuaArgs a)
    {
        Building(a).Production.WorkingRadius = Truncate(a.Float(1));
        return Nothing;
    }

    /// <summary>
    /// S 0054d230.
    /// </summary>
    [LuaFunction("bp_setSize", Class = BindingClass.Data)]
    public LuaResult BpSetSize(LuaArgs a)
    {
        Building(a).Size = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d2d0: reads an integer and stores <c>!= 0</c> (§3.1 item 4).
    /// </summary>
    [LuaFunction("bp_setSpawn", Class = BindingClass.Data)]
    public LuaResult BpSetSpawn(LuaArgs a)
    {
        Building(a).Spawn = a.Int(1) != 0;
        return Nothing;
    }

    /// <summary>
    /// S 0054d460: <c>(b, good, n)</c> → product slot 0.
    /// </summary>
    [LuaFunction("bp_setGoods", Class = BindingClass.Data)]
    public LuaResult BpSetGoods(LuaArgs a)
    {
        Building(a).Production.Product = new GoodAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// <summary>
    /// S 0054d4c0: <c>(b, good, n)</c> → product slot 1.
    /// </summary>
    [LuaFunction("bp_setSecondGoods", Class = BindingClass.Data)]
    public LuaResult BpSetSecondGoods(LuaArgs a)
    {
        Building(a).Production.SecondProduct = new GoodAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// <summary>
    /// S 0054d720.
    /// </summary>
    [LuaFunction("bp_setConstructionTime", Class = BindingClass.Data)]
    public LuaResult BpSetConstructionTime(LuaArgs a)
    {
        Building(a).Construction.ConstructionTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d7e0 → S 00553a50: <c>(b, tribe, i, x, y)</c>; <c>x</c>, <c>y</c> read as integers (fractions are lost) and stored as
    /// floats; the tribe's vector grows to <c>i + 1</c> with (0, 0). [deviation: crash] S 00553a50: a negative index (memory
    /// before the vector in the original) or one above 4095 (an allocation the original could not survive either) is a Lua
    /// error here.
    /// </summary>
    [LuaFunction("bp_setConstructionPosition", Class = BindingClass.Data)]
    public LuaResult BpSetConstructionPosition(LuaArgs a)
    {
        SetPosition(Building(a).Construction.ConstructionPositions, a);
        return Nothing;
    }

    /// <summary>
    /// S 0054d770 → S 00553af0: as <c>bp_setConstructionPosition</c>, for the idle spots.
    /// </summary>
    [LuaFunction("bp_setIdlePosition", Class = BindingClass.Data)]
    public LuaResult BpSetIdlePosition(LuaArgs a)
    {
        SetPosition(Building(a).Construction.IdlePositions, a);
        return Nothing;
    }

    void SetPosition(RefMap<TribeDef, DefList<Position>> map, LuaArgs a)
    {
        var list = map.GetOrAdd(RefArg<TribeDef>(BaseKinds.Tribe, a, 1), () => new DefList<Position>());
        int i = a.Int(2);
        if (i < 0 || i > 4095) throw new LuaBindingException($"properties: position index {i} outside 0..4095");
        while (list.Count <= i) list.Add(new Position(0, 0));
        list[i] = new Position(a.Int(3), a.Int(4));
    }

    /// <summary>
    /// S 0054d570 → <c>BuildingProperty::AddCostAt</c> S 00552e90 (slot 1): merging append (§3.2).
    /// </summary>
    [LuaFunction("bp_addCost", Class = BindingClass.Data)]
    public LuaResult BpAddCost(LuaArgs a)
    {
        Building(a).Construction.Cost.AddAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// <summary>
    /// S 0054d620 → <c>AddCostAt</c> S 00552e90 (slot 0): merging append (§3.2).
    /// </summary>
    [LuaFunction("bp_addFrameCost", Class = BindingClass.Data)]
    public LuaResult BpAddFrameCost(LuaArgs a)
    {
        Building(a).Construction.FrameCost.AddAmount(OptRefArg<GoodDef>(BaseKinds.Good, a, 1), a.Int(2));
        return Nothing;
    }

    /// <summary>
    /// S 0054d6d0.
    /// </summary>
    [LuaFunction("bp_setStockLimit", Class = BindingClass.Data)]
    public LuaResult BpSetStockLimit(LuaArgs a)
    {
        Building(a).Production.StockLimit = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d850.
    /// </summary>
    [LuaFunction("bp_setWorker", Class = BindingClass.Data)]
    public LuaResult BpSetWorker(LuaArgs a)
    {
        Building(a).Production.Worker = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d8a0.
    /// </summary>
    [LuaFunction("bp_setWorkerLimit", Class = BindingClass.Data)]
    public LuaResult BpSetWorkerLimit(LuaArgs a)
    {
        Building(a).Production.WorkerLimit = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d8f0.
    /// </summary>
    [LuaFunction("bp_setTerritoryRange", Class = BindingClass.Data)]
    public LuaResult BpSetTerritoryRange(LuaArgs a)
    {
        Building(a).Military.TerritoryRange = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d940.
    /// </summary>
    [LuaFunction("bp_setSoldierLimit", Class = BindingClass.Data)]
    public LuaResult BpSetSoldierLimit(LuaArgs a)
    {
        Building(a).Military.SoldierLimit = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d990: <c>(b, tribe, dir)</c>.
    /// </summary>
    [LuaFunction("bp_setDoorOffsetDirection", Class = BindingClass.Data)]
    public LuaResult BpSetDoorOffsetDirection(LuaArgs a)
    {
        Building(a).Construction.DoorOffsetDirection[RefArg<TribeDef>(BaseKinds.Tribe, a, 1)] = a.Int(2);
        return Nothing;
    }

    /// <summary>
    /// S 0054d9e0.
    /// </summary>
    [LuaFunction("bp_setRemains", Class = BindingClass.Data)]
    public LuaResult BpSetRemains(LuaArgs a)
    {
        Building(a).Remains = OptRefArg<RemainsDef>(BaseKinds.Remains, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054da30.
    /// </summary>
    [LuaFunction("bp_setExploreRadius", Class = BindingClass.Data)]
    public LuaResult BpSetExploreRadius(LuaArgs a)
    {
        Building(a).Military.ExploreRadius = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cfa0.
    /// </summary>
    [LuaFunction("bp_setAiScore", Class = BindingClass.Data)]
    public LuaResult BpSetAiScore(LuaArgs a)
    {
        Building(a).Ai.Score = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cff0.
    /// </summary>
    [LuaFunction("bp_setAiThreat", Class = BindingClass.Data)]
    public LuaResult BpSetAiThreat(LuaArgs a)
    {
        Building(a).Ai.Threat = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cf50.
    /// </summary>
    [LuaFunction("bp_setPlantingDeposit", Class = BindingClass.Data)]
    public LuaResult BpSetPlantingDeposit(LuaArgs a)
    {
        Building(a).Production.PlantingDeposit = OptRefArg<DepositDef>(BaseKinds.Deposit, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054db70.
    /// </summary>
    [LuaFunction("bp_setCatapultDamage", Class = BindingClass.Data)]
    public LuaResult BpSetCatapultDamage(LuaArgs a)
    {
        Building(a).Military.CatapultDamage = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d520.
    /// </summary>
    [LuaFunction("bp_setRestTime", Class = BindingClass.Data)]
    public LuaResult BpSetRestTime(LuaArgs a)
    {
        Building(a).Production.RestTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054dbc0.
    /// </summary>
    [LuaFunction("bp_setArrangementValue", Class = BindingClass.Data)]
    public LuaResult BpSetArrangementValue(LuaArgs a)
    {
        Building(a).Production.ArrangementValue = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ceb0.
    /// </summary>
    [LuaFunction("bp_setUpgrade", Class = BindingClass.Data)]
    public LuaResult BpSetUpgrade(LuaArgs a)
    {
        Building(a).Military.Upgrade = OptRefArg<BuildingDef>(BaseKinds.Building, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ce60.
    /// </summary>
    [LuaFunction("bp_setIgnoreGoodCosts", Class = BindingClass.Data)]
    public LuaResult BpSetIgnoreGoodCosts(LuaArgs a)
    {
        Building(a).Production.IgnoreGoodCosts = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cd30.
    /// </summary>
    [LuaFunction("bp_setWorkingMode", Class = BindingClass.Data)]
    public LuaResult BpSetWorkingMode(LuaArgs a)
    {
        Building(a).Production.WorkingMode = (BuildingWorkingMode)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d3c0.
    /// </summary>
    [LuaFunction("bp_setCasern", Class = BindingClass.Data)]
    public LuaResult BpSetCasern(LuaArgs a)
    {
        Building(a).Military.Casern = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054d370.
    /// </summary>
    [LuaFunction("bp_setTerritoryBuilding", Class = BindingClass.Data)]
    public LuaResult BpSetTerritoryBuilding(LuaArgs a)
    {
        Building(a).Military.TerritoryBuilding = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cce0: a good (mode 4) or an animal (mode 10, <c>sheepBreeding</c>) — a tagged reference, looked up in the
    /// goods first.
    /// </summary>
    [LuaFunction("bp_setProducedSettler", Class = BindingClass.Data)]
    public LuaResult BpSetProducedSettler(LuaArgs a)
    {
        var b = Building(a);
        int id = a.Int(1);
        var r = Db.Registry;
        b.Production.ProducedSettler = id == -1 ? null
            : r.TryGetByOriginalId(BaseKinds.Good, id, out var g) ? Ref.To(g)
            : r.TryGetByOriginalId(BaseKinds.Animal, id, out var an) ? Ref.To(an)
            : Ref.ById(id, BaseKinds.Good, BaseKinds.Animal);
        return Nothing;
    }

    /// <summary>
    /// S 0054cdd0.
    /// </summary>
    [LuaFunction("bp_setArrangementLocked", Class = BindingClass.Data)]
    public LuaResult BpSetArrangementLocked(LuaArgs a)
    {
        Building(a).Production.ArrangementLocked = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054cd80.
    /// </summary>
    [LuaFunction("bp_setGfxBreeding", Class = BindingClass.Data)]
    public LuaResult BpSetGfxBreeding(LuaArgs a)
    {
        Building(a).GfxBreeding = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054ce20: <c>(b)</c>, takes no value and clears <c>productivity</c>.
    /// </summary>
    [LuaFunction("bp_setNoProductivity", Class = BindingClass.Data)]
    public LuaResult BpSetNoProductivity(LuaArgs a)
    {
        Building(a).Production.Productivity = false;
        return Nothing;
    }
}
