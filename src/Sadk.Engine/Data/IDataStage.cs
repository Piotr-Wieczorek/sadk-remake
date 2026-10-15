using Sadk.Engine.Assets;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Data;

/// The data stage's sub-stages, each run over all mods in load order before the next starts (mods.md §6.3).
public enum DataSubStage { Definitions, Updates, FinalFixes }

/// A mod's C# part of the data stage (mods.md §6.3): runs before the mod's Lua file of the same sub-stage
/// (`data/data.lua`, `data/data-updates.lua`, `data/data-final-fixes.lua`).
public interface IDataStage
{
    void Definitions(DataStageContext ctx) { }
    void Updates(DataStageContext ctx) { }
    void FinalFixes(DataStageContext ctx) { }
}

/// What a mod's data-stage code sees. One registry and one Lua data-stage state are shared by all mods of a run
/// (lua.md §2.2); the context names the mod that is running.
public sealed class DataStageContext
{
    public required string ModId { get; init; }
    public required DataSubStage Stage { get; init; }
    public required Registry.Registry Registry { get; init; }
    public required LuaState Lua { get; init; }
    public required VirtualFileSystem Vfs { get; init; }
    public required ModLog Log { get; init; }
}
