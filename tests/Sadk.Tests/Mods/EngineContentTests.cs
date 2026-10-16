using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The record types, the kinds and the <c>properties</c> API are the engine's (the maintainer, 2026-10-15: "if you want
/// to add a new tribe, you don't need the core.game mod per se"): a mod adds records without core.game, and core.game's
/// own records come out as before.
/// </summary>
[Collection("harmony")]
public sealed class EngineContentTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static readonly string[] Kinds =
    {
        BaseKinds.Tribe, BaseKinds.Good, BaseKinds.Building, BaseKinds.Deposit, BaseKinds.Pattern, BaseKinds.Doodad,
        BaseKinds.Remains, BaseKinds.Animal, BaseKinds.SpawnPointType, BaseKinds.Sacrifice, BaseKinds.AiProfile,
        BaseKinds.Harbour, BaseKinds.Sound, BaseKinds.Config,
    };

    ModSet Load(VirtualFileSystem vfs, params ModSource[] builtIn)
    {
        var catalog = ModCatalog.Scan(builtIn, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, catalog.Mods.Select(m => m.Id).ToArray());
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
    }

    [Fact]
    public void TheEnginesKindsExistWithNoModLoaded()
    {
        using var vfs = new VirtualFileSystem();
        var set = Load(vfs);
        Assert.True(set.Registry.IsFrozen);
        foreach (var name in Kinds) Assert.Equal(ModSet.EngineOwner, set.Registry.Kind(name).Owner);
        // the singleton blocks with the ctor defaults, as the original's PropertiesDb ctor S 00549dd0 creates them
        Assert.Equal(new[] { BaseKinds.GameConfigKey, BaseKinds.MilitaryConfigKey, BaseKinds.ShipConfigKey, BaseKinds.SignTableKey },
            set.Registry.Entries(BaseKinds.Config).Select(e => e.Key));
        Assert.All(set.Registry.Entries(BaseKinds.Config), e => Assert.Equal(ModSet.EngineOwner, e.Owner));
        Assert.Empty(set.Registry.Entries(BaseKinds.Tribe));
        Assert.True(set.Unload().Clean);
        Assert.Null(set.Properties);
    }

    [Fact]
    public void AModWithoutCoreGameAddsATribeInCSharp()
    {
        using var vfs = new VirtualFileSystem();
        var set = Load(vfs, new ModSource
        {
            Manifest = new ModManifest { Id = "vikings", Version = new SemVer(1, 0, 0) },
            Origin = ModOrigin.BuiltIn, Location = kit.Mod("vikings"), BuiltInEntryTypes = new[] { typeof(VikingsEntry) },
        });
        var vikings = set.Registry.Get("tribe", "vikings.vikings");
        Assert.Equal("vikings", vikings.Owner);
        Assert.Equal("Wikinger", vikings.As<TribeDef>().Name);
        // named through the engine's property database: the id derived from the name
        Assert.Equal(unchecked((int)Sadk.Engine.Content.Properties.NamedIds.Start(BaseKinds.Tribe, "vikings.vikings")), vikings.OriginalId);
        Assert.True(set.Unload().Clean);
    }

    [Fact]
    public void AModWithoutCoreGameAddsATribeInLua()
    {
        var mod = kit.Mod("luatribes");
        kit.File(mod, "data/data.lua", """
            vikings = properties.tp_createNamed("vikings")
            properties.tp_setName(vikings, "Wikinger")
            celts = properties.tp_create("0000c317")
            properties.tp_setName(celts, "Kelten")
            """);
        using var vfs = new VirtualFileSystem();
        var set = LoadAndCheckLua(vfs);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheckLua(VirtualFileSystem vfs)
    {
        var set = Load(vfs);
        var vikings = set.Registry.Get("tribe", "luatribes.vikings");
        Assert.Equal("luatribes", vikings.Owner);
        Assert.Equal("Wikinger", vikings.As<TribeDef>().Name);
        // a create with a hex id is named by its global, as in the original's scripts
        var celts = set.Registry.Get("tribe", "celts");
        Assert.Equal(0xc317, celts.OriginalId);
        Assert.Equal("Kelten", celts.As<TribeDef>().Name);
        Assert.Equal(2, set.Properties!.Creates.Count);
        return set;
    }

    static string? Conversion() =>
        Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
            ? Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted"))
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "data/game/scripts/properties/data.lua")))
            : null;

    /// <summary>
    /// core.game's data stage through the engine's database gives the same records as when core.game defined the kinds
    /// itself: 892 creates. The reference installation's checksum is 874b7d6c… since the good rule of the presentation's
    /// donkey (<c>GoodRulesDef.DrawnAsDonkey</c>; 4fd6e0a7… before it), the computer player's good roles
    /// (<c>AiGoodRolesDef</c>; fdb47520… before them) and the good rules of the original's code
    /// include the scholar's water (142868c8… before; 22926df0… before any good rules): each entry's canonical form names its type
    /// without namespace (DefWalker), so moving the types into the engine or anywhere else does not change it (written
    /// with the namespace, the move had given 60cea541… instead of the earlier bb11cd11…). Owners are not part of the
    /// checksum. Skipped without a conversion.
    /// </summary>
    [Fact]
    public void CoreGamesRecordsComeOutTheSame()
    {
        if (Conversion() is not { } conversion) return;
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = Load(vfs, new ModSource
        {
            Manifest = new ModManifest { Id = "core.game", Version = new SemVer(0, 1, 0) },
            Origin = ModOrigin.BuiltIn, Location = kit.Mod("core.game-builtin"), BuiltInEntryTypes = new[] { typeof(Core.Game.CoreGameMod) },
        });
        Assert.Equal(892, set.Properties!.Creates.Count);
        Assert.All(set.Registry.Entries(BaseKinds.Building), e => Assert.Equal("core.game", e.Owner));
        Assert.Equal("874b7d6c4530d911020a94a61a68d9037a06753c7f2db0bfdfab145ca75ee674", set.Registry.Checksum);
        Assert.True(set.Unload().Clean);
    }

    /// <summary>
    /// A tribe in C#, through the engine's property database (<c>CreateNamed</c>), without core.game.
    /// </summary>
    public sealed class VikingsEntry : IMod, IDataStage
    {
        public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

        public void Definitions(DataStageContext ctx)
        {
            int id = ctx.Properties.CreateNamed<TribeDef>("tp_createNamed", BaseKinds.Tribe, "vikings", replace: true);
            ctx.Registry.GetByOriginalId(BaseKinds.Tribe, id).As<TribeDef>().Name = "Wikinger";
        }
    }
}
