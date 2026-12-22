using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.ReadModel.Generator;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The change streams' half of the read model's generator (docs/remake/mod-api.md §5.3) through Roslyn's generator driver: a
/// <c>[Stream]</c> struct gets its stream members and its change event, which compile and run against the engine's store; what
/// is no stream, a missing name, a bad start and a member that would share a live object are reported.
/// </summary>
public sealed class StreamGeneratorTests
{
    static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Append(typeof(StreamAttribute).Assembly.Location).Append(typeof(Sadk.Engine.ModApiAttribute).Assembly.Location)
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    static (Compilation Output, ImmutableArray<Diagnostic> Generator) Run(string source)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("StreamProbe", new[] { CSharpSyntaxTree.ParseText(source, parse) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create(new[] { new ReadModelGenerator().AsSourceGenerator() }, parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return (output, diagnostics);
    }

    static string[] Errors(Compilation output) =>
        output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();

    const string Streams = """
        using Sadk.Engine;
        using Sadk.Engine.Simulation;
        using Sadk.Engine.Simulation.ReadModel;
        namespace Probe;

        public enum Mood { Calm, Angry }

        [ModApi(Since = "0.4")]
        [Stream("probe.wounds", Kind = "settler")]
        public readonly partial record struct Wounds(int Count, bool Bleeding, string? Note, Mood Mood, MapPos Cell, FinePos? At);

        [Stream("probe.ship", Kind = "ship", Event = "ShipShown", Entity = "Ship", Values = "Inputs", Start = nameof(None), AnnouncesNew = true)]
        public readonly partial record struct Hull(int State, float Remaining)
        {
            public static Hull None => new(-1, 0);
        }

        public static class Check
        {
            public static string Run()
            {
                var store = new StreamStore<Wounds>();
                var log = new System.Collections.Generic.List<string>();
                store.Changed = (id, w) => log.Add($"changed {id.Value} {w.Count}");
                store.Removed = id => log.Add($"removed {id.Value}");
                var settler = new EntityId(5);
                store.Apply(new WoundsChanged(settler, new Wounds(2, true, "deep", Mood.Angry, new MapPos(1, 2), null)));
                log.Add($"get {store.Get(settler).Count} {store.Get(new EntityId(6)).Count} count {store.Count}");
                // a removal of another kind leaves it, of its kind forgets it
                store.Apply(new EntityRemoved(settler, EntityKind.Building, null, -1, MapPos.None, default, RemoveReason.Removed));
                store.Apply(new EntityRemoved(settler, EntityKind.Settler, null, -1, MapPos.None, default, RemoveReason.Removed));
                log.Add($"count {store.Count}");
                var hulls = new StreamStore<Hull>();
                hulls.Apply(new ShipShown(new EntityId(9), new Hull(3, 0.5f)));
                hulls.Apply(new WorldBuildBegin(null, 0, 0));
                log.Add($"hulls {hulls.Count} start {hulls.Get(new EntityId(9)).State}");
                log.Add(Describe<Wounds>());
                log.Add(Describe<Hull>());
                return string.Join("; ", log);
            }

            static string Describe<T>() where T : struct, IStreamValues<T> =>
                $"{T.StreamName} {T.StreamKind.Name} {T.HasStart} {T.Changed(new EntityId(1), T.Start).GetType().Name}";
        }
        """;

    [Fact]
    public void AStreamGetsItsMembersAndItsEventThatCompileAndRun()
    {
        var (output, diagnostics) = Run(Streams);
        Assert.Empty(diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Assert.Empty(Errors(output));
        var changed = output.GetTypeByMetadataName("Probe.WoundsChanged")!;
        Assert.NotNull(changed);
        Assert.Equal(["Entity", "Values"], changed.InstanceConstructors.Single(c => c.Parameters.Length == 2).Parameters.Select(p => p.Name));
        // the struct's mark is the event's
        Assert.Contains(changed.GetAttributes(), a => a.AttributeClass?.Name == "ModApiAttribute" && a.NamedArguments.Any(n => n.Key == "Since" && (string?)n.Value.Value == "0.4"));
        var shown = output.GetTypeByMetadataName("Probe.ShipShown")!;
        Assert.Equal(["Ship", "Inputs"], shown.InstanceConstructors.Single(c => c.Parameters.Length == 2).Parameters.Select(p => p.Name));
        Assert.DoesNotContain(shown.GetAttributes(), a => a.AttributeClass?.Name == "ModApiAttribute");

        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var assembly = Assembly.Load(stream.ToArray());
        var result = (string)assembly.GetType("Probe.Check")!.GetMethod("Run")!.Invoke(null, null)!;
        Assert.Equal("changed 5 2; get 2 0 count 1; removed 5; count 0; hulls 0 start -1; probe.wounds settler True WoundsChanged; probe.ship ship False ShipShown", result);
    }

    [Theory]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public readonly record struct A(int X);", "SADKRM201")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public partial record struct A(int X);", "SADKRM201")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public sealed partial class A { }", "SADKRM201")]
    [InlineData("[Stream(\"p.a\")] public readonly partial record struct A(int X);", "SADKRM202")]
    [InlineData("[Stream(\"\", Kind = \"settler\")] public readonly partial record struct A(int X);", "SADKRM202")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\", Values = \"class\")] public readonly partial record struct A(int X);", "SADKRM203")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\", Values = \"Entity\")] public readonly partial record struct A(int X);", "SADKRM203")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\", Start = \"Nothing\")] public readonly partial record struct A(int X);", "SADKRM204")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\", Start = \"Wrong\")] public readonly partial record struct A(int X) { public static int Wrong => 0; }", "SADKRM204")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public readonly partial record struct A(System.Collections.Generic.List<int> Cells);", "SADKRM205")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public readonly partial record struct A(Live Settler);", "SADKRM205")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public readonly partial record struct A(int[] Cells);", "SADKRM205")]
    [InlineData("[Stream(\"p.a\", Kind = \"settler\")] public readonly partial record struct A(Inner Pair);", "SADKRM205")]
    public void WhatIsNoStreamIsReported(string declaration, string id)
    {
        var (output, diagnostics) = Run($$"""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            public sealed class Live { public int Hitpoints; }
            public readonly record struct Inner(int A, Live B);
            {{declaration}}
            """);
        Assert.Contains(diagnostics, d => d.Id == id);
        // nothing is written for it
        Assert.Null(output.GetTypeByMetadataName("Probe.AChanged"));
    }

    [Fact]
    public void AStreamHoldsSharedDefinitions()
    {
        var (output, diagnostics) = Run("""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            [SharedWithFrames] public sealed class Kind { public string Name = ""; }
            [Stream("p.a", Kind = "building")] public readonly partial record struct A(Kind? Type, int? Count, System.Type Of);
            """);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(Errors(output));
        Assert.NotNull(output.GetTypeByMetadataName("Probe.AChanged"));
    }

    /// <summary>
    /// The view publication is retired (mod-api.md §5.8 q4): a mod's <c>[Published]</c> view still compiles, with the
    /// deprecation's warning, and the generator writes nothing for it.
    /// </summary>
    [Fact]
    public void APublishedViewIsDeprecatedAndGetsNothing()
    {
        var (output, diagnostics) = Run("""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            [Published] public interface IGaugeView { int Level { get; } int Of([PublishedOver(nameof(Level))] int i); }
            """);
        Assert.Empty(diagnostics);
        Assert.Empty(Errors(output));
        Assert.Contains(output.GetDiagnostics(), d => d.Id == PublicationDeprecation.DiagnosticId);
        Assert.Single(output.SyntaxTrees);
        Assert.Null(output.GetTypeByMetadataName("Probe.GaugeViewSnapshot"));
    }
}
