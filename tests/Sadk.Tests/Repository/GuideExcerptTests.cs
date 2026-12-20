namespace Sadk.Tests.Repository;

/// <summary>
/// The SDK guide's examples that compile (<c>src/Sdk/README.md</c>, docs/remake/mod-api.md M14): a code block after
/// <c>&lt;!-- excerpt: &lt;path&gt; --&gt;</c> is a part of that file of the repository, a mod or the example the solution
/// builds (and a test runs): every line of the block, trimmed, stands in the file in the same order (lines between them
/// left out). An empty line and a line that starts with <c>// …</c> (a C# elision) are not looked for. Every part of the
/// guide (a <c>##</c> heading but the title's) starts with such an example.
/// </summary>
public sealed class GuideExcerptTests
{
    const string Marker = "<!-- excerpt: ";

    /// <summary>
    /// The folders whose files the solution builds into mods the tests load.
    /// </summary>
    static readonly string[] Built = { "src/Mods/", "src/Sdk/example/", "tests/TestMods/", "tests/SimTestTypes/" };

    static string[] Guide() => File.ReadAllLines(Path.Combine(SurfaceReference.Repo(), "src", "Sdk", "README.md"));

    /// <summary>
    /// The excerpts: the file each names, the guide's line of its marker and the block's lines.
    /// </summary>
    static List<(string File, int Line, List<string> Block)> Excerpts(string[] guide)
    {
        var found = new List<(string, int, List<string>)>();
        for (int i = 0; i < guide.Length; i++)
        {
            if (!guide[i].StartsWith(Marker, StringComparison.Ordinal)) continue;
            var file = guide[i][Marker.Length..].TrimEnd().TrimEnd('>').TrimEnd('-').Trim();
            int open = i + 1;
            while (open < guide.Length && guide[open].Length == 0) open++;
            Assert.True(open < guide.Length && guide[open].StartsWith("```", StringComparison.Ordinal),
                $"README.md:{i + 1}: an excerpt note stands before a code block");
            var block = new List<string>();
            int j = open + 1;
            for (; j < guide.Length && !guide[j].StartsWith("```", StringComparison.Ordinal); j++) block.Add(guide[j]);
            Assert.True(j < guide.Length, $"README.md:{i + 1}: the excerpt's block is closed");
            found.Add((file, i + 1, block));
        }
        return found;
    }

    [Fact]
    public void EveryExcerptIsTheTextOfABuiltFile()
    {
        var excerpts = Excerpts(Guide());
        Assert.NotEmpty(excerpts);
        foreach (var (file, line, block) in excerpts)
        {
            Assert.True(Built.Any(b => file.StartsWith(b, StringComparison.Ordinal)), $"README.md:{line}: {file} is in a folder the solution builds into mods");
            var path = Path.Combine(SurfaceReference.Repo(), file);
            Assert.True(File.Exists(path), $"README.md:{line}: {file} exists");
            var source = File.ReadAllLines(path).Select(l => l.Trim()).ToList();
            int at = 0;
            foreach (var wanted in block.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("// …", StringComparison.Ordinal)))
            {
                int next = source.IndexOf(wanted, at);
                Assert.True(next >= 0, $"README.md:{line}: {file} has, after the lines before it, the line\n  {wanted}");
                at = next + 1;
            }
        }
    }

    [Fact]
    public void EveryPartStartsWithAnExample()
    {
        var guide = Guide();
        bool fence = false;
        var parts = new List<int>();
        for (int i = 0; i < guide.Length; i++)
        {
            if (guide[i].StartsWith("```", StringComparison.Ordinal)) fence = !fence;
            else if (!fence && guide[i].StartsWith("## ", StringComparison.Ordinal)) parts.Add(i);
        }
        Assert.True(parts.Count >= 13, $"the guide has its thirteen parts ({parts.Count})");
        foreach (var (start, index) in parts.Select((p, n) => (p, n)))
        {
            int end = index + 1 < parts.Count ? parts[index + 1] : guide.Length;
            int firstSection = Enumerable.Range(start + 1, end - start - 1).FirstOrDefault(i => guide[i].StartsWith("### ", StringComparison.Ordinal), end);
            var lead = guide[start..firstSection];
            // a part about the command line and the log shows a command; every other part an excerpt of a built file
            Assert.True(lead.Any(l => l.StartsWith(Marker, StringComparison.Ordinal)) || lead.Any(l => l == "```bash"),
                $"README.md:{start + 1} ({guide[start]}) starts with an example");
        }
    }
}
