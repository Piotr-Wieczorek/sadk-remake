using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.TestTargets;

namespace Sadk.Tests.Mods;

/// <summary>
/// Patches in the match identity (mod-surface.md §3.2 P8): a world takes the set's patches on simulation code when it is made
/// and puts them in its identity and its checksum; a mod whose client code patches the simulation is in the match set; the
/// match set's mods that are not built in carry their content hash (mods.md §9.1). The base game alone records neither part,
/// so its bytes stay as they were (<see cref="Sadk.Tests.Simulation.MatchIdentityTests"/>).
/// </summary>
[Collection("harmony")]   // patches are process-wide
public sealed class PatchIdentityTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static readonly MatchSetup Setup = new() { Players = new[] { 0 } };

    const string Target = "Sadk.TestTargets.PatchTarget.Value()";

    ModSet Load(bool client, params string[] enabled)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        return ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = client }, order);
    }

    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }

    [Fact]
    public void AWorldTakesThePatchesWhenItIsMadeAndChecksumsThem()
    {
        kit.CodeMod("patcher", "PatchMod");
        var set = Load(client: false, "patcher");
        try { CheckWorlds(set, kit.Log); }
        finally { set.Unload(); }
        Assert.Equal(1, PatchTarget.Value());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckWorlds(ModSet set, IReadOnlyList<string> log)
    {
        var catalog = set.Simulation!;
        var patched = new World(catalog, Setup);
        var patch = Assert.Single(patched.SimulationPatches);
        Assert.Equal(new ModPatch(Target, "patcher", PatchKind.Postfix, ApiSurfaceKind.Unmarked, Simulation: true), patch);
        Assert.Equal(new[] { (Target, "patcher", "postfix") }, patched.Identity.Patches!);
        Assert.Equal(".aavx", SaveGame.FileExtensionFor(patched));
        var identity = MatchIdentity.Of(catalog, null);
        Assert.Equal(patched.Identity.Patches, identity.Patches);
        Assert.Equal(4, Bytes(identity)[0]);

        // the patches are taken again for each world: one made after the mod took its patch back has none
        set.Mods.Single().Context.Harmony.UnpatchSelf();
        var unpatched = new World(catalog, Setup);
        Assert.Empty(unpatched.SimulationPatches);
        Assert.Null(unpatched.Identity.Patches);
        Assert.Contains($"harmony patcher: postfix {Target} [unmarked, simulation] (patch removed)", log);

        // the checksum: the patches' fingerprint when there are any, nothing without them (a world of the engine alone sums the same)
        var engineOnly = new World(SimulationCatalog.Build(Array.Empty<SimulationSource>()), Setup);
        Assert.NotEqual(unpatched.ComputeStateHash(), patched.ComputeStateHash());
        Assert.NotEqual(unpatched.ComputeStateHash(), patched.ComputeStateHash());
        Assert.Equal(engineOnly.ComputeStateHash(), unpatched.ComputeStateHash());

        // a match recorded with the patch and continued without it warns; the join hash differs
        Assert.Contains($"the save ran with the simulation patches patcher: postfix {Target}; this mod set's are none",
            patched.Identity.Compare(unpatched.Identity, "the save"));
        Assert.Empty(unpatched.Identity.Compare(unpatched.Identity, "the save"));
        Assert.NotEqual(NetSession.ContentHash(identity), NetSession.ContentHash(MatchIdentity.Of(catalog, null)));
    }

    [Fact]
    public void AClientOnlyModThatPatchesTheSimulationIsASimulationMod()
    {
        var dir = kit.Mod("clientpatcher", extra: "<Assemblies><Client>bin/PatchMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "PatchMod", "bin", "PatchMod.dll"), Path.Combine(dir, "bin", "PatchMod.dll"));

        // without its client code (a headless run) it patches nothing and changes no simulation
        var headless = Load(client: false, "clientpatcher");
        try
        {
            Assert.Empty(headless.MatchSet);
            Assert.Empty(headless.Simulation!.ContentHashes);
            Assert.Null(MatchIdentity.Of(headless.Simulation, null).Patches);
        }
        finally { headless.Unload(); }

        var set = Load(client: true, "clientpatcher");
        try { CheckClientPatcher(set); }
        finally { set.Unload(); }
        Assert.Equal(1, PatchTarget.Value());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckClientPatcher(ModSet set)
    {
        Assert.Equal(7, PatchTarget.Value());
        Assert.Equal(new[] { ("clientpatcher", "1.0.0") }, set.MatchSet);
        Assert.Equal(new[] { "clientpatcher" }, set.Simulation!.ExtendedBy);
        Assert.Equal(new[] { (Target, "clientpatcher", "postfix") }, MatchIdentity.Of(set.Simulation, null).Patches!);
        // its content hash covers the client code that holds the patch
        var m = set.Mods.Single();
        var (id, hash) = Assert.Single(set.Simulation.ContentHashes);
        Assert.Equal("clientpatcher", id);
        Assert.Equal(ModSource.ContentHashOf(m.Source.Manifest, m.Files, clientCode: true), hash);
        Assert.NotEqual(m.Source.ContentHash, hash);
    }

    [Fact]
    public void OnlyTheModsThatAreNotBuiltInRecordAContentHash()
    {
        var game = kit.Mod("base.game", folder: "../base-base.game");
        kit.File(game, "scripts/base.lua", "-- a library map scripts require");
        var extra = kit.Mod("extra");
        kit.File(extra, "scripts/extra.lua", "-- another");
        var catalog = kit.Catalog(ModSource.BuiltIn(game));

        var (alone, _) = LoadOrder.Resolve(catalog, Array.Empty<string>());
        var baseGame = ModSet.Load(kit.Host(new VirtualFileSystem(), new AssetLoaders()), alone);
        try
        {
            Assert.Equal(new[] { "base.game" }, baseGame.MatchSet.Select(m => m.Id));
            Assert.Empty(baseGame.Simulation!.ContentHashes);
            var identity = MatchIdentity.Of(baseGame.Simulation, null);
            Assert.Null(identity.ContentHashes);
            Assert.Equal(3, Bytes(identity)[0]);
        }
        finally { baseGame.Unload(); }

        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "extra" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(new VirtualFileSystem(), new AssetLoaders()), order);
        try
        {
            Assert.Equal(new[] { "base.game", "extra" }, set.MatchSet.Select(m => m.Id));
            var source = set.Mods.Single(m => m.Id == "extra").Source;
            Assert.Equal(new[] { ("extra", source.ContentHash) }, set.Simulation!.ContentHashes);
            Assert.Equal(64, source.ContentHash.Length);
            var identity = MatchIdentity.Of(set.Simulation, null);
            Assert.Equal(set.Simulation.ContentHashes, identity.ContentHashes!);
            Assert.Equal(4, Bytes(identity)[0]);
            Assert.Empty(identity.Compare(identity, "the save"));
            // another file of the same mod and version: another hash, another join hash, a warning
            var other = identity with { ContentHashes = new[] { ("extra", new string('0', 64)) } };
            Assert.Contains($"the save ran with other files of the mod extra (0000000000000000…); this mod set's are {source.ContentHash[..16]}…",
                other.Compare(identity, "the save"));
            Assert.NotEqual(NetSession.ContentHash(identity), NetSession.ContentHash(other));
        }
        finally { set.Unload(); }
    }
}
