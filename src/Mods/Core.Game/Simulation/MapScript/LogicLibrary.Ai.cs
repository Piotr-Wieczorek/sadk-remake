using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game;

// logic.ai_* (lua-runtime.md §3.6 "Computer players", ai-player.md §2.5; addresses lua-surface.md §3.6). The computer player
// (NAI::System) is not built yet (ComputerPlayerSystem is empty), so every switch is reported once and changes nothing. The
// "AI guard" of the original ((unsigned) p < 8 and ai->players[p]->bActive) is stood in by the player table: a new game
// activates the AI of every active computer slot (Game_CreatePlayersFromDescriptor S 005abb60 → NAI::System::ActivatePlayer),
// so an active computer slot is an active AI player until a script disables it [inferred stand-in; the AI system replaces it].
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The AI guard's stand-in: the slot is an active computer player.
    /// </summary>
    static bool AiActive(int player) =>
        Sys<PlayerTable>() is { } table && table.IsActive(player) && table[player].Kind == SlotKind.Computer;

    /// <summary>
    /// An AI switch behind the AI guard: no value on a failed guard, else the unbuilt report.
    /// </summary>
    static LuaResult AiSwitch(string function, LuaArgs a) =>
        !AiActive(a.Int(0)) ? LuaResult.None : Unbuilt("logic." + function, "the computer player (NAI::System) is not built");

    /// <summary>
    /// <c>logic.ai_isEnabled(p)</c> S 005ada40: guard <c>p &lt; 8</c> only; the AI player's <c>bActive</c> (here its stand-in, an
    /// active computer slot).
    /// </summary>
    [LuaFunction("ai_isEnabled", Class = BindingClass.Query)]
    public LuaResult AiIsEnabled(LuaArgs a) => IsSlot(a.Int(0)) ? LuaResult.Of(AiActive(a.Int(0))) : LuaResult.None;

    /// <summary>
    /// <c>logic.ai_enable(p, profile)</c> S 005b2660: P guard and an inactive AI slot; <c>NAI::System::ActivatePlayer(player, start
    /// position of slot p, profile)</c>. Not built.
    /// </summary>
    [LuaFunction("ai_enable", Class = BindingClass.Sim)]
    public LuaResult AiEnable(LuaArgs a) =>
        !ValidPlayer(a.Int(0)) ? LuaResult.None : Unbuilt("logic.ai_enable", "the computer player (NAI::System::ActivatePlayer) is not built");

    /// <summary>
    /// <c>logic.ai_disable(p)</c> S 005add10: <c>NAI::Player::Deactivate</c>. Not built.
    /// </summary>
    [LuaFunction("ai_disable", Class = BindingClass.Sim)]
    public LuaResult AiDisable(LuaArgs a) => AiSwitch("ai_disable", a);

    /// <summary>
    /// <c>logic.ai_allowAttack(p, bool)</c> S 005add70: <c>attackAllowed</c>.
    /// </summary>
    [LuaFunction("ai_allowAttack", Class = BindingClass.Sim)]
    public LuaResult AiAllowAttack(LuaArgs a) => AiSwitch("ai_allowAttack", a);

    /// <summary>
    /// <c>logic.ai_setAllowedAttackCount(p, n)</c> S 005ade50: the AI military's remaining attacks (+0x144).
    /// </summary>
    [LuaFunction("ai_setAllowedAttackCount", Class = BindingClass.Sim)]
    public LuaResult AiSetAllowedAttackCount(LuaArgs a) => AiSwitch("ai_setAllowedAttackCount", a);

    /// <summary>
    /// <c>logic.ai_setAttackEnable(p, bool)</c> S 005addd0: the same field, −1 for true, 0 for false.
    /// </summary>
    [LuaFunction("ai_setAttackEnable", Class = BindingClass.Sim)]
    public LuaResult AiSetAttackEnable(LuaArgs a) => AiSwitch("ai_setAttackEnable", a);

    /// <summary>
    /// <c>logic.ai_enableExpansion(p, bool)</c> S 005adec0.
    /// </summary>
    [LuaFunction("ai_enableExpansion", Class = BindingClass.Sim)]
    public LuaResult AiEnableExpansion(LuaArgs a) => AiSwitch("ai_enableExpansion", a);

    /// <summary>
    /// <c>logic.ai_enableNeeds(p, bool)</c> S 005adf20.
    /// </summary>
    [LuaFunction("ai_enableNeeds", Class = BindingClass.Sim)]
    public LuaResult AiEnableNeeds(LuaArgs a) => AiSwitch("ai_enableNeeds", a);

    /// <summary>
    /// <c>logic.ai_enableCoinProduction(p, bool)</c> S 005adf80.
    /// </summary>
    [LuaFunction("ai_enableCoinProduction", Class = BindingClass.Sim)]
    public LuaResult AiEnableCoinProduction(LuaArgs a) => AiSwitch("ai_enableCoinProduction", a);

    /// <summary>
    /// <c>logic.ai_enableForesting(p, bool)</c> S 005adfe0.
    /// </summary>
    [LuaFunction("ai_enableForesting", Class = BindingClass.Sim)]
    public LuaResult AiEnableForesting(LuaArgs a) => AiSwitch("ai_enableForesting", a);

    /// <summary>
    /// <c>logic.ai_enableCatapultsLocal(p, bool)</c> S 005ae040.
    /// </summary>
    [LuaFunction("ai_enableCatapultsLocal", Class = BindingClass.Sim)]
    public LuaResult AiEnableCatapultsLocal(LuaArgs a) => AiSwitch("ai_enableCatapultsLocal", a);

    /// <summary>
    /// <c>logic.ai_enableSacrifices(p, bool)</c> S 005ae0a0.
    /// </summary>
    [LuaFunction("ai_enableSacrifices", Class = BindingClass.Sim)]
    public LuaResult AiEnableSacrifices(LuaArgs a) => AiSwitch("ai_enableSacrifices", a);

    /// <summary>
    /// <c>logic.ai_enableShipConstruction(p, bool)</c> S 005ae100.
    /// </summary>
    [LuaFunction("ai_enableShipConstruction", Class = BindingClass.Sim)]
    public LuaResult AiEnableShipConstruction(LuaArgs a) => AiSwitch("ai_enableShipConstruction", a);

    /// <summary>
    /// <c>logic.ai_forbidHarborPosition(p, x, y)</c> S 005ada90: guards A and C; the cell into the AI's forbidden harbour list.
    /// </summary>
    [LuaFunction("ai_forbidHarborPosition", Class = BindingClass.Sim)]
    public LuaResult AiForbidHarborPosition(LuaArgs a) =>
        !ValidCell(a.Int(1), a.Int(2)) ? LuaResult.None : AiSwitch("ai_forbidHarborPosition", a);

    /// <summary>
    /// <c>logic.ai_allowHarborPosition(p, x, y)</c> S 005adb50: the cell out of that list.
    /// </summary>
    [LuaFunction("ai_allowHarborPosition", Class = BindingClass.Sim)]
    public LuaResult AiAllowHarborPosition(LuaArgs a) =>
        !ValidCell(a.Int(1), a.Int(2)) ? LuaResult.None : AiSwitch("ai_allowHarborPosition", a);

    /// <summary>
    /// <c>logic.ai_forbidAttackingPlayer(p, q)</c> S 005adc10: guards A and <c>q &lt; 8</c>; <c>q</c> into the AI's enemy exclusion
    /// list.
    /// </summary>
    [LuaFunction("ai_forbidAttackingPlayer", Class = BindingClass.Sim)]
    public LuaResult AiForbidAttackingPlayer(LuaArgs a) =>
        !IsSlot(a.Int(1)) ? LuaResult.None : AiSwitch("ai_forbidAttackingPlayer", a);

    /// <summary>
    /// <c>logic.ai_allowAttackingPlayer(p, q)</c> S 005adc90: <c>q</c> out of that list.
    /// </summary>
    [LuaFunction("ai_allowAttackingPlayer", Class = BindingClass.Sim)]
    public LuaResult AiAllowAttackingPlayer(LuaArgs a) =>
        !IsSlot(a.Int(1)) ? LuaResult.None : AiSwitch("ai_allowAttackingPlayer", a);
}
