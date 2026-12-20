using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Base;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Worlds from the converted original data (<c>~/.local/share/sadk-remake/converted/&lt;install&gt;</c>): the converted property
/// scripts run through core.game's data stage into a frozen registry (once per test run), the converted map packages in a
/// virtual file system. Tests that need them return early without a conversion, as the other conversion tests do.
/// </summary>
static class MatchKit
{
    /// <summary>
    /// The twenty free-game maps of the shipped game (MP_* and sp*; the campaign maps C01..C11 are type 1 maps with scripts).
    /// </summary>
    public static IReadOnlyList<string> FreeGameMaps => new[]
    {
        "MP_2P_fata_morgana", "MP_2P_glacial_cave", "MP_2P_ladybird_isle", "MP_2P_oases", "MP_2P_steinfjord", "MP_2P_thick_grove",
        "MP_4P_butterfly_isle", "MP_4P_icicles", "MP_4P_luscious_green", "MP_4P_quicksand", "MP_4P_sudden_frost",
        "MP_4P_white_desert_sun", "MP_6P_middle_of_nowhere", "MP_6P_ship_ahoi", "MP_6P_snowflake", "sp01_ring_of_brodgar",
        "sp02_perpetual_ice", "sp03_the_sun", "sp04_hayfield", "sp05_icebound",
    };

    public static string? Conversion
    {
        get => TestPaths.Conversion(withMaps: true);
    }

    sealed record Loaded(Sadk.Engine.Registry.Registry Registry, VirtualFileSystem Vfs, IReadOnlyList<CreateCall> Creates);

    static readonly Lazy<Loaded?> Shared = new(Load);

    static Loaded? Load() => Load(null);

    static Loaded? Load(Action<Sadk.Engine.Registry.Registry>? definitions)
    {
        if (Conversion is not { } conversion) return null;
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var db = new PropertyDatabase(registry, "core.game");
        var library = new PropertiesLibrary();
        library.Attach(db);
        CoreGameDataStage.Define(db, vfs, new ModLog("core.game", _ => { }), new MoonSharpPropertyHost(library));
        // core.game's own XML definitions, which the mod loader applies after its data stage
        Assert.Empty(XmlDefinitions.Apply(registry, "core.game", DataSubStage.Updates, CoreGameDefinitions()));
        definitions?.Invoke(registry);
        // core.game's final fixes, which the mod loader runs after every mod's definitions: the base names of the pieces
        CoreGameDataStage.WriteBaseNames(registry);
        registry.Freeze();
        return new Loaded(registry, vfs, db.Creates);
    }

    static IEnumerable<(string, byte[])> CoreGameDefinitions() =>
        Directory.EnumerateFiles(Path.Combine(Mods.ModTestKit.CoreGame().Location, "defs"), "*.xml").Order(StringComparer.Ordinal)
            .Select(f => ($"defs/{Path.GetFileName(f)}", File.ReadAllBytes(f)));

    /// <summary>
    /// Whether the converted data is there.
    /// </summary>
    public static bool Available => Shared.Value is not null;

    public static Sadk.Engine.Registry.Registry Registry => Shared.Value!.Registry;
    public static VirtualFileSystem Vfs => Shared.Value!.Vfs;

    public static LoadedMap Map(string name) => MatchMaps.Load(Vfs, Registry, name);

    /// <summary>
    /// A registry of its own (not the shared one): core.game's data stage, then <paramref name="definitions"/> as a mod's data
    /// stage would add them, then the freeze. Null without a conversion.
    /// </summary>
    public static Sadk.Engine.Registry.Registry? RegistryWith(Action<Sadk.Engine.Registry.Registry> definitions) =>
        Load(definitions)?.Registry;

    /// <summary>
    /// What a match state needs from the mod set, as core.game alone gives it: its match libraries (without texts, so
    /// <c>txt.isValid</c> answers false) and the data stage's create recording.
    /// </summary>
    public static MatchScriptSupport ScriptSupport
    {
        get
        {
            var libraries = new Sadk.Engine.Lua.LuaLibraries();
            foreach (var library in CoreGameMod.MatchLibraries(null))
                libraries.Add(Sadk.Engine.Lua.LuaContext.Match, new Sadk.Engine.Lua.LuaLibraryEntry(library.TableName, "core.game", st => st.Install(library)));
            return new MatchScriptSupport(libraries, Shared.Value!.Creates) { Code = MapCode };
        }
    }

    /// <summary>
    /// The compiler of maps' C# scripts against core.game alone, its cache shared by the test run.
    /// </summary>
    public static Sadk.Engine.Mods.MapScriptBuild MapCode { get; } =
        new(new Sadk.Engine.Mods.SourceCompiler(Path.Combine(Path.GetTempPath(), $"sadk-map-scripts-{Environment.ProcessId}")), CoreGameMapScripts());

    /// <summary>
    /// What core.game registers for maps' C# scripts (<see cref="CoreGameMod.RegisterMapScripts"/>).
    /// </summary>
    public static Sadk.Engine.Mods.MapScriptSurface CoreGameMapScripts()
    {
        var surface = new Sadk.Engine.Mods.MapScriptSurface();
        CoreGameMod.RegisterMapScripts(surface);
        return surface;
    }

    /// <summary>
    /// A campaign map's world with its script running (map type 1, the map's own slots), the script's log lines collected.
    /// </summary>
    public static World BuildScripted(LoadedMap map, List<string>? log = null, SimulationCatalog? catalog = null) =>
        new(catalog ?? Catalog(), MatchSetups.ForMap(map, Registry),
            new WorldInputs(Registry, map.Map, map.ScriptSource(Vfs, ScriptSupport, log is null ? null : log.Add)));

    public static SimulationCatalog Catalog(params SimulationSource[] extra) => SimKit.Catalog(new[] { SimKit.CoreGame }.Concat(extra).ToArray());

    /// <summary>
    /// The guard house of the player's tribe (<c>guardHouseBav</c> for the Bavarians): its military building with the fewest
    /// soldiers that has a territory and is neither a headquarters nor a depot. core.game's place command takes only a type of
    /// the sender's tribe (<c>village.placeBuilding</c>), which <c>guardHouse</c> is not.
    /// </summary>
    public static Sadk.Engine.Registry.RegistryEntry GuardHouseOf(World world, int player)
    {
        var tribe = world.System<PlayerTable>()[player].TribeDef!;
        return tribe.Buildings.Select(r => r.Entry!).Where(e => e.Definition is BuildingDef d && d.Military.SoldierLimit > 0
                && d.Military.TerritoryRange > 0 && !VillageSystem.IsHeadquartersType(d) && !d.Depot)
            .OrderBy(e => ((BuildingDef)e.Definition!).Military.SoldierLimit).ThenBy(e => e.Key, StringComparer.Ordinal).First();
    }

    /// <summary>
    /// The simulation of core.game alone, as a mod set builds it.
    /// </summary>
    public static SimulationCatalog CoreGameCatalog()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame });
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// The simulation of <c>{core.game, rulelayers}</c> (the test mod tests/TestMods/RuleLayersMod: two layers over core.game's
    /// rules, each switched by a match setting) with its settings as the profile would give them
    /// (<c>("doubleHarvest", "false")</c>); unnamed ones at their defaults (on).
    /// </summary>
    public static SimulationCatalog RuleLayersCatalog(params (string Name, string Value)[] settings)
    {
        var values = new Sadk.Engine.Mods.ModSettings();
        values.DeclareMod("rulelayers", new[] { typeof(global::RuleLayers.RuleLayersSettings).Assembly });
        values.SetValues(settings.Select(s => ($"rulelayers.{s.Name}", s.Value)));
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimKit.RuleLayers }, values);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// Both layers of the test mod rulelayers switched off: a match with these runs core.game's rules alone.
    /// </summary>
    public static readonly (string Name, string Value)[] RuleLayersOff = { ("doubleHarvest", "false"), ("shortStreets", "false") };

    /// <summary>
    /// The simulation of <c>{core.game, builderprofession}</c> (src/Mods/BuilderProfession, mods.md §14.4) with its switch
    /// <c>builderUsesBuildingProfession</c> as the profile would give it.
    /// </summary>
    public static SimulationCatalog BuilderProfessionCatalog(bool on)
    {
        var values = new Sadk.Engine.Mods.ModSettings();
        values.DeclareMod("builderprofession", new[] { typeof(global::BuilderProfession.BuilderProfessionSettings).Assembly });
        const string key = "builderprofession." + global::BuilderProfession.BuilderProfessionSettings.Switch;
        values.SetValues(new[] { (key, on ? "true" : "false") });
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimKit.BuilderProfession }, values);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// The setup of a free game on a map with the map's own slots (the shipped maps: a local human in slot 0, computers in
    /// the other start positions).
    /// </summary>
    public static MatchSetup Setup(LoadedMap map, Func<int, MatchSlot, MatchSlot>? slot = null) => new()
    {
        Map = map.Ref,
        Slots = Enumerable.Range(0, 8).Select(i =>
        {
            var (tribe, colour, team, ai) = map.Map.Info.Players[i];
            var s = new MatchSlot((SlotKind)map.Map.Info.PlayerController[i], tribe, colour, team, ai, map.Map.Info.PlayerNames[i]);
            return slot is null ? s : slot(i, s);
        }).ToArray(),
    };

    /// <summary>
    /// The map's own setup with every computer slot played by a (remote) human instead: no computer player acts, for tests of
    /// the mechanics that script both sides themselves.
    /// </summary>
    public static MatchSetup WithoutComputers(LoadedMap map) =>
        Setup(map, (_, s) => s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);

    public static World Build(LoadedMap map, MatchSetup? setup = null, SimulationCatalog? catalog = null) =>
        new(catalog ?? Catalog(), setup ?? Setup(map), new WorldInputs(Registry, map.Map));

    public static SimHost Host(World world, ICommandTransport? transport = null) =>
        new(world, transport ?? new OfflineTransport(world.Catalog.Commands), SimKit.Options());

    /// <summary>
    /// A host whose tick interval is the game config's, as the game's own host runs (<c>SimHostOptions.For</c>): the saved
    /// <c>nextTickTime</c> then equals the computer players' game time (<c>ComputerPlayerSystem.Now</c>, which adds the same
    /// interval), so a loaded world with computer players continues exactly as the uninterrupted one.
    /// </summary>
    public static SimHost GameSpeedHost(World world) =>
        new(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed));
}
