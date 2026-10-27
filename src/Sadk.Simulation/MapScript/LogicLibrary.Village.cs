using Core.Game.Map;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// logic.vi_* (lua-runtime.md §3.6 "Buildings"; read in Ghidra 2026-10-16). "The building at the cell" is the building
/// anchored on it (object layer 1, NVillage::System::FindBuildingAtOrNearest(cell, 0) S 00558890: VillageSystem.BuildingAt);
/// "finished" is both construction floats &lt;= 0 (Building.Finished). The guards run in the original's order: the cell
/// first, then the player, so a failed guard pushes no value.
/// </para>
/// </remarks>
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The building anchored on the cell owned by the player, or null.
    /// </summary>
    static Building? OwnBuildingAt(int player, MapPos cell) =>
        Sys<VillageSystem>()?.BuildingAt(cell) is { } b && b.Owner == player ? b : null;

    /// <summary>
    /// <c>logic.vi_isBuildingAtPosition(p, x, y, type)</c> S 005ae940: the building at the cell is the player's and of the type
    /// (its property id).
    /// </summary>
    [LuaFunction("vi_isBuildingAtPosition", Class = BindingClass.Query)]
    public LuaResult IsBuildingAtPosition(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        var b = OwnBuildingAt(a.Int(0), Cell(a, 1));
        return LuaResult.Of(b is not null && b.Type?.Id == a.Int(3));
    }

    /// <summary>
    /// <c>logic.vi_getBuildingPosition(p, type)</c> S 005b0860: the anchor of the first finished building of the player and type
    /// in the village's vector (creation order); no value when there is none.
    /// </summary>
    [LuaFunction("vi_getBuildingPosition", Class = BindingClass.Query)]
    public LuaResult GetBuildingPosition(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player) || Sys<VillageSystem>() is not { } village) return LuaResult.None;
        int type = a.Int(1);
        foreach (var b in village.Buildings)
            if (b.Owner == player && b.Finished && b.Type?.Id == type) return Position(b.Cell);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_getFirstBuildingPosition(p)</c> S 005b0780: the anchor of the player's first building in the vector, finished
    /// or not; no value when there is none.
    /// </summary>
    [LuaFunction("vi_getFirstBuildingPosition", Class = BindingClass.Query)]
    public LuaResult GetFirstBuildingPosition(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player) || Sys<VillageSystem>() is not { } village) return LuaResult.None;
        foreach (var b in village.Buildings)
            if (b.Owner == player) return Position(b.Cell);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_forEachBuilding(p, type, "fn")</c> S 005b14c0: the global <c>fn(x, y)</c> (<c>GameScript_CallLuaFunctionXY</c>
    /// S 005af860, the anchor as two numbers) for every finished building of the player and type, in vector order; nothing when
    /// the name is empty. The original walks the live vector with a raw iterator while the callback runs (lua-runtime.md §10
    /// item 3); the remake walks a copy and skips a building the callback removed (lua.md §5.2), the same result for the shipped
    /// callbacks, which remove nothing.
    /// </summary>
    [LuaFunction("vi_forEachBuilding", Class = BindingClass.Sim)]
    public LuaResult ForEachBuilding(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player) || Sys<VillageSystem>() is not { } village) return LuaResult.None;
        int type = a.Int(1);
        string name = a.String(2);
        if (name.Length == 0) return LuaResult.None;
        var script = Script;
        foreach (var b in village.Buildings.ToArray())
            if (village.ById(b.Id) == b && b.Owner == player && b.Finished && b.Type?.Id == type)
                script.CallIfDefined(name, (double)b.Cell.X, (double)b.Cell.Y);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_countMilitaryBuildings(p)</c> S 005b0ae0: the player's entries, finished or not, in the village's
    /// <c>territoryBuilding</c> list (<c>NVillage::System +0x3c</c>).
    /// </summary>
    [LuaFunction("vi_countMilitaryBuildings", Class = BindingClass.Query)]
    public LuaResult CountMilitaryBuildings(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player)) return LuaResult.None;
        return LuaResult.Of(Sys<VillageSystem>()?.TerritoryBuildings.Count(b => b.Owner == player) ?? 0);
    }

    /// <summary>
    /// <c>logic.vi_allBuildingsDestroyed(p)</c> S 005b0bc0: the same list has no entry of the player (despite the name, other
    /// building kinds are not looked at).
    /// </summary>
    [LuaFunction("vi_allBuildingsDestroyed", Class = BindingClass.Query)]
    public LuaResult AllBuildingsDestroyed(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player)) return LuaResult.None;
        return LuaResult.Of(!(Sys<VillageSystem>()?.TerritoryBuildings.Any(b => b.Owner == player) ?? false));
    }

    /// <summary>
    /// <c>logic.vi_isMilitaryBuildingAtContinent(p, x, y)</c> S 005aebb0 → <c>GameQuery_IsMilitaryBuildingOnContinent</c> S 00534000:
    /// an entry of the player in the <c>territoryBuilding</c> list whose territory updater is active (<c>+0xc4</c> byte <c>+8</c>,
    /// <see cref="Building.TerritoryActive"/>) is anchored on the continent of the cell (the map's continent grid).
    /// </summary>
    [LuaFunction("vi_isMilitaryBuildingAtContinent", Class = BindingClass.Query)]
    public LuaResult IsMilitaryBuildingAtContinent(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        int player = a.Int(0);
        if (Sys<MapSystem>() is not { } map || Sys<VillageSystem>() is not { } village) return LuaResult.Of(false);
        int continent = map.ContinentAt(Cell(a, 1));
        foreach (var b in village.TerritoryBuildings)
            if (b.Owner == player && b.TerritoryActive && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent) return LuaResult.Of(true);
        return LuaResult.Of(false);
    }

    /// <summary>
    /// <c>logic.vi_isSacrificeBuildingAtContinent(p, x, y)</c> S 005b0970: a finished building of the player in the village's
    /// sacrifice list (<c>NVillage::System +0xa0</c>, working mode 9) anchored on the continent of the cell.
    /// </summary>
    [LuaFunction("vi_isSacrificeBuildingAtContinent", Class = BindingClass.Query)]
    public LuaResult IsSacrificeBuildingAtContinent(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        int player = a.Int(0);
        if (Sys<MapSystem>() is not { } map || Sys<VillageSystem>() is not { } village) return LuaResult.Of(false);
        int continent = map.ContinentAt(Cell(a, 1));
        foreach (var b in village.SacrificeBuildings)
            if (b.Owner == player && b.Finished && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent) return LuaResult.Of(true);
        return LuaResult.Of(false);
    }

    /// <summary>
    /// <c>logic.vi_destroyBuilding(p, x, y)</c> S 005ae740: the player's building at the cell is removed at once with spilling
    /// (<c>NVillage::System::RemoveBuilding(unique, true)</c> S 00559db0), not through the fight-aware destroy command.
    /// </summary>
    [LuaFunction("vi_destroyBuilding", Class = BindingClass.Sim)]
    public LuaResult DestroyBuilding(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (OwnBuildingAt(a.Int(0), Cell(a, 1)) is { } b) Sys<VillageSystem>()!.RemoveBuilding(b, true);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_destroyBuildingsInArea(p, x1, y1, x2, y2)</c> S 005afe00: <c>vi_destroyBuilding</c> for every cell of the
    /// bounding rectangle of the two corners, x outer, y inner, ascending.
    /// </summary>
    [LuaFunction("vi_destroyBuildingsInArea", Class = BindingClass.Sim)]
    public LuaResult DestroyBuildingsInArea(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player) || !ValidCell(a.Int(1), a.Int(2)) || !ValidCell(a.Int(3), a.Int(4))) return LuaResult.None;
        var village = Sys<VillageSystem>();
        if (village is null) return LuaResult.None;
        int x0 = Math.Min(a.Int(1), a.Int(3)), x1 = Math.Max(a.Int(1), a.Int(3));
        int y0 = Math.Min(a.Int(2), a.Int(4)), y1 = Math.Max(a.Int(2), a.Int(4));
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (OwnBuildingAt(player, new MapPos(x, y)) is { } b) village.RemoveBuilding(b, true);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_changePlayerOfBuilding(x, y, newPlayer)</c> S 005ae830 (argument order x, y, player): the finished building at
    /// the cell, whoever owns it, is conquered for the new owner (<c>NVillage::System::ConquerBuilding</c> S 0055a890).
    /// </summary>
    [LuaFunction("vi_changePlayerOfBuilding", Class = BindingClass.Sim)]
    public LuaResult ChangePlayerOfBuilding(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || !ValidPlayer(a.Int(2))) return LuaResult.None;
        if (Sys<VillageSystem>() is { } village && village.BuildingAt(Cell(a, 0)) is { Finished: true } b)
            village.ConquerBuilding(b, a.Int(2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_addGoodsToDepot(p, x, y, good, amount)</c> S 005aea40: the player's building at the cell whose type has
    /// <c>depot</c> gets the amount of the good in its depot stock (<c>NLogic::Stock::AddEntry</c> S 00539e10; the output stock, as
    /// <c>Depot::AddInitialStock</c> fills it). A good the registry lacks is a Lua error (the original stores an id no reader
    /// resolves).
    /// </summary>
    [LuaFunction("vi_addGoodsToDepot", Class = BindingClass.Sim)]
    public LuaResult AddGoodsToDepot(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (OwnBuildingAt(a.Int(0), Cell(a, 1)) is not { } b || !b.Definition.Depot) return LuaResult.None;
        b.OutputStock.AddEntry(GoodOfId(a.Int(3)), a.Int(4));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_enableProduction(p, x, y, on)</c> S 005aeec0: on the player's finished building at the cell that produces goods
    /// (<c>Production::ProducesGoods</c> S 00565550: product slot 0 set and not a catapult), <c>Production::SetEnabled</c> when the
    /// state differs (the toggle of command 0x2000a, <see cref="VillageSystem.SetProductionEnabled"/>).
    /// </summary>
    [LuaFunction("vi_enableProduction", Class = BindingClass.Sim)]
    public LuaResult EnableProduction(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (OwnBuildingAt(a.Int(0), Cell(a, 1)) is not { Finished: true } b) return LuaResult.None;
        if (b.Definition.Production.Product.Good?.Entry is null || b.Definition.Military.Catapult) return LuaResult.None;
        bool on = a.Bool(3);
        if (b.ProductionEnabled != on) Sys<VillageSystem>()!.SetProductionEnabled(b, on);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_orderSacrifice(p, x, y, sacrifice)</c> S 005aeda0: on the player's building at the cell with working mode 9,
    /// <c>VillageSacrifice::CanOrder</c> (<see cref="SacrificeSystem.CheckCanOrder"/> is 0) → <c>Order(id, false)</c>.
    /// </summary>
    [LuaFunction("vi_orderSacrifice", Class = BindingClass.Sim)]
    public LuaResult OrderSacrifice(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (OwnBuildingAt(a.Int(0), Cell(a, 1)) is not { } b || Sys<SacrificeSystem>() is not { } sacrifices || !sacrifices.IsSacrificeBuilding(b))
            return LuaResult.None;
        if (sacrifices.CheckCanOrder(b, a.Int(3)) == 0) sacrifices.Order(b, a.Int(3));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.vi_startSacrifice(p, x, y, target)</c> S 005aec70: the target must pass the player guard
    /// (<c>LuaGame_IsValidPlayerArg(4)</c>); on the player's building at the cell with working mode 9 whose
    /// <c>VillageSacrifice::CanStart</c> holds (<see cref="SacrificeSystem.CheckCanStart"/> is 0), the target is set (component
    /// +0x0c) and the ordered sacrifice started (<c>VillageSacrifice::Start</c> S 005615e0).
    /// </summary>
    [LuaFunction("vi_startSacrifice", Class = BindingClass.Sim)]
    public LuaResult StartSacrifice(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0)) || !ValidPlayer(a.Int(3))) return LuaResult.None;
        if (OwnBuildingAt(a.Int(0), Cell(a, 1)) is not { } b || Sys<SacrificeSystem>() is not { } sacrifices || !sacrifices.IsSacrificeBuilding(b))
            return LuaResult.None;
        if (sacrifices.CheckCanStart(b) == 0)
        {
            sacrifices.SetTarget(b, a.Int(3));
            sacrifices.StartOrdered(b);
        }
        return LuaResult.None;
    }

    /// <summary>
    /// A good by its original id; a Lua error for an id the registry lacks.
    /// </summary>
    static Sadk.Engine.Registry.RegistryEntry GoodOfId(int id) =>
        World.Registry is { } r && r.TryGetById(BaseKinds.Good, id, out var e)
            ? e
            : throw new LuaBindingException($"no good {(uint)id:x8} in the registry");
}
