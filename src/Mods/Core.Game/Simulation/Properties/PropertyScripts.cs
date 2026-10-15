using Sadk.Engine.Assets;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Formats.Install;

namespace Core.Game.Properties;

/// <summary>
/// Runs the original's property scripts in the data stage (lua.md §3.3; properties-data.md §4): <c>data.lua</c> from the
/// virtual file system, which loads the 21 others through <c>Default.CallScript</c> in its fixed order. They fill the
/// engine's registry through the engine's <c>properties</c> API; this runner is core.game's: the content, not the types.
/// </summary>
public static class PropertyScripts
{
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
