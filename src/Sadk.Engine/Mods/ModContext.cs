using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Mods;

/// <summary>
/// What a mod's entry point gets (mods.md §7.2): its id, log, Harmony instance (id = mod id) and the registration
/// APIs. Every registration is recorded with the mod as owner, so the engine can take it back when the mod set is
/// unloaded (in-process, decision 2026-10-15). An entry of an open registry (a map layer, a HUD widget, an info box, a
/// character family, a rich tip) is registered with <see cref="Register{T}"/> and is the mod's by construction: it goes with
/// the mod, with no handle to keep. Only what the mod makes itself and must undo (a render global, an input action, an event
/// subscription wrapped in a disposable) is given to <see cref="Own{T}"/> and taken back with the set, also when the mod's
/// load failed.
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
    /// The mod's own folder in the virtual file system (<c>mods/&lt;id&gt;/</c>, assets.md §5.2).
    /// </summary>
    public string Folder => $"mods/{Manifest.Id}";

    public string Id => Manifest.Id;

    /// <summary>
    /// The mod set's services by type (mods.md §7.2): what the engine offers every mod (the set's <see cref="ModSettings"/>,
    /// <see cref="Registry.Registry"/>, <see cref="VirtualFileSystem"/>, <see cref="RegistrySet"/> and, where the run has them,
    /// <see cref="AssetCache"/>, <see cref="Text.TextService"/>, <see cref="MapGate"/> and <see cref="MapAdmission"/>; from the
    /// set's load on also its <see cref="Sadk.Engine.Simulation.SimulationCatalog"/> and <see cref="PresentationDocuments"/>) and
    /// what a mod offers the others. A class of a mod that the engine makes (a mode, an overlay, a handler, a registry entry)
    /// gets them as constructor parameters (<see cref="ModObjects"/>). The services go with the set.
    /// <code><![CDATA[
    /// // OnLoad of the mod that offers it
    /// ctx.Services.Provide<IWeatherForecast>(new Forecast());
    /// // a mode of a mod that depends on it
    /// public sealed class ForecastMode(IWeatherForecast forecast, ModSettings settings) : IMode { ... }
    /// ]]></code>
    /// </summary>
    public ServiceContainer Services { get; init; } = new();

    /// <summary>
    /// What a map's C# script is compiled with, as the set's mods register it (docs/remake/map-editor.md §6.2,
    /// <see cref="MapScriptSurface"/>): the namespaces every file sees, the classes a script derives from and the types a script
    /// may not declare. core.game registers its own here as any mod does.
    /// <code><![CDATA[
    /// ctx.MapScripts.AddUsing("Vikings.Scripting");
    /// ctx.MapScripts.AddBaseClass(typeof(VikingMapScript), "AfterRaid");
    /// ]]></code>
    /// </summary>
    public MapScriptSurface MapScripts { get; init; } = new();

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

    internal List<ILoadCheck> LoadChecks { get; } = new();

    /// <summary>
    /// Adds a check of the loaded mod set (<see cref="ILoadCheck"/>): run once the registry is frozen and the set's
    /// simulation code is collected; its errors are the load's.
    /// </summary>
    public void AddLoadCheck(ILoadCheck check) => LoadChecks.Add(check);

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
    /// An importer of a format of the original's (assets.md §5.2): the files of mods' <c>assets/</c> with its extensions go
    /// through it before they are loaded. It goes with the mod.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void AddAssetImporter(IAssetImporter importer) => AssetImporters.Add(importer);

    internal readonly List<IAssetImporter> AssetImporters = new();

    /// <summary>
    /// The mod set's registries (docs/remake/mods.md §14.5): every open registry of the presentation, the engine's, core.game's
    /// and the mods' alike, by its key. A mod registers with <see cref="Register{T}"/>; it reads here what the set holds.
    /// </summary>
    public RegistrySet Registries { get; init; } = RegistrySet.Current;

    /// <summary>
    /// The mod set's registries with this mod as the owner of what is registered: what a helper that registers several
    /// entries takes (<c>BaseHudWidgets.Register(ctx.Registrar)</c>).
    /// </summary>
    public Registrar Registrar => new(Registries, Id);

    /// <summary>
    /// Registers an entry of an open registry for this mod, over any earlier entry of the name (mods.md §14.5). The entry is
    /// the mod's: it is taken away when the mod set is unloaded, and the entry it covered is back. The result takes it away
    /// earlier; nobody needs to keep it.
    /// <code><![CDATA[
    /// ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);
    /// ctx.Register(MapLayers.Registry, "mymod.grid", () => new GridLayer(), order: 500);
    /// ctx.Register(InfoBoxes.Registry, box.Name, box);
    /// ]]></code>
    /// </summary>
    /// <param name="key">the registry (a static field of the type that owns it)</param>
    /// <param name="name">the entry's name: the mod's id and a word for its own, a registered name to replace that entry</param>
    /// <param name="value">the entry</param>
    /// <param name="order">the entry's order in its registry (lower first)</param>
    /// <param name="after">the name of an entry to be listed right after, or null</param>
    /// <param name="before">the name of an entry to be listed right before, or null</param>
    public IDisposable Register<T>(RegistryKey<T> key, string name, T value, int? order = null, string? after = null, string? before = null) =>
        Registries.Register(key, name, value, Id, order, after, before);

    /// <summary>
    /// Registers a wrapper of the entry of a name for this mod (mods.md §14.5): <paramref name="wrap"/> gets the entry in place
    /// and returns the entry in effect, so the mod changes another's entry without replacing it. It goes with the mod.
    /// <code><![CDATA[
    /// ctx.Wrap(HudWidgets.Registry, "btSpeed", below => () => new Framed(below()));
    /// ]]></code>
    /// </summary>
    public IDisposable Wrap<T>(RegistryKey<T> key, string name, Func<T, T> wrap) => Registries.Wrap(key, name, wrap, Id);

    /// <summary>
    /// Hands a registration to the engine: it is disposed when the mod set is unloaded, after the mod's <c>OnUnload</c>, the
    /// last one handed over first; also when the set's load failed and no <c>OnUnload</c> runs (a service offered to a container
    /// that is not the mod's, an input action):
    /// <code><![CDATA[
    /// ctx.Own(services.Provide<IMyClock>(new MyClock()));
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

    /// <summary>
    /// The host's settings sections (<see cref="ModHost.SettingsSections"/>), where <see cref="AddSettingsSection"/> registers.
    /// </summary>
    internal Settings.SettingsSections SettingsSections { get; init; } = new();

    /// <summary>
    /// Registers a section of the player's preferences of the mod's own (a <see cref="Settings.SettingsSection"/> with
    /// <see cref="Settings.SettingsSectionAttribute"/>), owned by the mod: the game keeps its chosen settings in
    /// <c>settings.xml</c> under <c>&lt;Mod id="&lt;mod id&gt;"&gt;</c> and the options show it where its attribute's
    /// <see cref="Settings.SettingsSectionAttribute.Tab"/> names (its items <c>&lt;mod id&gt;/&lt;element&gt;.&lt;property&gt;</c>).
    /// It goes when the mod set is unloaded, its values kept in the file for the next load. A preference of the player's alone,
    /// never part of a match: a value a match needs is a match or slot setting (<see cref="ModSettings"/>).
    /// <code><![CDATA[
    /// [SettingsSection("Mist", "!mymod.mist", Tab = "graphics")]
    /// public sealed class MistSettings : SettingsSection
    /// {
    ///     [Setting("density", Min = 0, Max = 1)] public float Density { get; set; } = 0.5f;
    /// }
    /// var mist = ctx.AddSettingsSection(new MistSettings()).Section;
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public Settings.SettingsSectionEntry AddSettingsSection(Settings.SettingsSection section, string? controlPrefix = null)
    {
        var sections = SettingsSections;
        var entry = sections.Register(section, Id, controlPrefix);
        Owned.Add(new Removal(() => sections.Remove(entry)));
        return entry;
    }

    sealed class Removal(Action remove) : IDisposable
    {
        Action? remove = remove;

        public void Dispose()
        {
            remove?.Invoke();
            remove = null;
        }
    }
}
