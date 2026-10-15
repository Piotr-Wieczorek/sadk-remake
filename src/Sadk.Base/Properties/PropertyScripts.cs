using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Formats.Install;

namespace Sadk.Base.Properties;

/// [seam] What running the property scripts needs from the Lua host, for one data-stage state (lua.md §2.2, §3.3).
/// The coordinator implements it over `Sadk.Lua`'s `LuaState` once that can run chunks, and sets
/// `PropertyScripts.HostFactory`; the tests implement it on MoonSharp. The `properties` table itself is installed by
/// the engine from `base`'s registration (`ModContext.AddLuaLibrary`).
public interface IPropertyScriptHost
{
    /// Calls `onAssigned(name, value)` for every assignment to a global of the state, values converted as for
    /// `LuaArgs` (numbers as `double`). In Lua this is a `__newindex` hook on an empty proxy of the globals table, so
    /// that every assignment passes it, not only the first.
    void HookGlobalAssignments(Action<string, object?> onAssigned);

    /// Defines `Default.CallScript(path)` for the state; it calls `callScript` and returns nothing.
    void SetCallScript(Func<LuaArgs, LuaResult> callScript);

    /// Runs a converted chunk as the original's `LuaScriptHost::RunFile` S 005c9690 does (lua-runtime.md §3.2): a
    /// compile or run-time error ends this chunk only, is logged with its file and line, and is not thrown.
    void RunChunk(byte[] code, string chunkName);
}

/// Runs the original's property scripts in the data stage (lua.md §3.3; properties-data.md §4): `data.lua` from the
/// virtual file system, which loads the 21 others through `Default.CallScript` in its fixed order.
public static class PropertyScripts
{
    /// [seam] Makes the host for a data-stage state; set by whoever owns the Lua runtime. Holds engine code only (no
    /// mod objects), so it survives a mod set's unloading (mods.md §9.3).
    public static Func<LuaState, IPropertyScriptHost>? HostFactory { get; set; }

    /// The request `PropertiesDb::RunPropertyScript("data")` S 0054f8d0 makes.
    public static string DataScript => @"[data]\scripts\properties\data.lua";

    /// Runs `data.lua`. Script paths resolve as the original's `FileScan::ResolvePath` S 006ef8a0 does: by bare file
    /// name over every file of the virtual file system (the converted tree keeps the installation's paths), the folders
    /// deciding only between equal names (`BareNameIndex`); `goods` finds `Goods.lua`. A request that finds no file
    /// runs an empty chunk (lua-runtime.md §3.2 rule 5), logged here.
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
