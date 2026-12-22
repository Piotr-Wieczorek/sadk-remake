using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace Sadk.Tests.Mods;

/// <summary>
/// Loading and unloading mod sets in the process (decision 2026-10-15): patches applied and taken back, code
/// collected, leaks named. The test mods are real assemblies loaded into collectible contexts.
/// </summary>
[Collection("harmony")]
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
        using var own = NamedTarget.Values.Register("value", () => 1);
        for (int round = 0; round < 3; round++)
        {
            var set = LoadAndCheckPatcher(loaders);
            var result = set.Unload();
            Assert.Equal(1, PatchTarget.Value());
            Assert.True(NamedTarget.Values.TryGet("value", out var value));
            Assert.Equal(1, value());   // the registration the mod handed to its context is gone, the one it covered is back
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
            Assert.IsType<AssetLoader<TextTableAsset>>(loaders.Get(AssetKinds.TextTable, ".txt"));   // the engine's loader is back
        }
    }

    /// <summary>
    /// Everything that touches the mod's objects happens here, so this frame is gone when the set is unloaded: a
    /// Debug build keeps a method's locals alive to its end, and a local holding the mod's loader would pin its code.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndCheckPatcher(AssetLoaders loaders)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "patcher" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(new VirtualFileSystem(), loaders), order);
        Assert.Equal(42, PatchTarget.Value());
        Assert.Contains("harmony patcher: postfix Sadk.TestTargets.PatchTarget.Value() [unmarked, simulation]", set.PatchReport);
        // the survey (mod-surface.md §3.2 P7): the owner is the mod whose code holds the postfix; a test target is outside the
        // presentation's assemblies, so simulation code, and the catalog takes it again for a world
        var patch = Assert.Single(set.Patches);
        Assert.Equal(new ModPatch("Sadk.TestTargets.PatchTarget.Value()", "patcher", PatchKind.Postfix, ApiSurfaceKind.Unmarked, Simulation: true), patch);
        Assert.Equal(set.Patches, set.Simulation!.SimulationPatches());
        Assert.Equal(3, set.Settings.Get<int>("patcher.strength"));
        Assert.Equal("from patchmod", loaders.Get(AssetKinds.TextTable, ".txt")!.Decode(null!));
        Assert.True(NamedTarget.Values.TryGet("value", out var value));
        Assert.Equal(42, value());
        return set;
    }

    [Fact]
    public void APatchMadeWithTheModsOwnHarmonyGoesWithIt()
    {
        kit.CodeMod("patcher", "PatchMod");
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = LoadAndPatchWithOwnHarmony(loaders);
        var result = set.Unload();
        Assert.Equal(2, FailTarget.Run(1));   // the postfix that the mod's own Harmony instance made is gone too
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    // a Harmony instance of the mod's own (not ctx.Harmony) patches with the mod's code; the survey names the mod
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndPatchWithOwnHarmony(AssetLoaders loaders)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "patcher" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(new VirtualFileSystem(), loaders), order);
        var postfix = set.Mods.Single().Code.Single().GetType("PatchMod.Entry")!.GetMethod("Postfix")!;
        new HarmonyLib.Harmony("patcher.own").Patch(typeof(FailTarget).GetMethod(nameof(FailTarget.Run))!, postfix: new HarmonyLib.HarmonyMethod(postfix));
        Assert.Equal(42, FailTarget.Run(1));
        Assert.Contains(set.SurveyPatches(), p => p is { Owner: "patcher", Kind: PatchKind.Postfix, Target: "Sadk.TestTargets.FailTarget.Run(int)" });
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
        Assert.Contains(e.Errors.Texts(), x => x.Contains("[godotsim]") && x.Contains("must not reference Godot"));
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

/// <summary>
/// The tests that patch with Harmony: one after another, and after the rest of the suite. A patch is process-wide, and from the
/// first one on HarmonyX's hook of the JIT runs managed code on every thread that compiles a method, so the tests that measure
/// a thread's allocations would find it there. A test of a mod without a patch needs no collection: its set registers into a
/// scope of its own (<see cref="TestScope"/>).
/// </summary>
[CollectionDefinition("harmony", DisableParallelization = true)]
public sealed class HarmonyCollection { }

/// <summary>
/// The data stage over mods: one shared Lua state, sub-stages over all mods in load order, errors with mod and line.
/// </summary>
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
    public void TheMatchSetHasTheModsTheCatalogCallsSimulationMods()
    {
        kit.File(kit.Mod("looks"), "assets/textures/a.dds", "x");
        kit.File(kit.Mod("options"), "data/settings.lua", "-- settings only");
        kit.File(kit.Mod("rules"), "data/data-updates.lua", "-- a registry change");
        kit.File(kit.Mod("library"), "Scripts/Helpers.lua", "return {}");
        var all = new[] { "library", "looks", "options", "rules" };
        var set = Load(all);
        Assert.Equal(new[] { ("library", "1.0.0"), ("rules", "1.0.0") }, set.MatchSet);
        Assert.Equal(set.MatchSet.Select(m => m.Id),
            kit.Catalog().Mods.Where(m => m.ChangesSimulation).Select(m => m.Id).Order(StringComparer.Ordinal));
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
        Assert.Contains(e!.Errors.Texts(), x => x.Contains("[c]") && x.Contains("c/data/data.lua:3") && x.Contains("broken on purpose"));
    }

    [Fact]
    public void AManifestListsSeveralAssembliesPerSide()
    {
        var m = ModManifest.Parse("""
            <Mod id="core.game" version="0.1.0"><Assemblies>
              <Simulation>bin/Core.Game.Simulation.dll</Simulation>
              <Client>bin/Core.Game.Renderer.dll</Client>
              <Client>bin/Core.Game.Hud.dll</Client>
            </Assemblies></Mod>
            """, "test");
        Assert.Equal(new[] { "bin/Core.Game.Simulation.dll" }, m.SimulationAssemblies);
        Assert.Equal(new[] { "bin/Core.Game.Renderer.dll", "bin/Core.Game.Hud.dll" }, m.ClientAssemblies);
    }

    [Fact]
    public void AModsClientAssemblyUsesTheCopyOfItsSimulationAssembly()
    {
        var dir = kit.Mod("split", extra: "<Assemblies><Simulation>bin/SplitMod.Simulation.dll</Simulation><Client>bin/SplitMod.Client.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        foreach (var name in new[] { "SplitMod.Simulation", "SplitMod.Client" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll"), Path.Combine(dir, "bin", name + ".dll"));
        for (int round = 0; round < 2; round++)
        {
            var set = LoadSplit();
            var result = set.Unload();
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadSplit()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "split" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true }, order);
        var m = set.Mods.Single();
        Assert.Equal(new[] { "SplitMod.Simulation", "SplitMod.Client" }, m.Code.Select(a => a.GetName().Name));
        var client = m.ClientEntries.Single();
        var shared = (Type)client.GetType().GetProperty("SharedType")!.GetValue(client)!;
        Assert.Same(m.Code[0], shared.Assembly);   // the simulation half's copy in the mod's context, not a second one
        return set;
    }
}
