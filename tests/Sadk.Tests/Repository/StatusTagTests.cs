using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The status tags of the code comments (docs/development.md "Code"): an omission of the original's behaviour is a
/// <c>[TODO] S address</c>, never prose alone; a crash guard is a <c>[deviation: crash]</c>, not one of the wordings it
/// replaced; a decision note (<c>[decision: …]</c>, mod-surface.md P12) has one of its four forms. The scan reads whole-line
/// comments (<c>//</c>, <c>///</c>); a block is a run of such lines.
/// </summary>
public class StatusTagTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    /// <summary>
    /// The projects whose comments carry the original's citations.
    /// </summary>
    static readonly string[] Ported = ["src/Sadk.Simulation", "src/Sadk.Engine", "src/Sadk.Session"];

    /// <summary>
    /// Omission prose: "not built" (not "not yet built in", the construction's materials, nor "not built at a site", a
    /// ship), "not ported/implemented/wired", "not yet here", a parked mode switch, and "stub" unless it names the
    /// original's own empty function by its address before the clause ends.
    /// </summary>
    static readonly Regex Omission = new(
        @"\bnot (?:yet )?built\b(?! (?:in|at)\b)|\bnot (?:yet )?(?:ported|implemented|wired)\b|\bnot yet here\b"
        + @"|\b(?:no|waits for a|until a) mode switch\b|\bstub(?:s|bed)?\b(?![^.;]*\bS [0-9a-f]{8})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The crash-guard wordings the vocabulary replaced.
    /// </summary>
    static readonly Regex OldCrashGuardWording = new(
        @"refined deviation|\[refined:|deviations? \(refined",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static IEnumerable<string> Sources(string root, string folder) =>
        Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj"));

    /// <summary>
    /// The comment blocks of a file: the 1-based number of each line and its text without the comment marks.
    /// </summary>
    static IEnumerable<List<(int Line, string Text)>> CommentBlocks(string file)
    {
        var block = new List<(int, string)>();
        int n = 0;
        foreach (var raw in File.ReadLines(file))
        {
            n++;
            var line = raw.TrimStart();
            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                block.Add((n, line.TrimStart('/').Trim()));
                continue;
            }
            if (block.Count > 0) yield return block;
            block = new List<(int, string)>();
        }
        if (block.Count > 0) yield return block;
    }

    [Fact]
    public void OmissionsCarryATodo()
    {
        var root = Repo();
        var found = new List<string>();
        foreach (var folder in Ported)
            foreach (var file in Sources(root, folder))
                foreach (var block in CommentBlocks(file))
                {
                    // the block's lines joined, so that a clause wrapped over two lines is read whole
                    var text = string.Join(" ", block.Select(b => b.Text));
                    if (text.Contains("[TODO]", StringComparison.Ordinal)) continue;
                    foreach (Match m in Omission.Matches(text))
                        found.Add($"{Path.GetRelativePath(root, file)}:{LineOf(block, m.Index)}: \"{m.Value}\" without [TODO]");
                }
        Assert.True(found.Count == 0, "omission prose without a [TODO] S address:\n" + string.Join("\n", found));
    }

    [Fact]
    public void ACrashGuardIsADeviationMark()
    {
        var root = Repo();
        var found = new List<string>();
        foreach (var file in Sources(root, "src"))
            foreach (var block in CommentBlocks(file))
                foreach (var (line, text) in block)
                    if (OldCrashGuardWording.Match(text) is { Success: true } m)
                        found.Add($"{Path.GetRelativePath(root, file)}:{line}: \"{m.Value}\"");
        Assert.True(found.Count == 0,
            "a crash guard is a [deviation: crash] S address:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// A decision note (mod-surface.md P12, P13; the open-by-default analyzer reads the closed form): <c>[decision: rule
    /// &lt;name&gt;]</c>, <c>[decision: piece &lt;name.step&gt;]</c>, <c>[decision: data &lt;Def.Field&gt;]</c> or
    /// <c>[decision: closed — &lt;reason&gt;]</c>.
    /// </summary>
    static readonly Regex DecisionNote = new(
        @"\[decision: (?:(?<kind>rule|piece|data) (?<name>[A-Za-z][\w.]*)|closed — [^\]\s][^\]]*)\]",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The names a slot declares in an attribute: <c>[GameRule("military.soldierUpgrade")]</c> and its sibling spellings.
    /// </summary>
    static readonly Regex DeclaredName = new(@"\[(?:GameRule|Rule|NamedContract|Named|Slot)\(""(?<name>[^""]+)""",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Every <c>[decision: …]</c> note in a comment has one of the four forms, and one that names a rule names a declared one.
    /// </summary>
    [Fact]
    public void ADecisionNoteIsWellFormed()
    {
        var root = Repo();
        var files = Sources(root, "src").ToList();
        var declared = files.SelectMany(f => DeclaredName.Matches(File.ReadAllText(f)).Select(m => m.Groups["name"].Value))
                            .ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (var file in files)
            foreach (var block in CommentBlocks(file))
                foreach (var (line, text) in block)
                {
                    for (int at = text.IndexOf("[decision", StringComparison.Ordinal); at >= 0; at = text.IndexOf("[decision", at + 1, StringComparison.Ordinal))
                    {
                        var m = DecisionNote.Match(text, at);
                        if (!m.Success || m.Index != at)
                            found.Add($"{Path.GetRelativePath(root, file)}:{line}: not one of [decision: rule|piece|data <name>] or [decision: closed — <reason>]");
                        else if (m.Groups["kind"].Value == "rule" && !declared.Contains(m.Groups["name"].Value))
                            found.Add($"{Path.GetRelativePath(root, file)}:{line}: names the rule {m.Groups["name"].Value}, which no [GameRule] declares");
                    }
                }
        Assert.True(found.Count == 0, "decision notes:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// The line of the block that holds the character at <paramref name="index"/> of the joined text.
    /// </summary>
    static int LineOf(List<(int Line, string Text)> block, int index)
    {
        int at = 0;
        foreach (var (line, text) in block)
        {
            at += text.Length + 1;
            if (index < at) return line;
        }
        return block[^1].Line;
    }
}
