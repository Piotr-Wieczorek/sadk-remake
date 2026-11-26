using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// logic.se_* (lua-runtime.md §3.6 "Settlers / NPCs", S 005ae160..S 005ae660, read in Ghidra 2026-11-26): (player, settler
/// good id, cell[, target]), acting on the NPC (<see cref="Npc"/>) of that profession at the cell whose owner is the player
/// (<c>FindNpcAtCellWithProperty</c> S 00654390, <see cref="SettlerSystem.FindNpcAt"/>). The player guard is
/// <c>(unsigned) p &lt; 8</c> only (no active test, unlike <c>se_createSettler</c>). Every call in the shipped scripts is
/// commented out; the bindings serve mods' map scripts.
/// </para>
/// </remarks>
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The guard of the NPC bindings: <c>player &lt; 8</c> (unsigned) and the cell (arguments 3, 4) inside the map.
    /// </summary>
    static bool NpcGuard(LuaArgs a) => IsSlot(a.Int(0)) && ValidCell(a.Int(2), a.Int(3));

    /// <summary>
    /// The player's NPC of the profession at the cell (arguments 1..4), null for none or another player's.
    /// </summary>
    static Npc? ScriptNpc(LuaArgs a) =>
        Sys<SettlerSystem>()?.FindNpcAt(Cell(a, 2), a.Int(1)) is { } npc && npc.Player == a.Int(0) ? npc : null;

    /// <summary>
    /// <c>logic.se_createSettler(p, good, x, y)</c> S 005ae160 [known]: for a player below 8 that is active and a cell in the map,
    /// <c>NSettlers::System::CreateSettler(player, cell, good)</c> S 00656500 (<see cref="SettlerSystem.CreateFromScript"/>:
    /// the good's settler type decides the class; workers, constructors, specialists and NPCs leave a building); returns
    /// nothing. A good the registry lacks is a Lua error (the original's property lookup has no not-found case).
    /// </summary>
    [LuaFunction("se_createSettler", Class = BindingClass.Sim)]
    public LuaResult SeCreateSettler(LuaArgs a)
    {
        if (!IsSlot(a.Int(0)) || !ValidPlayer(a.Int(0)) || !ValidCell(a.Int(2), a.Int(3)) || Sys<SettlerSystem>() is not { } settlers)
            return LuaResult.None;
        settlers.CreateFromScript(a.Int(0), Entry(BaseKinds.Good, a.Int(1)), Cell(a, 2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_activateNPC(p, good, x, y)</c> S 005ae250 [known]: the player's NPC there gets its flag <c>+0x144</c>
    /// (<see cref="Npc.ActiveFlag"/>, which no update reads); returns nothing.
    /// </summary>
    [LuaFunction("se_activateNPC", Class = BindingClass.Sim)]
    public LuaResult SeActivateNpc(LuaArgs a)
    {
        if (NpcGuard(a) && ScriptNpc(a) is { } npc) npc.ActiveFlag = true;
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_deactivateNPC(p, good, x, y)</c> S 005ae300 [known]: the player's NPC there loses its flag <c>+0x144</c>
    /// (<see cref="Npc.ActiveFlag"/>); returns nothing.
    /// </summary>
    [LuaFunction("se_deactivateNPC", Class = BindingClass.Sim)]
    public LuaResult SeDeactivateNpc(LuaArgs a)
    {
        if (NpcGuard(a) && ScriptNpc(a) is { } npc) npc.ActiveFlag = false;
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_moveNPCTo(p, good, x, y, tx, ty)</c> S 005ae3b0 [known]: with the target cell in the map
    /// (<c>LuaGame_IsValidMapCellArg</c> S 005ac8f0), the player's NPC there walks to it (<c>NPC::SetMoveTargetCell</c>
    /// S 0065df90, <see cref="Npc.SetMoveTargetCell"/>); returns nothing.
    /// </summary>
    [LuaFunction("se_moveNPCTo", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcTo(LuaArgs a)
    {
        if (NpcGuard(a) && ValidCell(a.Int(4), a.Int(5)) && ScriptNpc(a) is { } npc) npc.SetMoveTargetCell(Cell(a, 4));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_moveNPCToFine(p, good, x, y, fx, fy)</c> S 005ae490 [known]: with the target inside the vertex grid
    /// (<c>LuaGame_IsValidFineGridArg</c> S 005ac940), the player's NPC there walks to the fine position
    /// (<c>NPC::SetMoveTargetFinePos</c> S 0065dfd0, <see cref="Npc.SetMoveTargetFinePos"/>); returns nothing.
    /// </summary>
    [LuaFunction("se_moveNPCToFine", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcToFine(LuaArgs a)
    {
        if (!NpcGuard(a) || Sys<Map.MapSystem>() is not { } map) return LuaResult.None;
        var fine = new FinePos(a.Int(4), a.Int(5));
        if (map.InVertexGrid(fine) && ScriptNpc(a) is { } npc) npc.SetMoveTargetFinePos(fine);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_NPCLookAt(p, good, x, y, tx, ty)</c> S 005ae660 [known]: with the target cell in the map, the player's NPC there
    /// looks at it (<c>Settler::SetLookAtPos</c> S 00656890, <see cref="Settler.LookAt"/>); returns nothing.
    /// </summary>
    [LuaFunction("se_NPCLookAt", Class = BindingClass.Sim)]
    public LuaResult SeNpcLookAt(LuaArgs a)
    {
        if (NpcGuard(a) && ValidCell(a.Int(4), a.Int(5)) && ScriptNpc(a) is { } npc) npc.LookAt = Cell(a, 4);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.se_isSettlerOnPosition(p, good, x, y)</c> S 005ae570 [known] → bool: the settler of any type nearest to the cell
    /// within distance 0 (<c>FindNearestSettlerWithinRadius</c> S 00654720, <see cref="SettlerSystem.FindNearest"/>: the first
    /// settler on the cell in list order) is the player's, of the profession and on the cell; no value for a player of 8 or more
    /// or a cell outside the map. Only that first settler is asked: another one on the cell that would match does not count.
    /// </summary>
    [LuaFunction("se_isSettlerOnPosition", Class = BindingClass.Query)]
    public LuaResult SeIsSettlerOnPosition(LuaArgs a)
    {
        if (!NpcGuard(a)) return LuaResult.None;
        var cell = Cell(a, 2);
        bool on = Sys<SettlerSystem>()?.FindNearest(cell, 0) is { } s && s.Player == a.Int(0) && s.Profession.Id == a.Int(1)
                  && s.Cell == cell;
        return LuaResult.Of(on);
    }
}
