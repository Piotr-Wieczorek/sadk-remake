using System.Runtime.CompilerServices;
using Sadk.Engine.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// core.game's data stage through the mod loader on the real Lua host, from the converted installation, with a property
/// mod written the original's way as a later mod's <c>data-updates.lua</c> (lua.md §3.3); and core.game as the game loads it,
/// a compiled mod in a collectible context, unloaded again. Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class CoreGameDataStageEndToEndTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static string? Conversion() => TestPaths.Conversion();

    static VirtualFileSystem Install(string conversion)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        return vfs;
    }

    /// <summary>
    /// A sadkmod-style property mod after core.game.
    /// </summary>
    string PropertyMod()
    {
        var mod = kit.Mod("brewery-tweak", extra: "<Dependencies><Requires id=\"core.game\"/></Dependencies>");
        // Lua 5.0, as a sadkmod property mod is written: core.game's globals are visible, a new good is named by its global
        kit.File(mod, "data/data-updates.lua", """
            properties.bp_setProductionTime(brauhaus, 300)
            yeast = properties.gp_create("7e57c0de")
            properties.gp_setName(yeast, "Hefe")
            """);
        return mod;
    }

    [Fact]
    public void APropertyModChangesTheBaseGameAndAddsItsOwnEntries()
    {
        if (Conversion() is not { } conversion) return;
        PropertyMod();
        // core.game's types in this test's own context, so the definitions can be read as their classes
        var catalog = ModCatalog.Scan(new[]
        {
            new ModSource
            {
                Manifest = new ModManifest { Id = "core.game", Version = new SemVer(0, 1, 0), SimulationAssemblies = new[] { "Sadk.Simulation.dll" } },
                Origin = ModOrigin.BuiltIn, Location = Path.Combine(kit.Root, "core.game"),
            },
        }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "brewery-tweak", "core.game" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "brewery-tweak" }, order.Select(m => m.Id));
        var set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        var registry = set.Registry;
        var brewery = registry.Get<BuildingDef>("building", "brauhaus");
        Assert.Equal(300f, brewery.Production.ProductionTime);
        var yeast = registry.Get("good", "yeast");
        Assert.Equal("brewery-tweak", yeast.Owner);
        Assert.Equal("core.game", registry.Get("building", "brauhaus").Owner);
        Assert.Equal(177, registry.Entries("good").Count);
        Assert.True(registry.IsFrozen);
        Assert.Matches("^[0-9a-f]{64}$", registry.Checksum);
        Assert.True(set.Unload().Clean);
    }

    /// <summary>
    /// The built-in core.game (part of the engine since 2026-10-22) loads with a property mod, and the set unloads and
    /// loads again: the mod's code is released, the engine's own stays.
    /// </summary>
    [Fact]
    public void TheBuiltInCoreGameLoadsAndUnloadsAgain()
    {
        if (Conversion() is not { } conversion) return;
        PropertyMod();
        for (int round = 0; round < 2; round++)
        {
            var set = LoadAndCheck(conversion);
            var result = set.Unload();
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        }
    }

    /// <summary>
    /// A mod of rule layers as the game loads it (compiled, after core.game, mods.md §9.4, §14; the test mod
    /// tests/TestMods/RuleLayersMod): a simulation mod of the match set whose rules wrap core.game's; the settings from the
    /// profile switch each layer (here the doubled harvest off) and core.game's own match setting (long water streets on), and
    /// the set unloads clean.
    /// </summary>
    [Fact]
    public void AModOfRuleLayersWrapsCoreGamesRulesBySettings()
    {
        if (Conversion() is not { } conversion) return;
        kit.CodeMod("rulelayers", "RuleLayersMod", extra: "<Dependencies><Requires id=\"core.game\"/></Dependencies>");
        var set = LoadRuleLayers(conversion);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadRuleLayers(string conversion)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(ModTestKit.CoreGame()), new[] { "rulelayers" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "rulelayers" }, order.Select(m => m.Id));
        Assert.True(order[1].ChangesSimulation);
        var host = new ModHost
        {
            Vfs = Install(conversion), AssetLoaders = new AssetLoaders(), Log = _ => { },
            SettingValues = new[] { ("rulelayers.doubleHarvest", "false"), ("core.game.longWaterStreets", "true") },
        };
        var set = ModSet.Load(host, order);
        Assert.Contains(("rulelayers.doubleHarvest", "false"), set.Simulation!.MatchSettings().Record);
        Assert.Contains(("rulelayers.shortStreets", "true"), set.Simulation!.MatchSettings().Record);
        Assert.Contains(("core.game.longWaterStreets", "true"), set.Simulation!.MatchSettings().Record);
        Assert.Equal(new[] { "core.game", "rulelayers" }, set.MatchSet.Select(m => m.Id));
        var rules = set.Simulation!.Rules.Fingerprint.Split(';');
        Assert.Contains("production.productAmount=core.game:Core.Game.Rules.CoreGameProductAmount", rules);
        Assert.Contains("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>core.game:Core.Game.Net.WaterStreetsByLength[waterStreetLength=12]"
            + ">rulelayers:RuleLayers.ShortWaterStreets[streetLength=6]", rules);
        return set;
    }

    [Fact]
    public void ACSharpModAddsATribeAndChangesABaseTribe()
    {
        if (Conversion() is not { } conversion) return;
        kit.CodeMod("tribemod", "TribeMod", extra: "<Dependencies><Requires id=\"core.game\"/></Dependencies>");
        var set = LoadTribes(conversion);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadTribes(string conversion)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(ModTestKit.CoreGame()), new[] { "tribemod" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        var tribes = set.Registry.Entries("tribe");
        Assert.Equal(4, tribes.Count);
        var vikings = set.Registry.Get("tribe", "tribemod_vikings");
        Assert.Equal("tribemod", vikings.Owner);
        // the tribe mod's TribeDef is the engine's, the same type core.game's records have
        Assert.Same(typeof(TribeDef), vikings.Definition.GetType());
        Assert.Same(typeof(TribeDef), set.Registry.Entries("tribe").First(t => t.Owner == "core.game").Definition.GetType());
        Assert.Equal("Wikinger", vikings.Definition.GetType().GetProperty("Name")!.GetValue(vikings.Definition));
        Assert.Contains(tribes, t => ((string)t.Definition.GetType().GetProperty("Name")!.GetValue(t.Definition)!).EndsWith(" (changed by tribemod)"));
        return set;
    }

    /// <summary>
    /// In a frame of its own: nothing of the mods may stay in a local when the set unloads.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(string conversion)
    {
        // an enabled list that still names the built-in core.game (an old profile or replay) loads the same set
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(ModTestKit.CoreGame()), new[] { "core.game", "brewery-tweak" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        Assert.Equal(177, set.Registry.Entries("good").Count);
        Assert.Equal("core.game", set.Registry.Get("building", "brauhaus").Owner);
        Assert.Equal("brewery-tweak", set.Registry.Get("good", "yeast").Owner);
        Assert.Equal(typeof(Core.Game.CoreGameMod).Assembly, set.Mods[0].Entries[0].GetType().Assembly);   // the engine's own
        return set;
    }
}
