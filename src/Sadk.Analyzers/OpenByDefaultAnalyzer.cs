using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Sadk.Analyzers;

/// <summary>
/// Open by default, closed by reason (docs/remake/mods.md §15 item 3, mod-api api-3; the maintainer's decision of
/// 2026-12-17: port pieces are open by default, the analyzer an error). A method that cites the original (an
/// <c>S &lt;address&gt;</c> in its doc comment, its comments or its body) is a port; a mod must be able to reach it. It is
/// open when a mod can see it (public, or protected, in types a mod can see: the rule of <c>ModApiSurface</c>), when it is a
/// <c>[Port]</c> piece, or when its doc comment closes it with a reason: <c>[decision: closed — &lt;reason&gt;]</c>
/// (mod-surface.md P12's tag; for example <c>[decision: closed — hot path, one call per settler per tick]</c>). Any other is
/// the error <see cref="ClosedId"/>.
/// <para>
/// The ports that were closed when the rule came are listed by documentation id in the project's additional file
/// <c>OpenByDefault.suppressions.txt</c>, so the build stays green while the sweep opens them; a listed method that is open
/// now, or that no longer exists, is the warning <see cref="StaleId"/>, so the list only shrinks.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OpenByDefaultAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// A ported method a mod cannot reach, without a reason.
    /// </summary>
    public const string ClosedId = "SADK1001";

    /// <summary>
    /// A line of the suppression file that names no closed port any more.
    /// </summary>
    public const string StaleId = "SADK1002";

    /// <summary>
    /// The additional file that lists the closed ports the build accepts, one documentation id per line.
    /// </summary>
    public const string SuppressionFile = "OpenByDefault.suppressions.txt";

    static readonly DiagnosticDescriptor Closed = new(ClosedId,
        "A ported method is closed without a reason",
        "{0} ports the original ({1}) but a mod cannot reach it: make it public, make it a [Port] piece, or close it in its doc comment with [decision: closed — <reason>]",
        "Sadk.OpenByDefault", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Every ported rule is reachable by a mod unless it is closed on purpose, with the reason written down (docs/remake/mods.md §15).");

    static readonly DiagnosticDescriptor Stale = new(StaleId,
        "A suppressed closed port is open now or gone",
        "{0} is listed in " + SuppressionFile + " but is no closed port any more: remove its line",
        "Sadk.OpenByDefault", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>
    /// A citation of the original, as the accessibility audit reads it (<c>S 0055fd00</c>).
    /// </summary>
    static readonly Regex Citation = new(@"\bS (?:0x)?[0-9a-fA-F]{6,8}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The reason a port stays closed (mod-surface.md P12).
    /// </summary>
    static readonly Regex ClosedReason = new(@"\[decision: closed — [^\]\s][^\]]*\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Closed, Stale);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            // a project that has the analyzers for another of their rules (a mod's, for SADK1003) and does not set
            // SadkOpenByDefault is not checked
            if (start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.SadkOpenByDefault", out var on)
                && !string.Equals(on, "true", StringComparison.OrdinalIgnoreCase)) return;
            var suppressed = Suppressions(start.Options.AdditionalFiles, start.CancellationToken);
            var used = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            start.RegisterSymbolAction(symbol => Check(symbol, suppressed, used), SymbolKind.Method);
            start.RegisterCompilationEndAction(end =>
            {
                foreach (var id in suppressed.Where(id => !used.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal))
                    end.ReportDiagnostic(Diagnostic.Create(Stale, Location.None, id));
            });
        });
    }

    static HashSet<string> Suppressions(ImmutableArray<AdditionalText> files, System.Threading.CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files.Where(f => string.Equals(Path.GetFileName(f.Path), SuppressionFile, StringComparison.OrdinalIgnoreCase)))
        {
            if (file.GetText(ct) is not { } text) continue;
            foreach (var line in text.Lines)
            {
                var s = line.ToString().Trim();
                if (s.Length > 0 && s[0] != '#') ids.Add(s);
            }
        }
        return ids;
    }

    static void Check(SymbolAnalysisContext context, HashSet<string> suppressed, ConcurrentDictionary<string, byte> used)
    {
        if (context.Symbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary, IsImplicitlyDeclared: false } method) return;
        if (Visible(method)) return;
        if (method.GetAttributes().Any(a => a.AttributeClass?.Name == "PortAttribute")) return;
        string? citation = null;
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var node = reference.GetSyntax(context.CancellationToken);
            if (ClosedReason.IsMatch(node.GetLeadingTrivia().ToFullString())) return;
            citation ??= Citation.Match(node.ToFullString()) is { Success: true } m ? m.Value : null;
        }
        if (citation is null) return;
        var id = method.GetDocumentationCommentId();
        if (id is not null && suppressed.Contains(id))
        {
            used.TryAdd(id, 0);
            return;
        }
        context.ReportDiagnostic(Diagnostic.Create(Closed, method.Locations.FirstOrDefault(), id ?? method.Name, citation));
    }

    /// <summary>
    /// Whether a mod can see <paramref name="symbol"/>: it and every type it is declared in public, protected or protected
    /// internal (the rule of <c>Sadk.Engine.Mods.ModApiSurface</c>).
    /// </summary>
    static bool Visible(ISymbol symbol)
    {
        for (ISymbol? s = symbol; s is not null && s is not INamespaceSymbol; s = s.ContainingSymbol)
            if (s.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        return true;
    }
}
