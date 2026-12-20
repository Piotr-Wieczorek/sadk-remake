using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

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
        kit.CodeMod("vikings", "VikingsMod");
        var set = Load(vfs);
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

    static string? Conversion() => TestPaths.Conversion();

    /// <summary>
    /// core.game's data stage through the engine's database gives the same records as when core.game defined the kinds
    /// itself: 892 creates, and the reference installation's registry checksum (<see cref="Checksum04"/>). Each entry's
    /// canonical form names its type without namespace (DefWalker), so moving a definition type between namespaces or
    /// assemblies does not change it; a change of what a definition holds does, and is named here. Owners are not part of the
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
            Manifest = new ModManifest { Id = "core.game", Version = new SemVer(0, 1, 0), SimulationAssemblies = new[] { "Sadk.Simulation.dll" } },
            Origin = ModOrigin.BuiltIn, Location = kit.Mod("core.game-builtin"),
        });
        Assert.Equal(892, set.Properties!.Creates.Count);
        Assert.All(set.Registry.Entries(BaseKinds.Building), e => Assert.Equal("core.game", e.Owner));
        var checksum = set.Registry.Checksum;
        Assert.True(checksum == Checksum04, checksum);
        CheckBaseNamesAndTheOlderSave(set);
        Assert.True(set.Unload().Clean);
    }

    /// <summary>
    /// The reference installation's registry checksum from 0.4.0 on, and the one of 0.3 (to 0.3.3). They differ by one thing:
    /// core.game's data stage writes each building type's base work behaviour and each good's base settler class into the
    /// definition (<c>CoreGameDataStage.WriteBaseNames</c>), where 0.3 left the member empty and the engine derived the name.
    /// </summary>
    const string Checksum04 = "09123e3d283d74aeb1d3d891130f569e74690871db6f75503f3ffb67266de78e";
    const string Checksum03 = "874b7d6c4530d911020a94a61a68d9037a06753c7f2db0bfdfab145ca75ee674";

    // what changed the checksum, and what a save of 0.3 meets: every building type and every good with a settler type names
    // its piece, and the older save's identity compares with one warning, which names the registry checksum
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckBaseNamesAndTheOlderSave(ModSet set)
    {
        Assert.All(set.Registry.Entries(BaseKinds.Building), e => Assert.StartsWith("work.", e.As<BuildingDef>().Production.Behaviour.Use));
        Assert.All(set.Registry.Entries(BaseKinds.Good).Where(e => e.As<GoodDef>().SettlerType != SettlerType.None),
            e => Assert.StartsWith("settler.", e.As<GoodDef>().SettlerClass));
        var now = MatchIdentity.Of(set.Simulation!, set.Registry);
        Assert.Equal(Checksum04, now.RegistryChecksum);
        var saved = now with { RegistryChecksum = Checksum03 };
        // through the save's own form, as a loaded save gives it
        var w = new SimBinaryWriter();
        saved.Write(w);
        var read = MatchIdentity.Read(new SimBinaryReader(w.ToArray()));
        var warning = Assert.Single(read.Compare(now, "the save"));
        Assert.Equal("the save's registry checksum 874b7d6c4530d911… differs from this mod set's 09123e3d283d74ae…", warning);
        Assert.Empty(now.Compare(now, "the save"));
    }
}
