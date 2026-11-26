using Core.Game.Map;
using Core.Game.Victory;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The original's <c>logic</c> table (<c>GameScript_RegisterLuaLibraries</c> S 005b2990; lua-surface.md §3.6, lua-runtime.md
/// §3.6; docs/remake/lua.md §5.2): reading and changing the simulation from a map script. One partial file per group: time,
/// random, user, script data, quests and the scenario victory here; players, village, map, ships, computer players and
/// settlers in their own files. Every binding follows the original's conventions (truncated integers, 0 is true, no value on
/// a failed guard); a call whose system or operation is not ported (a <c>[TODO]</c> in its doc) is reported once and returns
/// the original's neutral value.
/// <para>
/// The original registers <c>logic</c> only in an offline session (S 00784d40, S 004083d0); the remake registers it in every
/// match state until the network session exists (lua.md §4.5 leaves the compatibility-mode rule to the maintainer).
/// </para>
/// </summary>
[LuaLibrary("logic")]
public sealed partial class LogicLibrary : MapScriptLibrary
{
    // ---- time, random, user (S 005ad6d0, S 005ad6f0, S 005ad710, S 005bdda0)

    /// <summary>
    /// <c>logic.getTick()</c> S 005ad6d0: the tick counter, −1 before the first tick.
    /// </summary>
    [LuaFunction("getTick", Class = BindingClass.Query)]
    public LuaResult GetTick(LuaArgs a) => LuaResult.Of(World.Tick);

    /// <summary>
    /// <c>logic.getSpeed()</c> S 005ad6f0: the local game speed (<c>UserProfile+0x24</c>) in the original; the remake answers the
    /// session's speed, the same on every machine (lua.md §5.2). A script only runs while the game runs, so the original's 0
    /// of a paused game never reaches it from <c>onLogicTick</c>.
    /// <para>
    /// While a cinematic runs (from <c>menu.startCinematic</c> to <see cref="CinematicFinished"/>, <see cref="GameCinematic"/>) it
    /// answers 1.0: the original's cinematic screen sets the profile's float to 1 for its pages and its end
    /// (<c>nMenu::Cinematic::Update</c> S 005fb3e0) and sets the kept speed again when it closes (<c>OnHide</c> S 005faee0). Its
    /// fade-in and fade-out ramps (1.5 s and 1 s of real time) give values between that depend on the frame times, which the
    /// simulation cannot read; there, and for a speed the player sets while the pages show, the answer stays 1.0. The ticks'
    /// rate follows the ramp in the presentation (<c>SimHost.SetLocalTimeScale</c>).
    /// </para>
    /// </summary>
    [LuaFunction("getSpeed", Class = BindingClass.Local)]
    public LuaResult GetSpeed(LuaArgs a) =>
        LuaResult.Of(Sys<Sacrifices.SacrificeSystem>() is { CinematicActive: true } ? 1f : (float)World.Session.GameSpeed);

    /// <summary>
    /// <c>logic.getRandom(max)</c> S 005ad710: one draw of the simulation generator (<c>LogicRandom_Next</c>), <c>value % (max + 1)</c>
    /// with C's signed division; <c>max</c> truncated, nil counts as 0 and still draws. <c>max = −1</c> divides by zero in the
    /// original; a Lua error here (after the draw).
    /// </summary>
    [LuaFunction("getRandom", Class = BindingClass.Rng)]
    public LuaResult GetRandom(LuaArgs a)
    {
        int max = a.Int(0);
        int value = unchecked((int)World.Random.Next());
        int divisor = unchecked(max + 1);
        if (divisor == 0) throw new LuaBindingException("division by zero (max = -1)");
        if (divisor == -1) return LuaResult.Of(0);
        return LuaResult.Of(value % divisor);
    }

    /// <summary>
    /// <c>logic.pl_getUser()</c> S 005bdda0: the first active slot with a local human, slot 0 if none
    /// (<see cref="MapScriptSystem.LocalPlayer"/>).
    /// </summary>
    [LuaFunction("pl_getUser", Class = BindingClass.Local)]
    public LuaResult GetUser(LuaArgs a) => LuaResult.Of(Script.LocalPlayer);

    // ---- script data (S 005b28b0, S 005b24d0)

    /// <summary>
    /// <c>logic.sd_setValue(key, value)</c> S 005b28b0: <c>store[key] = Lua_ToInt(value)</c>, truncated; booleans, nil and tables
    /// store 0. Nothing while no map script is loaded.
    /// </summary>
    [LuaFunction("sd_setValue", Class = BindingClass.Sim)]
    public LuaResult SetValue(LuaArgs a)
    {
        var script = Script;
        if (!script.HasScript) return LuaResult.None;
        script.Data[a.String(0)] = a.Int(1);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.sd_getValue(key)</c> S 005b24d0: the stored value, or no value when the key is absent.
    /// </summary>
    [LuaFunction("sd_getValue", Class = BindingClass.Query)]
    public LuaResult GetValue(LuaArgs a) =>
        Script.Data.TryGetValue(a.String(0), out int v) ? LuaResult.Of(v) : LuaResult.None;

    // ---- quests (S 005b1670, S 005b1850, S 005b1980, S 005b1ab0, S 005af580..005af790, S 005b1be0)

    /// <summary>
    /// The quest guard of every <c>q_*</c> but <c>q_add</c> and <c>q_isValid</c>: a slot index and the slot in use.
    /// </summary>
    static bool UsedSlot(int i) => QuestSlots.IsSlot(i) && Script.Quests[i].InUse;

    /// <summary>
    /// <c>logic.q_isValid(i)</c>: the slot is in use; no value for an index ≥ 40.
    /// </summary>
    [LuaFunction("q_isValid", Class = BindingClass.Query)]
    public LuaResult IsValid(LuaArgs a)
    {
        int i = a.Int(0);
        return QuestSlots.IsSlot(i) ? LuaResult.Of(Script.Quests[i].InUse) : LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_add(i, name, kind, x, y, visible)</c> S 005b1670: only into an unused slot. <c>Quest::Init</c> (the text is kept);
    /// when the match ticks (<c>tickCounter != −1</c>) and the quest is visible, message type 7 <c>!New main quest</c> (kind 0)
    /// or <c>!New sub quest</c> to the local player with the name, at the marker; the quest log selects the quest
    /// (presentation, from the event).
    /// </summary>
    [LuaFunction("q_add", Class = BindingClass.Sim)]
    public LuaResult Add(LuaArgs a)
    {
        int i = a.Int(0);
        var script = Script;
        if (!QuestSlots.IsSlot(i) || script.Quests[i].InUse) return LuaResult.None;
        string name = a.String(1);
        int kind = a.Int(2);
        var marker = Cell(a, 3);
        bool visible = a.Bool(5);
        script.Quests.SetQuest(i, name, kind, marker, visible, World.Tick, World);
        if (World.Tick != -1 && visible) QuestMessage(kind == 0 ? "!New main quest" : "!New sub quest", name, marker);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_remove(i)</c>: kind 2, the id cleared (<c>Quests::ClearQuestSlot</c> S 00536310).
    /// </summary>
    [LuaFunction("q_remove", Class = BindingClass.Sim)]
    public LuaResult Remove(LuaArgs a)
    {
        int i = a.Int(0);
        if (UsedSlot(i)) Script.Quests.Clear(i, World);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_finish(i, notify)</c>: finished; with <c>notify</c>, message type 7 <c>!main quest finished</c> /
    /// <c>!sub quest finished</c> with the quest's id, at its marker.
    /// </summary>
    [LuaFunction("q_finish", Class = BindingClass.Sim)]
    public LuaResult Finish(LuaArgs a) => SetFlag(a, "!main quest finished", "!sub quest finished", finished: true);

    /// <summary>
    /// <c>logic.q_failed(i, notify)</c>: failed; with <c>notify</c>, <c>!main quest failed</c> / <c>!sub quest failed</c>.
    /// </summary>
    [LuaFunction("q_failed", Class = BindingClass.Sim)]
    public LuaResult Failed(LuaArgs a) => SetFlag(a, "!main quest failed", "!sub quest failed", failed: true);

    /// <summary>
    /// <c>logic.q_reset(i, notify)</c>: finished and failed cleared; with <c>notify</c>, <c>!New main quest</c> / <c>!New sub quest</c>.
    /// </summary>
    [LuaFunction("q_reset", Class = BindingClass.Sim)]
    public LuaResult Reset(LuaArgs a) => SetFlag(a, "!New main quest", "!New sub quest", finished: false, failed: false);

    LuaResult SetFlag(LuaArgs a, string mainKey, string subKey, bool? finished = null, bool? failed = null)
    {
        int i = a.Int(0);
        if (!UsedSlot(i)) return LuaResult.None;
        var script = Script;
        script.Quests.Set(i, World, finished: finished, failed: failed);
        if (a.Bool(1))
        {
            var slot = script.Quests[i];
            QuestMessage(slot.Kind == 0 ? mainKey : subKey, slot.Id, slot.Marker);
        }
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_hide(i)</c>: invisible.
    /// </summary>
    [LuaFunction("q_hide", Class = BindingClass.Sim)]
    public LuaResult Hide(LuaArgs a)
    {
        int i = a.Int(0);
        if (UsedSlot(i)) Script.Quests.Set(i, World, visible: false);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_isVisible(i)</c>.
    /// </summary>
    [LuaFunction("q_isVisible", Class = BindingClass.Query)]
    public LuaResult IsVisible(LuaArgs a) => Flag(a, s => s.Visible);

    /// <summary>
    /// <c>logic.q_isFinished(i)</c>.
    /// </summary>
    [LuaFunction("q_isFinished", Class = BindingClass.Query)]
    public LuaResult IsFinished(LuaArgs a) => Flag(a, s => s.Finished);

    /// <summary>
    /// <c>logic.q_isFailed(i)</c>.
    /// </summary>
    [LuaFunction("q_isFailed", Class = BindingClass.Query)]
    public LuaResult IsFailed(LuaArgs a) => Flag(a, s => s.Failed);

    static LuaResult Flag(LuaArgs a, Func<QuestSlot, bool> read)
    {
        int i = a.Int(0);
        return UsedSlot(i) ? LuaResult.Of(read(Script.Quests[i])) : LuaResult.None;
    }

    /// <summary>
    /// <c>logic.q_updateInfo(i, text)</c>: a different text is stored with the tick of the change (<c>Quest::SetText</c> S 00536390).
    /// </summary>
    [LuaFunction("q_updateInfo", Class = BindingClass.Sim)]
    public LuaResult UpdateInfo(LuaArgs a)
    {
        int i = a.Int(0);
        if (UsedSlot(i)) Script.Quests.SetText(i, a.String(1), World.Tick, World);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.victory_setupQuests()</c> S 005b1be0: the win condition (<c>MapInfo+0x1c8</c>) becomes 5, the scenario: the main
    /// quests decide the match, and the victory code keeps away from slot 0 (players-victory.md §3.6).
    /// </summary>
    [LuaFunction("victory_setupQuests", Class = BindingClass.Sim)]
    public LuaResult SetupQuests(LuaArgs a)
    {
        if (Sys<MapSystem>() is { } map) map.Info.WinCondition = WinConditions.Scenario;
        return LuaResult.None;
    }

    /// <summary>
    /// A quest message (type 7) to the local player, with the quest's name as its argument, at the marker
    /// (quests-sacrifices-stats.md §3.1.2).
    /// </summary>
    static void QuestMessage(string key, string name, MapPos marker) =>
        World.Emit(new MessagePosted(Script.LocalPlayer, key, QuestMessageType, marker) { Args = new[] { name } });

    /// <summary>
    /// The message type of the quest messages.
    /// </summary>
    public static int QuestMessageType => 7;
}
