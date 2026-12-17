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
/// The read model's source generator (docs/remake/sim-boundary.md §4.4): for every interface marked
/// <c>Sadk.Engine.Simulation.ReadModel.PublishedAttribute</c> it writes, in the interface's namespace, a snapshot class
/// (<c>FooViewSnapshot</c> for <c>IFooView</c>: a <c>FrameSnapshot</c> that implements the interface, with
/// <c>CopyFrom(IFooView live)</c>) and, unless the attribute says otherwise, a publisher (<c>FooViewPublisher</c>, marked
/// <c>[ViewPublisher]</c>). Members it cannot copy are reported (<see cref="ReadModelDiagnostics"/>) unless the snapshot's own
/// partial class implements them.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReadModelGenerator : IIncrementalGenerator
{
    public const string Namespace = "Sadk.Engine.Simulation.ReadModel";
    public const string PublishedAttribute = Namespace + ".PublishedAttribute";
    public const string PublishedOverAttribute = Namespace + ".PublishedOverAttribute";
    public const string SharedAttribute = Namespace + ".SharedWithFramesAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var outputs = context.SyntaxProvider.ForAttributeWithMetadataName(PublishedAttribute,
            static (node, _) => node is TypeDeclarationSyntax,
            static (ctx, ct) => SnapshotWriter.Write((INamedTypeSymbol)ctx.TargetSymbol, ctx.Attributes[0], ctx.SemanticModel.Compilation, ct));
        context.RegisterSourceOutput(outputs, static (spc, output) => output.Emit(spc));
    }
}

/// <summary>
/// The diagnostics of the read model's generator.
/// </summary>
public static class ReadModelDiagnostics
{
    const string Category = "ReadModel";
    const string Help = " (docs/remake/sim-boundary.md §4.4)";

    public static readonly DiagnosticDescriptor Parameterised = new("SADKRM001", "A published view's member takes parameters",
        "{0}.{1} takes parameters, which a snapshot cannot answer: mark each int parameter [PublishedOver(nameof(Count))], implement it in the partial class {2} (copying what it needs in CopyMore), or ask it as an IWorldQuery" + Help,
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor Writable = new("SADKRM002", "A published view's member is not read-only",
        "{0}.{1} is {2}: a view is read-only; take it out of the view or implement it in the partial class {3}" + Help,
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor Uncopyable = new("SADKRM003", "A published view's member cannot be copied",
        "{0}.{1} is of type {2}, which a frame cannot hold: {3}; or implement it in the partial class {4}" + Help,
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor NotAView = new("SADKRM004", "[Published] on a type that is not a plain view interface",
        "{0}: [Published] marks a non-generic interface declared in a namespace, not nested in a type" + Help,
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor BadRange = new("SADKRM005", "[PublishedOver] names no int property",
        "{0}.{1}: the parameter {2} is published over \"{3}\", which is no int property of {0} or its base interfaces" + Help,
        Category, DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor Enumerated = new("SADKRM101", "A published view's list is walked with an enumerator object",
        "{0}.{1} is an {2}: the publication and every caller walk it with an enumerator object; declare it ViewList<T> (or IReadOnlyList<T>) so it is read by index" + Help,
        Category, DiagnosticSeverity.Info, true);

    public static readonly DiagnosticDescriptor DefaultBody = new("SADKRM102", "A published view's method keeps the interface's body",
        "{0}.{1} has a body in the interface: the snapshot runs that body over its copied members, not the live view's override" + Help,
        Category, DiagnosticSeverity.Info, true);
}

/// <summary>
/// What the generator emits for one interface: a source file (none when the interface is no view) and its diagnostics. Compared
/// by value, so an unchanged interface is not emitted again.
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
