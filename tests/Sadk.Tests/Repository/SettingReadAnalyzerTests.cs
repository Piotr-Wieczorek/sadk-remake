using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Sadk.Analyzers;

namespace Sadk.Tests.Repository;

/// <summary>
/// The setting analyzer (<see cref="SettingReadAnalyzer"/>, docs/remake/mods.md §6.2): simulation code (a compilation with the
/// engine and without Godot) that reads a setting by its name through <c>ModSettings</c> or <c>MatchSettings</c> is the error
/// SADK1003; client code may. The repository builds core.game's simulation and the shipped mods with it.
/// </summary>
public sealed class SettingReadAnalyzerTests
{
    static readonly ImmutableArray<MetadataReference> Platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    static readonly MetadataReference Engine = MetadataReference.CreateFromFile(typeof(Sadk.Engine.Mods.ModSettings).Assembly.Location);

    // a stand-in for Godot's assembly: client code references it
    static readonly MetadataReference Godot = CSharpCompilation.Create("GodotSharp", new[] { CSharpSyntaxTree.ParseText("namespace Godot; public class Node { }") },
        Platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference();

    const string Reads = """
        using Sadk.Engine.Mods;
        using Sadk.Engine.Simulation;

        public sealed class Probe
        {
            public int Startup(ModSettings s) => s.Get<int>("probe.depth");
            public bool Match(World w) => w.MatchSettings.Get<bool>("probe.on");
            public bool Declared(ModSettings s) => s.Has("probe.on");
            public Godot.Node? Node;
        }
        """;

    static string[] Run(bool client)
    {
        var references = Platform.Add(Engine);
        var source = client ? Reads : Reads.Replace("public Godot.Node? Node;", "");
        if (client) references = references.Add(Godot);
        var compilation = CSharpCompilation.Create("Probe", new[] { CSharpSyntaxTree.ParseText(source) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new SettingReadAnalyzer())).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult()
            .Select(d => $"{d.Id}: {d.GetMessage().Split(' ')[0]}").OrderBy(s => s, StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public void SimulationCodeReadsNoSettingByItsName() =>
        Assert.Equal(new[] { "SADK1003: MatchSettings.Get", "SADK1003: ModSettings.Get" }, Run(client: false));

    [Fact]
    public void ClientCodeMay() => Assert.Empty(Run(client: true));
}
