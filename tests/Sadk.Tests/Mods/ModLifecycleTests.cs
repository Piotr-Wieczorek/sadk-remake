using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// A mod's lifecycle (docs/remake/mods.md §6.1, §7.2): <c>OnLoad</c> before the settings and the data, <c>OnReady</c> once the set
/// is loaded (settings with their values, the registry frozen, the catalogs built, every mod's services offered), and the set's
/// services as the constructor parameters of a mod's classes. The mods are source mods compiled by the test.
/// </summary>
public sealed class ModLifecycleTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    ModHost Host(params (string Name, string Value)[] values) => new()
    {
        Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = line => { lock (kit.Log) kit.Log.Add(line); },
        Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")), SettingValues = values,
    };

    void SourceMod(string id, string code, string extra = "")
    {
        var dir = kit.Mod(id, extra: $"<Assemblies><SimulationSources>src/</SimulationSources></Assemblies>{extra}");
        kit.File(dir, "src/Entry.cs", code);
    }

    const string Ready = """
        using Sadk.Engine.Data;
        using Sadk.Engine.Mods;

        namespace Ready;

        public sealed class Entry : IMod, ISettingsStage
        {
            public void OnLoad(ModContext ctx)
            {
                ctx.AddSettingsStage(this);
                ctx.Services.Provide(new List<string> { "offered by ready" });
                ctx.Log.Info($"load: frozen={ctx.Registry.IsFrozen} declared={ctx.Settings.Has("ready.depth")} simulation={ctx.Simulation is not null}");
            }

            public void Declare(ModSettings s) => s.Int("depth", 3, SettingScope.Startup);

            public void OnReady(ModContext ctx) =>
                ctx.Log.Info($"ready: frozen={ctx.Registry.IsFrozen} depth={ctx.Settings.Get<int>("ready.depth")} simulation={ctx.Simulation is not null} "
                             + $"documents={ctx.Documents is not null} settings={ReferenceEquals(ctx.Services.Get<ModSettings>(), ctx.Settings)}");
        }

        public sealed class Thing(ModSettings settings, List<string> offered, ModLog log)
        {
            public override string ToString() => $"{settings.Get<int>("ready.depth")} {offered[0]} {log.ModId}";
        }
        """;

    const string Other = """
        using Sadk.Engine.Mods;

        namespace Other;

        public sealed class Entry : IMod
        {
            public void OnLoad(ModContext ctx) => ctx.Log.Info($"load: {ctx.Services.Get<List<string>>()?[0] ?? "nothing yet"}");

            public void OnReady(ModContext ctx) => ctx.Log.Info($"ready: {ctx.Services.Get<List<string>>()?[0]}");
        }
        """;

    [Fact]
    public void OnReadyRunsOnceTheSetIsLoadedAndAModsClassesTakeTheSetsServices()
    {
        SourceMod("ready", Ready);
        SourceMod("other", Other);
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "ready", "other" });
        Assert.Empty(errors);
        var set = ModSet.Load(Host(("ready.depth", "5")), order);
        try
        {
            var lines = kit.Log.Where(l => (l.StartsWith("[ready] ", StringComparison.Ordinal) || l.StartsWith("[other] ", StringComparison.Ordinal))
                                           && !l.Contains("source files", StringComparison.Ordinal)).ToList();
            // load order: other before ready (ids ordinal); every OnLoad before any OnReady
            Assert.Equal(new[]
            {
                "[other] load: nothing yet",
                "[ready] load: frozen=False declared=False simulation=False",
                "[other] ready: offered by ready",
                "[ready] ready: frozen=True depth=5 simulation=True documents=True settings=True",
            }, lines);
            Assert.Equal("5 offered by ready ready", MadeThing(set));
            Assert.Contains(set.Services.Offered, o => o.Service == typeof(Sadk.Engine.Simulation.SimulationCatalog));
        }
        finally { Assert.True(set.Unload().Clean); }
        Assert.Empty(set.Services.Offered);
    }

    // in a frame of its own: no local of the test may hold the mod's object when the set is unloaded
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string MadeThing(ModSet set) =>
        set.Create("ready", set.Mods.Single(m => m.Id == "ready").Code.Single().GetType("Ready.Thing")!).ToString()!;

    [Fact]
    public void AFailingOnReadyIsALoadErrorOfItsMod()
    {
        SourceMod("failing", """
            namespace Failing;

            public sealed class Entry : Sadk.Engine.Mods.IMod
            {
                public void OnLoad(Sadk.Engine.Mods.ModContext ctx) { }

                public void OnReady(Sadk.Engine.Mods.ModContext ctx) => throw new InvalidOperationException("not ready");
            }
            """);
        var (order, _) = LoadOrder.Resolve(kit.Catalog(), new[] { "failing" });
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(Host(), order));
        var error = Assert.Single(e.Errors);
        Assert.Equal(("failing", "OnReady failed: InvalidOperationException: not ready"), (error.Owner, error.Message));
    }
}
