using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

/// <summary>
/// One project's line in the report: how much was read and how much of it did not bind.
/// </summary>
/// <param name="Name">the project</param>
/// <param name="Role">what it is to the audit</param>
/// <param name="Files">its source files</param>
/// <param name="Errors">its compile errors (members of source generators, which do not run, among them): places whose
/// symbols the audit could not see</param>
public sealed record ProjectSummary(string Name, ProjectRole Role, int Files, int Errors);

/// <summary>
/// The audit's result.
/// </summary>
/// <param name="Projects">the projects read</param>
/// <param name="Findings">every finding, ordered by category, area, file and line</param>
public sealed record AuditResult(IReadOnlyList<ProjectSummary> Projects, IReadOnlyList<Finding> Findings);

/// <summary>
/// The accessibility audit (docs/remake/mods.md §14.4): where the base game (core.game's simulation and
/// client, the main menu, the engine's Godot side) does something a mod could not. It reads the semantic models of the
/// audited projects (<see cref="ProjectRole.BaseGame"/>), the <c>[ModApi]</c> marks of every project and what the
/// repository's mods call, and reports seven categories (<see cref="Category"/>). Categories 1, 2, 4, 6 and 7 are
/// complete over the code the compiler binds; 3 and 5 are heuristics, each finding tagged with its rule.
/// <para>
/// A "system" or "area" is a project's first folder (<c>Simulation/Navy</c>, <c>Client/Hud</c>); a file at a project's
/// root belongs to the project's own area (<c>Simulation</c>). A partial class spread over folders has a part in each.
/// </para>
/// </summary>
public sealed partial class Audit
{
    /// <summary>
    /// A citation of the original (<c>S 0055fd00</c>).
    /// </summary>
    static readonly Regex Citation = new(@"\bS (?:0x)?[0-9a-fA-F]{6,8}\b", RegexOptions.Compiled);

    /// <summary>
    /// A project's short name in areas: its name without the <c>Sadk.</c> prefix (<c>Sadk.Simulation</c>: <c>Simulation</c>).
    /// </summary>
    static string ShortName(string project) => project.StartsWith("Sadk.", StringComparison.Ordinal) ? project["Sadk.".Length..] : project;

    readonly AuditWorkspace ws;

    /// <summary>
    /// Per source file: its project and its area.
    /// </summary>
    readonly Dictionary<string, (AuditProject Project, string Area, string File)> files = new(StringComparer.Ordinal);

    readonly ConcurrentBag<Finding> findings = [];

    Audit(AuditWorkspace ws)
    {
        this.ws = ws;
        foreach (var p in ws.Projects)
        {
            var dir = Path.Combine(ws.Root, p.RelativeDirectory);
            foreach (var t in p.SourceTrees)
            {
                var rel = Path.GetRelativePath(dir, t.FilePath).Replace('\\', '/');
                string area;
                if (p.Role == ProjectRole.Mod)
                {
                    area = p.Name;
                }
                else
                {
                    var name = ShortName(p.Name);
                    area = rel.Contains('/') ? $"{name}/{rel[..rel.IndexOf('/')]}" : name;
                }
                files[t.FilePath] = (p, area, ws.Relative(t.FilePath));
            }
            // what the read model's generator wrote: a place in the project's own area (never walked for findings)
            foreach (var t in p.Compilation.SyntaxTrees.Where(t => !Path.IsPathRooted(t.FilePath)))
                files[t.FilePath] = (p, p.Role == ProjectRole.Mod ? p.Name : ShortName(p.Name), $"{p.RelativeDirectory}/(generated)/{Path.GetFileName(t.FilePath)}");
        }
    }

    /// <summary>
    /// Runs the audit over a loaded workspace.
    /// </summary>
    public static AuditResult Run(AuditWorkspace ws)
    {
        var audit = new Audit(ws);
        return audit.Execute();
    }

    AuditResult Execute()
    {
        var work = new List<(AuditProject Project, SyntaxTree Tree)>();
        foreach (var p in ws.Projects)
        {
            work.AddRange(p.SourceTrees.Select(t => (p, t)));
        }
        var errors = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, item =>
        {
            var model = item.Project.Compilation.GetSemanticModel(item.Tree);
            var tree = new TreeContext(this, item.Project, item.Tree, model);
            switch (item.Project.Role)
            {
                case ProjectRole.BaseGame:
                    errors.AddOrUpdate(item.Project.Name, _ => tree.ErrorCount(), (_, n) => n + tree.ErrorCount());
                    WalkBaseGame(tree);
                    break;
                case ProjectRole.Mod:
                    errors.AddOrUpdate(item.Project.Name, _ => tree.ErrorCount(), (_, n) => n + tree.ErrorCount());
                    WalkMod(tree);
                    break;
                default:
                    WalkEvents(tree);
                    break;
            }
        });
        Declarations();
        FinishStaticRules();
        FinishEvents();
        var projects = ws.Projects.Select(p => new ProjectSummary(p.Name, p.Role, p.SourceTrees.Count(),
                                                                  errors.GetValueOrDefault(p.Name, -1))).ToList();
        var ordered = findings.OrderBy(f => f.Category).ThenBy(f => f.Area, StringComparer.Ordinal)
                              .ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line)
                              .ThenBy(f => f.Rule, StringComparer.Ordinal).ThenBy(f => f.Subject, StringComparer.Ordinal)
                              .ThenBy(f => f.Container, StringComparer.Ordinal).ThenBy(f => f.Reason, StringComparer.Ordinal)
                              .ToList();
        return new AuditResult(projects, ordered);
    }

    /// <summary>
    /// One source file under analysis.
    /// </summary>
    sealed class TreeContext(Audit audit, AuditProject project, SyntaxTree tree, SemanticModel model)
    {
        public Audit Audit { get; } = audit;
        public AuditProject Project { get; } = project;
        public SyntaxTree Tree { get; } = tree;
        public SemanticModel Model { get; } = model;
        public string Area { get; } = audit.files[tree.FilePath].Area;
        public string File { get; } = audit.files[tree.FilePath].File;

        /// <summary>
        /// Nodes a switch or an if/else-if chain already reported, so their comparisons are not reported again.
        /// </summary>
        public HashSet<SyntaxNode> Consumed { get; } = [];

        public int ErrorCount() => Model.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);

        public int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        /// <summary>
        /// The type and member that hold <paramref name="node"/>.
        /// </summary>
        public string Container(SyntaxNode node)
        {
            var symbol = Model.GetEnclosingSymbol(node.SpanStart);
            while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } m) symbol = m.ContainingSymbol;
            return symbol is null ? "" : Audit.Name(symbol);
        }

        public void Add(Category category, string rule, SyntaxNode at, string subject, string subjectArea, string reason, string need) =>
            Audit.findings.Add(new Finding(category, rule, Area, File, Line(at), Container(at), subject, subjectArea, reason, need));
    }

    /// <summary>
    /// The area of a symbol's (first) declaration, or null when it is not in the repository's sources.
    /// </summary>
    string? AreaOf(ISymbol symbol)
    {
        var loc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return loc is not null && files.TryGetValue(loc.SourceTree!.FilePath, out var f) ? f.Area : null;
    }

    /// <summary>
    /// The project of a symbol's (first) declaration, or null when it is not in the repository's sources.
    /// </summary>
    AuditProject? ProjectOf(ISymbol symbol)
    {
        var loc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return loc is not null && files.TryGetValue(loc.SourceTree!.FilePath, out var f) ? f.Project : null;
    }

    /// <summary>
    /// <c>file:line</c> of a symbol's first declaration.
    /// </summary>
    (string File, int Line, string Area) Place(ISymbol symbol)
    {
        // a repository file before a generated part (a change stream's members and event)
        var sources = symbol.Locations.Where(l => l.IsInSource).OrderBy(l => Path.IsPathRooted(l.SourceTree!.FilePath) ? 0 : 1).ToList();
        // a partial type: the part in the file named after it
        var loc = sources.FirstOrDefault(l => symbol is INamedTypeSymbol && Path.GetFileNameWithoutExtension(l.SourceTree!.FilePath) == symbol.Name)
                  ?? sources.First();
        var f = files[loc.SourceTree!.FilePath];
        return (f.File, loc.GetLineSpan().StartLinePosition.Line + 1, f.Area);
    }

    static readonly SymbolDisplayFormat NameFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <summary>
    /// A symbol's name with its containing types (<c>SeaRoutes.CanPlayerAssignShip</c>, <c>Building.ctor</c>).
    /// </summary>
    string Name(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctor)
        {
            return ctor.ContainingType.ToDisplayString(NameFormat) + ".ctor";
        }
        if (symbol is IMethodSymbol { AssociatedSymbol: { } associated }) symbol = associated;
        return symbol.ToDisplayString(NameFormat);
    }

    /// <summary>
    /// The most restrictive accessibility along a symbol and its containing types.
    /// </summary>
    static Accessibility Effective(ISymbol symbol)
    {
        var result = Accessibility.Public;
        for (var s = symbol; s is not null and not INamespaceSymbol; s = s.ContainingSymbol)
        {
            var a = s.DeclaredAccessibility;
            if (a == Accessibility.NotApplicable) continue;
            result = Combine(result, a);
        }
        return result;
    }

    static Accessibility Combine(Accessibility a, Accessibility b)
    {
        if (a == Accessibility.Public) return b;
        if (b == Accessibility.Public) return a;
        if (a == Accessibility.Private || b == Accessibility.Private) return Accessibility.Private;
        if (a == b) return a;
        if (a == Accessibility.ProtectedOrInternal) return b;
        if (b == Accessibility.ProtectedOrInternal) return a;
        return Accessibility.ProtectedAndInternal;
    }

    static string Keyword(Accessibility a) => a switch
    {
        Accessibility.Private => "private",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "public",
    };

    /// <summary>
    /// The citation of the original in a node's own text and its leading comments (its doc comment included), or null.
    /// </summary>
    static string? CitationOf(SyntaxNode node)
    {
        var m = Citation.Match(node.ToFullString());
        return m.Success ? m.Value : null;
    }

    /// <summary>
    /// The citation on the line of <paramref name="node"/> or in the comments above its statement, or null.
    /// </summary>
    static string? CitationNear(SyntaxNode node)
    {
        var text = node.SyntaxTree.GetText();
        var line = text.Lines.GetLineFromPosition(node.SpanStart);
        var m = Citation.Match(line.ToString());
        if (m.Success) return m.Value;
        var holder = node.FirstAncestorOrSelf<SyntaxNode>(n => n is StatementSyntax or MemberDeclarationSyntax);
        if (holder is null) return null;
        m = Citation.Match(holder.GetLeadingTrivia().ToFullString());
        return m.Success ? m.Value : null;
    }

    /// <summary>
    /// <paramref name="symbol"/> reduced to what it was declared as: the extension method's static form, the generic
    /// definition.
    /// </summary>
    static ISymbol Normalize(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced }) symbol = reduced;
        return symbol.OriginalDefinition;
    }

    /// <summary>
    /// The text of <paramref name="node"/> on one line, at most <paramref name="max"/> characters.
    /// </summary>
    static string Short(SyntaxNode node, int max = 80)
    {
        var s = Regex.Replace(node.ToString(), @"\s+", " ");
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
