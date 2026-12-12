using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// The menu functions that change the simulation (lua-runtime.md §3.7; lua.md §5.3), read in Ghidra 2026-10-16: addResource S
/// 005d9970, clearResources S 005d9c30, createBuilding S 005d9a30, createBuildingWithSettler S 005d9ac0, createStreet S
/// 005dada0, the lock maps (players-victory.md §3.10) and the sacrifice offers (quests-sacrifices-stats.md §3.2.12). The
/// original runs them without guards: a player index of 8 or more, a player without a finished depot or an unknown id
/// dereferences garbage or null. [deviation: crash]: the remake raises a Lua error there instead (lua.md §2.7), which aborts
/// the calling callback at the statement.
/// </para>
/// </remarks>
public sealed partial class MenuLibrary
{
    /// <summary>
    /// The player argument as the unguarded bindings read it (<c>PlayerTable_GetEntry</c> without a test): a slot, active or
    /// not; anything else is a Lua error.
    /// </summary>
    static Player SlotPlayer(LuaArgs a, int i = 0)
    {
        int p = a.Int(i);
        if (!IsSlot(p) || Sys<PlayerTable>() is not { } table) throw new LuaBindingException($"no player {p} (the original reads past the player table)");
        return table[p];
    }

    /// <summary>
    /// The player's first finished depot (<c>FindCompletedBuildingOfPlayerInList20</c> S 00558730); none is a Lua error where the
    /// original dereferences null ([deviation: crash]).
    /// </summary>
    static Building Depot(Player p) =>
        LogicLibrary.FirstFinishedDepot(p.Index) ?? throw new LuaBindingException($"player {p.Index} has no finished depot (the original dereferences null)");

    static RegistryEntry Entry(string kind, int id, string what) =>
        World.Registry is { } r && r.TryGetById(kind, id, out var e) ? e : throw new LuaBindingException($"no {what} {(uint)id:x8}");

    /// <summary>
    /// <c>menu.addResource(p, good, amount)</c> S 005d9970: <c>Stock::AddEntry(good, amount)</c> on the store stock of the player's
    /// first finished depot (unit by unit; nothing for an amount ≤ 0). The player's stock cache follows at its next recount.
    /// </summary>
    [LuaFunction("addResource", Class = BindingClass.Sim)]
    public LuaResult AddResource(LuaArgs a)
    {
        var depot = Depot(SlotPlayer(a));
        depot.OutputStock.AddEntry(Entry(BaseKinds.Good, a.Int(1), "good"), a.Int(2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.clearResources(p)</c> S 005d9c30: <c>Stock::Clear</c> of that depot's store stock.
    /// </summary>
    [LuaFunction("clearResources", Class = BindingClass.Sim)]
    public LuaResult ClearResources(LuaArgs a)
    {
        Depot(SlotPlayer(a)).OutputStock.Clear();
        return LuaResult.None;
    }

    /// <summary>
    /// The building type of the argument when the original's <c>NVillage::System::PlaceBuilding</c> finds it and the cell is in the
    /// map, else null: it places nothing.
    /// </summary>
    static RegistryEntry? Placeable(LuaArgs a) =>
        Sys<MapSystem>() is { } map && map.InMap(Cell(a, 2)) && World.Registry is { } r && r.TryGetById(BaseKinds.Building, a.Int(1), out var type)
        && type.Definition is BuildingDef ? type : null;

    /// <summary>
    /// <c>menu.createBuilding(p, type, x, y)</c> S 005d9a30: placed (<see cref="VillageSystem.PlaceBuilding"/>) and, only when the
    /// placement gave a building, completed at once (<c>Construction::Complete</c>). No worker and no garrison.
    /// </summary>
    [LuaFunction("createBuilding", Class = BindingClass.Sim)]
    public LuaResult CreateBuilding(LuaArgs a)
    {
        var owner = SlotPlayer(a);
        if (Placeable(a) is { } type) MapOperations.CreateBuilding(World, owner, type, Cell(a, 2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.createBuildingWithSettler(p, type, x, y [, soldierGood])</c> S 005d9ac0: the building completed with its worker, a
    /// territory building with three soldiers of the 5th argument (<see cref="MapOperations.CreateMannedBuilding"/>). A soldier good
    /// the registry lacks is a Lua error (the original constructs a soldier of an unknown property).
    /// </summary>
    [LuaFunction("createBuildingWithSettler", Class = BindingClass.Sim)]
    public LuaResult CreateBuildingWithSettler(LuaArgs a)
    {
        var owner = SlotPlayer(a);
        if (Placeable(a) is { } type) MapOperations.CreateMannedBuilding(World, owner, type, Cell(a, 2), () => Entry(BaseKinds.Good, a.Int(4), "soldier good"));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.createStreet(p, x1, y1, x2, y2)</c> S 005dada0: a land street from the player's flag on the first cell to the second
    /// (<see cref="MapOperations.CreateStreet"/>).
    /// </summary>
    [LuaFunction("createStreet", Class = BindingClass.Sim)]
    public LuaResult CreateStreet(LuaArgs a)
    {
        var owner = SlotPlayer(a);
        MapOperations.CreateStreet(World, owner.Index, Cell(a, 1), Cell(a, 3));
        return LuaResult.None;
    }

    // ---- lock maps 0 and 3 (MapScriptSystem.Locks) and the sacrifice system's 1 and 2

    /// <summary>
    /// <c>menu.lockBuilding(p, type)</c>: lock map 0 entry set (<c>Player::SetLockFlag(0, type)</c> S 005bfeb0).
    /// </summary>
    [LuaFunction("lockBuilding", Class = BindingClass.Sim)]
    public LuaResult LockBuilding(LuaArgs a) => SetLock(a, PlayerLocks.Buildings, true);

    /// <summary>
    /// <c>menu.unlockBuilding(p, type)</c>: lock map 0 entry erased (<c>Player::Unlock(0, type)</c> S 005bf040).
    /// </summary>
    [LuaFunction("unlockBuilding", Class = BindingClass.Sim)]
    public LuaResult UnlockBuilding(LuaArgs a) => SetLock(a, PlayerLocks.Buildings, false);

    /// <summary>
    /// <c>menu.lockJob(p, job)</c>: lock map 3 entry set.
    /// </summary>
    [LuaFunction("lockJob", Class = BindingClass.Sim)]
    public LuaResult LockJob(LuaArgs a) => SetLock(a, PlayerLocks.Jobs, true);

    /// <summary>
    /// <c>menu.unlockJob(p, job)</c>: lock map 3 entry erased.
    /// </summary>
    [LuaFunction("unlockJob", Class = BindingClass.Sim)]
    public LuaResult UnlockJob(LuaArgs a) => SetLock(a, PlayerLocks.Jobs, false);

    static LuaResult SetLock(LuaArgs a, int category, bool locked)
    {
        var p = SlotPlayer(a);
        if (locked) Script.Locks.Lock(p.Index, category, a.Int(1));
        else Script.Locks.Unlock(p.Index, category, a.Int(1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.lockSacrifice(p, sacrifice)</c> S 005dab40: lock map 1 entry set (<see cref="SacrificeSystem.LockSacrifice"/>; the
    /// sacrifice start and order checks read it); the open sacrifice tab is refreshed (presentation, from the state).
    /// </summary>
    [LuaFunction("lockSacrifice", Class = BindingClass.Sim)]
    public LuaResult LockSacrifice(LuaArgs a)
    {
        var p = SlotPlayer(a);
        Sys<SacrificeSystem>()?.LockSacrifice(p.Index, a.Int(1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.unlockSacrifice(p, sacrifice)</c> S 005dabd0: lock map 1 entry erased.
    /// </summary>
    [LuaFunction("unlockSacrifice", Class = BindingClass.Sim)]
    public LuaResult UnlockSacrifice(LuaArgs a)
    {
        var p = SlotPlayer(a);
        Sys<SacrificeSystem>()?.UnlockSacrifice(p.Index, a.Int(1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.addSacrifice(p, sacrifice, notify)</c> S 005dac60: lock map 2 entry (the offer, <see cref="SacrificeSystem.AddSacrificeOffer"/>);
    /// with <c>notify</c> true, the type-4 message <c>!New Sacrifice available</c> with the definition's name to the player.
    /// </summary>
    [LuaFunction("addSacrifice", Class = BindingClass.Sim)]
    public LuaResult AddSacrifice(LuaArgs a)
    {
        var p = SlotPlayer(a);
        Sys<SacrificeSystem>()?.AddSacrificeOffer(p.Index, a.Int(1), a.Bool(2));
        return LuaResult.None;
    }
}
