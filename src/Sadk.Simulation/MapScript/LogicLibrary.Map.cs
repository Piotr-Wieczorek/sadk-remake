using Core.Game.Chests;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Net;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// logic.map_* (lua-runtime.md §3.6 "Map", §3.6.1, §3.6.2; read in Ghidra 2026-10-16). Cells are column and row; the spiral
/// functions walk the original's hex spiral (HexGrid.Spiral, the order of S 005af910, S 005b1290, S 005afaa0), the rectangle
/// functions the bounding rectangle of their two corners, x outer, y inner, ascending.
/// </para>
/// </remarks>
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The spiral of a binding: the original compares the ring with the radius as an unsigned number, so a negative radius walks
    /// about 2³² rings and the game hangs; here it is a Lua error.
    /// </summary>
    static IEnumerable<MapPos> ScriptSpiral(MapPos center, int radius) =>
        radius < 0 ? throw new LuaBindingException($"negative radius {radius} (the original's walk never ends)") : HexGrid.Spiral(center, radius);

    /// <summary>
    /// <c>ConstructionFlags_MatchesPlaceKind</c> S 0052dd80 (lua-runtime.md §3.6.2): no match when the cell lacks bit 6 (military)
    /// and the mask asks for it; else a match when the mask and the cell share one of the size bits 0..5.
    /// </summary>
    public static bool MatchesPlaceKind(uint cellFlags, uint mask)
    {
        if ((cellFlags & 0x40) == 0 && (mask & 0x40) != 0) return false;
        return (mask & cellFlags & 0x3f) != 0;
    }

    /// <summary>
    /// <c>logic.map_getTerritoryPlayerId(x, y)</c> S 005b25d0: the territory grid's owner of the cell (−1 for none).
    /// </summary>
    [LuaFunction("map_getTerritoryPlayerId", Class = BindingClass.Query)]
    public LuaResult GetTerritoryPlayerId(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || Sys<MapSystem>() is not { } map) return LuaResult.None;
        return LuaResult.Of(map.TerritoryAt(Cell(a, 0)));
    }

    /// <summary>
    /// <c>logic.map_exploreArea(p, x, y, radius)</c> S 005ad960: <c>MapModifier::ExploreArea</c> S 00674800 (reveals for the
    /// player and its allies, <see cref="MapSystem.ExploreArea"/>).
    /// </summary>
    [LuaFunction("map_exploreArea", Class = BindingClass.Sim)]
    public LuaResult ExploreArea(LuaArgs a)
    {
        if (!ValidPlayer(a.Int(0)) || !ValidCell(a.Int(1), a.Int(2))) return LuaResult.None;
        int radius = a.Int(3);
        if (radius < 0) throw new LuaBindingException($"negative radius {radius}");
        Sys<MapSystem>()?.ExploreArea(Cell(a, 1), radius, a.Int(0));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_exchangePatternType(x1, y1, x2, y2, from, to)</c> S 005b00e0 [known]: both corners in the map, else nothing;
    /// the bounding rectangle of the two (<c>MapRect::ExpandToPoint</c> twice) handed to
    /// <c>MapModifier::ExchangePatternInRect(..., noFlush = 0)</c> S 00674470 (<see cref="ResourceSystem.ExchangePatternInRect"/>:
    /// the cells set deferred, then the modifier's own flush, outside the map-update batch).
    /// </summary>
    [LuaFunction("map_exchangePatternType", Class = BindingClass.Sim)]
    public LuaResult ExchangePatternType(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || !ValidCell(a.Int(2), a.Int(3))) return LuaResult.None;
        if (Sys<ResourceSystem>() is not { } resources) return LuaResult.None;
        int x0 = Math.Min(a.Int(0), a.Int(2)), x1 = Math.Max(a.Int(0), a.Int(2));
        int y0 = Math.Min(a.Int(1), a.Int(3)), y1 = Math.Max(a.Int(1), a.Int(3));
        resources.ExchangePatternInRect(x0, y0, x1, y1, a.Int(4), a.Int(5));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_createDoodad(x, y, doodad)</c> S 005ad880: <c>NDoodads::System::AddDoodadAtCell</c> S 00545150; a blocking type
    /// (property byte +0x48) then rebuilds the continents and refreshes the computer players and their resource map
    /// ([TODO] S 00679430: not ported, reported; <see cref="ContinentsNotRebuilt"/>), invalidates the construction flags around
    /// the cell and removes a street through the cell. A doodad type the registry lacks is a Lua error (the original
    /// dereferences a null property).
    /// </summary>
    [LuaFunction("map_createDoodad", Class = BindingClass.Sim)]
    public LuaResult CreateDoodad(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || Sys<DoodadSystem>() is not { } doodads) return LuaResult.None;
        var cell = Cell(a, 0);
        var type = Entry(BaseKinds.Doodad, a.Int(2));
        doodads.AddAtCell(type, cell);
        if (type.Definition is DoodadDef { Blocking: true })
        {
            ContinentsNotRebuilt("map_createDoodad");
            var map = Sys<MapSystem>()!;
            World.MapBatch.InvalidateConstructionAround(cell, map.Width, map.Height);
            if (Sys<StreetNetSystem>() is { } net && map.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street) net.RemoveStreet(street);
        }
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_removeDoodads(x, y, radius, doodad)</c> S 005af910: every doodad of the type found at a cell of the spiral
    /// (<c>FindDoodadAtCell(cell, 0)</c> S 00543dc0) is removed (<c>RemoveDoodad</c> S 00544480); when the last one removed is of a
    /// blocking type, the continents are rebuilt and the computer players refreshed once at the end ([TODO] S 00679430: not
    /// ported, reported; <see cref="ContinentsNotRebuilt"/>).
    /// </summary>
    [LuaFunction("map_removeDoodads", Class = BindingClass.Sim)]
    public LuaResult RemoveDoodads(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || Sys<DoodadSystem>() is not { } doodads || Sys<MapSystem>() is not { } map)
            return LuaResult.None;
        int type = a.Int(3);
        Doodad? last = null;
        foreach (var c in ScriptSpiral(Cell(a, 0), a.Int(2)))
        {
            if (!map.InMap(c)) continue;
            if (doodads.FindAtCell(c, DoodadType.Landscape) is { } d && d.TypeId == type)
            {
                doodads.Remove(d, RemoveReason.Removed);
                last = d;
            }
        }
        if (last?.Definition is { Blocking: true }) ContinentsNotRebuilt("map_removeDoodads");
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_forEachDoodad(x, y, radius, doodad, "fn")</c> S 005b1290: the global <c>fn(x, y)</c> for every cell of the
    /// spiral whose doodad (<c>FindDoodadAtCell(cell, 0)</c>) is of the type, in spiral order; nothing when the name is empty.
    /// </summary>
    [LuaFunction("map_forEachDoodad", Class = BindingClass.Sim)]
    public LuaResult ForEachDoodad(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1))) return LuaResult.None;
        string name = a.String(4);
        if (name.Length == 0 || Sys<DoodadSystem>() is not { } doodads || Sys<MapSystem>() is not { } map) return LuaResult.None;
        int type = a.Int(3);
        var script = Script;
        foreach (var c in ScriptSpiral(Cell(a, 0), a.Int(2)).ToArray())
            if (map.InMap(c) && doodads.FindAtCell(c, DoodadType.Landscape) is { } d && d.TypeId == type)
                script.CallIfDefined(name, (double)c.X, (double)c.Y);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_searchConstructionPlace(p, x, y, radius, sizeMask)</c> S 005afaa0: the first in-map cell of the spiral whose
    /// construction flags for the player match the mask (<see cref="MatchesPlaceKind"/>), as two integers; no value when none
    /// lies within the radius. The player guard comes first here.
    /// </summary>
    [LuaFunction("map_searchConstructionPlace", Class = BindingClass.Query)]
    public LuaResult SearchConstructionPlace(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player) || !ValidCell(a.Int(1), a.Int(2)) || Sys<MapSystem>() is not { } map) return LuaResult.None;
        uint mask = unchecked((uint)a.Int(4));
        foreach (var c in ScriptSpiral(Cell(a, 1), a.Int(3)))
            if (map.InMap(c) && MatchesPlaceKind(map.ConstructionFlagsAt(c, player), mask)) return Position(c);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_createDeposit(x, y, deposit, full)</c> S 005ad7e0: <c>NResources::System::CreateDeposit(type, cell, full)</c>
    /// S 00540b40, which <b>draws one number</b> from the simulation generator; a deposit that is not full starts at its type's
    /// start size (<c>ResetAmountFromProperty</c> S 00542da0; <see cref="ResourceSystem.CreateDepositFromScript"/>). <c>full</c>
    /// follows <c>lua_toboolean</c>. A deposit type the registry lacks is a Lua error.
    /// </summary>
    [LuaFunction("map_createDeposit", Class = BindingClass.Rng)]
    public LuaResult CreateDeposit(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || Sys<ResourceSystem>() is not { } resources) return LuaResult.None;
        resources.CreateDepositFromScript(Entry(BaseKinds.Deposit, a.Int(2)), Cell(a, 0), a.Bool(3));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_killDeposits(x1, y1, x2, y2 [, deposit])</c> S 005afc80: for every cell of the bounding rectangle, x outer and
    /// y inner, the cell's deposit (<c>GetResourceAt</c>) that is not already being removed (<c>depletedTicks</c> +0x50 is 0) and
    /// passes the filter (the 5th argument is not a number, or is −1, or is the deposit's type id) is killed
    /// (<c>KillDepositAt</c> S 00540e60).
    /// </summary>
    [LuaFunction("map_killDeposits", Class = BindingClass.Sim)]
    public LuaResult KillDeposits(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1)) || !ValidCell(a.Int(2), a.Int(3)) || Sys<ResourceSystem>() is not { } resources)
            return LuaResult.None;
        int filter = a.Raw(4) is double ? a.Int(4) : -1;
        int x0 = Math.Min(a.Int(0), a.Int(2)), x1 = Math.Max(a.Int(0), a.Int(2));
        int y0 = Math.Min(a.Int(1), a.Int(3)), y1 = Math.Max(a.Int(1), a.Int(3));
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                var c = new MapPos(x, y);
                if (resources.DepositAt(c) is { DepletedTicks: 0 } d && (filter == -1 || filter == d.TypeId)) resources.KillDepositAt(c);
            }
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.map_createChest(x, y, good, amount)</c> S 005ad740: for a cell in the map and <c>good != −1</c>,
    /// <c>LogicChestSystem::AddChest(kind 1, cell)</c> (<see cref="ChestSystem.AddChest"/>) and <c>SetContentGood(good, amount)</c>
    /// (<see cref="Chest.SetContentGood"/>), neither checked further; returns nothing.
    /// </summary>
    [LuaFunction("map_createChest", Class = BindingClass.Sim)]
    public LuaResult CreateChest(LuaArgs a)
    {
        if (!ValidCell(a.Int(0), a.Int(1))) return LuaResult.None;
        int good = a.Int(2);
        if (good == -1 || Sys<ChestSystem>() is not { } chests) return LuaResult.None;
        int amount = a.Int(3);
        chests.AddChest(Chest.GoodsContent, new MapPos(a.Int(0), a.Int(1))).SetContentGood(good, amount);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>MapModifier::RebuildContinents</c> S 00679430 and <c>NAI::System::RefreshPlayersAndResourceMap</c>, which a blocking
    /// doodad triggers: [TODO] S 00679430: neither is ported; the map keeps the continents it was loaded with. Reported once per
    /// binding.
    /// </summary>
    static void ContinentsNotRebuilt(string function) =>
        Script.ReportOnce("continents:" + function,
            $"logic.{function}: a blocking doodad changed the map; the continents are not rebuilt and the computer players not refreshed (MapModifier::RebuildContinents S 00679430 is not built)");

    /// <summary>
    /// A registry entry of a kind by its original id; a Lua error for an id the registry lacks.
    /// </summary>
    static RegistryEntry Entry(string kind, int id) =>
        World.Registry is { } r && r.TryGetById(kind, id, out var e)
            ? e
            : throw new LuaBindingException($"no {kind} {(uint)id:x8} in the registry");
}
