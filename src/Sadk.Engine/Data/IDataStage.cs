using Sadk.Engine.Assets;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Data;

/// <summary>
/// The data stage's sub-stages, each run over all mods in load order before the next starts (mods.md §6.3).
/// </summary>
[ModApi]
public enum DataSubStage { Definitions, Updates, FinalFixes }

/// <summary>
/// A mod's C# part of the data stage (mods.md §6.3): runs before the mod's Lua file of the same sub-stage
/// (<c>data/data.lua</c>, <c>data/data-updates.lua</c>, <c>data/data-final-fixes.lua</c>).
/// </summary>
[ModApi]
public interface IDataStage
{
    void Definitions(DataStageContext ctx) { }
    void Updates(DataStageContext ctx) { }
    void FinalFixes(DataStageContext ctx) { }
}

/// <summary>
/// What a mod's data-stage code sees. One registry, one property database and one Lua data-stage state are shared by all
/// mods of a run (lua.md §2.2); the context names the mod that is running.
/// </summary>
[ModApi]
public sealed class DataStageContext
{
    public required string ModId { get; init; }
    public required DataSubStage Stage { get; init; }
    public required Registry.Registry Registry { get; init; }
    public required LuaState Lua { get; init; }
    public required VirtualFileSystem Vfs { get; init; }
    public required ModLog Log { get; init; }

    /// <summary>
    /// The engine's property database: the registry's record kinds with the original's create rules (<c>Create</c>,
    /// <c>CreateNamed</c>, the singleton blocks); the same one the <c>properties</c> table of <see cref="Lua"/> writes to. A record
    /// created through it while this mod runs is the mod's.
    /// </summary>
    public required Content.Properties.PropertyDatabase Properties { get; init; }

    /// <summary>
    /// The data-stage state's script host: runs chunks with the global naming of records (lua.md §3.3) and defines
    /// <c>Default.CallScript</c>.
    /// </summary>
    public required Content.Properties.IPropertyScriptHost ScriptHost { get; init; }
}
