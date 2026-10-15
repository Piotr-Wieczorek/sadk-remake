using Sadk.Base.Defs;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// base's data stage through the mod loader on the real Lua host, from the converted installation, with a property mod
/// written the original's way as a later mod's `data-updates.lua` (lua.md §3.3). Skipped without a conversion.
public sealed class BaseDataStageEndToEndTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static string? Conversion() =>
        Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
            ? Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "data/game/scripts/properties/data.lua")))
            : null;

    [Fact]
    public void APropertyModChangesBaseAndAddsItsOwnEntries()
    {
        if (Conversion() is not { } conversion) return;
        var mod = kit.Mod("brewery-tweak", extra: "<Simulation>true</Simulation>");
        // Lua 5.0, as a sadkmod property mod is written: base's globals are visible, a new good is named by its global
        kit.File(mod, "data/data-updates.lua", """
            properties.bp_setProductionTime(brauhaus, 300)
            yeast = properties.gp_create("7e57c0de")
            properties.gp_setName(yeast, "Hefe")
            """);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var catalog = ModCatalog.Scan(new[]
        {
            new ModSource
            {
                Manifest = new ModManifest { Id = "base", Version = new SemVer(1, 0, 0), Simulation = true },
                Origin = ModOrigin.BuiltIn, Location = kit.BaseAssets, BuiltInEntryTypes = new[] { typeof(Sadk.Base.BaseMod) },
            },
        }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "brewery-tweak" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        var registry = set.Registry;
        var brewery = registry.Get<BuildingDef>("building", "brauhaus");
        Assert.Equal(300f, brewery.Production.ProductionTime);
        var yeast = registry.Get("good", "yeast");
        Assert.Equal("brewery-tweak", yeast.Owner);
        Assert.Equal("base", registry.Get("building", "brauhaus").Owner);
        Assert.Equal(177, registry.Entries("good").Count);
        Assert.True(registry.IsFrozen);
        Assert.Matches("^[0-9a-f]{64}$", registry.Checksum);
        Assert.True(set.Unload().Clean);
    }
}
