using System.Reflection;
using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// What the game or the headless runner gives the mod loader.
/// </summary>
public sealed class ModHost
{
    /// <summary>
    /// The game's file system with the converted installation mounted at the bottom; the mod set adds its layers on
    /// top and takes them away again.
    /// </summary>
    public required VirtualFileSystem Vfs { get; init; }
    public required AssetLoaders AssetLoaders { get; init; }
    public AssetCache? AssetCache { get; init; }
    public required Action<string> Log { get; init; }

    /// <summary>
    /// The game loads client assemblies (presentation); the headless runner does not.
    /// </summary>
    public bool LoadClientCode { get; init; }

    /// <summary>
    /// Overrides for tests: how the data stage's Lua state is made and a data file run. By default the state is an
    /// <c>Original</c>-profile data-stage state and files are converted from Lua 5.0 before they run.
    /// </summary>
    public Func<LuaLibraries, Action<string>, LuaState>? CreateDataStageState { get; init; }
    public Action<LuaState, byte[], string>? RunDataFile { get; init; }

    /// <summary>
    /// Stored setting values (<c>&lt;mod id&gt;.&lt;name&gt;</c>, text) from the profile.
    /// </summary>
    public IEnumerable<(string Name, string Value)> SettingValues { get; init; } = Array.Empty<(string, string)>();

    /// <summary>
    /// The game's intent bus (mods.md §11a); null in a headless run, where emitted intents are only logged.
    /// </summary>
    public IntentBus? Intents { get; init; }

    /// <summary>
    /// The host's own services, offered in the set's services with the engine's before any mod loads, so a mod's
    /// <c>OnLoad</c> and its classes' constructors find them: the game's run-wide audio (<c>AudioService</c>), which the
    /// engine does not know. Null in a run without them.
    /// </summary>
    public Action<ServiceContainer>? ProvideServices { get; init; }

    /// <summary>
    /// The settings sections of the run (the game's <c>EngineOptions.Sections</c>), where a mod registers its own
    /// (<see cref="ModContext.AddSettingsSection"/>) for the options to show and the settings file to keep; null in a run
    /// without them (the mods' sections then stand in a registry of the set's own).
    /// </summary>
    public Settings.SettingsSections? SettingsSections { get; init; }

    /// <summary>
    /// The game's texts (docs/remake/assets.md §8), handed to every mod's context; the host reads the tables again after
    /// the set is loaded or unloaded, since the mods' layers hold tables of their own.
    /// </summary>
    public Text.TextService? Text { get; init; }

    /// <summary>
    /// The map the game is in, handed to every mod's context (<see cref="ModContext.EnteredMap"/>); null in a run without modes.
    /// </summary>
    public MapAdmission? EnteredMap { get; init; }

    /// <summary>
    /// What maps bring and need of mods, handed to every mod's context (<see cref="ModContext.Maps"/>); null in a run without modes.
    /// </summary>
    public MapGate? Maps { get; init; }

    /// <summary>
    /// The scope the set's open registries are in (mods.md §14.5); null for the current one (<see cref="RegistrySet.Current"/>:
    /// a tool's or a test's process-wide scope). The game gives the scope it made for the set and made active, which ends
    /// with the set.
    /// </summary>
    public RegistrySet? Registries { get; init; }

    /// <summary>
    /// The compiler of source mods (mods.md §7.5) and its cache: by default <c>&lt;user data&gt;/cache/mods/</c>, without
    /// Godot's source generators (the game passes them, <c>GameMods</c>).
    /// </summary>
    public SourceCompiler Sources { get; init; } = new(Path.Combine(UserData.Root, "cache", "mods"));

    /// <summary>
    /// The layer a mod's <c>assets/</c> folder becomes, or null when it has none (a built-in mod's folder is laid out as
    /// a mod's).
    /// </summary>
    internal VfsLayer? AssetsLayerOf(ModSource source, VfsLayer files)
    {
        if (!files.Entries.Any(e => e.Key.StartsWith("assets/", StringComparison.Ordinal))) return null;
        // a mod's files may be in the original's formats: the asset cache imports them (VfsLayer.Imports)
        if (source.Files is not null) return new FolderLayer($"mod:{source.Id}", files.Entries, "assets") { Imports = true };
        return source.IsZip ? new ZipLayer($"mod:{source.Id}", source.Location, "assets/") { Imports = true }
                            : new DirectoryLayer($"mod:{source.Id}", Path.Combine(source.Location, "assets")) { Imports = true };
    }
}

/// <summary>
/// A mod of a loaded set: its files, layer, code and what it registered.
/// </summary>
public sealed class LoadedMod
{
    public required ModSource Source { get; init; }
    public required VfsLayer Files { get; init; }
    public required ModContext Context { get; init; }
    public VfsLayer? AssetsLayer { get; init; }
    public ModAssemblyContext? Assemblies { get; set; }
    public List<IMod> Entries { get; } = new();
    public List<IClientMod> ClientEntries { get; } = new();

    /// <summary>
    /// The mod's own assemblies (simulation and client, or a built-in mod's): where its intent attributes and bindings
    /// are looked up.
    /// </summary>
    public List<Assembly> Code { get; } = new();

    /// <summary>
    /// The part of <see cref="Code"/> that is simulation code (its simulation assemblies, or a built-in mod's simulation
    /// entry points' assemblies): where its game commands and systems are looked up.
    /// </summary>
    public List<Assembly> SimulationCode { get; } = new();

    /// <summary>
    /// True when the mod has client code that this run did not load (headless).
    /// </summary>
    public bool ClientCodeMissing { get; set; }

    public ModObjects Objects { get; }
    public string Id => Source.Id;

    /// <summary>
    /// Whether the mod's content reaches the simulation: the catalog's rule over its files
    /// (<see cref="ModSource.ChangesSimulationIn"/>), or a data stage in C# its code registered at load.
    /// </summary>
    public bool ChangesSimulation => Source.ChangesSimulationIn(Files) || Context.DataStages.Count > 0;

    public LoadedMod() => Objects = new ModObjects(this);
}

public sealed class ModLoadException : Exception
{
    public Diagnostics Diagnostics { get; }

    /// <summary>
    /// The diagnostics among <see cref="Diagnostics"/>, in the order the stages found them.
    /// </summary>
    public IReadOnlyList<Diagnostic> Errors { get; }

    public ModLoadException(Diagnostics diagnostics) : base(string.Join("\n", diagnostics.Errors))
    {
        Diagnostics = diagnostics;
        Errors = diagnostics.Errors.ToList();
    }
}

/// <summary>
/// The outcome of unloading: mods whose code could not be collected keep running code in the process (something
/// still references their assemblies); the game then has to restart to be rid of them.
/// </summary>
public sealed record UnloadResult(IReadOnlyList<string> StillLoaded)
{
    public bool Clean => StillLoaded.Count == 0;
}

/// <summary>
/// A loaded mod set (docs/remake/mods.md §6.1): steps 2-8 on load, all of it taken back on unload. The maintainer
/// chose in-process unloading over restarting (2026-10-15): every mod's code lives in a collectible context, every
/// registration has an owner, Harmony patches are removed by owner, and the unload checks that each context was
/// collected.
/// </summary>
public sealed partial class ModSet : IModObjects
{
    readonly ModHost host;
    List<LoadedMod> mods = new();

    public IReadOnlyList<LoadedMod> Mods => mods;

    /// <summary>
    /// The mods' intents: declarations, listeners and routes, bound to the code (mods.md §11a).
    /// </summary>
    public IntentTable? Intents { get; private set; }
    public Registry.Registry Registry { get; private set; } = new();

    /// <summary>
    /// The simulation's code of the set (docs/remake/sim-boundary.md §7): the engine's and the mods' game commands and
    /// the systems of the tick in their order. Null after unloading.
    /// </summary>
    public SimulationCatalog? Simulation { get; private set; }

    /// <summary>
    /// The presentation rules of the set (docs/remake/mod-api.md M2, <see cref="Sadk.Engine.Simulation.PresentationRules"/>): resolved from
    /// the mods' client code in load order with the startup settings, after the simulation's code; also a service of the set
    /// (<see cref="Services"/>). Never part of a match's identity, save or checksum. Empty until the set is loaded.
    /// </summary>
    public PresentationRules PresentationRules { get; private set; } = PresentationRules.Empty;

    /// <summary>
    /// The match set (docs/remake/mods.md §9.1): the mods whose content reaches the simulation in load order, as id and version;
    /// what a command log records and a replay loads again. A mod is in it when its files say so
    /// (<see cref="LoadedMod.ChangesSimulation"/>) or when its code holds a Harmony patch on simulation code as of the last
    /// survey (<see cref="Patches"/>, mod-surface.md §7 decision 6: a mod with only client code that patches the simulation is a
    /// simulation mod). The survey runs after the entry points, before the simulation's catalog is built, which takes the match
    /// set then.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> MatchSet =>
        mods.Where(InMatchSet).Select(m => (m.Id, m.Source.Manifest.Version.ToString())).ToList();

    bool InMatchSet(LoadedMod m) => m.ChangesSimulation || PatchesSimulation(m);

    bool PatchesSimulation(LoadedMod m) => Patches.Any(p => p.Simulation && p.Owner == m.Id);

    /// <summary>
    /// The content hash of each mod of the match set that is not built in (docs/remake/mods.md §9.1,
    /// <see cref="SimulationCatalog.ContentHashes"/>), in load order, as id and hash, read from the files this load opened
    /// (<see cref="ModSource.ContentHashOf"/>): the files that reach the simulation, and for a mod that patches simulation code
    /// its client code too, since its patches may sit there. The built-in mods are the engine's own code and data, which the
    /// engine's version and the registry checksum name.
    /// </summary>
    /// A file that cannot be read is a load error of its mod.
    List<(string Id, string Hash)> ReadContentHashes(Diagnostics diagnostics)
    {
        var hashes = new List<(string, string)>();
        foreach (var m in mods.Where(m => m.Source.Origin != ModOrigin.BuiltIn && InMatchSet(m)))
        {
            try { hashes.Add((m.Id, ModSource.ContentHashOf(m.Source.Manifest, m.Files, clientCode: PatchesSimulation(m)))); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Error(m.Id, $"cannot read its files for the content hash: {e.Message}");
            }
        }
        return hashes;
    }

    /// <summary>
    /// The owner of what the engine itself defines in the registry: the record kinds and the singleton blocks.
    /// </summary>
    public const string EngineOwner = EngineIds.Owner;

    /// <summary>
    /// The engine's property database of this set (lua.md §3.3): the record kinds every game has, defined by the engine
    /// before any mod runs, with the original's create rules; every mod's data stage writes to it, in C#
    /// (<c>DataStageContext.Properties</c>) or in Lua (the <c>properties</c> table). Its create recording is what a match
    /// state's vocabulary replay needs (<c>new VocabularyReplay(set.Properties.Creates)</c>). Null after unloading.
    /// </summary>
    public PropertyDatabase? Properties { get; private set; }

    PropertiesLibrary? propertiesLibrary;
    public LuaLibraries LuaLibraries { get; private set; } = new();

    /// <summary>
    /// What a match's map script state needs from the set (docs/remake/lua.md §2.2): the libraries registered for
    /// <c>LuaContext.Match</c> and the data stage's create recording (<see cref="Properties"/>); null after unloading.
    /// </summary>
    public MatchScriptSupport? MatchScripts { get; private set; }
    public ModSettings Settings { get; private set; } = new();
    public PresentationDocuments? Documents { get; private set; }
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// What the load found, in the order the stages ran: the errors (a set with errors does not load) and the warnings
    /// (the registry's validation, the intents'), each with its owner and source.
    /// </summary>
    public Diagnostics Diagnostics { get; } = new();

    /// <summary>
    /// The mods of the set whose code uses deprecated attribute names (<see cref="DeprecatedNames"/>): found when the code is
    /// loaded and logged then, one line per mod (a headless run prints them); the game's start names them once.
    /// </summary>
    public DeprecatedNames Deprecations { get; private set; } = DeprecatedNames.None;

    ModSet(ModHost host)
    {
        this.host = host;
        Registries = host.Registries ?? RegistrySet.Current;
        Sections = host.SettingsSections ?? new Settings.SettingsSections();
    }

    /// <summary>
    /// Where the set's mods register their settings sections (<see cref="ModContext.AddSettingsSection"/>): the host's
    /// (<see cref="ModHost.SettingsSections"/>), else one of the set's own. A mod's sections go when the set is unloaded.
    /// </summary>
    public Settings.SettingsSections Sections { get; }

    /// <summary>
    /// The set's open registries (mods.md §14.5): what its mods registered by <c>ModContext.Register</c> and by attribute
    /// (<see cref="RegistryEntryAttribute"/>), each entry with its mod as the owner. Unloading takes every mod's entries away.
    /// </summary>
    public RegistrySet Registries { get; }

    /// <summary>
    /// The set's services by type (<see cref="ModContext.Services"/>): the engine's (the settings, the registry, the file system,
    /// the open registries, the asset cache, the texts, the map gate and admission where the run has them, from the load on the
    /// simulation's catalog and the presentation documents) and what the mods offer. Withdrawn when the set is unloaded.
    /// </summary>
    public ServiceContainer Services { get; } = new();

    /// <summary>
    /// What a map's C# script is compiled with, as the set's mods registered it (<see cref="ModContext.MapScripts"/>).
    /// </summary>
    public MapScriptSurface MapScripts { get; private set; } = new();

    /// <summary>
    /// Loads the mods in the given order (from <c>LoadOrder.Resolve</c>). On any error everything loaded so far is taken
    /// back and a <c>ModLoadException</c> lists the diagnostics, each with its mod.
    /// </summary>
    public static ModSet Load(ModHost host, IReadOnlyList<ModSource> order)
    {
        var set = new ModSet(host);
        try { set.LoadAll(order); }
        catch (Exception e) { set.Diagnostics.Error("", e.ToString()); }
        if (!set.Diagnostics.HasErrors)
        {
            set.IsLoaded = true;
            return set;
        }
        set.Unload();
        throw new ModLoadException(set.Diagnostics);
    }

    void LoadAll(IReadOnlyList<ModSource> order)
    {
        var diagnostics = Diagnostics;
        // step 1: the engine's own content model: the record kinds and the singleton blocks, before any mod, so a mod
        // that adds a tribe needs nothing but the engine (the maintainer, 2026-10-15)
        BaseKinds.Register(Registry, EngineOwner);
        Properties = new PropertyDatabase(Registry, EngineOwner);
        propertiesLibrary = new PropertiesLibrary();
        propertiesLibrary.Attach(Properties);
        var engineLibrary = propertiesLibrary;
        LuaLibraries.Add(LuaContext.DataStage, new LuaLibraryEntry(engineLibrary.TableName, EngineOwner, state => state.Install(engineLibrary)));
        // the engine's services, which a mod's classes take as constructor parameters
        Services.Provide(Settings);
        Services.Provide(Registry);
        Services.Provide(host.Vfs);
        Services.Provide(Registries);
        if (host.AssetCache is { } assets) Services.Provide(assets);
        if (host.Text is { } text) Services.Provide(text);
        if (host.Maps is { } maps) Services.Provide(maps);
        if (host.EnteredMap is { } entered) Services.Provide(entered);
        host.ProvideServices?.Invoke(Services);
        // step 2: files, layers, contexts
        foreach (var source in order)
        {
            var files = source.OpenFiles();
            var ctx = new ModContext
            {
                Manifest = source.Manifest,
                Log = new ModLog(source.Id, host.Log),
                Harmony = new Harmony(source.Id),
                Vfs = host.Vfs,
                Settings = Settings,
                Intents = host.Intents?.Emitter(source.Id) ?? new IntentEmitter(null, source.Id, host.Log),
                Assets = host.AssetCache,
                Text = host.Text,
                EnteredMap = host.EnteredMap,
                Maps = host.Maps,
                Registry = Registry,
                Registries = Registries,
                Services = Services,
                MapScripts = MapScripts,
                SettingsSections = Sections,
            };
            var loaded = new LoadedMod { Source = source, Files = files, Context = ctx, AssetsLayer = host.AssetsLayerOf(source, files) };
            mods.Add(loaded);
            if (loaded.AssetsLayer is not null) host.Vfs.Mount(loaded.AssetsLayer);
        }
        // step 3: assemblies and entry points, simulation side first, client side after (mods.md §7.2)
        foreach (var m in mods) LoadCode(m, diagnostics);
        if (diagnostics.HasErrors) return;
        // the mods that still write the slots' deprecated attribute names (decision 1 of the mod API review): they load and
        // run; the log names them here, the game's start once
        Deprecations = new DeprecatedNames(mods.Where(m => m.Source.Origin != ModOrigin.BuiltIn)
            .Select(m => (Mod: m, Names: DeprecatedNames.UsedBy(m.Code))).Where(u => u.Names.Count > 0)
            .Select(u => new DeprecatedMod(u.Mod.Id, u.Mod.Source.Manifest.Title is { Length: > 0 } title ? title : u.Mod.Id, u.Names)).ToList());
        foreach (var line in Deprecations.LogLines()) host.Log($"mods: warning: {line}");
        foreach (var m in mods) Call(m, diagnostics, () => { foreach (var e in m.Entries) e.OnLoad(m.Context); }, "OnLoad");
        if (diagnostics.HasErrors) return;
        foreach (var m in mods) Call(m, diagnostics, () => { foreach (var e in m.ClientEntries) e.OnLoad(m.Context); }, "client OnLoad");
        if (diagnostics.HasErrors) return;
        // the registry entries the client code declares by attribute (mods.md §14.5), each its mod's
        foreach (var m in mods)
            foreach (var problem in RegistryEntryAttribute.RegisterAll(Registries, m.Code.Except(m.SimulationCode).ToList(), m.Id, m.Objects.Create))
                diagnostics.Error(m.Id, problem);
        if (diagnostics.HasErrors) return;
        SurveyPatches(first: true);
        foreach (var m in mods)
        {
            foreach (var (context, library) in m.Context.LuaLibraries) LuaLibraries.Add(context, library);
            foreach (var loader in m.Context.AssetLoaders) host.AssetLoaders.Register(loader, m.Id);
            foreach (var importer in m.Context.AssetImporters) host.AssetLoaders.RegisterImporter(importer, m.Id);
        }
        host.AssetCache?.Clear();
        // step 4: settings stage — the stages each mod added, then what its code declares by attribute (mods.md §6.2)
        foreach (var m in mods)
        {
            Settings.SetTitle(m.Id, m.Source.Manifest.Title);
            Call(m, diagnostics, () => Settings.DeclareMod(m.Id, m.Code, m.Context.SettingsStages), "settings stage");
        }
        Settings.SetValues(host.SettingValues);
        if (diagnostics.HasErrors) return;
        // step 5: data stage, sub-stage by sub-stage over all mods; C# first, then the mod's XML definitions, then its Lua file
        // (mods.md §6.3, §14.1)
        RunDataStage(diagnostics);
        if (diagnostics.HasErrors) return;
        // step 6: freeze
        try { Registry.Freeze(); }
        catch (RegistryException e) { diagnostics.AddRange(e.Errors); return; }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or KeyNotFoundException) { diagnostics.Error(EngineOwner, $"registry: {e.Message}"); return; }
        diagnostics.AddRange(Registry.Warnings);
        // step 6b: the simulation's code — game commands, the systems of the tick and the game rules (resolved with the
        // startup settings, so after the settings stage) from the engine and every mod's
        // simulation assemblies; client code declares none (sim-boundary.md §7)
        BuildSimulation(diagnostics);
        if (diagnostics.HasErrors) return;
        // step 6c: the presentation rules ([Slot(…, Presentation = true)]) from every mod's client code, with the startup
        // settings; simulation code declares none (mod-api.md M2)
        BuildPresentationRules(diagnostics);
        if (diagnostics.HasErrors) return;
        // step 7: presentation documents, every patched one built now so that a patch's errors are the load's
        Documents = new PresentationDocuments(host.Vfs, mods.Select(m => (m.Id, m.Files)), host.Log);
        Documents.BuildPatched();
        foreach (var m in mods) m.Context.Documents = Documents;
        Services.Provide(Documents);
        diagnostics.AddRange(Documents.Problems);
        if (diagnostics.HasErrors) return;
        // step 8: intents — every mod's attributes and intents.xml, merged in load order, patched, checked, bound to
        // the code (mods.md §11a)
        var sources = mods.Select(m => new IntentSource(m.Id, m.Code, ReadIntents(m, diagnostics),
            m.Source.Manifest.Dependencies.Where(d => d.Kind != DependencyKind.Incompatible).Select(d => d.Id).ToList(), m.ClientCodeMissing)).ToList();
        if (diagnostics.HasErrors) return;
        var documents = Documents;
        Intents = IntentTable.Build(sources, doc => documents.Patch(IntentTable.FileName, doc));
        diagnostics.AddRange(Intents.Diagnostics);
        foreach (var w in Intents.Diagnostics.Warnings) host.Log($"intents: warning: {w}");
        if (diagnostics.HasErrors) return;
        // step 9: ready — the set is loaded, its settings read, its registry frozen, its catalogs built; every entry point
        // reads what it could not in OnLoad (mods.md §6.1, §7.2), simulation side first
        foreach (var m in mods) Call(m, diagnostics, () => { foreach (var e in m.Entries) e.OnReady(m.Context); }, "OnReady");
        if (diagnostics.HasErrors) return;
        foreach (var m in mods) Call(m, diagnostics, () => { foreach (var e in m.ClientEntries) e.OnReady(m.Context); }, "client OnReady");
    }

    void BuildSimulation(Diagnostics diagnostics)
    {
        foreach (var m in mods)
            foreach (var asm in m.Code.Except(m.SimulationCode))
                foreach (var t in AssemblyTypes.LoadableTypes(asm))
                    if (t.IsDefined(typeof(GameCommandAttribute), false) || t.IsDefined(typeof(SimSystemAttribute), false)
                        || (typeof(IPlacementRule).IsAssignableFrom(t) || typeof(IComponentType).IsAssignableFrom(t)) && SlotSpelling.PieceMark(t) is not null)
                        diagnostics.Error(m.Id, $"{t.FullName} is client code ({asm.GetName().Name}); game commands, systems, placement rules and component types belong in a simulation assembly");
        var matchSet = MatchSet;
        var catalog = SimulationCatalog.Build(mods.Select(m => new SimulationSource(m.Id, m.SimulationCode, BuiltIn: m.Source.Origin == ModOrigin.BuiltIn)), Settings, matchSet,
            ReadContentHashes(diagnostics));
        diagnostics.AddRange(catalog.Diagnostics);
        // a rule layer that silences the one below (RuleSet.Resolve), in the log, validate-mods and the mods screen
        foreach (var w in catalog.Diagnostics.Warnings) host.Log($"simulation: warning: {w}");
        if (!catalog.Diagnostics.HasErrors)
        {
            // every use of a piece by a definition of any kind ([SlotOf]: a building's placement rules and work behaviour, a
            // definition's components, a sacrifice's named effects, a profile's tasks, a good's settler class, a mod's own):
            // the name registered by some mod of the set, the parameters as the piece wants them (mods.md §14.1)
            SlotUses.Check(Registry, catalog.Named, diagnostics);
            // what the engine's own mechanisms need of the definitions (components: mods.md §14.2)
            ComponentTypes.CheckKinds(catalog, Registry, diagnostics);
            // the mods' own checks of the set (ILoadCheck), in load order
            foreach (var m in mods)
                Call(m, diagnostics, () =>
                {
                    foreach (var check in m.Context.LoadChecks)
                        check.Check(new LoadCheckContext { ModId = m.Id, Registry = Registry, Simulation = catalog, Problems = diagnostics });
                }, "load check");
        }
        // a world takes the set's simulation patches again when it is made, so a patch made after the load is caught (P7, P8)
        catalog.PatchSource = SimulationPatches;
        Simulation = catalog;
        Services.Provide(catalog);
        MatchScripts = new MatchScriptSupport(LuaLibraries, Properties?.Creates ?? Array.Empty<CreateCall>())
        {
            // a map's C# script compiles against what the set's source mods do, and the simulation code of them all; both are
            // asked when it is compiled and loaded, and answer nothing once the set is gone
            Code = new MapScriptBuild(host.Sources, MapScripts,
                () => mods.SelectMany(m => m.SimulationCode.Select(asm => ReferenceTo(m, asm))).ToList(),
                name => mods.SelectMany(m => m.SimulationCode).FirstOrDefault(a => a.GetName().Name == name.Name), host.Log),
        };
        foreach (var m in mods)
        {
            m.Context.Simulation = catalog;
            m.Context.MatchSet = matchSet;
            m.Context.MatchScripts = MatchScripts;
        }
    }

    void BuildPresentationRules(Diagnostics diagnostics)
    {
        foreach (var m in mods)
            foreach (var asm in m.SimulationCode)
                foreach (var t in AssemblyTypes.LoadableTypes(asm))
                    if (SlotSpelling.PresentationMark(t) is not null)
                        diagnostics.Error(m.Id, $"{t.FullName} implements a presentation rule in simulation code ({asm.GetName().Name}); presentation rules belong in a client assembly");
        var found = new Diagnostics();
        var rules = PresentationRules.Resolve(mods.Select(m => (m.Id, (IReadOnlyList<Type>)m.Code.Except(m.SimulationCode)
            .SelectMany(a => AssemblyTypes.LoadableTypes(a)).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList())), Settings, found);
        diagnostics.AddRange(found);
        // a rule layer that silences the one below, in the log, validate-mods and the mods screen
        foreach (var w in found.Warnings) host.Log($"presentation: warning: {w}");
        if (found.HasErrors) return;
        PresentationRules = rules;
        Services.Provide(rules);
    }

    static System.Xml.Linq.XDocument? ReadIntents(LoadedMod m, Diagnostics diagnostics)
    {
        if (!m.Files.TryGet(IntentTable.FileName, out var entry)) return null;
        try
        {
            using var s = m.Files.Open(entry);
            return System.Xml.Linq.XDocument.Load(s);
        }
        catch (System.Xml.XmlException e)
        {
            diagnostics.Error(m.Id, e.Message, IntentTable.FileName);
            return null;
        }
    }

    /// <summary>
    /// A mod's new object of a class (a mode or overlay), for the intent bus.
    /// </summary>
    public object Create(string mod, Type type) => ModOf(mod).Objects.Create(type);

    /// <summary>
    /// A mod's shared object of a class, for the intent bus.
    /// </summary>
    public object Shared(string mod, Type type) => ModOf(mod).Objects.Shared(type);

    LoadedMod ModOf(string id) => mods.Find(m => m.Id == id) ?? throw new InvalidOperationException($"the mod {id} is not loaded");

    void LoadCode(LoadedMod m, Diagnostics diagnostics)
    {
        var manifest = m.Source.Manifest;
        try
        {
            if (!manifest.HasSimulationCode && !manifest.HasClientCode) return;
            m.ClientCodeMissing = manifest.HasClientCode && !host.LoadClientCode;
            Func<string, Assembly?> load;
            var dependencies = new List<string>();
            if (m.Source.Origin == ModOrigin.BuiltIn)
            {
                // a built-in mod's code is compiled with the game: its assemblies are the engine's own, found by name in
                // the engine's load context and never collected; everything after the loading is a mod's (mods.md §11a)
                if (manifest.SimulationSources.Count + manifest.ClientSources.Count > 0)
                {
                    diagnostics.Error(m.Id, "a built-in mod's code is compiled with the game: it cannot have source parts");
                    return;
                }
                load = EngineAssembly;
            }
            else
            {
                // the resolver lives in the mod's load context: it must hold nothing of the mod (only ids), or the context
                // would keep the mod's own objects reachable and never be collected
                dependencies = DependencyIds(m.Source.Manifest);
                var context = m.Assemblies = new ModAssemblyContext(m.Id, m.Files, fromDependencies: name => DependencyAssembly(dependencies, name));
                // a built assembly's references into the game and into the mods it depends on are looked up before any of
                // its code runs (ModReferenceCheck, mod-surface.md §3.1 P6)
                // (the loader is made in a method of its own: a lambda here would share its closure with the resolver above
                // and put the mod into it)
                load = CheckedLoader(m, context, dependencies, diagnostics);
            }
            // simulation code first: a client assembly of the mod may use its types (one context, one copy); on each side
            // the built assemblies, then the source parts, which may use them
            foreach (var simPath in manifest.SimulationAssemblies)
                if (!AddSimulationCode(m, load(simPath) ?? throw new FileNotFoundException($"{simPath} not found in the mod"), simPath, diagnostics)) return;
            foreach (var part in manifest.SimulationSources)
                if (LoadSources(m, part, client: false, dependencies, diagnostics) is not { } asm || !AddSimulationCode(m, asm, part.Folder, diagnostics)) return;
            if (!host.LoadClientCode) return;
            foreach (var clientPath in manifest.ClientAssemblies)
                AddClientCode(m, load(clientPath) ?? throw new FileNotFoundException($"{clientPath} not found in the mod"));
            foreach (var part in manifest.ClientSources)
                if (LoadSources(m, part, client: true, dependencies, diagnostics) is { } asm) AddClientCode(m, asm);
                else return;
        }
        catch (ReferencesMissingException) { }
        catch (Exception e) when (e is FileNotFoundException or BadImageFormatException or FileLoadException or ReflectionTypeLoadException or MissingMethodException or TargetInvocationException or InvalidOperationException)
        {
            diagnostics.Error(m.Id, $"cannot load its code: {e.Message}");
        }
    }

    /// <summary>
    /// The loader of a mod's built assemblies by path, each checked before it is used (<see cref="CheckReferences"/>).
    /// </summary>
    Func<string, Assembly?> CheckedLoader(LoadedMod m, ModAssemblyContext context, List<string> dependencies, Diagnostics diagnostics) =>
        path => context.LoadFromMod(path) is { } asm ? CheckReferences(m, context, dependencies, asm, path, diagnostics) : null;

    /// <summary>
    /// The references of a built assembly <paramref name="asm"/> of the mod checked against the running game and the mods it
    /// depends on (<see cref="ModReferenceCheck"/>): each one the game does not have is a load error of the mod naming the
    /// member and the game's version, and the mod's code is not run (<see cref="ReferencesMissingException"/>); the ones off
    /// the supported surface are a line of the log.
    /// </summary>
    Assembly CheckReferences(LoadedMod m, ModAssemblyContext context, List<string> dependencies, Assembly asm, string path, Diagnostics diagnostics)
    {
        if (context.ImageOf(asm.GetName().Name!) is not { } image) return asm;
        using var check = new ModReferenceCheck(name =>
        {
            foreach (var id in dependencies)
                if (mods.Find(x => x.Id == id)?.Assemblies?.ImageOf(name) is { } found) return found;
            return null;
        });
        ModReferenceCheck.Result result;
        try { result = check.Check(image); }
        catch (Exception e) when (e is BadImageFormatException or IOException or InvalidOperationException or ArgumentException)
        {
            host.Log($"[{m.Id}] warning: {path}: its references could not be read ({e.Message})");
            return asm;
        }
        if (result.Unmarked.Count > 0)
            host.Log($"[{m.Id}] {path} uses {result.Unmarked.Count} types or members off the supported surface ([ModApi]), which may change without notice: "
                     + string.Join(", ", result.Unmarked.Take(8)) + (result.Unmarked.Count > 8 ? ", …" : ""));
        if (result.Missing.Count == 0) return asm;
        foreach (var missing in result.Missing) diagnostics.Error(m.Id, ModReferenceCheck.Message(path, missing));
        throw new ReferencesMissingException();
    }

    /// <summary>
    /// A mod's assembly references what the running game does not have; the errors are in the load's diagnostics.
    /// </summary>
    sealed class ReferencesMissingException : Exception;

    /// <summary>
    /// A built-in mod's assembly (<c>&lt;Simulation&gt;Sadk.Simulation.dll&lt;/Simulation&gt;</c> in its <c>mod.xml</c>): the
    /// assembly of that name in the engine's load context, where the game's assemblies are (the default context, or the
    /// one Godot loads the game into).
    /// </summary>
    static Assembly EngineAssembly(string path) =>
        System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(ModSet).Assembly)!
            .LoadFromAssemblyName(new AssemblyName(Path.GetFileNameWithoutExtension(path)));

    /// <summary>
    /// A simulation assembly of the mod and its entry points; false (an error) when it references Godot.
    /// </summary>
    static bool AddSimulationCode(LoadedMod m, Assembly asm, string what, Diagnostics diagnostics)
    {
        var godot = asm.GetReferencedAssemblies().FirstOrDefault(r => r.Name is "GodotSharp");
        if (godot is not null)
        {
            diagnostics.Error(m.Id, $"{what} references {godot.Name}: simulation assemblies must not reference Godot (mods.md §7.1)");
            return false;
        }
        m.Code.Add(asm);
        m.SimulationCode.Add(asm);
        m.Entries.AddRange(EntryPoints<IMod>(asm));
        return true;
    }

    static void AddClientCode(LoadedMod m, Assembly asm)
    {
        m.Code.Add(asm);
        m.ClientEntries.AddRange(EntryPoints<IClientMod>(asm));
    }

    /// <summary>
    /// A source part compiled (or taken from the cache, mods.md §7.5) and loaded into the mod's context; null when it does
    /// not compile, with each error as <c>[mod] src/File.cs(line,col): error CSxxxx: …</c>. It compiles against the
    /// engine's assemblies (<see cref="SourceCompiler.EngineReferences"/>), the code of the mods it depends on (a simulation
    /// part only their simulation code), the mod's own code loaded so far and the libraries in the mod's <c>bin/</c>:
    /// what a built mod's references resolve to when it loads.
    /// </summary>
    Assembly? LoadSources(LoadedMod m, SourcePart part, bool client, List<string> dependencies, Diagnostics diagnostics)
    {
        var manifest = m.Source.Manifest;
        var files = SourceCompiler.FilesOf(manifest, m.Files, part);
        if (files.Count == 0)
        {
            diagnostics.Error(m.Id, $"no .cs files for {part.Name}", part.Folder);
            return null;
        }
        var references = new List<SourceReference>(host.Sources.EngineReferences(client));
        foreach (var dep in dependencies.Select(id => mods.Find(x => x.Id == id)!))
            foreach (var asm in client ? dep.Code : dep.SimulationCode) references.Add(ReferenceTo(dep, asm));
        foreach (var asm in m.Code) references.Add(ReferenceTo(m, asm));
        var parts = manifest.SimulationSources.Concat(manifest.ClientSources).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in m.Files.Entries.Where(e => IsLibrary(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(lib.Path);
            if (parts.Contains(name) || (!client && manifest.ClientAssemblies.Any(c => LogicalPath.Key(c) == lib.Key))) continue;
            references.Add(SourceReference.OfImage(name, m.Files.ReadAllBytes(lib)));
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var build = host.Sources.Build(m.Id, part, files.Select(f => (f.Path, m.Files.ReadAllBytes(f))).ToList(), references, client);
        foreach (var w in build.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning)) host.Log(w.ToString());
        if (!build.Succeeded)
        {
            diagnostics.AddRange(build.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            return null;
        }
        host.Log($"[{m.Id}] {part.Name}: {files.Count} source files in {part.Folder}, {(build.FromCache ? "built earlier (cache)" : "compiled")} in {watch.ElapsedMilliseconds} ms");
        return m.Assemblies!.LoadFromImage(build.Image, build.Pdb);
    }

    /// <summary>
    /// A library the mod ships: an assembly directly in its <c>bin/</c>, where its load context finds it.
    /// </summary>
    static bool IsLibrary(string key) => ModContentKinds.IsLibrary(key);

    /// <summary>
    /// A mod's loaded assembly as a reference: the image its context read, or a built-in mod's file.
    /// </summary>
    static SourceReference ReferenceTo(LoadedMod owner, Assembly asm) =>
        owner.Assemblies?.ImageOf(asm.GetName().Name!) is { } image ? SourceReference.OfImage(asm.GetName().Name!, image) : SourceReference.OfAssembly(asm);

    /// <summary>
    /// The ids of the mods a mod depends on (required or optional, and their dependencies in turn) that are in the set.
    /// </summary>
    List<string> DependencyIds(ModManifest manifest)
    {
        var ids = new List<string>();
        var todo = new Queue<string>(Dependencies(manifest));
        while (todo.Count > 0)
        {
            var id = todo.Dequeue();
            if (ids.Contains(id) || mods.Find(x => x.Id == id) is not { } dep) continue;
            ids.Add(id);
            foreach (var next in Dependencies(dep.Source.Manifest)) todo.Enqueue(next);
        }
        return ids;
    }

    /// <summary>
    /// An assembly of those mods, by name: the copy that mod loaded. A mod uses another mod's types only through a
    /// declared dependency (mods.md §7.1). Nothing once the set is unloaded.
    /// </summary>
    Assembly? DependencyAssembly(List<string> dependencies, AssemblyName name)
    {
        foreach (var id in dependencies)
            if (mods.Find(x => x.Id == id)?.Code.FirstOrDefault(a => a.GetName().Name == name.Name) is { } found) return found;
        return null;
    }

    static IEnumerable<string> Dependencies(ModManifest manifest) =>
        manifest.Dependencies.Where(d => d.Kind != DependencyKind.Incompatible).Select(d => d.Id);

    static IEnumerable<T> EntryPoints<T>(Assembly asm) where T : class =>
        AssemblyTypes.LoadableTypes(asm).Where(t => typeof(T).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (T)Activator.CreateInstance(t)!);

    void Call(LoadedMod m, Diagnostics diagnostics, Action action, string what)
    {
        try { action(); }
        catch (Exception e)
        {
            var inner = e is TargetInvocationException { InnerException: { } ie } ? ie : e;
            diagnostics.Error(m.Id, $"{what} failed: {inner.GetType().Name}: {inner.Message}");
            host.Log(inner.ToString());
        }
    }

    /// <summary>
    /// The data-stage scripts in the order the stage runs them, each over every mod (mods.md §6); their kind in the match
    /// decisions is <see cref="ModContentKinds.DataScripts"/>.
    /// </summary>
    internal static readonly (DataSubStage Stage, string File)[] DataFiles =
    {
        (DataSubStage.Definitions, "data/data.lua"), (DataSubStage.Updates, "data/data-updates.lua"), (DataSubStage.FinalFixes, "data/data-final-fixes.lua"),
    };

    void RunDataStage(Diagnostics diagnostics)
    {
        bool anyLua = mods.Any(m => DataFiles.Any(f => m.Files.TryGet(f.File, out _)));
        bool anyCode = mods.Any(m => m.Context.DataStages.Count > 0);
        bool anyXml = mods.Any(m => DefinitionFiles(m.Files).Any());
        if (!anyLua && !anyCode && !anyXml) return;
        // one data-stage state for the whole run, shared by every mod (lua.md §2.2), with the engine's `properties` table
        // and the libraries the mods registered for it; every chunk runs through the global naming of records (§3.3)
        var lua = host.CreateDataStageState?.Invoke(LuaLibraries, host.Log)
                  ?? LuaState.Create(LuaContext.DataStage, LuaProfile.Original, LuaLibraries, host.Log);
        var properties = Properties!;
        var scriptHost = new LuaPropertyScriptHost(lua);
        scriptHost.HookGlobalAssignments(properties.OnGlobalAssigned);
        var run = host.RunDataFile ?? RunConverted;
        try
        {
            foreach (var (stage, file) in DataFiles)
                foreach (var m in mods)
                {
                    var ctx = new DataStageContext
                    {
                        ModId = m.Id, Stage = stage, Registry = Registry, Lua = lua, Vfs = host.Vfs, Log = m.Context.Log,
                        Properties = properties, ScriptHost = scriptHost,
                    };
                    lua.Owner = m.Id;
                    properties.Owner = m.Id;
                    Call(m, diagnostics, () =>
                    {
                        foreach (var s in m.Context.DataStages)
                            switch (stage)
                            {
                                case DataSubStage.Definitions: s.Definitions(ctx); break;
                                case DataSubStage.Updates: s.Updates(ctx); break;
                                case DataSubStage.FinalFixes: s.FinalFixes(ctx); break;
                            }
                    }, $"data stage ({stage})");
                    if (!diagnostics.HasErrors) ApplyDefinitions(m, stage, diagnostics);
                    if (!diagnostics.HasErrors && m.Files.TryGet(file, out var entry))
                        Call(m, diagnostics, () => run(lua, m.Files.ReadAllBytes(entry), $"{m.Id}/{file}"), file);
                    if (diagnostics.HasErrors) return;
                }
        }
        finally
        {
            properties.Owner = EngineOwner;
            lua.Dispose();
        }
    }

    /// <summary>
    /// A mod's XML definitions (<c>defs/*.xml</c>, <see cref="XmlDefinitions"/>, the kind <see cref="ModContentKinds.Definitions"/>)
    /// in ordinal name order.
    /// </summary>
    internal static IEnumerable<VfsEntry> DefinitionFiles(VfsLayer files) =>
        files.Entries.Where(e => ModContentKinds.IsDefinition(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal);

    /// <summary>
    /// One sub-stage of a mod's XML definitions (mods.md §14.1), after its C# part and before its Lua file; each error is the
    /// mod's, with file, line and member. A <c>type</c> attribute names a class of the engine or of the simulation code of
    /// this mod or of a mod loaded before it.
    /// </summary>
    void ApplyDefinitions(LoadedMod m, DataSubStage stage, Diagnostics diagnostics)
    {
        var files = DefinitionFiles(m.Files).ToList();
        if (files.Count == 0) return;
        var assemblies = new List<Assembly> { typeof(Registry.Def).Assembly };
        foreach (var other in mods)
        {
            assemblies.AddRange(other.SimulationCode);
            if (other == m) break;
        }
        Type? Resolve(string name)
        {
            foreach (var asm in assemblies)
                if (asm.GetType(name, throwOnError: false) is { } t) return t;
            var bySimpleName = assemblies.SelectMany(a => AssemblyTypes.LoadableTypes(a))
                .Where(t => t.Name == name && typeof(Registry.Freezable).IsAssignableFrom(t)).Distinct().ToList();
            return bySimpleName.Count == 1 ? bySimpleName[0] : null;
        }
        try { diagnostics.AddRange(XmlDefinitions.Apply(Registry, m.Id, stage, files.Select(f => (f.Path, m.Files.ReadAllBytes(f))), Resolve)); }
        catch (IOException e) { diagnostics.Error(m.Id, $"defs: {e.Message}"); }
    }

    /// <summary>
    /// A mod's data file: Lua 5.0 as the original's property mods are written, converted first (lua.md §3), then run;
    /// a Lua error stops the load with the mod, file and line.
    /// </summary>
    static void RunConverted(LuaState lua, byte[] source, string chunkName)
    {
        var converted = Sadk.Formats.Lua.Lua50Converter.Convert(source, chunkName);
        if (!converted.Success) throw new InvalidDataException(string.Join("; ", converted.Errors));
        var result = lua.RunChunk(converted.Output!, chunkName);
        if (!result.Ok) throw new InvalidDataException(result.Error);
    }

    /// <summary>
    /// Takes the whole set back, in reverse order: entry points' <c>OnUnload</c>, the registrations each mod handed over
    /// (<see cref="ModContext.Own{T}"/>, last first) and the ones recorded with it, Harmony patches, layers,
    /// registry and caches; then unloads every mod's code and checks that it is gone (WeakReference after GC). Mods
    /// still loaded afterwards are named in the result.
    /// </summary>
    public UnloadResult Unload() => new(WaitForCollection(Release()));

    /// <summary>
    /// Everything but the waiting, in a frame of its own: no local of this method may still hold a mod when the
    /// collector runs (a Debug build keeps locals alive to the end of their method).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    List<(string Id, WeakReference Ref)> Release()
    {
        for (int i = mods.Count - 1; i >= 0; i--)
        {
            var m = mods[i];
            if (IsLoaded)
            {
                foreach (var e in m.ClientEntries) TryLog(m, () => e.OnUnload(m.Context), "client OnUnload");
                foreach (var e in m.Entries) TryLog(m, () => e.OnUnload(m.Context), "OnUnload");
            }
            for (int k = m.Context.Owned.Count - 1; k >= 0; k--)
            {
                var owned = m.Context.Owned[k];
                TryLog(m, owned.Dispose, "dispose a registration");
            }
            m.Context.Owned.Clear();
            TryLog(m, () => Registries.RemoveOwner(m.Id), "take its registry entries away");
            m.Objects.Clear();
            TryLog(m, () => UnpatchOwnCode(m), "unpatch its own Harmony instances");
            // a survey (a world made on another thread, a failure's blame) reads the lists under the same lock
            lock (patchLock)
            {
                m.Code.Clear();
                m.SimulationCode.Clear();
            }
            m.Context.Simulation = null;
            m.Context.MatchScripts = null;
            m.Entries.Clear();
            m.ClientEntries.Clear();
            host.AssetLoaders.RemoveOwner(m.Id);
            TryLog(m, () => m.Context.Harmony.UnpatchSelf(), "unpatch");
            if (m.AssetsLayer is not null) host.Vfs.Unmount(m.AssetsLayer);
            m.Files.Dispose();
        }
        host.AssetCache?.Clear();
        var contexts = new List<(string Id, WeakReference Ref)>();
        foreach (var m in mods)
            if (m.Assemblies is { } alc)
            {
                contexts.Add((m.Id, new WeakReference(alc)));
                alc.Unload();
            }
        lock (patchLock) mods = new List<LoadedMod>();
        propertiesLibrary?.Detach();
        propertiesLibrary = null;
        Properties = null;
        Registry = new Registry.Registry();
        if (Simulation is { } catalog) catalog.PatchSource = null;
        Simulation = null;
        // the rules' objects are the mods' classes: let them go with the code
        PresentationRules = PresentationRules.Empty;
        MatchScripts = null;
        LuaLibraries = new LuaLibraries();
        Settings = new ModSettings();
        Documents = null;
        Intents = null;
        Services.Clear();
        MapScripts = new MapScriptSurface();
        ClearPatches();
        IsLoaded = false;
        return contexts;
    }

    /// <summary>
    /// Collects until every context is gone or the tries run out; the ones left are reported.
    /// </summary>
    static List<string> WaitForCollection(List<(string Id, WeakReference Ref)> contexts)
    {
        for (int i = 0; i < 20 && contexts.Any(c => c.Ref.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return contexts.Where(c => c.Ref.IsAlive).Select(c => c.Id).ToList();
    }

    void TryLog(LoadedMod m, Action action, string what)
    {
        try { action(); }
        catch (Exception e) { host.Log($"[{m.Id}] {what} failed: {e.Message}"); }
    }
}
