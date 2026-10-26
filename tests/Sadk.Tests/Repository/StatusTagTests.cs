using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The status tags of the code comments (docs/development.md "Code"): an omission of the original's behaviour is a
/// <c>[TODO] S address</c>, never prose alone; a crash guard is a <c>[deviation: crash]</c>; "refined" names only the
/// Refined mod's rule path. The scan reads whole-line comments (<c>//</c>, <c>///</c>); a block is a run of such lines.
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
    static readonly Regex RefinedMisuse = new(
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
    public void RefinedNamesOnlyTheRefinedMod()
    {
        var root = Repo();
        var refined = Path.Combine(root, "src", "Mods", "Refined") + Path.DirectorySeparatorChar;
        var found = new List<string>();
        foreach (var file in Sources(root, "src").Where(f => !f.StartsWith(refined, StringComparison.Ordinal)))
            foreach (var block in CommentBlocks(file))
                foreach (var (line, text) in block)
                    if (RefinedMisuse.Match(text) is { Success: true } m)
                        found.Add($"{Path.GetRelativePath(root, file)}:{line}: \"{m.Value}\"");
        Assert.True(found.Count == 0,
            "a crash guard is a [deviation: crash] S address; \"refined\" is the Refined mod's rule path only:\n" + string.Join("\n", found));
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
