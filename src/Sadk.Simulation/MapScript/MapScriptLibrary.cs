using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// Base of the map script's binding tables (<c>logic</c>, <c>menu</c>, <c>ui</c>, <c>gfx</c>, <c>Default</c>; docs/remake/lua.md §5,
/// §6, §10): the world of the calling state and the original's shared guards (lua-runtime.md §2.3). One library instance
/// serves every match state; the world is found through the calling state (<see cref="MapScriptSystem.Of"/>).
/// <para>
/// A mod's map-script functions derive from it too: its own table (<c>ModContext.AddLuaLibrary</c>) or functions added to one
/// of core.game's tables (<c>ModContext.ExtendLuaTable</c>: <c>[LuaLibrary("logic")]</c> keeps every function of the original's
/// <c>logic</c> table and adds, or replaces, only the mod's).
/// </para>
/// </summary>
[Sadk.Engine.ModApi]
public abstract class MapScriptLibrary : LuaLibrary
{
    /// <summary>
    /// The map-script system of the calling state's world.
    /// </summary>
    protected static MapScriptSystem Script => MapScriptSystem.Of(State);

    /// <summary>
    /// The calling state's world.
    /// </summary>
    protected static World World => Script.World;

    /// <summary>
    /// A system of the world; null when the mod set has none of that type.
    /// </summary>
    protected static T? Sys<T>() where T : SimSystem => World.TryGetSystem<T>(out var s) ? s : null;

    /// <summary>
    /// The player guard (<c>LuaGame_IsValidPlayerArg</c> S 005ac9c0): <c>(unsigned) player &lt; 8</c> and the player table entry
    /// is active.
    /// </summary>
    protected static bool ValidPlayer(int player) => Sys<PlayerTable>() is { } table && table.IsActive(player);

    /// <summary>
    /// The guard of the bindings that test only <c>player &lt; 8</c>.
    /// </summary>
    protected static bool IsSlot(int player) => PlayerTable.IsSlot(player);

    /// <summary>
    /// The cell guard (<c>LuaGame_IsValidMapCellArg</c> S 005ac8f0): <c>0 &lt;= x &lt; width</c> and <c>0 &lt;= y &lt; height</c>.
    /// </summary>
    protected static bool ValidCell(int x, int y) =>
        World.Map is { } map && x >= 0 && y >= 0 && x < map.Width && y < map.Height;

    /// <summary>
    /// A call the remake does not provide yet (its system or operation is not ported; the binding's doc names it as a
    /// <c>[TODO]</c>): reported once per binding (the log,
    /// <see cref="MapScriptSystem.Reports"/>), then answered with the original's neutral result, by default no value (the
    /// failed-guard convention; a predicate reads it as nil).
    /// </summary>
    protected static LuaResult Unbuilt(string function, string why, LuaResult? neutral = null)
    {
        Script.ReportOnce("unbuilt:" + function, $"{function} is not built yet ({why}); it returns {(neutral is { Values.Length: > 0 } n ? string.Join(", ", n.Values) : "no value")}");
        return neutral ?? LuaResult.None;
    }

    /// <summary>
    /// A presentation request (<see cref="ScriptUi"/>) with the call's arguments, for every human player (lua.md §6.1); returns
    /// no value, as the original's UI bindings do.
    /// </summary>
    protected static LuaResult Ui(string function, LuaArgs a, int player = -1)
    {
        var args = new object?[a.Count];
        for (int i = 0; i < args.Length; i++)
            args[i] = a.Raw(i) switch
            {
                ILuaTable or LuaOpaque => null,
                var v => v,
            };
        World.Emit(new ScriptUi(player, function, args));
        return LuaResult.None;
    }

    /// <summary>
    /// A cell as the bindings take it: two integers.
    /// </summary>
    protected static MapPos Cell(LuaArgs a, int i) => new(a.Int(i), a.Int(i + 1));

    /// <summary>
    /// A position result: two integers <c>x, y</c>.
    /// </summary>
    protected static LuaResult Position(MapPos p) => LuaResult.Many(p.X, p.Y);
}

/// <summary>
/// The original's <c>Default</c> table for the map script (<c>LuaScriptHost_ctor</c> S 005c8ef0 registers it; lua-runtime.md
/// §3.2, §3.3): <c>CallScript</c>, the scripts' include, and the three functions no shipped script uses.
/// </summary>
[LuaLibrary("Default")]
public sealed class DefaultLibrary : MapScriptLibrary
{
    /// <summary>
    /// <c>Default.CallScript(path)</c> S 005cdfb0: <see cref="MapScriptSystem"/> resolves and runs the file; no value.
    /// </summary>
    [LuaFunction("CallScript", Class = BindingClass.Sim)]
    public LuaResult CallScript(LuaArgs a)
    {
        Script.CallScript(a.String(0));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>Default.WriteToLog(text)</c> S 005cdde0: nothing in the original; the remake writes the line to the log.
    /// </summary>
    [LuaFunction("WriteToLog", Class = BindingClass.Ui)]
    public LuaResult WriteToLog(LuaArgs a)
    {
        Script.Log($"Default.WriteToLog: {(a.Raw(0) is string or double ? a.String(0) : "")}");
        return LuaResult.None;
    }

    /// <summary>
    /// <c>Default.Break()</c> S 005cdf10: an optional debugger DLL's break, else nothing.
    /// </summary>
    [LuaFunction("Break", Class = BindingClass.Ui)]
    public LuaResult Break(LuaArgs a) => LuaResult.None;

    /// <summary>
    /// <c>Default.Wait(seconds)</c> S 005cde50 yields the calling thread by wall time; no shipped script calls it, and the
    /// remake's wait by ticks (lua.md §2.8) is a [TODO] S 005cde50: not built, the call is reported once.
    /// </summary>
    [LuaFunction("Wait", Class = BindingClass.Local)]
    public LuaResult Wait(LuaArgs a) => Unbuilt("Default.Wait", "waits by ticks, lua.md §2.8");
}
