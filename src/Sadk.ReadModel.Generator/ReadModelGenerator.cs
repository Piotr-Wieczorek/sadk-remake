using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Sadk.ReadModel.Generator;

/// <summary>
/// The read model's source generator (docs/remake/sim-boundary.md §4.4): for every struct marked
/// <c>Sadk.Engine.Simulation.ReadModel.StreamAttribute</c> it writes the struct's stream members (<c>IStreamValues&lt;T&gt;</c>)
/// and its change event (docs/remake/mod-api.md §5.3; <see cref="StreamWriter"/>), and reports what is no stream
/// (<see cref="ReadModelDiagnostics"/>).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReadModelGenerator : IIncrementalGenerator
{
    public const string Namespace = "Sadk.Engine.Simulation.ReadModel";
    public const string SharedAttribute = Namespace + ".SharedWithFramesAttribute";
    public const string StreamAttribute = Namespace + ".StreamAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var streams = context.SyntaxProvider.ForAttributeWithMetadataName(StreamAttribute,
            static (node, _) => node is TypeDeclarationSyntax,
            static (ctx, ct) => StreamWriter.Write((INamedTypeSymbol)ctx.TargetSymbol, ctx.Attributes[0], ct));
        context.RegisterSourceOutput(streams, static (spc, output) => output.Emit(spc));
    }
}

/// <summary>
/// The diagnostics of the read model's generator.
/// </summary>
public static class ReadModelDiagnostics
{
    const string Category = "ReadModel";

    public static readonly DiagnosticDescriptor NotAStream = new("SADKRM201", "[Stream] on a type that is not a readonly partial struct",
        "{0}: [Stream] marks a readonly partial struct (a readonly partial record struct), not generic, declared in a namespace and not nested in a type (docs/remake/mod-api.md §5.3)",
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor StreamUnnamed = new("SADKRM202", "A stream without its name or kind",
        "{0}: [Stream] needs {1} (the stream's name, unique in the match, and Kind, the entity kind it follows: settler, building, ship, a mod's) (docs/remake/mod-api.md §5.3)",
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor StreamBadName = new("SADKRM203", "A stream's event or parameter name is no identifier",
        "{0}: the stream's {1} \"{2}\" is no C# identifier the event can carry (docs/remake/mod-api.md §5.3)",
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor StreamBadStart = new("SADKRM204", "A stream's start names no static member of its values",
        "{0}: Start = \"{1}\" names no static property or field of type {0} (docs/remake/mod-api.md §5.3)",
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor StreamUnshareable = new("SADKRM205", "A stream's member would share a live object",
        "{0}.{1} is of type {2}, which the main thread's store cannot hold: {3} (docs/remake/mod-api.md §5.3)",
        Category, DiagnosticSeverity.Error, true);
}

/// <summary>
/// What the generator emits for one type: a source file (none when the type is no stream) and its diagnostics. Compared by
/// value, so an unchanged type is not emitted again.
/// </summary>
sealed class GeneratorOutput : IEquatable<GeneratorOutput>
{
    public GeneratorOutput(string hint, string? source, ImmutableArray<Diagnostic> diagnostics)
    {
        Hint = hint;
        Source = source;
        Diagnostics = diagnostics;
    }

    public string Hint { get; }
    public string? Source { get; }
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    public void Emit(SourceProductionContext context)
    {
        foreach (var d in Diagnostics) context.ReportDiagnostic(d);
        if (Source is not null) context.AddSource(Hint, SourceText.From(Source, Encoding.UTF8));
    }

    public bool Equals(GeneratorOutput? other) => other is not null && Hint == other.Hint && Source == other.Source
        && Diagnostics.Select(d => d.ToString()).SequenceEqual(other.Diagnostics.Select(d => d.ToString()));

    public override bool Equals(object? obj) => Equals(obj as GeneratorOutput);

    public override int GetHashCode() => (Hint.GetHashCode() * 31) ^ (Source?.GetHashCode() ?? 0);
}
