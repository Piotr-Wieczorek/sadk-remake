using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Sadk.Analyzers;

namespace Sadk.Tests.Repository;

/// <summary>
/// The open-by-default analyzer (<see cref="OpenByDefaultAnalyzer"/>, docs/remake/mods.md §15) on small sources through
/// Roslyn's analyzer driver: a method that cites the original and that a mod cannot see is the error SADK1001, unless it is a
/// <c>[Port]</c> piece, its doc comment closes it with a reason, or the suppression file lists it; a listed method that is open
/// now or gone is the warning SADK1002. The repository's own build runs it over core.game (<c>SadkOpenByDefault</c>).
/// </summary>
public sealed class OpenByDefaultAnalyzerTests
{
    static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    // the analyzer's diagnostics over one source, as "id: the documentation id or the method's name"
    static string[] Run(string source, string? suppressions = null)
    {
        var compilation = CSharpCompilation.Create("Probe", new[] { CSharpSyntaxTree.ParseText(source) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var files = suppressions is null ? ImmutableArray<AdditionalText>.Empty
            : ImmutableArray.Create<AdditionalText>(new Text(Path.Combine("src", "Sadk.Analyzers", OpenByDefaultAnalyzer.SuppressionFile), suppressions));
        var diagnostics = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new OpenByDefaultAnalyzer()),
                new AnalyzerOptions(files)).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        return diagnostics.Select(d => $"{d.Id}: {d.GetMessage().Split(' ')[0]}").OrderBy(s => s, StringComparer.Ordinal).ToArray();
    }

    const string Ports = """
        namespace Probe;

        public class Village
        {
            /// <summary>The original's rule (<c>Village_Pick</c> S 0055fd00).</summary>
            public int Open() => 1;

            /// <summary>The original's rule (S 0055fd10).</summary>
            protected int Seen() => 2;

            /// <summary>The original's rule (S 0055fd20).</summary>
            int Hidden() => 3;

            // the original's loop (S 0055fd30)
            internal int InBody() => 4;

            /// <summary>
            /// The original's rule (S 0055fd40). [decision: closed — hot path, one call per settler per tick]
            /// </summary>
            int ClosedOnPurpose() => 5;

            /// <summary>The original's rule (S 0055fd50).</summary>
            [Port("village.pick", "S 0055fd50")]
            int APiece() => 6;

            /// <summary>No citation: a helper of the remake's own.</summary>
            int Helper() => 7;

            /// <summary>The original's rule (S 0055fd60).</summary>
            int Unused() => Hidden() + InBody() + ClosedOnPurpose() + APiece() + Helper();
        }

        internal sealed class Hidden
        {
            /// <summary>Public, in a type a mod cannot see (S 0055fd70).</summary>
            public int Run() => 8;
        }

        [System.AttributeUsage(System.AttributeTargets.Method)]
        public sealed class PortAttribute(string name, string address) : System.Attribute
        {
            public string Name { get; } = name;
            public string Address { get; } = address;
        }
        """;

    [Fact]
    public void APortAModCannotSeeIsAnErrorUnlessItIsAPieceOrClosedWithAReason()
    {
        Assert.Equal(new[]
        {
            "SADK1001: M:Probe.Hidden.Run",
            "SADK1001: M:Probe.Village.Hidden",
            "SADK1001: M:Probe.Village.InBody",
            "SADK1001: M:Probe.Village.Unused",
        }, Run(Ports));
    }

    [Fact]
    public void TheSuppressionFileAcceptsTheListedPortsAndOnlyShrinks()
    {
        // two of the closed ports listed, a comment, an open method and a method that does not exist
        var listed = """
            # the closed ports of today
            M:Probe.Village.Hidden
            M:Probe.Village.InBody
            M:Probe.Village.Open
            M:Probe.Village.Gone
            """;
        Assert.Equal(new[]
        {
            "SADK1001: M:Probe.Hidden.Run",
            "SADK1001: M:Probe.Village.Unused",
            "SADK1002: M:Probe.Village.Gone",
            "SADK1002: M:Probe.Village.Open",
        }, Run(Ports, listed));
    }

    [Fact]
    public void ACitationNeedsTheAddressShapeAndOnlyOrdinaryMethodsCount()
    {
        const string source = """
            namespace Probe;

            public class Other
            {
                /// <summary>A sum of 5 and 3 (not a citation), an S 12 (too short).</summary>
                int Sum() => 5 + 3;

                /// <summary>The original's constructor (S 00561230): constructors are not ports of their own.</summary>
                Other() { }

                /// <summary>The original's getter (S 00561240): accessors are not methods to open.</summary>
                int Value => Sum();

                public static Other Make() => new();
            }
            """;
        Assert.Empty(Run(source));
    }
}
