using MoonSharp.Interpreter;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// The property-script seam on the engine's data-stage state (lua.md §3.3): chunks run in an empty proxy of the globals whose
/// <c>__newindex</c> sees every assignment, so the first global a create call's id is assigned to names the entry; the
/// proxy becomes the state's chunk environment, so the later mods' <c>data*.lua</c> pass the same hook. <c>Default.CallScript</c>
/// is a function of the state; a chunk's error ends that chunk only and is logged, as the original's <c>RunFile</c> does
/// (lua-runtime.md §3.2).
/// </summary>
public sealed class LuaPropertyScriptHost : IPropertyScriptHost
{
    readonly LuaState state;
    Action<string, object?>? onAssigned;

    public LuaPropertyScriptHost(LuaState state)
    {
        this.state = state;
        var script = state.Script;
        var env = new Table(script);
        var meta = new Table(script);
        meta["__index"] = script.Globals;
        meta["__newindex"] = DynValue.NewCallback((_, args) =>
        {
            var key = args[1];
            var value = args[2];
            if (key.Type == DataType.String) Guard(() => onAssigned?.Invoke(key.String, LuaValues.ToPlain(value, state)));
            script.Globals.Set(key, value);
            return DynValue.Nil;
        });
        env.MetaTable = meta;
        state.ChunkEnvironment = env;
    }

    public void HookGlobalAssignments(Action<string, object?> hook) => onAssigned = hook;

    public void SetCallScript(Func<LuaArgs, LuaResult> callScript)
    {
        var script = state.Script;
        var table = script.Globals.Get("Default").Table ?? new Table(script);
        table["CallScript"] = DynValue.NewCallback((_, args) =>
        {
            var values = new object?[args.Count];
            for (int i = 0; i < args.Count; i++) values[i] = LuaValues.ToPlain(args[i], state);
            LuaResult r = default;
            Guard(() => r = callScript(new LuaArgs(values)));
            return LuaValues.FromResult(r, script);
        });
        script.Globals["Default"] = table;
    }

    public void RunChunk(byte[] code, string chunkName) => state.RunChunk(code, chunkName);

    static void Guard(Action action)
    {
        try { action(); }
        catch (LuaBindingException e) { throw new ScriptRuntimeException(e.Message); }
    }
}
