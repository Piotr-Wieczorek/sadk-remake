using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Game;

/// <summary>
/// The game's mods (docs/remake/mods.md §4-§6): the built-in base game (<c>&lt;game folder&gt;/base/</c>), the catalog of
/// <c>&lt;game folder&gt;/mods/</c>, the profile (the enabled mods and their settings) in the user's folder beside the saves
/// (<c>&lt;user data&gt;/profiles/</c>), and the loaded set. Changing the enabled mods unloads the current set in the process
/// and loads the new one (maintainer's decision, 2026-10-15); a mod whose code cannot be released is reported, and
/// only a restart removes it.
/// </summary>
public static class GameMods
{
    public static ModCatalog Catalog { get; private set; } = new();
    public static ModProfile Profile { get; private set; } = null!;
    public static ModSet? Current { get; private set; }

    /// <summary>
    /// The intent bus of the whole run (mods.md §11a); each loaded set's table is put under it, and taken away
    /// before the set unloads.
    /// </summary>
    public static IntentBus Intents { get; private set; } = null!;

    public static void Attach(IntentBus bus) => Intents = bus;

    /// <summary>
    /// The ids of the player's own set, as last loaded (<see cref="Load"/>), without the mods left out (<see cref="LeftOut"/>): what
    /// comes back when the game leaves a map whose mods were loaded for it (<see cref="LoadPlayerSet"/>), and what a map's and a
    /// room's set are made from.
    /// </summary>
    public static IReadOnlyList<string> PlayerSet { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The ids the player switched on, as last given to <see cref="Load"/>, the mods left out among them: what the mods screen
    /// ticks.
    /// </summary>
    public static IReadOnlyList<string> Chosen { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The mods the player's set is loaded without, each with its reason (mods.md §5): the start's message, the mods screen's rows.
    /// The profile keeps them.
    /// </summary>
    public static IReadOnlyList<LeftOutMod> LeftOut { get; private set; } = Array.Empty<LeftOutMod>();

    /// <summary>
    /// What the loaded set holds for the map the game is in besides the player's mods (<see cref="MapModSet.Key"/>); empty when it
    /// is the player's own.
    /// </summary>
    public static string MapSet { get; private set; } = "";

    /// <summary>
    /// What maps bring and need of mods, and the map the game is in; handed to the mods.
    /// </summary>
    public static MapGate? Maps { get; set; }

    /// <summary>
    /// Mods that survived an unload: their code stays in the process until the game restarts.
    /// </summary>
    public static List<string> Lingering { get; } = new();

    public static string ModsFolder => Path.Combine(Boot.GameFolder, "mods");
    /// <summary>
    /// The profiles: per user, beside the saves (<see cref="UserData.Root"/>), as the maintainer decided 2026-10-28.
    /// </summary>
    public static string ProfilesFolder => Path.Combine(UserData.Root, "profiles");

    // where the profiles were kept before: a game folder's are copied to the user's once, a profile there wins
    static string GameFolderProfiles => Path.Combine(Boot.GameFolder, "profiles");

    static void TakeOverGameFolderProfiles()
    {
        if (!Directory.Exists(GameFolderProfiles)) return;
        Directory.CreateDirectory(ProfilesFolder);
        foreach (var file in Directory.GetFiles(GameFolderProfiles, "*.xml"))
            if (Path.Combine(ProfilesFolder, Path.GetFileName(file)) is var target && !File.Exists(target))
                File.Copy(file, target);
    }

    /// <summary>
    /// The built-in mods' data (<c>&lt;game folder&gt;/base/&lt;id&gt;/</c>, built from <c>src/Base</c>).
    /// </summary>
    public static string BaseFolder => Path.Combine(Boot.GameFolder, "base");

    /// <summary>
    /// The base game, part of the engine (maintainer's decision 2026-10-22): <c>core.game</c> (its simulation and its
    /// renderer), <c>core.mainmenu</c> and <c>core.mapeditor</c>, built-in mods that are always loaded, before every other mod.
    /// </summary>
    public static IReadOnlyList<ModSource> BuiltIns() => new[]
    {
        ModSource.BuiltIn(Path.Combine(BaseFolder, "core.game")),
        ModSource.BuiltIn(Path.Combine(BaseFolder, "core.mainmenu")),
        ModSource.BuiltIn(Path.Combine(BaseFolder, "core.mapeditor")),
    };

    public static void Scan(IEnumerable<string> developmentFolders)
    {
        Catalog = ModCatalog.Scan(BuiltIns(), ModsFolder, developmentFolders);
        TakeOverGameFolderProfiles();
        Profile = ModProfile.Load(ProfilesFolder);
        foreach (var p in Catalog.Problems) GD.PrintErr($"mods: {p}");
    }

    // the shader globals of the old set held until the next set declared its own; the rendering server following the loaded
    // set's declarations
    static IDisposable? globalsBetweenSets, globalsOfSet;

    // the loaded set's registries (mods.md §14.5): made and made active before the set loads, gone after it is unloaded
    static Sadk.Presentation.PresentationCatalog? catalogOfSet;

    static ModHost Host() => new()
    {
        Registries = catalogOfSet?.Registries,
        Vfs = GameAssets.Vfs,
        AssetLoaders = GameAssets.Loaders,
        AssetCache = GameAssets.Cache,
        LoadClientCode = true,
        Log = line => GD.Print(line),
        Intents = Intents,
        Text = GameText.Service,
        EnteredMap = Maps?.Admission,
        Maps = Maps,
        // source mods (mods.md §7.5): their builds in the user data's cache, Godot's generators (client parts), the read
        // model's (every part, sim-boundary.md §4.4), the slots' (every part: a mod's own rules get their layer classes) and
        // the game's analyzers (every part: SADK1003 over a simulation part) from the game's sdk/
        Sources = new SourceCompiler(Path.Combine(UserData.Root, "cache", "mods"),
                                     new[] { Path.Combine(Boot.GameFolder, "sdk", "analyzers", "Godot.SourceGenerators.dll") },
                                     generators: new[]
                                     {
                                         Path.Combine(Boot.GameFolder, "sdk", "analyzers", "Sadk.ReadModel.Generator.dll"),
                                         Path.Combine(Boot.GameFolder, "sdk", "analyzers", "Sadk.Slots.Generator.dll"),
                                         Path.Combine(Boot.GameFolder, "sdk", "analyzers", "Sadk.Analyzers.dll"),
                                     }),
        // the values of the mods' settings the player changed (on the options' tabs)
        SettingValues = Profile.SettingValues,
        // the options' settings sections: a mod's own go into them (ModContext.AddSettingsSection), the game keeps them in
        // settings.xml (Boot follows them)
        SettingsSections = Sadk.Presentation.Settings.EngineOptions.Sections,
        // the run's audio and the player's profile, reachable by every mod of the set (ModContext.Services), the menus and the
        // editor included
        ProvideServices = services =>
        {
            if (Sadk.Presentation.Audio.AudioService.Current is { } audio) services.Provide(audio);
            services.Provide(Sadk.Presentation.Campaign.UserProfile.Current);
            // which release this is, in a release alone (the main menu's version line)
            if (Sadk.Engine.Updates.GameBuild.Load(Boot.GameFolder) is { } release) services.Provide(release);
        },
    };

    /// <summary>
    /// Loads the player's set: the given mods without the ones that cannot be used (<see cref="PlayerSetLoad"/>), which
    /// <see cref="LeftOut"/> names and the log lists. The problems returned are those no mod can be left out for; nothing is
    /// loaded then.
    /// </summary>
    public static IReadOnlyList<Diagnostic> Load(IEnumerable<string> enabled)
    {
        Chosen = enabled.ToList();
        var result = PlayerSetLoad.Load(Catalog, Chosen, order => LoadSet(order, ""));
        PlayerSet = result.Loaded;
        LeftOut = result.LeftOut;
        foreach (var m in LeftOut) GD.PrintErr($"mods: {m}");
        return result.Errors;
    }

    /// <summary>
    /// Loads the player's set again as it was loaded last (the game comes back from a map with mods of its own).
    /// </summary>
    public static IReadOnlyList<Diagnostic> LoadPlayerSet() => LoadSet(Catalog, PlayerSet, "");

    /// <summary>
    /// Loads the set for a map, the player's mods and the map's (docs/remake/map-editor.md §6.1); on failure nothing is loaded. The
    /// profile is not touched, and <see cref="PlayerSet"/> stays what it was.
    /// </summary>
    public static IReadOnlyList<Diagnostic> LoadForMap(MapModSet set) => LoadSet(set.Catalog, set.Enabled, set.Key);

    // a set exactly as it is asked for: what cannot be loaded is an error (LoadOrder.Resolve)
    static IReadOnlyList<Diagnostic> LoadSet(ModCatalog catalog, IReadOnlyList<string> enabled, string mapSet)
    {
        var (order, errors) = LoadOrder.Resolve(catalog, enabled);
        if (errors.HasErrors) return errors;
        foreach (var w in errors.Warnings) GD.PrintErr($"mods: warning: {w}");
        return LoadSet(order, mapSet);
    }

    static IReadOnlyList<Diagnostic> LoadSet(IReadOnlyList<ModSource> order, string mapSet)
    {
        using var globals = globalsBetweenSets;
        globalsBetweenSets = null;
        MapSet = "";
        try
        {
            catalogOfSet = new Sadk.Presentation.PresentationCatalog();
            // the mods' shader globals reach the rendering server as they are declared (renderer.md §7.3)
            globalsOfSet = Sadk.Presentation.Rendering.RenderGlobals.Server.Follow(catalogOfSet.Registries);
            RegisterConsumers(catalogOfSet.Registries);
            Current = ModSet.Load(Host(), order);
            MapSet = mapSet;
            GD.Print($"mods: {string.Join(", ", Current.Mods.Select(m => m.Source.Manifest.ToString()))}");
            // what the registrations leave unsaid or contradict: a refused declaration, a name nobody registers, a cycle
            foreach (var p in catalogOfSet.Registries.Problems()) GD.PrintErr($"mods: registry {p}");
            // the host's consumers and the mods' take the set, in their order
            ModSetConsumers.UseAll(catalogOfSet.Registries.Get(ModSetConsumers.Registry), Current);
            return Array.Empty<Diagnostic>();
        }
        catch (ModLoadException e)
        {
            catalogOfSet?.Dispose();
            catalogOfSet = null;
            globalsOfSet?.Dispose();
            globalsOfSet = null;
            GameText.Reload();
            GameAssets.RebuildTheme();
            return e.Errors.ToList();
        }
    }

    /// <summary>
    /// The host's consumers of a loaded set (<see cref="ModSetConsumers.Host"/>), registered in the set's scope before it loads,
    /// so a mod adds its own between them or wraps one.
    /// </summary>
    static void RegisterConsumers(RegistrySet scope)
    {
        var host = scope.For(HostOwner);
        int Order(string name) => ModSetConsumers.Host.Orders.First(o => o.Name == name).Order;
        // doc:// in Godot's ResourceLoader: the set's merged and patched documents
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Documents, new ModSetConsumer(
            set => GameAssets.ResourceLoader.Documents = set.Documents, _ => GameAssets.ResourceLoader.Documents = null), Order(ModSetConsumers.Host.Documents));
        // the mods' layers bring text tables and UI themes of their own, which go with their layers
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Text, new ModSetConsumer(
            _ => GameText.Reload(), Released: GameText.Reload), Order(ModSetConsumers.Host.Text));
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Theme, new ModSetConsumer(
            _ => GameAssets.RebuildTheme(), Released: GameAssets.RebuildTheme), Order(ModSetConsumers.Host.Theme));
        // the set's sounds: the registry's records, the files of the layers, the music tables, the audio rules; they stop
        // before their files and records go
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Audio, new ModSetConsumer(
            set => Sadk.Presentation.Audio.AudioService.Current?.Use(GameAssets.Vfs, GameAssets.Cache, set.Registry, set.Documents, set.PresentationRules),
            _ => Sadk.Presentation.Audio.AudioService.Current?.Release()), Order(ModSetConsumers.Host.Audio));
        // the set's mouse cursors (cursors.xml of its layers)
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Cursors, new ModSetConsumer(
            set => Sadk.Presentation.Ui.UiCursors.Current?.Use(GameAssets.Vfs, GameAssets.Cache, set.Registry, set.Documents),
            _ => Sadk.Presentation.Ui.UiCursors.Current?.Release()), Order(ModSetConsumers.Host.Cursors));
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Intents, new ModSetConsumer(set =>
        {
            Intents.Use(set.Intents!, set);
            if (Intents.Trace) foreach (var line in set.Intents!.Describe()) GD.Print("  " + line);
        }, _ => Intents.Release()), Order(ModSetConsumers.Host.Intents));
        // a user setting changed while the mods run (the options panel's mods group) is kept in the profile
        host.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Settings, new ModSetConsumer(
            set => set.Settings.Changed += KeepSetting, set => set.Settings.Changed -= KeepSetting), Order(ModSetConsumers.Host.Settings));
    }

    // the owner of the host's entries in the set's scope (no mod's id)
    const string HostOwner = "engine";

    /// <summary>
    /// Unloads the current set; mods whose code stays alive are remembered in <c>Lingering</c>.
    /// </summary>
    public static UnloadResult Unload()
    {
        if (Current is null) return new UnloadResult(Array.Empty<string>());
        // the consumers let the set go in the reverse order: the settings, the intents, the cursors, the sounds, the documents
        var consumers = catalogOfSet?.Registries.Get(ModSetConsumers.Registry);
        if (consumers is not null) ModSetConsumers.ReleaseAll(consumers, Current);
        // the shader globals stand until the next set has declared its own
        globalsBetweenSets?.Dispose();
        globalsBetweenSets = Sadk.Presentation.Rendering.RenderGlobals.HoldDeclared();
        var result = Current.Unload();
        Current = null;
        // the unloaded mods' tables and themes go with their layers: the consumers still standing (the host's) build again
        if (consumers is not null) ModSetConsumers.ReleasedAll(consumers);
        catalogOfSet?.Dispose();
        catalogOfSet = null;
        globalsOfSet?.Dispose();
        globalsOfSet = null;
        MapSet = "";
        foreach (var id in result.StillLoaded)
            if (!Lingering.Contains(id)) Lingering.Add(id);
        if (!result.Clean) GD.PrintErr($"mods still loaded after unloading (restart to remove them): {string.Join(", ", result.StillLoaded)}");
        return result;
    }

    /// <summary>
    /// Keeps a mod's setting the player changed in the profile: a user setting's new value (<see cref="ModSettings.Set"/>), a
    /// startup setting's value for the next load (<see cref="ModSettings.SetPending"/>).
    /// </summary>
    static void KeepSetting(string name)
    {
        if (Current?.Settings is not { } settings) return;
        Profile.SetSettingValue(name, SettingValue.Format(settings.NextValue(name)));
        if (!Profile.TrySave()) GD.PrintErr($"cannot write {Profile.Path}");
    }

    /// <summary>
    /// Switches to another set of enabled mods and keeps it in the profile, the mods left out of it too (their boxes stay the
    /// player's choice).
    /// </summary>
    public static (UnloadResult Unload, IReadOnlyList<Diagnostic> Errors) Apply(IReadOnlyList<string> enabled)
    {
        var unload = Unload();
        var errors = Load(enabled);
        if (errors.Count == 0)
        {
            Profile.SetEnabled(enabled, Catalog);
            if (!Profile.TrySave()) GD.PrintErr($"cannot write {Profile.Path}");
        }
        return (unload, errors);
    }
}
