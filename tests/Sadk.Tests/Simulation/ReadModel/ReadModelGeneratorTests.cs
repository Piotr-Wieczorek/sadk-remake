using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.ReadModel.Generator;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The read model's source generator (sim-boundary.md §4.4) through Roslyn's generator driver: a <c>[Published]</c> interface
/// gets a snapshot that compiles and copies every member (values, shared references, lists, a nested view, a table over a count),
/// and a publisher; what it cannot copy is reported, unless the snapshot's own partial class implements it.
/// </summary>
public sealed class ReadModelGeneratorTests
{
    static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Append(typeof(PublishedAttribute).Assembly.Location)
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    static (Compilation Output, ImmutableArray<Diagnostic> Generator) Run(string source)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("Probe", new[] { CSharpSyntaxTree.ParseText(source, parse) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create(new[] { new ReadModelGenerator().AsSourceGenerator() }, parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return (output, diagnostics);
    }

    static string[] Errors(Compilation output) =>
        output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();

    const string Views = """
        using System.Collections.Generic;
        using Sadk.Engine.Simulation.ReadModel;
        namespace Probe;

        [SharedWithFrames] public sealed class Kind { public string Name = ""; }
        public readonly record struct Pair(Kind Kind, int Amount);
        public enum Mood { Calm, Angry }

        [Published(Publisher = false)]
        public interface IInnerView { int Depth { get; } }

        public interface IBaseView { int Id { get; } }

        [Published("thing")]
        public interface IThingView : IBaseView
        {
            string Name { get; }
            Mood Mood { get; }
            Kind? Kind { get; }
            int? Maybe { get; }
            int Players { get; }
            ViewList<Pair> Stock { get; }
            IReadOnlyList<int> Slots { get; }
            IEnumerable<Kind> Kinds { get; }
            IInnerView? Inner { get; }
            int Bonus => 7;
            bool Knows([PublishedOver(nameof(Players))] int player, [PublishedOver(nameof(Players))] int other);
        }
        """;

    [Fact]
    public void APublishedViewGetsASnapshotAndAPublisherThatCompile()
    {
        var (output, diagnostics) = Run(Views);
        Assert.Empty(diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Assert.Empty(Errors(output));
        Assert.NotNull(output.GetTypeByMetadataName("Probe.ThingViewSnapshot"));
        Assert.NotNull(output.GetTypeByMetadataName("Probe.ThingViewPublisher"));
        Assert.NotNull(output.GetTypeByMetadataName("Probe.InnerViewSnapshot"));
        // Publisher = false: a snapshot only
        Assert.Null(output.GetTypeByMetadataName("Probe.InnerViewPublisher"));
        // the IEnumerable member is reported as walked with an enumerator object (information)
        Assert.Contains(diagnostics, d => d.Id == "SADKRM101" && d.GetMessage().Contains("Kinds"));
    }

    [Fact]
    public void TheSnapshotCopiesEveryMember()
    {
        const string live = """
            namespace Probe;
            sealed class Inner : IInnerView { public int Depth { get; set; } }
            sealed class Thing : IThingView
            {
                public int Id => 42;
                public string Name => "hut";
                public Mood Mood => Mood.Angry;
                public Kind? Kind { get; } = new() { Name = "wood" };
                public int? Maybe => null;
                public int Players => 3;
                public ViewList<Pair> Stock { get; } = new();
                public IReadOnlyList<int> Slots { get; set; } = new[] { 4, 5 };
                public IEnumerable<Kind> Kinds { get { yield return Kind!; } }
                public IInnerView? Inner { get; } = new Inner { Depth = 9 };
                public int Bonus => 8;
                public bool Knows(int player, int other) => player + 1 == other;
            }
            public static class Probe
            {
                public static string Run()
                {
                    var thing = new Thing();
                    thing.Stock.Add(new Pair(thing.Kind!, 5));
                    var snapshot = new ThingViewSnapshot();
                    snapshot.CopyFrom(thing);
                    // a second copy reuses the snapshot's lists
                    thing.Slots = new[] { 6 };
                    var stock = snapshot.Stock;
                    snapshot.CopyFrom(thing);
                    IThingView v = snapshot;
                    var knows = string.Join("", Enumerable.Range(0, 3).SelectMany(a => Enumerable.Range(0, 3).Select(b => v.Knows(a, b) ? '1' : '0')));
                    bool thrown = false;
                    try { v.Knows(3, 0); } catch (ArgumentOutOfRangeException) { thrown = true; }
                    return $"{v.Id} {v.Name} {v.Mood} {v.Kind!.Name} {v.Maybe is null} {v.Players} {v.Stock[0].Amount} {string.Join(",", v.Slots)} {v.Kinds.Single().Name} "
                        + $"{v.Inner!.Depth} {v.Bonus} {knows} {thrown} {ReferenceEquals(stock, snapshot.Stock)} {ReferenceEquals(v.Kind, thing.Kind)}";
                }
            }
            """;
        // the live implementation in the views' file and namespace
        var (output, _) = Run("using System; using System.Linq;\n" + Views + live.Replace("namespace Probe;", ""));
        Assert.Empty(Errors(output));
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var assembly = Assembly.Load(image.ToArray());
        var result = (string)assembly.GetType("Probe.Probe")!.GetMethod("Run")!.Invoke(null, null)!;
        Assert.Equal("42 hut Angry wood True 3 5 6 wood 9 8 010001000 True True True", result);
    }

    [Theory]
    [InlineData("int Count(int player);", "SADKRM001")]
    [InlineData("int this[int i] { get; }", "SADKRM001")]
    [InlineData("int Speed { get; set; }", "SADKRM002")]
    [InlineData("event System.Action Changed;", "SADKRM002")]
    [InlineData("System.Collections.Generic.List<int> Live { get; }", "SADKRM003")]
    [InlineData("int[] Array { get; }", "SADKRM003")]
    [InlineData("System.Collections.Generic.IReadOnlyList<System.Text.StringBuilder> Builders { get; }", "SADKRM003")]
    [InlineData("int Count2([PublishedOver(\"Nope\")] int player);", "SADKRM005")]
    public void WhatCannotBeCopiedIsReported(string member, string id)
    {
        var (_, diagnostics) = Run($$"""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            [Published] public interface IOddView { {{member}} }
            """);
        Assert.Contains(diagnostics, d => d.Id == id && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void PublishedMarksOnlyAnInterface()
    {
        var (_, diagnostics) = Run("""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            #pragma warning disable CS0592
            [Published] public class NotAView { }
            """);
        Assert.Contains(diagnostics, d => d.Id == "SADKRM004");
    }

    [Fact]
    public void AMemberTheSnapshotsPartialImplementsIsNotReported()
    {
        var (output, diagnostics) = Run("""
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            [Published] public interface IRouteView { int Length { get; } int CostTo(int x, int y); }
            public sealed partial class RouteViewSnapshot
            {
                int origin;
                public int CostTo(int x, int y) { CheckFrame(); return origin + x + y; }
                partial void CopyMore(IRouteView live) => origin = live.CostTo(0, 0);
            }
            """);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(Errors(output));
    }
}
