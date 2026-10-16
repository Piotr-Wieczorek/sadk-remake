using Sadk.Engine.Lua;

namespace Core.Game;

// logic.se_* (lua-runtime.md §3.6 "Settlers / NPCs", S 005ae160..S 005ae660): (player, settler property id, cell[, target]),
// acting on the NPC of that property at the cell owned by the player. Every call in the shipped scripts is commented out; the
// NPC component is not built, so each binding keeps the original's guards and is reported once.
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The guard of the NPC bindings: <c>player &lt; 8</c> and the cell (arguments 3, 4) inside the map.
    /// </summary>
    static bool NpcGuard(LuaArgs a) => IsSlot(a.Int(0)) && ValidCell(a.Int(2), a.Int(3));

    /// <summary>
    /// <c>logic.se_createSettler(p, good, x, y)</c> S 005ae160: guards P and C. Not built.
    /// </summary>
    [LuaFunction("se_createSettler", Class = BindingClass.Sim)]
    public LuaResult SeCreateSettler(LuaArgs a) =>
        !ValidPlayer(a.Int(0)) || !ValidCell(a.Int(2), a.Int(3)) ? LuaResult.None : Unbuilt("logic.se_createSettler", "the NPC bindings are not built");

    /// <summary>
    /// <c>logic.se_activateNPC(p, good, x, y)</c> S 005ae250. Not built.
    /// </summary>
    [LuaFunction("se_activateNPC", Class = BindingClass.Sim)]
    public LuaResult SeActivateNpc(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_activateNPC", "the NPC component is not built");

    /// <summary>
    /// <c>logic.se_deactivateNPC(p, good, x, y)</c> S 005ae300. Not built.
    /// </summary>
    [LuaFunction("se_deactivateNPC", Class = BindingClass.Sim)]
    public LuaResult SeDeactivateNpc(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_deactivateNPC", "the NPC component is not built");

    /// <summary>
    /// <c>logic.se_moveNPCTo(p, good, x, y, tx, ty)</c> S 005ae3b0. Not built.
    /// </summary>
    [LuaFunction("se_moveNPCTo", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcTo(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_moveNPCTo", "the NPC component is not built");

    /// <summary>
    /// <c>logic.se_moveNPCToFine(...)</c> S 005ae490. Not built.
    /// </summary>
    [LuaFunction("se_moveNPCToFine", Class = BindingClass.Sim)]
    public LuaResult SeMoveNpcToFine(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_moveNPCToFine", "the NPC component is not built");

    /// <summary>
    /// <c>logic.se_NPCLookAt(...)</c> S 005ae660. Not built.
    /// </summary>
    [LuaFunction("se_NPCLookAt", Class = BindingClass.Sim)]
    public LuaResult SeNpcLookAt(LuaArgs a) => !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_NPCLookAt", "the NPC component is not built");

    /// <summary>
    /// <c>logic.se_isSettlerOnPosition(p, good, x, y)</c> S 005ae570 → bool. Not built: false.
    /// </summary>
    [LuaFunction("se_isSettlerOnPosition", Class = BindingClass.Query)]
    public LuaResult SeIsSettlerOnPosition(LuaArgs a) =>
        !NpcGuard(a) ? LuaResult.None : Unbuilt("logic.se_isSettlerOnPosition", "the NPC component is not built", LuaResult.Of(false));
}
