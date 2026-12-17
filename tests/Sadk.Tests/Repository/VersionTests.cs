using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Repository;

/// <summary>
/// The game's one version (mod-surface.md §3.1 P5, §7 decision 4): <c>SadkVersion</c> in <c>Directory.Build.props</c> is the
/// engine's (<see cref="EngineInfo.Version"/>) and the built-in mods' (<c>src/Base/*/mod.xml</c>), and every mod of the
/// repository that requires a built-in mod names a range that holds it, so they all load and a release that bumps the
/// version updates them. The check <c>validate-mods</c> runs (<see cref="BuiltInRanges"/>) warns of a mod without one.
/// </summary>
public sealed class VersionTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    static readonly string[] BuiltIns = { "core.game", "core.mainmenu", "core.mapeditor" };

    [Fact]
    public void TheEngineAndTheBuiltInModsShareOneVersion()
    {
        var props = XDocument.Load(Path.Combine(Repo(), "Directory.Build.props"));
        var version = Assert.Single(props.Descendants("SadkVersion")).Value.Trim();
        Assert.Equal(version, EngineInfo.Version.ToString());
        Assert.Equal(0, EngineInfo.Version.Major);                        // 0.x until 1.0 (decision 4)
        foreach (var id in BuiltIns)
        {
            var path = Path.Combine(Repo(), "src", "Base", id, "mod.xml");
            Assert.Equal(version, ModManifest.Parse(File.ReadAllText(path), path).Version.ToString());
        }
    }

    /// <summary>
    /// The shipped mods (<c>src/Mods</c>), the test mods (<c>tests/TestMods</c>) and the SDK's example: a requirement of a
    /// built-in mod has a bounded range holding this version, and an engine range holds it too.
    /// </summary>
    [Fact]
    public void EveryRepositoryModRequiresTheBuiltInModsByARangeThatHoldsThisVersion()
    {
        var root = Repo();
        var manifests = new[] { Path.Combine("src", "Mods"), Path.Combine("tests", "TestMods"), Path.Combine("src", "Sdk", "example") }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "mod.xml", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        Assert.True(manifests.Count > 10, $"{manifests.Count} manifests");
        var wrong = new List<string>();
        int requirements = 0;
        foreach (var path in manifests)
        {
            var m = ModManifest.Parse(File.ReadAllText(path), path);
            var where = Path.GetRelativePath(root, path);
            if (!m.Engine.Contains(EngineInfo.Version)) wrong.Add($"{where}: engine {m.Engine}");
            foreach (var d in m.Dependencies.Where(d => d.Kind == DependencyKind.Requires && BuiltIns.Contains(d.Id)))
            {
                requirements++;
                if (d.Range.Unbounded || !d.Range.Contains(EngineInfo.Version)) wrong.Add($"{where}: requires {d.Id} {d.Range}");
            }
        }
        Assert.True(requirements > 10, $"{requirements} requirements");
        Assert.True(wrong.Count == 0, $"ranges that do not hold {EngineInfo.Version}:\n" + string.Join("\n", wrong));
    }

    /// <summary>
    /// The one .NET of the repository: <c>SadkTargetFramework</c> in <c>Directory.Build.props</c>. Every project names it
    /// through the property, except the SDK's shipped <c>Mod.props</c> and the Godot projects (the Godot editor rewrites a
    /// framework that is not a value to its minimum), which name the same framework as a value; the tests run built for it.
    /// </summary>
    [Fact]
    public void EveryProjectAndTheSdkTargetTheOneFramework()
    {
        var root = Repo();
        var framework = Assert.Single(XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("SadkTargetFramework")).Value.Trim();
        var sdk = Assert.Single(XDocument.Load(Path.Combine(root, "src", "Sdk", "Mod.props")).Descendants("TargetFramework")).Value.Trim();
        Assert.Equal(framework, sdk);
        var built = typeof(VersionTests).Assembly.GetCustomAttributes(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), false)
            .Cast<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName;
        Assert.Equal($".NETCoreApp,Version=v{framework["net".Length..]}", built);
        static bool Build(string p) => p.Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj" or ".godot");
        // the SDK's Mod.props, and its copy in an exported game's sdk/ folder (src/Sadk.Game/release/sdk), name it themselves
        static bool ShippedSdk(string p) => Path.GetFileName(p) == "Mod.props"
                                            && string.Equals(Path.GetFileName(Path.GetDirectoryName(p)), "sdk", StringComparison.OrdinalIgnoreCase);
        var projects = new[] { "src", "tests", "tools" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.*", SearchOption.AllDirectories))
            .Where(p => (p.EndsWith(".csproj", StringComparison.Ordinal) || p.EndsWith(".props", StringComparison.Ordinal)) && !Build(Path.GetRelativePath(root, p)))
            .Where(p => !ShippedSdk(p))
            .ToList();
        Assert.True(projects.Count > 50, $"{projects.Count} projects");
        var godot = 0;
        var literal = new List<string>();
        foreach (var p in projects)
        {
            var project = XDocument.Load(p);
            // a Godot project names the framework as a value: the editor would rewrite the property
            bool isGodot = project.Root?.Attribute("Sdk")?.Value.StartsWith("Godot.NET.Sdk", StringComparison.Ordinal) == true;
            if (isGodot) godot++;
            // a Roslyn component (the read model's generator) targets netstandard2.0, which the compilers that load it require
            bool isRoslynComponent = project.Descendants().Any(e => e.Name.LocalName == "IsRoslynComponent" && e.Value.Trim() == "true");
            foreach (var e in project.Descendants().Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks"))
                if (e.Value.Trim() != (isGodot ? framework : isRoslynComponent ? "netstandard2.0" : "$(SadkTargetFramework)"))
                    literal.Add($"{Path.GetRelativePath(root, p)}: {e.Value.Trim()}");
        }
        Assert.Equal(2, godot);                                            // Sadk.Game, Sadk.Viewer
        Assert.True(literal.Count == 0, $"projects that do not target {framework} as the repository does:\n" + string.Join("\n", literal));
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("x", true)]
    [InlineData("^0.2", false)]
    [InlineData(">=0.2", false)]
    [InlineData("^0.1 || *", true)]
    public void ARangeWithoutABoundIsUnbounded(string range, bool unbounded) =>
        Assert.Equal(unbounded, VersionRange.Parse(range).Unbounded);

    /// <summary>
    /// A mod that uses a built-in mod without a bounded range is warned of, naming the range to add: by its dependency, or by its
    /// code's reference to the built-in mod's assembly; one with a range is not.
    /// </summary>
    [Fact]
    public void AModThatUsesABuiltInModWithoutARangeIsWarnedOf()
    {
        static LoadedMod Mod(string xml, params System.Reflection.Assembly[] code)
        {
            var manifest = ModManifest.Parse(xml, "test");
            var mod = new LoadedMod
            {
                Source = new ModSource { Manifest = manifest, Origin = manifest.Id.StartsWith("core.", StringComparison.Ordinal) ? ModOrigin.BuiltIn : ModOrigin.Player, Location = "test" },
                Files = new Sadk.Engine.Assets.DirectoryLayer("test", AppContext.BaseDirectory),
                Context = null!,
            };
            mod.Code.AddRange(code);
            return mod;
        }
        var core = Mod("""<Mod id="core.game" version="0.2.0"><Assemblies><Simulation>Sadk.Simulation.dll</Simulation></Assemblies></Mod>""");
        var unranged = Mod("""<Mod id="a" version="1.0.0"><Dependencies><Requires id="core.game"/></Dependencies></Mod>""");
        var referencing = Mod("""<Mod id="b" version="1.0.0"/>""", typeof(global::HighestFirst.HighestFirstMod).Assembly);
        var ranged = Mod("""<Mod id="c" version="1.0.0"><Dependencies><Requires id="core.game" version="^0.2"/></Dependencies></Mod>""",
            typeof(global::HighestFirst.HighestFirstMod).Assembly);
        var apart = Mod("""<Mod id="d" version="1.0.0"/>""");
        var warnings = BuiltInRanges.Missing(new[] { core, unranged, referencing, ranged, apart }).Texts();
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("[a] mod.xml: uses core.game (a dependency) without a version range") && w.Contains("version=\"^0.2\""));
        Assert.Contains(warnings, w => w.StartsWith("[b] mod.xml: uses core.game (its code references Sadk.Simulation)"));
    }
}
