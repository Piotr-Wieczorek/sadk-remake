using System.Reflection;
using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Lua;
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
    /// The game's texts (docs/remake/assets.md §8), handed to every mod's context; the host reads the tables again after
    /// the set is loaded or unloaded, since the mods' layers hold tables of their own.
    /// </summary>
    public Text.TextService? Text { get; init; }

    /// <summary>
    /// The layer a mod's <c>assets/</c> folder becomes, or null when it has none; a built-in mod's folder is laid out as
    /// a mod's, but may not exist.
    /// </summary>
    internal VfsLayer? AssetsLayerOf(ModSource source, VfsLayer files)
    {
        if (source.Origin == ModOrigin.BuiltIn)
        {
            var assets = Path.Combine(source.Location, "assets");
            return Directory.Exists(assets) ? new DirectoryLayer($"mod:{source.Id}", assets) : null;
        }
        if (!files.Entries.Any(e => e.Key.StartsWith("assets/", StringComparison.Ordinal))) return null;
        return source.IsZip ? new ZipLayer($"mod:{source.Id}", source.Location, "assets/")
                            : new DirectoryLayer($"mod:{source.Id}", Path.Combine(source.Location, "assets"));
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
    public IReadOnlyList<string> Errors { get; }
    public ModLoadException(IReadOnlyList<string> errors) : base(string.Join("\n", errors)) => Errors = errors;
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
public sealed class ModSet : IModObjects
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
    /// The match set (docs/remake/mods.md §9.1): the mods whose content reaches the simulation
    /// (<see cref="LoadedMod.ChangesSimulation"/>) in load order, as id and version; what a command log records and a replay
    /// loads again. The content hashes of §9.1 come with the transfer of mods.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> MatchSet =>
        mods.Where(m => m.ChangesSimulation).Select(m => (m.Id, m.Source.Manifest.Version.ToString())).ToList();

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
    public IReadOnlyList<string> PatchReport { get; private set; } = Array.Empty<string>();
    public bool IsLoaded { get; private set; }

    ModSet(ModHost host) => this.host = host;

    /// <summary>
    /// Loads the mods in the given order (from <c>LoadOrder.Resolve</c>). On any error everything loaded so far is taken
    /// back and a <c>ModLoadException</c> lists the errors, each with its mod.
    /// </summary>
    public static ModSet Load(ModHost host, IReadOnlyList<ModSource> order)
    {
        var set = new ModSet(host);
        var errors = new List<string>();
        try { set.LoadAll(order, errors); }
        catch (Exception e) { errors.Add(e.ToString()); }
        if (errors.Count == 0)
        {
            set.IsLoaded = true;
            return set;
        }
        set.Unload();
        throw new ModLoadException(errors);
    }

    void LoadAll(IReadOnlyList<ModSource> order, List<string> errors)
    {
        // step 1: the engine's own content model: the record kinds and the singleton blocks, before any mod, so a mod
        // that adds a tribe needs nothing but the engine (the maintainer, 2026-10-15)
        BaseKinds.Register(Registry, EngineOwner);
        Properties = new PropertyDatabase(Registry, EngineOwner);
        propertiesLibrary = new PropertiesLibrary();
        propertiesLibrary.Attach(Properties);
        var engineLibrary = propertiesLibrary;
        LuaLibraries.Add(LuaContext.DataStage, new LuaLibraryEntry(engineLibrary.TableName, EngineOwner, state => state.Install(engineLibrary)));
        // step 2: files, layers, contexts
        foreach (var source in order)
        {
            var files = source.Origin == ModOrigin.BuiltIn ? new DirectoryLayer($"mod:{source.Id}", source.Location) : source.OpenFiles();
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
                Registry = Registry,
            };
            var loaded = new LoadedMod { Source = source, Files = files, Context = ctx, AssetsLayer = host.AssetsLayerOf(source, files) };
            mods.Add(loaded);
            if (loaded.AssetsLayer is not null) host.Vfs.Mount(loaded.AssetsLayer);
        }
        // step 3: assemblies and entry points, simulation side first, client side after (mods.md §7.2)
        foreach (var m in mods) LoadCode(m, errors);
        if (errors.Count > 0) return;
        foreach (var m in mods) Call(m, errors, () => { foreach (var e in m.Entries) e.OnLoad(m.Context); }, "OnLoad");
        if (errors.Count > 0) return;
        foreach (var m in mods) Call(m, errors, () => { foreach (var e in m.ClientEntries) e.OnLoad(m.Context); }, "client OnLoad");
        if (errors.Count > 0) return;
        PatchReport = MakePatchReport();
        foreach (var line in PatchReport) host.Log(line);
        foreach (var m in mods)
        {
            foreach (var (context, library) in m.Context.LuaLibraries) LuaLibraries.Add(context, library);
            foreach (var loader in m.Context.AssetLoaders) host.AssetLoaders.Register(loader, m.Id);
        }
        host.AssetCache?.Clear();
        // step 4: settings stage
        foreach (var m in mods)
        {
            Settings.SetTitle(m.Id, m.Source.Manifest.Title);
            Call(m, errors, () => { foreach (var s in m.Context.SettingsStages) Settings.Declare(m.Id, s); }, "settings stage");
        }
        Settings.SetValues(host.SettingValues);
        if (errors.Count > 0) return;
        // step 5: data stage, sub-stage by sub-stage over all mods; C# first, then the mod's XML definitions, then its Lua file
        // (mods.md §6.3, §14.1)
        RunDataStage(errors);
        if (errors.Count > 0) return;
        // step 6: freeze
        try { Registry.Freeze(); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or KeyNotFoundException) { errors.Add($"registry: {e.Message}"); return; }
        // step 6b: the simulation's code — game commands, the systems of the tick and the game rules (resolved with the
        // startup settings, so after the settings stage) from the engine and every mod's
        // simulation assemblies; client code declares none (sim-boundary.md §7)
        BuildSimulation(errors);
        if (errors.Count > 0) return;
        // step 7: presentation documents (merged and patched on first use)
        Documents = new PresentationDocuments(host.Vfs, mods.Select(m => (m.Id, m.Files)), host.Log);
        foreach (var m in mods) m.Context.Documents = Documents;
        foreach (var p in Documents.Problems) errors.Add(p);
        if (errors.Count > 0) return;
        // step 8: intents — every mod's attributes and intents.xml, merged in load order, patched, checked, bound to
        // the code (mods.md §11a)
        var sources = mods.Select(m => new IntentSource(m.Id, m.Code, ReadIntents(m, errors),
            m.Source.Manifest.Dependencies.Where(d => d.Kind != DependencyKind.Incompatible).Select(d => d.Id).ToList(), m.ClientCodeMissing)).ToList();
        if (errors.Count > 0) return;
        var documents = Documents;
        Intents = IntentTable.Build(sources, doc => documents.Patch(IntentTable.FileName, doc));
        errors.AddRange(Intents.Errors);
        foreach (var w in Intents.Warnings) host.Log($"intents: warning: {w}");
    }

    void BuildSimulation(List<string> errors)
    {
        foreach (var m in mods)
            foreach (var asm in m.Code.Except(m.SimulationCode))
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.OfType<Type>().ToArray(); }
                foreach (var t in types)
                    if (t.IsDefined(typeof(GameCommandAttribute), false) || t.IsDefined(typeof(SimSystemAttribute), false) || t.IsDefined(typeof(PlacementRuleAttribute), false))
                        errors.Add($"[{m.Id}] {t.FullName} is client code ({asm.GetName().Name}); game commands, systems and placement rules belong in a simulation assembly");
            }
        var matchSet = MatchSet;
        var catalog = SimulationCatalog.Build(mods.Select(m => new SimulationSource(m.Id, m.SimulationCode)), Settings, matchSet);
        errors.AddRange(catalog.Errors);
        // every building's placement rules named by a registered rule, their parameters as the rule wants them (mods.md §14.1)
        if (catalog.Errors.Count == 0) PlacementRules.Check(catalog, Registry, errors);
        // every building type runs a work behaviour some mod of the set registers (docs/remake/mods.md §14.1)
        errors.AddRange(WorkBehaviourNames.Unresolved(Registry, catalog.Named));
        Simulation = catalog;
        MatchScripts = new MatchScriptSupport(LuaLibraries, Properties?.Creates ?? Array.Empty<CreateCall>());
        foreach (var m in mods)
        {
            m.Context.Simulation = catalog;
            m.Context.MatchSet = matchSet;
            m.Context.MatchScripts = MatchScripts;
        }
    }

    static System.Xml.Linq.XDocument? ReadIntents(LoadedMod m, List<string> errors)
    {
        if (!m.Files.TryGet(IntentTable.FileName, out var entry)) return null;
        try
        {
            using var s = m.Files.Open(entry);
            return System.Xml.Linq.XDocument.Load(s);
        }
        catch (System.Xml.XmlException e)
        {
            errors.Add($"[{m.Id}] {IntentTable.FileName}: {e.Message}");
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

    void LoadCode(LoadedMod m, List<string> errors)
    {
        var manifest = m.Source.Manifest;
        try
        {
            if (m.Source.Origin == ModOrigin.BuiltIn)
            {
                m.ClientCodeMissing = m.Source.BuiltInClientCode && !host.LoadClientCode;
                foreach (var t in m.Source.BuiltInEntryTypes)
                {
                    var entry = Activator.CreateInstance(t);
                    if (entry is IMod mod)
                    {
                        m.Entries.Add(mod);
                        if (!m.SimulationCode.Contains(t.Assembly)) m.SimulationCode.Add(t.Assembly);
                    }
                    if (entry is IClientMod client && host.LoadClientCode) m.ClientEntries.Add(client);
                    if (!m.Code.Contains(t.Assembly)) m.Code.Add(t.Assembly);
                }
                return;
            }
            if (manifest.SimulationAssemblies.Count == 0 && manifest.ClientAssemblies.Count == 0) return;
            m.ClientCodeMissing = manifest.ClientAssemblies.Count > 0 && !host.LoadClientCode;
            // the resolver lives in the mod's load context: it must hold nothing of the mod (only ids), or the context
            // would keep the mod's own objects reachable and never be collected
            var dependencies = DependencyIds(m.Source.Manifest);
            m.Assemblies = new ModAssemblyContext(m.Id, m.Files, fromDependencies: name => DependencyAssembly(dependencies, name));
            // simulation assemblies first: a client assembly of the mod may use their types (one context, one copy)
            foreach (var simPath in manifest.SimulationAssemblies)
            {
                var asm = m.Assemblies.LoadFromMod(simPath) ?? throw new FileNotFoundException($"{simPath} not found in the mod");
                var godot = asm.GetReferencedAssemblies().FirstOrDefault(r => r.Name is "GodotSharp");
                if (godot is not null)
                {
                    errors.Add($"[{m.Id}] {simPath} references {godot.Name}: simulation assemblies must not reference Godot (mods.md §7.1)");
                    return;
                }
                m.Code.Add(asm);
                m.SimulationCode.Add(asm);
                m.Entries.AddRange(EntryPoints<IMod>(asm));
            }
            if (host.LoadClientCode)
                foreach (var clientPath in manifest.ClientAssemblies)
                {
                    var asm = m.Assemblies.LoadFromMod(clientPath) ?? throw new FileNotFoundException($"{clientPath} not found in the mod");
                    m.Code.Add(asm);
                    m.ClientEntries.AddRange(EntryPoints<IClientMod>(asm));
                }
        }
        catch (Exception e) when (e is FileNotFoundException or BadImageFormatException or FileLoadException or ReflectionTypeLoadException or MissingMethodException or TargetInvocationException)
        {
            errors.Add($"[{m.Id}] cannot load its code: {e.Message}");
        }
    }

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
        asm.GetTypes().Where(t => typeof(T).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (T)Activator.CreateInstance(t)!);

    void Call(LoadedMod m, List<string> errors, Action action, string what)
    {
        try { action(); }
        catch (Exception e)
        {
            var inner = e is TargetInvocationException { InnerException: { } ie } ? ie : e;
            errors.Add($"[{m.Id}] {what} failed: {inner.GetType().Name}: {inner.Message}");
            host.Log(inner.ToString());
        }
    }

    /// <summary>
    /// The data-stage scripts in the order the stage runs them, each over every mod (mods.md §6).
    /// </summary>
    internal static readonly (DataSubStage Stage, string File)[] DataFiles =
    {
        (DataSubStage.Definitions, "data/data.lua"), (DataSubStage.Updates, "data/data-updates.lua"), (DataSubStage.FinalFixes, "data/data-final-fixes.lua"),
    };

    void RunDataStage(List<string> errors)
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
                    Call(m, errors, () =>
                    {
                        foreach (var s in m.Context.DataStages)
                            switch (stage)
                            {
                                case DataSubStage.Definitions: s.Definitions(ctx); break;
                                case DataSubStage.Updates: s.Updates(ctx); break;
                                case DataSubStage.FinalFixes: s.FinalFixes(ctx); break;
                            }
                    }, $"data stage ({stage})");
                    if (errors.Count == 0) ApplyDefinitions(m, stage, errors);
                    if (errors.Count == 0 && m.Files.TryGet(file, out var entry))
                        Call(m, errors, () => run(lua, m.Files.ReadAllBytes(entry), $"{m.Id}/{file}"), file);
                    if (errors.Count > 0) return;
                }
        }
        finally
        {
            properties.Owner = EngineOwner;
            lua.Dispose();
        }
    }

    /// <summary>
    /// A mod's XML definitions (<c>defs/*.xml</c>, <see cref="XmlDefinitions"/>) in ordinal name order.
    /// </summary>
    internal static IEnumerable<VfsEntry> DefinitionFiles(VfsLayer files) =>
        files.Entries.Where(e => e.Key.StartsWith(XmlDefinitions.Folder, StringComparison.Ordinal) && e.Key.EndsWith(".xml", StringComparison.Ordinal)
                                 && e.Key.IndexOf('/', XmlDefinitions.Folder.Length) < 0)
            .OrderBy(e => e.Key, StringComparer.Ordinal);

    /// <summary>
    /// One sub-stage of a mod's XML definitions (mods.md §14.1), after its C# part and before its Lua file; each error is the
    /// mod's, with file, line and member. A <c>type</c> attribute names a class of the engine or of the simulation code of
    /// this mod or of a mod loaded before it.
    /// </summary>
    void ApplyDefinitions(LoadedMod m, DataSubStage stage, List<string> errors)
    {
        var files = DefinitionFiles(m.Files).ToList();
        if (files.Count == 0 || stage == DataSubStage.FinalFixes) return;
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
            var bySimpleName = assemblies.SelectMany(a => { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>().ToArray(); } })
                .Where(t => t.Name == name && typeof(Registry.Freezable).IsAssignableFrom(t)).Distinct().ToList();
            return bySimpleName.Count == 1 ? bySimpleName[0] : null;
        }
        IReadOnlyList<string> problems;
        try { problems = XmlDefinitions.Apply(Registry, m.Id, stage, files.Select(f => (f.Path, m.Files.ReadAllBytes(f))), Resolve); }
        catch (IOException e) { problems = new[] { $"defs: {e.Message}" }; }
        foreach (var p in problems) errors.Add($"[{m.Id}] {p}");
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
    /// Every patched method with the mods that patch it and the kinds of patch (mods.md §7.3); two transpilers on one
    /// method are a warning.
    /// </summary>
    static IReadOnlyList<string> MakePatchReport()
    {
        var lines = new List<string>();
        foreach (var method in Harmony.GetAllPatchedMethods().OrderBy(m => $"{m.DeclaringType?.FullName}.{m.Name}", StringComparer.Ordinal))
        {
            var info = Harmony.GetPatchInfo(method);
            if (info is null) continue;
            string Kinds(IEnumerable<Patch> ps, string kind) => string.Join(", ", ps.Select(p => $"{p.owner} {kind}"));
            var parts = new[] { Kinds(info.Prefixes, "prefix"), Kinds(info.Postfixes, "postfix"), Kinds(info.Transpilers, "transpiler"), Kinds(info.Finalizers, "finalizer") }
                .Where(s => s.Length > 0);
            lines.Add($"patched {method.DeclaringType?.FullName}.{method.Name}: {string.Join("; ", parts)}");
            if (info.Transpilers.Count > 1)
                lines.Add($"warning: {info.Transpilers.Count} transpilers on {method.DeclaringType?.FullName}.{method.Name} ({string.Join(", ", info.Transpilers.Select(t => t.owner))})");
        }
        return lines;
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
            m.Objects.Clear();
            m.Code.Clear();
            m.SimulationCode.Clear();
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
        mods = new List<LoadedMod>();
        propertiesLibrary?.Detach();
        propertiesLibrary = null;
        Properties = null;
        Registry = new Registry.Registry();
        Simulation = null;
        MatchScripts = null;
        LuaLibraries = new LuaLibraries();
        Settings = new ModSettings();
        Documents = null;
        Intents = null;
        PatchReport = Array.Empty<string>();
        IsLoaded = false;
        return contexts;
    }

    /// <summary>
    /// Collects until every context is gone or the tries run out; the ones left are reported.
    /// </summary>
    static IReadOnlyList<string> WaitForCollection(List<(string Id, WeakReference Ref)> contexts)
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
