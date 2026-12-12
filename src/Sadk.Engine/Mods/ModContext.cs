using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Mods;

/// <summary>
/// What a mod's entry point gets (mods.md §7.2): its id, log, Harmony instance (id = mod id) and the registration
/// APIs. Every registration is recorded with the mod as owner, so the engine can take it back when the mod set is
/// unloaded (in-process, decision 2026-10-15). A registration of an open registry that hands back an <see cref="IDisposable"/>
/// (a map layer, a character family, a rich tip, a render global, a <see cref="NamedRegistry{T}"/> entry) is given to
/// <see cref="Own{T}"/> and taken back with the set, also when the mod's load failed.
/// </summary>
[ModApi]
public sealed class ModContext
{
    public required ModManifest Manifest { get; init; }
    public required ModLog Log { get; init; }
    public required Harmony Harmony { get; init; }
    public required VirtualFileSystem Vfs { get; init; }

    /// <summary>
    /// The mod set's settings: the mod's own and every other mod's (mods.md §6.2).
    /// </summary>
    public required ModSettings Settings { get; init; }

    /// <summary>
    /// Emits intents under the mod's id (mods.md §11a); in a headless run they are only logged.
    /// </summary>
    public required IntentEmitter Intents { get; init; }

    /// <summary>
    /// The game's asset cache (client side); null in a headless run.
    /// </summary>
    public AssetCache? Assets { get; init; }

    /// <summary>
    /// The game's texts by key (docs/remake/assets.md §8; also reachable as <c>Sadk.Engine.Text.Locale</c>); null when the
    /// runner has none.
    /// </summary>
    public Text.TextService? Text { get; init; }

    /// <summary>
    /// The map the game is in and whether the player let its code run (docs/remake/map-editor.md §6.3); null in a run without
    /// modes (headless).
    /// </summary>
    public MapAdmission? EnteredMap { get; init; }

    /// <summary>
    /// The player's mods and what maps bring and need of them (docs/remake/map-editor.md §6.1); null in a run without modes
    /// (headless).
    /// </summary>
    public MapGate? Maps { get; init; }

    /// <summary>
    /// Always 0: the original's build checksum (<c>GameData_ComputeBuildChecksum</c> S 005ab800) was the join hash of matches
    /// with the original client, which the remake no longer plays with. A remake's join hash is
    /// <c>NetSession.ContentHash</c> of the match identity (<c>MatchIdentity.Of</c>).
    /// </summary>
    [Obsolete("always 0: the remake plays only with remakes; a join hash is NetSession.ContentHash(MatchIdentity.Of(ctx.Simulation, ctx.Registry)); removed in 0.4", DiagnosticId = "SADK0001")]
    public uint OriginalBuildChecksum { get => 0; init { } }

    /// <summary>
    /// The mod's own folder in the virtual file system (<c>mods/&lt;id&gt;/</c>, assets.md §5.2).
    /// </summary>
    public string Folder => $"mods/{Manifest.Id}";

    public string Id => Manifest.Id;

    /// <summary>
    /// The mod set's registry (mods.md §6.4): filled by the data stage, frozen before any mode or overlay is made, so client
    /// code reads it from then on.
    /// </summary>
    public Registry.Registry Registry { get; internal set; } = null!;

    /// <summary>
    /// The mod set's presentation documents (mods.md §6.6): the original's settings XML and every other presentation file,
    /// merged over the layers and patched; null until the data stage is done.
    /// </summary>
    public PresentationDocuments? Documents { get; internal set; }

    /// <summary>
    /// The mod set's simulation code (docs/remake/sim-boundary.md §7): every mod's game commands and the systems of the
    /// tick in their order, from which a match's world is made (<c>new World(ctx.Simulation, setup)</c>); null until the
    /// set's code is loaded.
    /// </summary>
    public Sadk.Engine.Simulation.SimulationCatalog? Simulation { get; internal set; }

    /// <summary>
    /// The mod set's match set (docs/remake/mods.md §9.1, <c>ModSet.MatchSet</c>): its simulation mods in load order, as id
    /// and version, which a command log records.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> MatchSet { get; internal set; } = Array.Empty<(string, string)>();

    /// <summary>
    /// What a match's map script state needs from the mod set (<c>ModSet.MatchScripts</c>): the match libraries and the
    /// data stage's create recording for the vocabulary replay (docs/remake/lua.md §2.2); null until the set is loaded.
    /// </summary>
    public Sadk.Engine.Simulation.MatchScriptSupport? MatchScripts { get; internal set; }

    /// <summary>
    /// The patchers of a simulation failure (mod-surface.md §3.2 P10, <c>ModSet.Blame</c>): the mods whose patched methods
    /// or patch code are on the exception's stack, and every patch of the mod set on simulation code. What a match shows and
    /// logs when its simulation stops; <see cref="PatchBlame.None"/> before the set's entry points ran and after it
    /// is unloaded.
    /// </summary>
    public PatchBlame PatchersOf(Exception failure) => PatchSet?.Blame(failure) ?? PatchBlame.None;

    // the set whose patches PatchersOf reads, from its first survey of the patches on (ModSet.Patches.cs)
    internal ModSet? PatchSet;

    internal readonly List<IDataStage> DataStages = new();
    internal readonly List<ISettingsStage> SettingsStages = new();
    internal readonly List<(LuaContext Context, LuaLibraryEntry Library)> LuaLibraries = new();
    internal readonly List<IAssetLoader> AssetLoaders = new();
    internal readonly List<IDisposable> Owned = new();

    /// <summary>
    /// The mod's C# part of the data stage.
    /// </summary>
    public void AddDataStage(IDataStage stage) => DataStages.Add(stage);

    /// <summary>
    /// The mod's settings declarations (mods.md §6.2).
    /// </summary>
    public void AddSettingsStage(ISettingsStage stage) => SettingsStages.Add(stage);

    /// <summary>
    /// A Lua library for every new state of a context (<c>properties</c> for the data stage, <c>logic</c> for matches): a class
    /// with <c>[LuaLibrary]</c> and <c>[LuaFunction]</c> attributes (lua.md §10), installed as a global table. A binding whose
    /// class the context may not have (<see cref="BindingClasses.AllowedIn"/>) fails the mod's load, naming the binding.
    /// </summary>
    public void AddLuaLibrary(LuaContext context, LuaLibrary library)
    {
        LuaBinder.CheckClasses(library, context);
        LuaLibraries.Add((context, new LuaLibraryEntry(library.TableName, Id, state => state.Install(library))));
    }

    /// <summary>
    /// Functions added to a table another mod's library installs (core.game's <c>logic</c> for the map scripts): the class's
    /// <c>[LuaFunction]</c> methods go into the global table its <c>[LuaLibrary]</c> names, after the libraries of the mods
    /// loaded before, so the table keeps every function of theirs and a function of the same name replaces only that one
    /// (<see cref="AddLuaLibrary(LuaContext, LuaLibrary)"/> replaces the whole library of the name). The binding classes are
    /// checked as for a library of its own.
    /// <code><![CDATA[
    /// [LuaLibrary("logic")]
    /// public sealed class HillFunctions : MapScriptLibrary
    /// {
    ///     [LuaFunction("hill_getHolder")]
    ///     public LuaResult Holder(LuaArgs a) => LuaResult.One(World.System<Hill>().Holder);
    /// }
    /// // in OnLoad: ctx.ExtendLuaTable(LuaContext.Match, new HillFunctions());
    /// ]]></code>
    /// </summary>
    public void ExtendLuaTable(LuaContext context, LuaLibrary library)
    {
        LuaBinder.CheckClasses(library, context);
        LuaLibraries.Add((context, new LuaLibraryEntry($"{library.TableName}+{Id}:{library.GetType().FullName}", Id,
            state => state.Install(library))));
    }

    /// <summary>
    /// A library installed by code of its own (a table built by hand).
    /// </summary>
    public void AddLuaLibrary(LuaContext context, string name, Action<LuaState> install) =>
        LuaLibraries.Add((context, new LuaLibraryEntry(name, Id, install)));

    /// <summary>
    /// A loader for an asset format (assets.md §5.2).
    /// </summary>
    public void AddAssetLoader(IAssetLoader loader) => AssetLoaders.Add(loader);

    /// <summary>
    /// Hands a registration to the engine: it is disposed when the mod set is unloaded, after the mod's <c>OnUnload</c>, the
    /// last one handed over first; also when the set's load failed and no <c>OnUnload</c> runs.
    /// <code><![CDATA[
    /// ctx.Own(WorldLayers.Register("core.game.map", "mymod.grid", 500, () => new GridLayer()));
    /// ]]></code>
    /// </summary>
    public T Own<T>(T registration) where T : IDisposable
    {
        Owned.Add(registration);
        return registration;
    }

    /// <summary>
    /// <see cref="Own{T}"/> for each of several registrations, in their order.
    /// </summary>
    public void OwnAll(IEnumerable<IDisposable> registrations) => Owned.AddRange(registrations);
}
