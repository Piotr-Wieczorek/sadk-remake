using Sadk.Engine.Lua;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// logic.se_* (lua-runtime.md §3.6 "Settlers / NPCs", S 005ae160..S 005ae660): (player, settler property id, cell[, target]),
/// acting on the NPC of that property at the cell owned by the player. Every call in the shipped scripts is commented out.
/// The NPC settler exists (Settlers/SettlerClasses.cs Npc); [TODO] S 005ae160..S 005ae660: the bindings are not wired to it,
/// so each keeps the original's guards and is reported once.
/// </para>
/// </remarks>
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The guard of the NPC bindings: <c>player &lt; 8</c> and the cell (arguments 3, 4) inside the map.
    /// </summary>
    static bool NpcGuard(LuaArgs a) => IsSlot(a.Int(0)) && ValidCell(a.Int(2), a.Int(3));

    /// <summary>
    /// <c>logic.se_createSettler(p, good, x, y)</c> [TODO] S 005ae160: guards P and C; the rest is not ported (reported once).
    /// </summary>
    [LuaFunction("se_createSettler", Class = BindingClass.Sim)]
    public LuaResult SeCreateSettler(LuaArgs a) =>
        !ValidPlayer(a.Int(0)) || !ValidCell(a.Int(2), a.Int(3)) ? LuaResult.None : Unbuilt("logic.se_createSettler", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_activateNPC(p, good, x, y)</c> [TODO] S 005ae250: not ported (reported once).
    /// </summary>
    [LuaFunction("se_activateNPC", Class = BindingClass.Sim)]
    public LuaResult SeActivateNpc(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_activateNPC", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_deactivateNPC(p, good, x, y)</c> [TODO] S 005ae300: not ported (reported once).
    /// </summary>
    [LuaFunction("se_deactivateNPC", Class = BindingClass.Sim)]
    public LuaResult SeDeactivateNpc(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_deactivateNPC", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_moveNPCTo(p, good, x, y, tx, ty)</c> [TODO] S 005ae3b0: not ported (reported once).
    /// </summary>
    [LuaFunction("se_moveNPCTo", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcTo(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_moveNPCTo", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_moveNPCToFine(...)</c> [TODO] S 005ae490: not ported (reported once).
    /// </summary>
    [LuaFunction("se_moveNPCToFine", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcToFine(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_moveNPCToFine", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_NPCLookAt(...)</c> [TODO] S 005ae660: not ported (reported once).
    /// </summary>
    [LuaFunction("se_NPCLookAt", Class = BindingClass.Sim)]
    public LuaResult SeNpcLookAt(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_NPCLookAt", "the NPC bindings are not ported");

    /// <summary>
    /// <c>logic.se_isSettlerOnPosition(p, good, x, y)</c> [TODO] S 005ae570 → bool: not ported (reported once), false.
    /// </summary>
    [LuaFunction("se_isSettlerOnPosition", Class = BindingClass.Query)]
    public LuaResult SeIsSettlerOnPosition(LuaArgs a) =>
        !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_isSettlerOnPosition", "the NPC bindings are not ported", LuaResult.Of(false));
}
