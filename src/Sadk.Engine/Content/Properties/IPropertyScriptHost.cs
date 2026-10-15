using Sadk.Engine.Lua;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// What running property scripts needs from the Lua host, for one data-stage state (lua.md §2.2, §3.3). The engine makes
/// one for the data-stage state of a mod set (<see cref="LuaPropertyScriptHost"/>) and hands it to every data stage
/// (<c>DataStageContext.ScriptHost</c>); the tests implement it on MoonSharp.
/// </summary>
public interface IPropertyScriptHost
{
    /// <summary>
    /// Calls <c>onAssigned(name, value)</c> for every assignment to a global of the state, values converted as for
    /// <c>LuaArgs</c> (numbers as <c>double</c>). In Lua this is a <c>__newindex</c> hook on an empty proxy of the globals table, so
    /// that every assignment passes it, not only the first.
    /// </summary>
    void HookGlobalAssignments(Action<string, object?> onAssigned);

    /// <summary>
    /// Defines <c>Default.CallScript(path)</c> for the state; it calls <c>callScript</c> and returns nothing.
    /// </summary>
    void SetCallScript(Func<LuaArgs, LuaResult> callScript);

    /// <summary>
    /// Runs a converted chunk as the original's <c>LuaScriptHost::RunFile</c> S 005c9690 does (lua-runtime.md §3.2): a
    /// compile or run-time error ends this chunk only, is logged with its file and line, and is not thrown.
    /// </summary>
    void RunChunk(byte[] code, string chunkName);
}
