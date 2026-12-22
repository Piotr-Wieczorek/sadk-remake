using Core.Game.Rendering;
using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Borders;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Streets;
using Core.Game.Rendering.Terrain;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Mods;

/// <summary>
/// The render classes and clip event kinds by registration (docs/remake/mod-api.md api-35), used by one mod
/// (<c>tests/TestMods/RenderMod</c>) loaded with its client code over the base game's entries: its clip event kind makes the
/// events its element names, its wrap of the sound events leaves one sound out, its character family stands beside the base
/// game's four and its animal class replaces the base game's; unloaded, the base game's are back and the mod unloads clean.
/// Its patches of the look documents (the streets', the borders', the buildings' and the ground's) add an entry and change
/// one, and without the mod the base game's documents are served again. Its minimap part stands among the base game's in its
/// order, its exploration source wraps the one the map offers, its patches add a minimap symbol and a soldier kind's flag. Its
/// map layer stands right after the terrain by name, its wrap of the environment runs the day twice as fast, its shader global
/// is declared with it and gone after it, and its declaration of core.game's fog switch with another type is left out with
/// both owners named. The registries are process-wide, so the test runs alone (the harmony collection).
/// </summary>
[Collection("harmony")]
public sealed class RenderModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static readonly bool based = RegisterBase();

    // core.game's clip event kinds, character families, minimap parts, map layers and shader globals into the process's scope,
    // not as core.game (a test's mod set takes its mods' entries away by their ids)
    static bool RegisterBase()
    {
        var to = RegistrySet.Default.For("test.base");
        ClipEventKinds.Register(to);
        CharacterLibrary.RegisterOriginalFamilies(to);
        MinimapContributors.Register(to);
        RendererMod.RegisterLayers(to);
        RendererMod.RegisterGlobals(to);
        return true;
    }

    [Fact]
    public void AModsClipEventKindAndCharacterClassTakeEffectAndTheBaseGamesAreBackOnUnload()
    {
        _ = based;
        Check(loaded: false);
        var dir = kit.Mod("rendermod", extra: "<Assemblies><Client>bin/RenderMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "RenderMod", "bin", "RenderMod.dll"), Path.Combine(dir, "bin", "RenderMod.dll"));
        var set = Load();
        Check(loaded: true);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Check(loaded: false);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet Load()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "rendermod" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true }, order);
        Assert.Single(set.Mods.Single().ClientEntries);
        return set;
    }

    // every entry of the mod, with it and after it (in a frame of its own, so nothing of the mod stays referenced by the test's)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Check(bool loaded)
    {
        // a clip with a sound, a muted sound, a flash of the mod's kind and an item (no kind in the base game)
        var clip = new[]
        {
            new AnimationEvent("Sound", 0.2f, 0f, "scythe", null, null),
            new AnimationEvent("Sound", 0.3f, 0f, "mute", null, null),
            new AnimationEvent("Flash", 0.5f, 1f, "", null, null) { Attributes = new Dictionary<string, string> { ["colour"] = "gold" } },
            new AnimationEvent("Item", 0.6f, 0f, "Wood", null, null),
        };
        var reported = new List<string>();
        var context = new ClipEventContext(new WorldSounds(null, () => null), null, report: reported.Add);
        var runner = ClipEventRunner.Of(clip, context, _ => () => new ClipPlace(null, Godot.Transform3D.Identity))!;
        // the base game: both sounds, no flash; the mod: the scythe and the flash, the mute sound left out
        Assert.Equal(loaded ? new[] { nameof(ClipSoundEvent), "FlashEvent" } : new[] { nameof(ClipSoundEvent), nameof(ClipSoundEvent) },
            runner.Events.Select(e => e.GetType().Name));
        // an element without a kind is reported once and left out (the original's Item, which the base game does not make)
        Assert.Contains(reported, l => l.Contains("<Item>"));
        Assert.Equal(loaded, !reported.Any(l => l.Contains("<Flash>")));
        if (loaded)
        {
            // the flash runs from its start for its duration, with the element's own attribute
            var flash = runner.Events[1];
            runner.Tick(10.0, 0.7f, 1f, allowStart: true);
            Assert.True(flash.Started);
            Assert.Equal("gold", flash.GetType().GetProperty("Colour")!.GetValue(flash));
            Assert.Equal(true, flash.GetType().GetProperty("Lit")!.GetValue(flash));
            runner.Tick(11.0, 1.6f, 1f, allowStart: true);
            Assert.False(flash.Active);
        }
        runner.End();

        // the families: the mod's golem beside the base game's four, its animals picked by their sphere
        var families = CharacterFamilies.Registry.Current;
        Assert.Equal(loaded, families.Contains(ClientName.Golem));
        if (CharacterFamilies.ClassOf(ClientName.Golem) is { } golem)
        {
            Assert.False(golem.FollowsGround);
            Assert.Equal(CharacterPick.Sphere, golem.Pick);
            Assert.Equal(1.5, golem.RadiusShare);
            Assert.IsAssignableFrom<CoreGameAnimalClass>(golem);
        }
        var animal = CharacterFamilies.ClassOf(CharacterFamily.Animal)!;
        Assert.Equal(loaded ? CharacterPick.Sphere : CharacterPick.None, animal.Pick);
        Assert.Equal(loaded ? "rendermod" : "test.base", families.Find(CharacterFamily.Animal)!.Owner);
        Assert.IsType<CoreGameShipClass>(CharacterFamilies.ClassOf(CharacterFamily.Ship));

        // the minimap: the mod's part between the view frame and the list symbols, the base game's seven in their order
        var parts = MinimapContributors.Registry.Current.Entries.Select(e => e.Name).ToList();
        var basic = new[]
        {
            MinimapContributors.Picture, MinimapContributors.Exploration, MinimapContributors.Territory, MinimapContributors.Buildings,
            MinimapContributors.WorldSymbols, MinimapContributors.ViewFrame, MinimapContributors.Symbols,
        };
        Assert.Equal(loaded ? basic[..6].Append(ClientName.Beacons).Append(basic[6]) : basic, parts);

        // the exploration source: the mod's wrap over the one the fog's layer offers, following the players that one follows
        var services = new RenderServices();
        var own = new OneCell();
        services.Provide<IExplorationSource>(own);
        WorldServices.ApplyAll(MapRenderer.Kind, null!, services);
        var source = services.Get<IExplorationSource>()!;
        Assert.Equal(loaded ? "CentreRevealed" : nameof(OneCell), source.GetType().Name);
        Assert.True(source.IsExplored(3, 4));
        Assert.Equal((true, false), (source.Follows(1), source.Follows(2)));

        // the environment: the mod's wrap runs the day twice as fast and hands everything else to the one below
        var still = new StillEnvironment();
        services.Provide<IMapEnvironment>(still);
        WorldServices.ApplyAll(MapRenderer.Kind, null!, services);
        var environment = services.Get<IMapEnvironment>()!;
        Assert.Equal(loaded ? "FastDay" : nameof(StillEnvironment), environment.GetType().Name);
        environment.Clock = () => 30;
        environment.ShowAll = true;
        environment.Probe = (4, 5);
        Assert.Equal((loaded ? 60.0 : 30.0, true, ((float, float)?)(4f, 5f)), (still.Clock!(), still.ShowAll, still.Probe));

        // the map's layers: the mod's right after the terrain, named and without a number of its own
        var layers = MapLayers.Registry.Current;
        var baseLayers = layers.Entries.Select(e => e.Name).Where(n => n != ClientName.Grid).ToArray();
        Assert.Equal(15, baseLayers.Length);
        Assert.Equal(loaded ? baseLayers[..4].Append(ClientName.Grid).Concat(baseLayers[4..]) : baseLayers, layers.Entries.Select(e => e.Name));
        Assert.Empty(layers.Problems);

        // the shader globals: the mod's own declared with it and gone after it; its Float under the fog switch's name left out
        // with both owners named, core.game's Bool standing
        var server = new RecordingGlobals();
        var followed = new ShaderGlobalServer(server).Follow(RegistrySet.Default);
        Assert.Equal(loaded, server.Declared.ContainsKey(ClientName.Glow));
        Assert.Equal(Godot.RenderingServer.GlobalShaderParameterType.Bool, server.Declared[FogOfWarLayer.OnGlobal]);
        Assert.Equal(loaded ? new[] { $"{FogOfWarLayer.OnGlobal}: rendermod's registration is left out, test.base's stands (a Float, not a Bool)" } : [],
            RenderGlobals.Registry.Current.Problems);
        followed.Dispose();
        Assert.Empty(server.Declared);
    }

    // the rendering server's globals as a test sees them: name and type of each declared one
    sealed class RecordingGlobals : ShaderGlobalServer.ITarget
    {
        public readonly Dictionary<string, Godot.RenderingServer.GlobalShaderParameterType> Declared = new();
        public void Add(string name, Godot.RenderingServer.GlobalShaderParameterType type, Godot.Variant value) => Declared[name] = type;
        public void Remove(string name) => Declared.Remove(name);
    }

    // a map's environment that stands still: what the editor and the match set on it, kept
    sealed class StillEnvironment : IMapEnvironment
    {
        public ExtraValues Extras => default;
        public bool ShowAll { get; set; }
        public Func<double>? Clock { get; set; }
        public ulong WeatherSeed { get; set; }
        public (float X, float Z)? Probe { get; set; }
    }

    /// <summary>
    /// The shown map takes the viewing player's exploration changes, every player's (−1), and those of a player the map's
    /// exploration source follows (<see cref="MapChangeRelay.Copies"/>); without a source only the viewer's.
    /// </summary>
    [Fact]
    public void TheShownMapTakesTheExplorationOfThePlayersTheSourceFollows()
    {
        var follows = new OneCell();   // follows player 1
        Assert.True(MapChangeRelay.Copies(0, 0, viewer: 0, follows));
        Assert.True(MapChangeRelay.Copies(0, -1, viewer: 0, null));
        Assert.False(MapChangeRelay.Copies(0, 1, viewer: 0, follows));     // a change of 1 copies 1's cells, not the viewer's
        Assert.True(MapChangeRelay.Copies(1, 1, viewer: 0, follows));
        Assert.True(MapChangeRelay.Copies(1, -1, viewer: 0, follows));
        Assert.False(MapChangeRelay.Copies(1, 1, viewer: 0, null));
        Assert.False(MapChangeRelay.Copies(2, 2, viewer: 0, follows));
    }

    // the viewing player 1's exploration: the one cell (3, 4)
    sealed class OneCell : IExplorationSource
    {
        public bool IsExplored(int x, int y) => (x, y) == (3, 4);

        public bool Follows(int player) => player == 1;
    }

    // the mod's names, without a reference to its assembly
    static class ClientName
    {
        public const string Golem = "rendermod.golem", Beacons = "rendermod.beacons", Beacon = "rendermod.beacon", Glow = "rendermod_glow",
            Grid = "rendermod.grid";
    }

    // ── looks as documents (B4b) ──

    // the base game's look documents, as core.game's assets give them
    static readonly string[] LookDocuments = [StreetLooks.Path, BorderLooks.Path, "visuals/buildings.xml", TerrainTypes.Path];

    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    /// <summary>
    /// The mod's patches of the four look documents: a street kind's look beside the base game's four and the water street's
    /// changed, the border buoys' shader, the default building look and a ground look of its own as the default; without
    /// the mod the base game's documents are served again.
    /// </summary>
    [Fact]
    public void AModsLookPatchesTakeEffectAndTheBaseGamesLooksAreBackWithoutIt()
    {
        var install = Path.Combine(kit.Root, "install");
        foreach (var doc in LookDocuments)
        {
            var to = Path.Combine(install, doc);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(Repo(), "src", "Base", "core.game", "assets", doc), to);
        }
        // the symbol list's document of the converted install (a fixture: one symbol of number 5)
        Directory.CreateDirectory(Path.Combine(install, "game", "ui", "layout"));
        File.WriteAllText(Path.Combine(install, MinimapSymbols.File),
            "<mapSymbols><symbol type=\"5\" name=\"Chest\" texture=\"ui_ingame4\" mapping=\"0 0 8 8\" center=\"0 0\" lifetime=\"100\"/></mapSymbols>");
        var dir = kit.Mod("rendermod");
        kit.File(dir, "patches/looks.xml", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testmods", "RenderMod", "patches", "looks.xml")));
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));

        var set = LoadDocuments(vfs, "rendermod");
        CheckLooks(set.Documents!, modded: true);
        Assert.True(set.Unload().Clean);
        var plain = LoadDocuments(vfs);
        CheckLooks(plain.Documents!, modded: false);
        plain.Unload();
    }

    /// <summary>
    /// The base game's street and border documents say what the original's code does (<see cref="StreetLooks.Original"/>,
    /// <see cref="BorderLooks.Original"/>, what a world without the documents draws with).
    /// </summary>
    [Fact]
    public void TheBaseGamesStreetAndBorderLooksAreTheOriginals()
    {
        System.Xml.Linq.XDocument Base(string doc) => System.Xml.Linq.XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.game", "assets", doc));
        var streets = StreetLooks.Parse(Base(StreetLooks.Path));
        Assert.Empty(streets.Problems);
        Assert.Equal(StreetLooks.Original.ByKind.OrderBy(k => k.Key), streets.ByKind.OrderBy(k => k.Key));
        Assert.Equal(new StreetLook(""), streets.Default);
        var borders = BorderLooks.Parse(Base(BorderLooks.Path));
        Assert.Empty(borders.Problems);
        Assert.All(BorderLooks.Original, o => Assert.Equal(o, borders.Of(o.Kind)));
        // a world without the documents: the original's, reported
        Assert.Equal(StreetLooks.Original.ByKind.OrderBy(k => k.Key), StreetLooks.Parse(null).ByKind.OrderBy(k => k.Key));
        Assert.Single(StreetLooks.Parse(null).Problems);
    }

    ModSet LoadDocuments(VirtualFileSystem vfs, params string[] mods)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), mods);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.DoesNotContain(kit.Log, l => l.Contains("matches nothing", StringComparison.OrdinalIgnoreCase));
        return set;
    }

    static void CheckLooks(PresentationDocuments docs, bool modded)
    {
        // the streets: the tests' causeway (number 4) by the mod's look, else the default with a report; the water street a
        // strip beside its buoys with the mod
        var streets = StreetLooks.Parse(docs.Get(StreetLooks.Path));
        Assert.Empty(streets.Problems);
        var reported = new List<string>();
        var kinds = Core.Game.Net.StreetKindSet.Resolve(Simulation.MatchKit.Catalog(SimulationSource.Of("test",
            typeof(SimTestTypes.CausewayStreet), typeof(SimTestTypes.StraightStreetSearch))).Named);
        var table = new StreetLookTable(streets, kinds, reported.Add);
        var causeway = table.Of((StreetType)4);
        Assert.Equal(modded ? SimTestTypes.CausewayStreet.Name : "", causeway.Kind);
        Assert.Equal(modded, causeway.Paved);
        Assert.Equal(modded ? "rendermod/causeway.dds" : null, causeway.Texture);
        Assert.Equal(modded ? 0 : 1, reported.Count(l => l.Contains(SimTestTypes.CausewayStreet.Name, StringComparison.Ordinal)));
        Assert.Equal(StreetType.Upgraded, table.UpgradeOf((StreetType)4));
        var water = table.Of(StreetType.Water);
        Assert.Equal((modded, true, true, true), (water.Strip, water.Buoys, water.AtSeaLevel, water.Boat));
        Assert.True(table.Of(StreetType.Upgraded).Paved);
        Assert.False(table.Of(StreetType.Sea).Drawn);
        Assert.Same(table.Of(StreetType.Land), table.Of(StreetType.Land));
        // a number no kind has: the default, reported once
        Assert.Same(streets.Default, table.Of((StreetType)9));
        Assert.Same(streets.Default, table.Of((StreetType)9));
        Assert.Single(reported, l => l.Contains("street type 9", StringComparison.Ordinal));

        // the borders: the buoys' shader the mod's, the rest the original's
        var borders = BorderLooks.Parse(docs.Get(BorderLooks.Path));
        Assert.Empty(borders.Problems);
        Assert.Equal(BorderLooks.Original[0], borders.Of(BorderLooks.Land));
        Assert.Equal(modded ? BorderLooks.Original[1] with { Shader = "shaders/objects/rendermod/border_buoy.gdshader" } : BorderLooks.Original[1],
            borders.Of(BorderLooks.Water));

        // the buildings' default look: the castle with the mod, the depot without
        var buildings = BuildingLooks.Parse(docs.Get("visuals/buildings.xml"));
        Assert.Empty(buildings.Problems);
        Assert.Equal((modded ? "Castle" : "Depot", "RuinSmall01"), (buildings.DefaultBuilding, buildings.DefaultRuin));
        // the military flags: the original's two kinds at the original's meshes; kind 2 the mod's three meshes after them (its
        // soldiers capped at its last), without the mod the default kind's (the swords')
        Assert.Equal((0, (1, 11), (12, 11)), (buildings.DefaultFlagKind, buildings.FlagKinds[0], buildings.FlagKinds[1]));
        var third = new MilitaryFlagState(true, 5, 2, true, 0);
        Assert.Equal(modded ? 23 + 2 : 1 + 5, BuildingRules.FlagMesh(third, buildings));
        Assert.Equal(modded ? 26 : 23, buildings.FlagMeshes.Count);
        Assert.Equal(0, BuildingRules.FlagMesh(third with { Active = false }, buildings));

        // the minimap's symbols: the mod's, without a number of its own, numbered after the document's largest
        var symbols = MinimapSymbols.Read(docs.Get(MinimapSymbols.File));
        Assert.Equal(5, symbols.TypeOf("Chest"));
        Assert.Equal(modded ? 6 : -1, symbols.TypeOf(ClientName.Beacon));
        symbols.Add(ClientName.Beacon, 10, 12);
        Assert.Equal(modded ? new[] { (6, 10f, 12f, -1) } : [], symbols.Symbols);

        // the ground: the mod's look numbered after the seven and the default for a type the table lacks
        var types = TerrainTypes.Read(docs.Get(TerrainTypes.Path));
        Assert.Empty(types.Problems);
        Assert.Equal(modded ? "rendermod.glow" : "plain", types.Default!.Name);
        Assert.Equal(modded ? 7 : null, types.Named("rendermod.glow")?.Id);
        Assert.False(types.Has(99));
        Assert.Same(types.Default, types.Get(99));
        Assert.Equal("swamp", types.Get(2)!.Name);
    }
}
