using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Mods;

/// What a mod's entry point gets (mods.md §7.2): its id, log, Harmony instance (id = mod id) and the registration
/// APIs. Every registration is recorded with the mod as owner, so the engine can take it back when the mod set is
/// unloaded (in-process, decision 2026-10-15).
public sealed class ModContext
{
    public required ModManifest Manifest { get; init; }
    public required ModLog Log { get; init; }
    public required Harmony Harmony { get; init; }
    public required VirtualFileSystem Vfs { get; init; }

    /// The mod set's settings: the mod's own and every other mod's (mods.md §6.2).
    public required ModSettings Settings { get; init; }

    /// Emits intents under the mod's id (mods.md §11a); in a headless run they are only logged.
    public required IntentEmitter Intents { get; init; }

    /// The game's asset cache (client side); null in a headless run.
    public AssetCache? Assets { get; init; }

    /// The mod's own folder in the virtual file system (`mods/<id>/`, assets.md §5.2).
    public string Folder => $"mods/{Manifest.Id}";

    public string Id => Manifest.Id;

    internal readonly List<IDataStage> DataStages = new();
    internal readonly List<ISettingsStage> SettingsStages = new();
    internal readonly List<(LuaContext Context, LuaLibraryEntry Library)> LuaLibraries = new();
    internal readonly List<IAssetLoader> AssetLoaders = new();

    /// The mod's C# part of the data stage.
    public void AddDataStage(IDataStage stage) => DataStages.Add(stage);

    /// The mod's settings declarations (mods.md §6.2).
    public void AddSettingsStage(ISettingsStage stage) => SettingsStages.Add(stage);

    /// A Lua library for every new state of a context (`properties` for the data stage, `logic` for matches): a class
    /// with `[LuaLibrary]` and `[LuaFunction]` attributes (lua.md §10), installed as a global table.
    public void AddLuaLibrary(LuaContext context, LuaLibrary library) =>
        LuaLibraries.Add((context, new LuaLibraryEntry(library.TableName, Id, state => state.Install(library))));

    /// A library installed by code of its own (a table built by hand).
    public void AddLuaLibrary(LuaContext context, string name, Action<LuaState> install) =>
        LuaLibraries.Add((context, new LuaLibraryEntry(name, Id, install)));

    /// A loader for an asset format (assets.md §5.2).
    public void AddAssetLoader(IAssetLoader loader) => AssetLoaders.Add(loader);
}
