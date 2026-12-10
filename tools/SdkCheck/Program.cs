using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;

// SdkCheck <project.csproj> [--expect=ID,ID] [--reference=Name,Name] [--doc=Namespace.Type,...] [-p:Name=Value ...]
//
// Opens the project as the editor's language server does (MSBuildWorkspace: a design-time build in Roslyn's build
// host, then the compilation with the project's source generators and analyzers) and prints what the editor would
// know: the references it resolved, the analyzers, every warning and error, and the description the editor shows for
// each type named with --doc (from source, or from the documentation file next to a referenced dll). Exit 0 when the
// errors are exactly the expected ids (none by default), every named reference is there and every named type has a
// description; 1 otherwise.

var project = args.FirstOrDefault(a => !a.StartsWith('-')) ?? throw new ArgumentException("usage: SdkCheck <project.csproj> [--expect=ID,..] [--reference=Name,..] [-p:Name=Value]");
string[] List(string prefix) => args.Where(a => a.StartsWith(prefix)).SelectMany(a => a[prefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries)).ToArray();
var expected = List("--expect=").ToHashSet(StringComparer.Ordinal);
var references = List("--reference=");
var documented = List("--doc=");
var properties = args.Where(a => a.StartsWith("-p:")).Select(a => a[3..].Split('=', 2)).ToDictionary(kv => kv[0], kv => kv.Length > 1 ? kv[1] : "");

using var workspace = MSBuildWorkspace.Create(properties);
var loadProblems = new List<string>();
using var _ = workspace.RegisterWorkspaceFailedHandler(e => loadProblems.Add($"{e.Diagnostic.Kind}: {e.Diagnostic.Message}"));
var p = await workspace.OpenProjectAsync(Path.GetFullPath(project));
foreach (var problem in loadProblems) Console.WriteLine($"load: {problem}");

var referenceNames = p.MetadataReferences.Select(r => Path.GetFileNameWithoutExtension(r.Display ?? "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
// project references (the source repository) count as references of their assembly name
foreach (var pr in p.ProjectReferences)
    if (workspace.CurrentSolution.GetProject(pr.ProjectId) is { } other) referenceNames.Add(other.AssemblyName);
Console.WriteLine($"references: {string.Join(", ", referenceNames.Where(n => !n.StartsWith("System") && !n.StartsWith("Microsoft") && n is not "mscorlib" and not "netstandard").Order())}");
var analyzers = p.AnalyzerReferences.SelectMany(r => r.GetAnalyzers(p.Language)).ToImmutableArray();
Console.WriteLine($"analyzers: {string.Join(", ", p.AnalyzerReferences.Select(r => Path.GetFileNameWithoutExtension(r.Display ?? r.FullPath ?? "?")).Distinct().Order())} ({analyzers.Length} analyzers)");

var compilation = await p.GetCompilationAsync() ?? throw new InvalidOperationException("no compilation");
var diagnostics = compilation.GetDiagnostics().ToList();
if (!analyzers.IsEmpty)
    diagnostics.AddRange(await compilation.WithAnalyzers(analyzers, p.AnalyzerOptions).GetAnalyzerDiagnosticsAsync());
var shown = diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Distinct().OrderBy(d => d.Location.SourceSpan.Start).ToList();
foreach (var d in shown)
{
    var line = d.Location.GetLineSpan();
    Console.WriteLine($"{d.Severity.ToString().ToLowerInvariant()} {d.Id} {Path.GetFileName(line.Path)}({line.StartLinePosition.Line + 1}): {d.GetMessage()}");
}

var undocumented = new List<string>();
foreach (var name in documented)
{
    var summary = compilation.GetTypeByMetadataName(name) is { } type ? Summary(type.GetDocumentationCommentXml()) : null;
    if (string.IsNullOrEmpty(summary)) undocumented.Add(name);
    Console.WriteLine($"doc {name}: {(string.IsNullOrEmpty(summary) ? "(none)" : summary.Length > 90 ? summary[..90] + "…" : summary)}");
}

var errors = shown.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
var missing = references.Where(r => !referenceNames.Contains(r)).ToList();
bool ok = errors.SetEquals(expected) && missing.Count == 0 && undocumented.Count == 0 && loadProblems.All(l => !l.StartsWith("Failure"));
if (undocumented.Count > 0) Console.WriteLine($"no description: {string.Join(", ", undocumented)}");
if (missing.Count > 0) Console.WriteLine($"missing references: {string.Join(", ", missing)}");
if (!errors.SetEquals(expected))
    Console.WriteLine($"errors {(errors.Count == 0 ? "none" : string.Join(", ", errors.Order()))}, expected {(expected.Count == 0 ? "none" : string.Join(", ", expected.Order()))}");
Console.WriteLine(ok ? "ok" : "FAILED");
return ok ? 0 : 1;

// the text of a documentation comment's summary, on one line; null when there is none (a local function of the top-level
// statements, which takes no doc comment)
static string? Summary(string? xml)
{
    if (string.IsNullOrWhiteSpace(xml)) return null;
    try
    {
        var summary = System.Xml.Linq.XElement.Parse(xml).Element("summary");
        return summary is null ? null : string.Join(' ', summary.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
    catch (System.Xml.XmlException) { return null; }
}
