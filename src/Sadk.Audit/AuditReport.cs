using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sadk.Audit;

/// <summary>
/// The audit's result as JSON (every finding) or Markdown (per area and category; the numerous heuristic values counted
/// per file).
/// </summary>
public static class AuditReport
{
    /// <summary>
    /// The area that has to change for a finding: the callee's for a cross-system call and for an unmarked member, the
    /// event's for an event, the place's for the rest.
    /// </summary>
    public static string Owner(Finding f) =>
        f.Category is Category.CrossSystemCall or Category.UnmarkedSurface or Category.Events && f.SubjectArea.Length > 0 ? f.SubjectArea : f.Area;

    /// <summary>
    /// The categories' headings.
    /// </summary>
    public static string Title(Category c) => c switch
    {
        Category.CrossSystemCall => "1 Cross-system non-public calls",
        Category.ClosedDispatch => "2 Closed dispatch",
        Category.ExtensionPoint => "3 Sealed and static extension points",
        Category.EntityState => "4 State a mod cannot set",
        Category.FixedLimit => "5 Fixed limits",
        Category.UnmarkedSurface => "6 Unmarked surface used by mods",
        Category.Events => "7 Events",
        _ => c.ToString(),
    };

    /// <summary>
    /// The rules whose findings the Markdown report counts per file instead of listing them.
    /// </summary>
    static readonly HashSet<string> CountedRules = new(StringComparer.Ordinal) { "value", "value-cited" };

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Every finding, with the projects read.
    /// </summary>
    public static string Json(AuditResult result) => JsonSerializer.Serialize(new
    {
        projects = result.Projects,
        findings = result.Findings.Select(f => new
        {
            f.Category, f.Rule, owner = Owner(f), f.Area, f.File, f.Line, f.Container, f.Subject, f.SubjectArea, f.Reason, f.Need,
        }),
    }, JsonOptions);

    /// <summary>
    /// The report per owning area (<see cref="Owner"/>), then per category, grouped by subject.
    /// </summary>
    public static string Markdown(AuditResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Accessibility audit");
        sb.AppendLine();
        sb.AppendLine("Where the base game does something a mod could not (`Sadk.Headless audit`, sadk-resurrected docs/remake/mods.md §14.4).");
        sb.AppendLine("Categories 3 and 5 are heuristics: each finding names its rule. Values in game logic (rules `value`, `value-cited`) are");
        sb.AppendLine("counted per file here and listed in the JSON report.");
        sb.AppendLine();
        sb.AppendLine("| Project | Role | Files | Compile errors (unbound places) |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var p in result.Projects) sb.AppendLine($"| {p.Name} | {p.Role} | {p.Files} | {(p.Errors < 0 ? "not audited" : p.Errors.ToString())} |");
        sb.AppendLine();

        var categories = Enum.GetValues<Category>();
        var byOwner = result.Findings.GroupBy(Owner).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        sb.AppendLine("| Area | " + string.Join(" | ", categories.Select(c => ((int)c).ToString())) + " |");
        sb.AppendLine("|---|" + string.Concat(categories.Select(_ => "---|")));
        foreach (var g in byOwner)
        {
            sb.AppendLine($"| {g.Key} | " + string.Join(" | ", categories.Select(c => g.Count(f => f.Category == c).ToString())) + " |");
        }
        sb.AppendLine();
        sb.AppendLine("Category columns: " + string.Join("; ", categories.Select(Title)) + ".");
        sb.AppendLine();

        foreach (var area in byOwner)
        {
            sb.AppendLine($"## {area.Key}");
            sb.AppendLine();
            foreach (var cat in area.GroupBy(f => f.Category).OrderBy(g => g.Key))
            {
                sb.AppendLine($"### {Title(cat.Key)}");
                sb.AppendLine();
                if (cat.Key == Category.Events)
                {
                    Events(sb, cat.ToList());
                    continue;
                }
                var listed = cat.Where(f => !CountedRules.Contains(f.Rule)).ToList();
                foreach (var subject in listed.GroupBy(f => (f.Subject, f.Need)).OrderBy(g => g.Key.Subject, StringComparer.Ordinal))
                {
                    var items = subject.ToList();
                    if (items.Count == 1)
                    {
                        var f = items[0];
                        sb.AppendLine($"- `{f.Subject}` [{f.Rule}] {f.Reason} — {Site(f)}. Needs: {f.Need}");
                        continue;
                    }
                    var rules = string.Join(", ", items.Select(f => f.Rule).Distinct().Order(StringComparer.Ordinal));
                    sb.AppendLine($"- `{subject.Key.Subject}` [{rules}] {items.Count} places. Needs: {subject.Key.Need}");
                    foreach (var f in items) sb.AppendLine($"  - {Site(f)}: {f.Reason}");
                }
                var counted = cat.Where(f => CountedRules.Contains(f.Rule)).ToList();
                if (counted.Count > 0)
                {
                    sb.AppendLine($"- values in game logic ({counted.Count}; see the JSON report): " +
                                  string.Join(", ", counted.GroupBy(f => f.File).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                                                           .Select(g => $"{Path.GetFileName(g.Key)} {g.Count()}")));
                }
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    static string Site(Finding f) => $"{f.File}:{f.Line}{(f.Container.Length > 0 ? $" ({f.Container})" : "")}";

    static void Events(StringBuilder sb, List<Finding> findings)
    {
        sb.AppendLine("| Event | Created at | Handled by |");
        sb.AppendLine("|---|---|---|");
        foreach (var e in findings.Where(f => f.Rule is "event" or "never-created").OrderBy(f => f.Subject, StringComparer.Ordinal))
        {
            var created = findings.Where(f => f.Subject == e.Subject && f.Rule is "emit" or "create")
                                  .Select(f => $"{f.Container} ({Path.GetFileName(f.File)}:{f.Line}){(f.Rule == "create" ? " *created*" : "")}");
            var handled = findings.Where(f => f.Subject == e.Subject && f.Rule == "handler").Select(f => $"{f.Container} ({Path.GetFileName(f.File)}:{f.Line})");
            sb.AppendLine($"| `{e.Subject}` ({Path.GetFileName(e.File)}:{e.Line}) | {Join(created, "never")} | {Join(handled, "—")} |");
        }
        sb.AppendLine();
    }

    static string Join(IEnumerable<string> items, string empty)
    {
        var list = items.ToList();
        return list.Count == 0 ? empty : string.Join("<br>", list);
    }
}
