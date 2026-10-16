using Core.Game.AI;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game;

// logic.ai_* (lua-runtime.md §3.6 "Computer players", ai-player.md §2.5; addresses lua-surface.md §3.6): the computer players of
// ComputerPlayerSystem (NAI::System, g_pGameSystem->ai). Every binding returns no value. The "AI guard" A of the original is
// (unsigned) p < 8 and ai->players[p]->bActive (NAI::Player +0x10), not the player table's entry; only ai_enable tests the
// player guard P. The switches are bytes of NAI::Player that the AI's modules read (ai-player.md §2.5); the attack limiter
// (ai_setAllowedAttackCount, ai_setAttackEnable) is a field of the AI military's AttackSystem (MilitarySystem +0x144, §3.12),
// which is the military half (§3.10-§3.16) and not built: those two stay reported stand-ins behind the real guard.
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The AI guard: <c>(unsigned) p &lt; 8</c> and the computer player of slot <c>p</c> active (<c>bActive</c>); its player, or
    /// null on a failed guard (also without a computer-player system in the mod set).
    /// </summary>
    static AiPlayer? ActiveAi(int player) =>
        IsSlot(player) && Sys<ComputerPlayerSystem>() is { } ai && ai.AiPlayers.Count > player && ai.AiPlayers[player].Active
            ? ai.AiPlayers[player]
            : null;

    /// <summary>
    /// A switch setter behind the AI guard: <c>Lua_ToBool</c> of the second argument (0 is true) into the switch.
    /// </summary>
    static LuaResult AiSwitch(LuaArgs a, Action<AiPlayer, bool> set)
    {
        if (ActiveAi(a.Int(0)) is { } ai) set(ai, a.Bool(1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_isEnabled(p)</c> S 005ada40: guard <c>p &lt; 8</c> only; the computer player's <c>bActive</c>
    /// (<see cref="AiPlayer.Active"/>), false without a computer-player system.
    /// </summary>
    [LuaFunction("ai_isEnabled", Class = BindingClass.Query)]
    public LuaResult AiIsEnabled(LuaArgs a) => IsSlot(a.Int(0)) ? LuaResult.Of(ActiveAi(a.Int(0)) is not null) : LuaResult.None;

    /// <summary>
    /// <c>logic.ai_enable(p, profile)</c> S 005b2660: the player guard P and an inactive computer player of the slot; then
    /// <c>NAI::System::ActivatePlayer(player, map info start position of slot p, Lua_ToInt(profile))</c> S 00581c40
    /// (<see cref="ComputerPlayerSystem.ActivateComputer"/>: <c>Player::Activate</c> with the profile of that key, the player's
    /// buildings and harbour flags mirrored). Any active slot qualifies, a human one too. The start position is the map info's
    /// (<c>mapInfo +0x04</c>, bounds-checked in the original); an active player always has one.
    /// </summary>
    [LuaFunction("ai_enable", Class = BindingClass.Sim)]
    public LuaResult AiEnable(LuaArgs a)
    {
        int p = a.Int(0);
        if (!ValidPlayer(p) || Sys<ComputerPlayerSystem>() is not { } ai || ai.AiPlayers.Count <= p || ai.AiPlayers[p].Active)
            return LuaResult.None;
        int profile = a.Int(1);
        if (Sys<MapSystem>() is not { } map || p >= map.Info.StartPositions.Count) return LuaResult.None;
        ai.ActivateComputer(Sys<PlayerTable>()![p], map.Info.StartPositions[p], profile);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_disable(p)</c> S 005add10: guard A, then <c>NAI::Player::Deactivate</c> S 005839a0 (needs, productions,
    /// building mirrors, cells and harbours dropped; the player's buildings stay).
    /// </summary>
    [LuaFunction("ai_disable", Class = BindingClass.Sim)]
    public LuaResult AiDisable(LuaArgs a)
    {
        ActiveAi(a.Int(0))?.Deactivate();
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_allowAttack(p, bool)</c> S 005add70: <c>attackAllowed</c> (+0x9c). Its reader, the AttackSystem (§3.12), is the
    /// military half and not built: the switch is set and stored, nothing acts on it yet.
    /// </summary>
    [LuaFunction("ai_allowAttack", Class = BindingClass.Sim)]
    public LuaResult AiAllowAttack(LuaArgs a) => AiSwitch(a, (ai, on) => ai.AttackAllowed = on);

    /// <summary>
    /// <c>logic.ai_setAllowedAttackCount(p, n)</c> S 005ade50: guard A, then the AI military's remaining attacks
    /// (<c>MilitarySystem +0x144</c>, the AttackSystem's limiter, §3.12). The AttackSystem is the military half: not built.
    /// </summary>
    [LuaFunction("ai_setAllowedAttackCount", Class = BindingClass.Sim)]
    public LuaResult AiSetAllowedAttackCount(LuaArgs a) =>
        ActiveAi(a.Int(0)) is null ? LuaResult.None
            : Unbuilt("logic.ai_setAllowedAttackCount", "the AI military's AttackSystem (ai-player.md §3.12) is not built");

    /// <summary>
    /// <c>logic.ai_setAttackEnable(p, bool)</c> S 005addd0: guard A, then the same field, −1 (unlimited) for true, 0 for false.
    /// Not built (the AttackSystem, §3.12).
    /// </summary>
    [LuaFunction("ai_setAttackEnable", Class = BindingClass.Sim)]
    public LuaResult AiSetAttackEnable(LuaArgs a) =>
        ActiveAi(a.Int(0)) is null ? LuaResult.None
            : Unbuilt("logic.ai_setAttackEnable", "the AI military's AttackSystem (ai-player.md §3.12) is not built");

    /// <summary>
    /// <c>logic.ai_enableExpansion(p, bool)</c> S 005adec0: <c>expansionEnabled</c> (+0x94; the expansion system and cell
    /// clearing read it).
    /// </summary>
    [LuaFunction("ai_enableExpansion", Class = BindingClass.Sim)]
    public LuaResult AiEnableExpansion(LuaArgs a) => AiSwitch(a, (ai, on) => ai.ExpansionEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableNeeds(p, bool)</c> S 005adf20: <c>needsEnabled</c> (+0x96; need creation).
    /// </summary>
    [LuaFunction("ai_enableNeeds", Class = BindingClass.Sim)]
    public LuaResult AiEnableNeeds(LuaArgs a) => AiSwitch(a, (ai, on) => ai.NeedsEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableCoinProduction(p, bool)</c> S 005adf80: <c>coinProductionEnabled</c> (+0x95; the coin need of need
    /// creation; CoinProduction is the military half's).
    /// </summary>
    [LuaFunction("ai_enableCoinProduction", Class = BindingClass.Sim)]
    public LuaResult AiEnableCoinProduction(LuaArgs a) => AiSwitch(a, (ai, on) => ai.CoinProductionEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableForesting(p, bool)</c> S 005adfe0: <c>forestingEnabled</c> (+0x9b; ForesterConstruction).
    /// </summary>
    [LuaFunction("ai_enableForesting", Class = BindingClass.Sim)]
    public LuaResult AiEnableForesting(LuaArgs a) => AiSwitch(a, (ai, on) => ai.ForestingEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableCatapultsLocal(p, bool)</c> S 005ae040: <c>catapultsLocalEnabled</c> (+0x98). Its reader,
    /// CatapultConstruction (§3.14), is the military half: set and stored, nothing acts on it yet.
    /// </summary>
    [LuaFunction("ai_enableCatapultsLocal", Class = BindingClass.Sim)]
    public LuaResult AiEnableCatapultsLocal(LuaArgs a) => AiSwitch(a, (ai, on) => ai.CatapultsLocalEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableSacrifices(p, bool)</c> S 005ae0a0: <c>sacrificesEnabled</c> (+0x97). Its reader, the sacrifice manager
    /// (§3.15), is the military half: set and stored, nothing acts on it yet.
    /// </summary>
    [LuaFunction("ai_enableSacrifices", Class = BindingClass.Sim)]
    public LuaResult AiEnableSacrifices(LuaArgs a) => AiSwitch(a, (ai, on) => ai.SacrificesEnabled = on);

    /// <summary>
    /// <c>logic.ai_enableShipConstruction(p, bool)</c> S 005ae100: <c>shipConstructionEnabled</c> (+0x9a; ShipConstruction).
    /// </summary>
    [LuaFunction("ai_enableShipConstruction", Class = BindingClass.Sim)]
    public LuaResult AiEnableShipConstruction(LuaArgs a) => AiSwitch(a, (ai, on) => ai.ShipConstructionEnabled = on);

    /// <summary>
    /// <c>logic.ai_forbidHarborPosition(p, x, y)</c> S 005ada90: guards A and C; <c>NAI::Player::ForbidHarborPosition</c>
    /// S 005824b0 appends the cell to the forbidden harbour positions (+0xb0), duplicates included.
    /// </summary>
    [LuaFunction("ai_forbidHarborPosition", Class = BindingClass.Sim)]
    public LuaResult AiForbidHarborPosition(LuaArgs a)
    {
        if (ActiveAi(a.Int(0)) is { } ai && ValidCell(a.Int(1), a.Int(2))) ai.ForbidHarborPosition(new MapPos(a.Int(1), a.Int(2)));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_allowHarborPosition(p, x, y)</c> S 005adb50: guards A and C; S 005824c0 erases the first equal cell from
    /// that list (<see cref="AiPlayer.AllowHarborPosition"/>).
    /// </summary>
    [LuaFunction("ai_allowHarborPosition", Class = BindingClass.Sim)]
    public LuaResult AiAllowHarborPosition(LuaArgs a)
    {
        if (ActiveAi(a.Int(0)) is { } ai && ValidCell(a.Int(1), a.Int(2))) ai.AllowHarborPosition(new MapPos(a.Int(1), a.Int(2)));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_forbidAttackingPlayer(p, q)</c> S 005adc10: guards A and <c>q &lt; 8</c>; <c>NAI::Player::AddEnemyExclusion</c>
    /// S 00584840 (<c>q</c> into the enemy exclusions, the game player's ignore-distance flag for <c>q</c> set).
    /// </summary>
    [LuaFunction("ai_forbidAttackingPlayer", Class = BindingClass.Sim)]
    public LuaResult AiForbidAttackingPlayer(LuaArgs a)
    {
        if (ActiveAi(a.Int(0)) is { } ai && IsSlot(a.Int(1))) ai.AddEnemyExclusion(a.Int(1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.ai_allowAttackingPlayer(p, q)</c> S 005adc90: guards A and <c>q &lt; 8</c>; <c>NAI::Player::RemoveEnemyExclusion</c>
    /// S 00583650.
    /// </summary>
    [LuaFunction("ai_allowAttackingPlayer", Class = BindingClass.Sim)]
    public LuaResult AiAllowAttackingPlayer(LuaArgs a)
    {
        if (ActiveAi(a.Int(0)) is { } ai && IsSlot(a.Int(1))) ai.RemoveEnemyExclusion(a.Int(1));
        return LuaResult.None;
    }
}
