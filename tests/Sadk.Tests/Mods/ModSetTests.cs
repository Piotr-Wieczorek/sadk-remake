using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace Sadk.Tests.Mods;

/// Loading and unloading mod sets in the process (decision 2026-10-15): patches applied and taken back, code
/// collected, leaks named. The test mods are real assemblies loaded into collectible contexts.
[Collection("harmony")]   // patches are process-wide: these tests must not run in parallel with each other
public sealed class ModSetTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose()
    {
        EngineEvents.Reset();
        kit.Dispose();
    }

    (ModSet Set, VirtualFileSystem Vfs, AssetLoaders Loaders) Load(params string[] enabled)
    {
        var vfs = new VirtualFileSystem();
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        return (ModSet.Load(kit.Host(vfs, loaders), order), vfs, loaders);
    }

    [Fact]
    public void PatchesComeAndGoAndTheCodeIsCollected()
    {
        kit.CodeMod("patcher", "PatchMod");
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        for (int round = 0; round < 3; round++)
        {
            var set = LoadAndCheckPatcher(loaders);
            var result = set.Unload();
            Assert.Equal(1, PatchTarget.Value());
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
            Assert.IsType<AssetLoader<TextTableAsset>>(loaders.Get(AssetKinds.TextTable, ".txt"));   // the engine's loader is back
        }
    }

    /// Everything that touches the mod's objects happens here, so this frame is gone when the set is unloaded: a
    /// Debug build keeps a method's locals alive to its end, and a local holding the mod's loader would pin its code.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndCheckPatcher(AssetLoaders loaders)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "patcher" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(new VirtualFileSystem(), loaders), order);
        Assert.Equal(42, PatchTarget.Value());
        Assert.Contains(set.PatchReport, l => l.Contains("PatchTarget.Value") && l.Contains("patcher postfix"));
        Assert.Equal(3, set.Settings.Get<int>("patcher.strength"));
        Assert.Equal("from patchmod", loaders.Get(AssetKinds.TextTable, ".txt")!.Decode(null!));
        return set;
    }

    [Fact]
    public void AModThatKeepsItselfAliveIsNamed()
    {
        kit.CodeMod("leaky", "LeakyMod");
        kit.CodeMod("patcher", "PatchMod");
        var (set, _, _) = Load("leaky", "patcher");
        Assert.Equal(1, EngineEvents.Subscribers);
        var result = set.Unload();
        Assert.Equal(new[] { "leaky" }, result.StillLoaded);
        EngineEvents.Reset();
    }

    [Fact]
    public void SimulationCodeThatUsesGodotIsRefused()
    {
        kit.CodeMod("godotsim", "GodotSimMod");
        var vfs = new VirtualFileSystem();
        var (order, _) = LoadOrder.Resolve(kit.Catalog(), new[] { "godotsim" });
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(kit.Host(vfs, new AssetLoaders()), order));
        Assert.Contains(e.Errors, x => x.Contains("[godotsim]") && x.Contains("must not reference Godot"));
    }

    [Fact]
    public void AssetsAreLayersInLoadOrderAndGoWithTheSet()
    {
        var a = kit.Mod("a");
        var b = kit.Mod("b", extra: "<Dependencies><Requires id=\"a\"/></Dependencies>");
        kit.File(a, "assets/game/t.txt", "k\ta");
        kit.File(b, "assets/game/t.txt", "k\tb");
        kit.File(a, "assets/game/only-a.txt", "x\ty");
        var (set, vfs, _) = Load("b", "a");
        Assert.Equal(new[] { "mod:a", "mod:b" }, vfs.Layers.Select(l => l.Name));
        Assert.Equal("mod:b", vfs.Find("game/t.txt")!.Layer.Name);
        Assert.Equal("mod:a", vfs.Find("game/only-a.txt")!.Layer.Name);
        Assert.True(set.Unload().Clean);
        Assert.Empty(vfs.Layers);
    }
}

[CollectionDefinition("harmony", DisableParallelization = true)]
public sealed class HarmonyCollection { }

/// The data stage over mods: one shared Lua state, sub-stages over all mods in load order, errors with mod and line.
public sealed class DataStageTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    ModSet Load(params string[] enabled)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(new VirtualFileSystem(), new AssetLoaders()), order);
    }

    [Fact]
    public void SubStagesRunOverAllModsInOrderInOneState()
    {
        var a = kit.Mod("a");
        var b = kit.Mod("b", extra: "<Dependencies><Requires id=\"a\"/></Dependencies>");
        // Lua 5.0 as the original's property mods write it: converted before it runs (for k, v in t do ...)
        kit.File(a, "data/data.lua", "trace = {}\r\ntrace[1] = \"a.data\"\r\nt = { x = 1 }\r\nfor k, v in t do trace[2] = k end\r\n");
        kit.File(b, "data/data.lua", "trace[3] = \"b.data\"\r\n");
        kit.File(a, "data/data-updates.lua", "if trace[3] ~= \"b.data\" then error(\"updates before b's definitions\") end\r\n");
        kit.File(b, "data/data-final-fixes.lua", "if trace[2] ~= \"x\" then error(\"no shared state\") end\r\n");
        var set = Load("b", "a");
        Assert.True(set.Unload().Clean);
    }

    [Fact]
    public void ALuaErrorStopsTheLoadNamingModFileAndLine()
    {
        var c = kit.Mod("c");
        kit.File(c, "data/data.lua", "x = 1\r\n\r\nerror(\"broken on purpose\")\r\n");
        var (order, _) = LoadOrder.Resolve(kit.Catalog(), new[] { "c" });
        ModLoadException? e = null;
        try { ModSet.Load(kit.Host(new VirtualFileSystem(), new AssetLoaders()), order); }
        catch (ModLoadException x) { e = x; }
        Assert.True(e is not null, "no error; log:\n" + string.Join("\n", kit.Log));
        Assert.Contains(e!.Errors, x => x.Contains("[c]") && x.Contains("c/data/data.lua:3") && x.Contains("broken on purpose"));
    }
}
