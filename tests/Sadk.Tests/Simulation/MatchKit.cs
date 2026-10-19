using Core.Game;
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
        get
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted");
            return Directory.Exists(root)
                ? Directory.GetDirectories(root).Order(StringComparer.Ordinal)
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "data/game/scripts/properties/data.lua")) && Directory.Exists(Path.Combine(d, "data/maps")))
                : null;
        }
    }

    sealed record Loaded(Sadk.Engine.Registry.Registry Registry, VirtualFileSystem Vfs, IReadOnlyList<CreateCall> Creates);

    static readonly Lazy<Loaded?> Shared = new(() => Load(false));
    static readonly Lazy<Loaded?> SharedRefined = new(() => Load(true));

    /// <summary>
    /// The refined mod's folder in the repository (<c>src/Mods/Refined</c>, mods.md §9.4).
    /// </summary>
    public static string RefinedModFolder
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Mods", "Refined"))) dir = Path.GetDirectoryName(dir);
            return Path.Combine(dir ?? throw new DirectoryNotFoundException("src/Mods/Refined"), "src", "Mods", "Refined");
        }
    }

    static Loaded? Load(bool refined)
    {
        if (Conversion is not { } conversion) return null;
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var db = new PropertyDatabase(registry, "core.game");
        var library = new PropertiesLibrary();
        library.Attach(db);
        var host = new MoonSharpPropertyHost(library);
        CoreGameDataStage.Define(db, vfs, new ModLog("core.game", _ => { }), host);
        if (refined)
        {
            // the refined mod's data-updates.lua after core.game's definitions, as the mod loader runs it (mods.md §6.3)
            var file = Path.Combine(RefinedModFolder, "data", "data-updates.lua");
            var converted = Sadk.Formats.Lua.Lua50Converter.Convert(File.ReadAllBytes(file), "refined/data/data-updates.lua");
            if (!converted.Success) throw new InvalidDataException(string.Join("; ", converted.Errors));
            host.RunChunk(converted.Output!, "refined/data/data-updates.lua");
            if (host.Errors.Count > 0) throw new InvalidDataException(string.Join("; ", host.Errors));
        }
        registry.Freeze();
        return new Loaded(registry, vfs, db.Creates);
    }

    /// <summary>
    /// Whether the converted data is there.
    /// </summary>
    public static bool Available => Shared.Value is not null;

    public static Sadk.Engine.Registry.Registry Registry => Shared.Value!.Registry;

    /// <summary>
    /// The registry of a refined-mode match (<c>{core.game, refined}</c>, mods.md §9.4): core.game's data stage, then the
    /// refined mod's <c>data/data-updates.lua</c>.
    /// </summary>
    public static Sadk.Engine.Registry.Registry RefinedRegistry => SharedRefined.Value!.Registry;
    public static VirtualFileSystem Vfs => Shared.Value!.Vfs;

    public static LoadedMap Map(string name) => MatchMaps.Load(Vfs, Registry, name);

    /// <summary>
    /// A map loaded against the refined registry (<see cref="RefinedRegistry"/>).
    /// </summary>
    public static LoadedMap RefinedMap(string name) => MatchMaps.Load(Vfs, RefinedRegistry, name);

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
            return new MatchScriptSupport(libraries, Shared.Value!.Creates);
        }
    }

    /// <summary>
    /// A campaign map's world with its script running (map type 1, the map's own slots), the script's log lines collected.
    /// </summary>
    public static World BuildScripted(LoadedMap map, List<string>? log = null, SimulationCatalog? catalog = null) =>
        new(catalog ?? Catalog(), MatchSetups.ForMap(map, Registry),
            new WorldInputs(Registry, map.Map, map.ScriptSource(Vfs, ScriptSupport, log is null ? null : log.Add)));

    public static SimulationCatalog Catalog(params SimulationSource[] extra) => SimKit.Catalog(new[] { SimKit.CoreGame }.Concat(extra).ToArray());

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

    public static World Build(LoadedMap map, MatchSetup? setup = null, SimulationCatalog? catalog = null,
        Sadk.Engine.Registry.Registry? registry = null) =>
        new(catalog ?? Catalog(), setup ?? Setup(map), new WorldInputs(registry ?? Registry, map.Map));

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
