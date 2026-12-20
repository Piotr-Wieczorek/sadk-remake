using System.Xml.Linq;
using Core.Game.Rendering;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Assets;

/// <summary>
/// The asset side opened to a mod through its context (docs/remake/assets.md §4.2, §5.2, mods.md §14.5; the test mod
/// <c>tests/TestMods/AssetKindsMod</c>): a kind of asset of its own with an importer of its raw format, an extension to an
/// engine's kind, a kind of conversion job with an ignore rule, a settings section reader and a <c>vfs://</c> resource
/// factory. With the mod loaded each is in effect; unloaded, every one is gone and the mod's code unloads.
/// </summary>
public sealed class AssetKindsModTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    const string Id = "assetkindsmod";

    [Fact]
    public void AModsKindExtensionImporterConversionKindAndSectionReaderGoWithIt()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game"));
        var dir = kit.Mod(Id, extra: "<Assemblies><Client>bin/AssetKindsMod.dll</Client></Assemblies>");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", "AssetKindsMod", "bin", "AssetKindsMod.dll");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(built, Path.Combine(dir, "bin", "AssetKindsMod.dll"));
        kit.File(dir, "assets/mods/assetkindsmod/tracks/one.rawtrk", "LA LA LA");
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var before = loaders.Importers.Select(i => (i.Extension, i.Owner)).ToList();

        var set = LoadAndCheck(install, scope, loaders);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");

        // every opening is gone with the mod
        Assert.Null(AssetKinds.ByName("assetkindsmod.track"));
        Assert.Equal(AssetKinds.Texture.OwnExtensions, AssetKinds.Texture.Extensions);
        Assert.Equal(before, loaders.Importers.Select(i => (i.Extension, i.Owner)));
        Assert.Equal(ConversionRegistry.Base.Kinds, ConversionRegistry.Of(scope).Kinds);
        Assert.Empty(scope.Get(GameSettingsSections.Registry).Entries);
        Assert.Empty(scope.Get(VfsResourceFactories.Registry).Entries);
        Assert.Empty(scope.Dump());
    }

    // the mod's objects stay in here, so nothing on the test's stack keeps its code loaded
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(string install, RegistrySet scope, AssetLoaders loaders)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { Id });
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true, Registries = scope }, order);
        Assert.DoesNotContain(kit.Log, l => l.Contains("error", StringComparison.OrdinalIgnoreCase));

        // the kind, its loader and its importer: the raw file in the mod's assets is read as the .trk it makes
        var kind = AssetKinds.ByName("assetkindsmod.track")!;
        Assert.NotNull(kind);
        var cache = new AssetCache(vfs, loaders);
        Assert.Equal("la la la", cache.Load<string>("mods/assetkindsmod/tracks/one.trk", kind));
        Assert.Contains(loaders.Importers, i => i.Extension == ".rawtrk" && i.Owner == Id);
        // the extension after the texture kind's own, owned by the mod
        Assert.Equal(AssetKinds.Texture.OwnExtensions.Append(".basis"), AssetKinds.Texture.Extensions);
        Assert.True(AssetKinds.Texture.Accepts(".BASIS"));
        Assert.Equal(Id, scope.Get(AssetKinds.Extensions).Find("texture.basis")!.Owner);

        // the conversion kind: the base game ignores .lep, the mod's kind converts it into its folder; its rule takes .bak
        var data = Path.Combine(kit.Root, "original", "data");
        Directory.CreateDirectory(Path.Combine(data, "game", "tools"));
        File.WriteAllText(Path.Combine(data, "game", "tools", "one.lep"), "a preset");
        File.WriteAllText(Path.Combine(data, "game", "tools", "one.bak"), "a backup");
        var registry = ConversionRegistry.Of(scope, new[] { Id });
        Assert.Equal(Id, registry.Find("assetkindsmod.presets")!.Owner);
        var output = Path.Combine(kit.Root, "conversion");
        var original = Installation.Open(Path.GetDirectoryName(data)!);
        var run = Converter.RunAsync(original, output, registry: registry).GetAwaiter().GetResult();
        Assert.Contains("game/tools/one.bak (backups of the preset tool; assetkindsmod)", run.Report.Topics.Single(t => t.Topic == "not converted: ignored").Lines);
        Assert.Equal("a preset", File.ReadAllText(Path.Combine(ConversionRegistry.OwnerFolder(output, Id), "mods/assetkindsmod/presets/one.txt")));
        Assert.Equal(Id, ConversionRecord.Load(output)!.Jobs.Single(j => j.Kind == "assetkindsmod.presets").Owner);

        // the settings section: read from the document of its file after the original's sections
        var doc = new XDocument(new XElement("Graphics", new XElement("AssetKindsModMist", new XAttribute("density", "0.4"))));
        var settings = GameSettings.Load(name => name == "graphics.xml" ? doc : null, "", scope.Get(GameSettingsSections.Registry).Entries.Select(e => e.Value));
        Assert.Equal("0.4", settings.Section<string>("assetkindsmod.mist"));

        // the vfs:// factory of its kind
        Assert.Equal("Resource", VfsResourceFactories.ResourceType(kind));
        Assert.Equal(Id, scope.Get(VfsResourceFactories.Registry).Find("assetkindsmod.track")!.Owner);
        return set;
    }

    /// <summary>
    /// The engine's own kinds of <c>vfs://</c> resources: the Godot classes the closed switch gave, by kind.
    /// </summary>
    [Fact]
    public void TheEnginesResourceTypesAreTheClosedSwitchs()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        Assert.Equal(new[] { "PackedScene", "Texture2D", "AudioStream", "Resource", "FontFile", "Translation", "Resource", "Resource", "Resource" },
            new[] { AssetKinds.Model, AssetKinds.Texture, AssetKinds.Sound, AssetKinds.Effect, AssetKinds.Font, AssetKinds.TextTable,
                AssetKinds.Xml, AssetKinds.Lua, AssetKinds.Map }.Select(VfsResourceFactories.ResourceType));
        scope.Register(VfsResourceFactories.Registry, "effect", new VfsResourceFactory("Resource", _ => null), "testmod");
        Assert.NotNull(VfsResourceFactories.For(AssetKinds.Effect));
        scope.RemoveOwner("testmod");
        Assert.Null(VfsResourceFactories.For(AssetKinds.Effect));
    }

    /// <summary>
    /// A section reader that throws is a problem of the settings and reads nothing; the original's sections are read as before.
    /// </summary>
    [Fact]
    public void ASectionReaderThatFailsIsAProblem()
    {
        var bad = new GameSettingsSection("testmod.bad", "graphics.xml", _ => throw new FormatException("not a number"));
        var settings = GameSettings.Load(_ => null, "", new[] { bad });
        Assert.Null(settings.Section<object>("testmod.bad"));
        Assert.Contains("graphics.xml: section testmod.bad: not a number", settings.Problems);
        Assert.Contains("graphics.xml", settings.Missing);
    }
}
