using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Formats.Install;

namespace Core.Game.Properties;

/// <summary>
/// [seam] What running the property scripts needs from the Lua host, for one data-stage state (lua.md §2.2, §3.3).
/// The coordinator implements it over <c>Sadk.Lua</c>'s <c>LuaState</c> once that can run chunks, and sets
/// <c>PropertyScripts.HostFactory</c>; the tests implement it on MoonSharp. The <c>properties</c> table itself is installed by
/// the engine from core.game's registration (<c>ModContext.AddLuaLibrary</c>).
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

/// <summary>
/// Runs the original's property scripts in the data stage (lua.md §3.3; properties-data.md §4): <c>data.lua</c> from the
/// virtual file system, which loads the 21 others through <c>Default.CallScript</c> in its fixed order.
/// </summary>
public static class PropertyScripts
{
    /// <summary>
    /// Makes the host for a data-stage state: the engine's Lua host by default; tests may run the scripts on another.
    /// </summary>
    public static Func<LuaState, IPropertyScriptHost>? HostFactory { get; set; } = state => new LuaPropertyScriptHost(state);

    /// <summary>
    /// The request <c>PropertiesDb::RunPropertyScript("data")</c> S 0054f8d0 makes.
    /// </summary>
    public static string DataScript => @"[data]\scripts\properties\data.lua";

    /// <summary>
    /// Runs <c>data.lua</c>. Script paths resolve as the original's <c>FileScan::ResolvePath</c> S 006ef8a0 does: by bare file
    /// name over every file of the virtual file system (the converted tree keeps the installation's paths), the folders
    /// deciding only between equal names (<c>BareNameIndex</c>); <c>goods</c> finds <c>Goods.lua</c>. A request that finds no file
    /// runs an empty chunk (lua-runtime.md §3.2 rule 5), logged here.
    /// </summary>
    public static void Run(VirtualFileSystem vfs, ModLog log, PropertyDatabase db, IPropertyScriptHost host)
    {
        var index = new BareNameIndex(vfs.EnumerateFiles().Select(e => e.Path));
        host.HookGlobalAssignments(db.OnGlobalAssigned);
        host.SetCallScript(a =>
        {
            CallScript(a.String(0));
            return LuaResult.None;
        });
        CallScript(DataScript);

        void CallScript(string request)
        {
            var path = index.Resolve(request);
            var entry = path is null ? null : vfs.Find(path);
            if (entry is null)
            {
                log.Warning($"Default.CallScript: no file for {request}; it runs as an empty chunk");
                return;
            }
            host.RunChunk(vfs.ReadAllBytes(entry), entry.Path);
        }
    }
}
