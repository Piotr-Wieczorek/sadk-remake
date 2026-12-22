using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace Sadk.Tests.Mods;

/// <summary>
/// Source mods (docs/remake/mods.md §7.5): <c>.cs</c> files the game compiles when the mod loads, cached by a hash of the
/// sources and references, loaded into the mod's collectible context like a built mod's assembly. The test mods' own
/// sources (tests/TestMods) are the source mods here.
/// </summary>
[Collection("harmony")]   // the patch mod patches process-wide
public sealed class SourceModTests : IDisposable
{
    readonly ModTestKit kit = new();
    string Cache => Path.Combine(kit.Root, "cache");

    public void Dispose()
    {
        EngineEvents.Reset();
        kit.Dispose();
    }

    static string Repository([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    /// <summary>
    /// A source mod: the manifest's <c>&lt;Assemblies&gt;</c> and the files, by path inside the mod.
    /// </summary>
    string SourceMod(string id, string assemblies, params (string Path, string Text)[] files)
    {
        var dir = kit.Mod(id, extra: $"<Assemblies>{assemblies}</Assemblies>");
        foreach (var (path, text) in files) kit.File(dir, path, text);
        return dir;
    }

    /// <summary>
    /// The host of the tests, its source parts compiled into the test's cache and against the tests' shared targets.
    /// </summary>
    ModHost Host(bool client = false, params string[] generators) => new()
    {
        Vfs = new VirtualFileSystem(), AssetLoaders = Loaders(), Log = line => { lock (kit.Log) kit.Log.Add(line); },
        LoadClientCode = client, Sources = new SourceCompiler(Cache, generators, new[] { "Sadk.TestTargets" }),
    };

    static AssetLoaders Loaders()
    {
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        return loaders;
    }

    IReadOnlyList<ModSource> Order(params string[] enabled)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        return order;
    }

    [Fact]
    public void TheManifestDeclaresSourcePartsWithNamesAndFolders()
    {
        var m = ModManifest.Parse("""
            <Mod id="vikings" version="1.0.0"><Assemblies>
              <SimulationSources>src</SimulationSources>
              <ClientSources name="Vikings.View">./src/Client/</ClientSources>
            </Assemblies></Mod>
            """, "mod.xml");
        Assert.Equal(new[] { new SourcePart("vikings", "src/") }, m.SimulationSources);
        Assert.Equal(new[] { new SourcePart("Vikings.View", "src/Client/") }, m.ClientSources);
        Assert.True(m.HasSimulationCode && m.HasClientCode);
        Assert.Throws<InvalidDataException>(() => ModManifest.Parse("<Mod id=\"a\" version=\"1.0.0\"><Assemblies><SimulationSources>../x</SimulationSources></Assemblies></Mod>", "mod.xml"));
        Assert.Throws<InvalidDataException>(() => ModManifest.Parse("<Mod id=\"a\" version=\"1.0.0\"><Assemblies><SimulationSources name=\"../x\">src</SimulationSources></Assemblies></Mod>", "mod.xml"));
        Assert.Throws<InvalidDataException>(() => ModManifest.Parse("<Mod id=\"a\" version=\"1.0.0\"><Assemblies><SimulationSources name=\"X\">a</SimulationSources><ClientSources name=\"x\">b</ClientSources></Assemblies></Mod>", "mod.xml"));
    }

    [Fact]
    public void APartHasTheFilesOfItsFolderButNotADeeperPartsNorBuildOutput()
    {
        var dir = SourceMod("split", "<SimulationSources>src/</SimulationSources><ClientSources>src/Client/</ClientSources>",
            ("src/A.cs", ""), ("src/Rules/B.cs", ""), ("src/Client/C.cs", ""), ("src/obj/Debug/GlobalUsings.g.cs", ""),
            ("src/Rules/bin/D.cs", ""), ("src/notes.txt", ""));
        var source = kit.Catalog().Find("split")!;
        using var files = source.OpenFiles();
        var m = source.Manifest;
        Assert.Equal(new[] { "src/A.cs", "src/Rules/B.cs" }, SourceCompiler.FilesOf(m, files, m.SimulationSources[0]).Select(e => e.Path));
        Assert.Equal(new[] { "src/Client/C.cs" }, SourceCompiler.FilesOf(m, files, m.ClientSources[0]).Select(e => e.Path));
        Assert.True(source.ChangesSimulation);
    }

    /// <summary>
    /// The engine's unload test (<see cref="ModSetTests.PatchesComeAndGoAndTheCodeIsCollected"/>) with the patch mod as
    /// sources: compiled in the first round, from the cache in the next, its patch in place while it is loaded and its
    /// context collected after every unload.
    /// </summary>
    [Fact]
    public void APatchModFromSourcesPatchesUnloadsAndIsCollectedAndTheSecondLoadHitsTheCache()
    {
        SourceMod("patcher", "<SimulationSources name=\"PatchMod\">src/</SimulationSources>",
            ("src/PatchMod.cs", File.ReadAllText(Path.Combine(Repository(), "tests", "TestMods", "PatchMod", "PatchMod.cs"))));
        using var own = NamedTarget.Values.Register("value", () => 1);
        for (int round = 0; round < 3; round++)
        {
            var set = LoadAndCheckPatcher();
            var result = set.Unload();
            Assert.Equal(1, PatchTarget.Value());
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
            Assert.Contains(kit.Log, l => System.Text.RegularExpressions.Regex.IsMatch(l,
                $"^\\[patcher\\] PatchMod: 1 source files in src/, {(round == 0 ? "compiled" : "built earlier \\(cache\\)")} in \\d+ ms$"));
            kit.Log.Clear();
        }
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Cache, "patcher")).Length);   // one build: the dll and its symbols
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheckPatcher()
    {
        var set = ModSet.Load(Host(), Order("patcher"));
        Assert.Equal(42, PatchTarget.Value());
        Assert.Contains("harmony patcher: postfix Sadk.TestTargets.PatchTarget.Value() [unmarked, simulation]", set.PatchReport);
        Assert.Equal(3, set.Settings.Get<int>("patcher.strength"));
        var code = Assert.Single(set.Mods.Single(m => m.Id == "patcher").Code);
        Assert.Equal("PatchMod", code.GetName().Name);
        Assert.IsType<ModAssemblyContext>(AssemblyLoadContext.GetLoadContext(code));
        return set;
    }

    [Fact]
    public void ACompileErrorFailsTheLoadNamingFileLineAndCode()
    {
        SourceMod("broken", "<SimulationSources>src/</SimulationSources>",
            ("src/Entry.cs", "namespace Broken;\n\npublic sealed class Entry : Sadk.Engine.Mods.IMod\n{\n    public void OnLoad(Sadk.Engine.Mods.ModContext ctx) => missing();\n}\n"));
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(Host(), Order("broken")));
        var error = Assert.Single(e.Errors);
        Assert.StartsWith("[broken] src/Entry.cs(5,60): error CS0103: The name 'missing' does not exist in the current context", error.ToString());
        Assert.False(Directory.Exists(Path.Combine(Cache, "broken")));   // nothing cached
    }

    [Fact]
    public void ASimulationPartThatUsesGodotIsRefused()
    {
        SourceMod("godotsim", "<SimulationSources>src/</SimulationSources>",
            ("src/Uses.cs", "using Godot;\n\nnamespace GodotSim;\n\npublic static class Uses { public static Vector2 Zero => Vector2.Zero; }\n"));
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(Host(client: true), Order("godotsim")));
        Assert.Contains(e.Errors.Texts(), x => x.StartsWith("[godotsim] src/Uses.cs(1,7): error CS0246: The type or namespace name 'Godot' could not be found"));
        Assert.Contains(e.Errors.Texts(), x => x.StartsWith("[godotsim] src/: a simulation part is compiled without Godot"));
    }

    /// <summary>
    /// A client part that uses its mod's simulation part (one context, one copy of its types), the mod's dependency's code
    /// and Godot's types.
    /// </summary>
    [Fact]
    public void AClientPartUsesItsSimulationPartAndItsDependencysCode()
    {
        SourceMod("base", "<SimulationSources name=\"Base.Sim\">src/</SimulationSources>",
            ("src/Rules.cs", "namespace BaseMod;\n\npublic static class Rules { public static int Strength => 7; }\n"));
        var dir = SourceMod("viewer", "<SimulationSources>src/</SimulationSources><ClientSources>src/Client/</ClientSources>",
            ("src/Model.cs", "namespace Viewer;\n\npublic static class Model { public static int Value => BaseMod.Rules.Strength * 6; }\n"),
            ("src/Client/View.cs", "namespace Viewer.Client;\n\npublic sealed class View : Sadk.Engine.Mods.IClientMod\n{\n"
                + "    public static Godot.Vector2 At => new(Model.Value, 0);\n    public void OnLoad(Sadk.Engine.Mods.ModContext ctx) { }\n}\n"));
        File.WriteAllText(Path.Combine(dir, "mod.xml"), File.ReadAllText(Path.Combine(dir, "mod.xml"))
            .Replace("<Assemblies>", "<Dependencies><Requires id=\"base\"/></Dependencies><Assemblies>"));
        var set = ModSet.Load(Host(client: true), Order("viewer", "base"));
        try { CheckViewer(set); }
        finally { Assert.True(set.Unload().Clean); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckViewer(ModSet set)
    {
        var viewer = set.Mods.Single(m => m.Id == "viewer");
        Assert.Equal(new[] { "viewer", "viewer.client" }, viewer.Code.Select(a => a.GetName().Name));
        Assert.Equal(42, (int)viewer.Code[0].GetType("Viewer.Model")!.GetProperty("Value")!.GetValue(null)!);
        Assert.Single(viewer.ClientEntries);
        Assert.Equal(new[] { "viewer" }, viewer.SimulationCode.Select(a => a.GetName().Name));
    }

    const string NodeType = "namespace Viewer;\n\npublic partial class Marker : Godot.Node3D\n{\n    public override void _Ready() { }\n}\n";

    [Fact]
    public void AClientPartWithAGodotTypeIsRefusedWithoutGodotsGenerators()
    {
        SourceMod("nodes", "<ClientSources>src/</ClientSources>", ("src/Marker.cs", NodeType));
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(Host(client: true), Order("nodes")));
        Assert.StartsWith("[nodes] src/Marker.cs(3,22): error: Marker derives from Godot.GodotObject, which needs Godot's source generators", Assert.Single(e.Errors).ToString());
    }

    /// <summary>
    /// With Godot's generators (from their package, as the game's <c>sdk/analyzers/</c> has them) a node type gets its
    /// bridges, as in a built mod; a node type without <c>partial</c> is refused with Godot's own error.
    /// </summary>
    [Fact]
    public void GodotsGeneratorsGiveAClientPartsNodeTypeItsBridges()
    {
        var generators = Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            "godot.sourcegenerators", "4.7.2", "analyzers", "dotnet", "cs", "Godot.SourceGenerators.dll");
        if (!File.Exists(generators)) return;
        var compiler = new SourceCompiler(Cache, new[] { generators });
        var part = new SourcePart("Nodes", "src/");
        var build = compiler.Build("nodes", part, new[] { ("src/Marker.cs", System.Text.Encoding.UTF8.GetBytes(NodeType)) }, compiler.EngineReferences(client: true), client: true);
        Assert.True(build.Succeeded, string.Join("\n", build.Diagnostics));
        var context = new AssemblyLoadContext("nodes", isCollectible: true);
        try
        {
            var marker = context.LoadFromStream(new MemoryStream(build.Image)).GetType("Viewer.Marker")!;
            Assert.NotNull(marker.GetNestedType("MethodName"));   // the method bridge ScriptMethodsGenerator writes
        }
        finally { context.Unload(); }
        var notPartial = compiler.Build("nodes", part, new[] { ("src/Marker.cs", System.Text.Encoding.UTF8.GetBytes(NodeType.Replace("partial ", ""))) },
            compiler.EngineReferences(client: true), client: true);
        Assert.Contains(notPartial.Diagnostics, d => d.Source == "src/Marker.cs(3,14)" && d.Message.StartsWith("error GD0001"));
    }

    /// <summary>
    /// A part is C# 14 on net10.0, as the SDK's <c>Mod.props</c> builds a mod: a property's <c>field</c>, an extension block
    /// and the framework's preprocessor symbols.
    /// </summary>
    [Fact]
    public void APartIsCompiledAsCSharp14ForNet10()
    {
        const string source = """
            namespace Fourteen;

            public static class Words
            {
                extension(string s)
                {
                    public int Twice => s.Length * 2;
                }
            }

            public sealed class Box
            {
                public int Value { get; set => field = System.Math.Max(0, value); }
            #if NET10_0_OR_GREATER
                public const bool Net10 = true;
            #else
                public const bool Net10 = false;
            #endif
                public static int Measure() => "four".Twice;
            }
            """;
        var compiler = new SourceCompiler(Cache);
        var build = compiler.Build("fourteen", new SourcePart("Fourteen", "src/"), new[] { ("src/Box.cs", System.Text.Encoding.UTF8.GetBytes(source)) },
            compiler.EngineReferences(client: false), client: false);
        Assert.True(build.Succeeded, string.Join("\n", build.Diagnostics));
        Assert.Empty(build.Diagnostics);
        var context = new AssemblyLoadContext("fourteen", isCollectible: true);
        try
        {
            var box = context.LoadFromStream(new MemoryStream(build.Image)).GetType("Fourteen.Box")!;
            Assert.Equal(true, box.GetField("Net10")!.GetRawConstantValue());
            Assert.Equal(8, box.GetMethod("Measure")!.Invoke(null, null));
            var instance = Activator.CreateInstance(box)!;
            box.GetProperty("Value")!.SetValue(instance, -5);
            Assert.Equal(0, box.GetProperty("Value")!.GetValue(instance));
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void TheBuildIsDeterministicAndASecondCompilerFindsItInTheCache()
    {
        var part = new SourcePart("Det", "src/");
        var sources = new[] { ("src/A.cs", System.Text.Encoding.UTF8.GetBytes("namespace Det;\n\npublic static class A { public static int B => 3; }\n")) };
        var first = new SourceCompiler(Path.Combine(Cache, "one"));
        var references = first.EngineReferences(client: false);
        var a = first.Build("det", part, sources, references, client: false);
        var b = new SourceCompiler(Path.Combine(Cache, "two")).Build("det", part, sources, references, client: false);
        Assert.False(a.FromCache || b.FromCache);
        Assert.Equal(a.Image, b.Image);
        var again = new SourceCompiler(Path.Combine(Cache, "one")).Build("det", part, sources, references, client: false);
        Assert.True(again.FromCache);
        Assert.Equal(a.Image, again.Image);
    }

    /// <summary>
    /// The read model's generator runs over every part of a source mod (mod-api.md §5.3): a simulation part's <c>[Stream]</c>
    /// values get their stream members and their change event, as a built mod's do.
    /// </summary>
    [Fact]
    public void ASourceModsStreamGetsItsMembersAndItsEvent()
    {
        var part = new SourcePart("Views", "src/");
        var sources = new[] { ("src/V.cs", System.Text.Encoding.UTF8.GetBytes(
            "using Sadk.Engine.Simulation.ReadModel;\nnamespace Views;\n\n[Stream(\"views.gauge\", Kind = \"building\")] public readonly partial record struct Gauge(int Level);\n")) };
        var compiler = new SourceCompiler(Path.Combine(Cache, "views"), generators: new[] { typeof(Sadk.ReadModel.Generator.ReadModelGenerator).Assembly.Location });
        var build = compiler.Build("views", part, sources, compiler.EngineReferences(client: false), client: false);
        Assert.True(build.Succeeded, string.Join("\n", build.Diagnostics));
        var context = new System.Runtime.Loader.AssemblyLoadContext("views", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(build.Image));
            var gauge = assembly.GetType("Views.Gauge")!;
            Assert.Contains(gauge.GetInterfaces(), i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Sadk.Engine.Simulation.ReadModel.IStreamValues<>));
            Assert.NotNull(assembly.GetType("Views.GaugeChanged"));
        }
        finally { context.Unload(); }
    }

    /// <summary>
    /// Godot loads the engine from its bytes when the game runs from the Godot project: the assembly names no file, and a source
    /// mod compiles against the one in the program's folder.
    /// </summary>
    [Fact]
    public void AnEngineAssemblyLoadedFromItsBytesIsFoundInTheProgramsFolder()
    {
        var file = typeof(Sadk.Engine.Registry.Registry).Assembly.Location;
        var context = new System.Runtime.Loader.AssemblyLoadContext("bytes", isCollectible: true);
        try
        {
            var asm = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(file)));
            Assert.Equal("", asm.Location);
            Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(SourceReference.OfAssembly(asm).File!));
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void TheContentHashCoversTheSimulationSourcesButNotClientSourcesAssetsOrAStaleBuild()
    {
        var dir = SourceMod("hashed", "<SimulationSources>src/</SimulationSources><ClientSources>src/Client/</ClientSources>",
            ("src/A.cs", "class A { }"), ("src/Client/C.cs", "class C { }"), ("assets/game/t.txt", "k\tv"));
        string Hash() => ModCatalog.Scan(Array.Empty<ModSource>(), kit.ModsFolder, Array.Empty<string>()).Find("hashed")!.ContentHash;
        var start = Hash();
        Assert.Matches("^[0-9a-f]{64}$", start);
        kit.File(dir, "src/Client/C.cs", "class C { int x; }");
        kit.File(dir, "assets/game/t.txt", "k\tw");
        kit.File(dir, "bin/hashed.dll", "a stale build of the part");
        kit.File(dir, "src/obj/Debug/X.cs", "class X { }");
        Assert.Equal(start, Hash());
        kit.File(dir, "src/A.cs", "class A { int y; }");
        Assert.NotEqual(start, Hash());
    }
}
