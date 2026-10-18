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

    static string? Conversion() =>
        Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
            ? Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "data/game/scripts/properties/data.lua")))
            : null;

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
                Manifest = new ModManifest { Id = "core.game", Version = new SemVer(0, 1, 0) },
                Origin = ModOrigin.BuiltIn, Location = Path.Combine(kit.Root, "core.game"), BuiltInEntryTypes = new[] { typeof(Core.Game.CoreGameMod) },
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
    /// The refined mod of the repository (<c>src/Mods/Refined</c>, a data-only mod, mods.md §9.4) through the mod loader after
    /// core.game: ordered right after core.game, counted as a simulation mod, and its <c>data-updates.lua</c> gives each blessing
    /// of the fields the grain of its tribe (<see cref="DoubledGoodsDef"/>), which changes the registry checksum; without it
    /// no sacrifice has the component.
    /// </summary>
    [Fact]
    public void TheRefinedModNamesTheGrainEachBlessingDoubles()
    {
        if (Conversion() is not { } conversion) return;
        var coreGame = new ModSource
        {
            Manifest = new ModManifest { Id = "core.game", Version = new SemVer(0, 1, 0) },
            Origin = ModOrigin.BuiltIn, Location = Path.Combine(kit.Root, "core.game"), BuiltInEntryTypes = new[] { typeof(Core.Game.CoreGameMod) },
        };
        var catalog = ModCatalog.Scan(new[] { coreGame }, kit.ModsFolder, new[] { Simulation.MatchKit.RefinedModFolder });
        var refined = catalog.Find("refined");
        Assert.NotNull(refined);
        Assert.Equal(ModOrigin.Development, refined.Origin);
        Assert.True(refined.ChangesSimulation);
        static string Doubled(Sadk.Engine.Registry.Registry r, string key) =>
            DoubledGoodsDef.Of(r.Get<SacrificeDef>(BaseKinds.Sacrifice, key)) is { } d ? string.Join(",", d.Goods.Select(g => g.Entry!.Key)) : "-";
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "refined", "core.game" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "refined" }, order.Select(m => m.Id));
        var set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        Assert.Equal("corn", Doubled(set.Registry, "sacrifice_nilflood"));
        Assert.Equal("egyptCorn", Doubled(set.Registry, "sacrifice_nilfloodEgypt"));
        Assert.Equal(2, set.Registry.Entries(BaseKinds.Sacrifice).Count(e => DoubledGoodsDef.Of((SacrificeDef)e.Definition) is not null));
        var refinedChecksum = set.Registry.Checksum;
        Assert.True(set.Unload().Clean);
        (order, errors) = LoadOrder.Resolve(catalog, new[] { "core.game" });
        Assert.Empty(errors);
        set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        Assert.All(set.Registry.Entries(BaseKinds.Sacrifice), e => Assert.Null(DoubledGoodsDef.Of((SacrificeDef)e.Definition)));
        Assert.NotEqual(refinedChecksum, set.Registry.Checksum);
        Assert.True(set.Unload().Clean);
    }

    [Fact]
    public void TheCompiledCoreGameLoadsAndUnloadsLikeAnyMod()
    {
        if (Conversion() is not { } conversion) return;
        kit.CodeMod("core.game", "Core.Game.Simulation");
        PropertyMod();
        for (int round = 0; round < 2; round++)
        {
            var set = LoadAndCheck(conversion);
            var result = set.Unload();
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        }
    }

    [Fact]
    public void ACSharpModAddsATribeAndChangesABaseTribe()
    {
        if (Conversion() is not { } conversion) return;
        kit.CodeMod("core.game", "Core.Game.Simulation");
        kit.CodeMod("tribemod", "TribeMod", extra: "<Dependencies><Requires id=\"core.game\"/></Dependencies>");
        var set = LoadTribes(conversion);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadTribes(string conversion)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "tribemod", "core.game" });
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
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "core.game", "brewery-tweak" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(Install(conversion), new AssetLoaders()), order);
        Assert.Equal(177, set.Registry.Entries("good").Count);
        Assert.Equal("core.game", set.Registry.Get("building", "brauhaus").Owner);
        Assert.Equal("brewery-tweak", set.Registry.Get("good", "yeast").Owner);
        Assert.NotEqual(typeof(Core.Game.CoreGameMod).Assembly, set.Mods[0].Entries[0].GetType().Assembly);   // the mod's own copy
        return set;
    }
}
