using System.Reflection;
using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The test suite's segments (<c>tests/segments.txt</c>, run by <c>tools/test.sh</c>, docs/development.md "Tests"): every
/// test class belongs to a segment, every source file of the repository names at least one, and no entry of the map is
/// dead, so a run by segment leaves no test out and a run by changed files knows every file.
/// </summary>
public sealed class TestSegmentsTests
{
    sealed record Segment(string Name, string[] Tests, string[] Sources);

    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    static List<Segment> Read()
    {
        var segments = new List<Segment>();
        foreach (var raw in File.ReadLines(Path.Combine(Repo(), "tests", "segments.txt")))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var columns = line.Split('|');
            Assert.True(columns.Length == 3, $"'{line}' is not name | tests | sources");
            static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            segments.Add(new Segment(columns[0].Trim(), Words(columns[1]), Words(columns[2])));
        }
        return segments;
    }

    /// <summary>
    /// The test classes' names as the script matches them: the full name with a closing dot, as a test's name continues.
    /// </summary>
    static IEnumerable<string> TestClasses() =>
        from type in typeof(TestSegmentsTests).Assembly.GetTypes()
        where !type.IsAbstract
            && type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Any(m => m.IsDefined(typeof(FactAttribute), inherit: true))
        select type.FullName + ".";

    /// <summary>
    /// A source of the map as the script's <c>[[ $file == $source* ]]</c> reads it: the start of a path, <c>*</c> any run.
    /// </summary>
    static Regex Pattern(string source) =>
        new("^" + string.Join(".*", source.Split('*').Select(Regex.Escape)), RegexOptions.CultureInvariant);

    /// <summary>
    /// The repository's files a change can touch, as paths from its root: no build output and no Godot cache.
    /// </summary>
    static List<string> Files(string repo, params string[] folders)
    {
        var files = new List<string>();
        void Walk(string dir)
        {
            foreach (var file in Directory.EnumerateFiles(dir))
                files.Add(Path.GetRelativePath(repo, file).Replace('\\', '/'));
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (Path.GetFileName(sub) is not ("bin" or "obj" or ".godot" or "release" or "TestResults")) Walk(sub);
        }
        foreach (var folder in folders) Walk(Path.Combine(repo, folder));
        return files;
    }

    [Fact]
    public void TheNamesAreUniqueAndPlain()
    {
        var segments = Read();
        Assert.NotEmpty(segments);
        Assert.Equal(segments.Count, segments.Select(s => s.Name).Distinct().Count());
        foreach (var segment in segments)
        {
            Assert.Matches("^[a-z][a-z.]*$", segment.Name);
            Assert.NotEmpty(segment.Tests);
            Assert.NotEmpty(segment.Sources);
            // a part goes into a dotnet test filter and a source into a shell pattern as they stand
            foreach (var part in segment.Tests) Assert.Matches(@"^[A-Za-z0-9.+]+$", part);
            foreach (var source in segment.Sources) Assert.Matches(@"^[A-Za-z0-9._/*-]+$", source);
        }
    }

    [Fact]
    public void EveryTestClassBelongsToASegmentAndEveryPartNamesOne()
    {
        var segments = Read();
        var used = new HashSet<(string, string)>();
        var homeless = new List<string>();
        foreach (var name in TestClasses())
        {
            var home = segments.FirstOrDefault(s => s.Tests.Any(name.Contains));
            if (home is null) { homeless.Add(name); continue; }
            // every part of the first segment that holds the class counts: a second part that also fits is not dead
            foreach (var part in home.Tests.Where(name.Contains)) used.Add((home.Name, part));
        }
        Assert.True(homeless.Count == 0, "test classes in no segment of tests/segments.txt: " + string.Join(", ", homeless));
        var dead = from s in segments from part in s.Tests where !used.Contains((s.Name, part)) select $"{s.Name}: {part}";
        Assert.True(!dead.Any(), "parts of tests/segments.txt that name no test class (after the segments above them): "
            + string.Join(", ", dead));
    }

    [Fact]
    public void EverySourceFileNamesASegmentAndEverySourceNamesAFile()
    {
        var repo = Repo();
        var segments = Read();
        var patterns = segments.SelectMany(s => s.Sources.Select(source => (Source: $"{s.Name}: {source}", Regex: Pattern(source))))
            .ToList();
        var all = Files(repo, "src", "tests", "tools", "docs");
        all.AddRange(Directory.EnumerateFiles(repo).Select(f => Path.GetFileName(f)));
        if (Directory.Exists(Path.Combine(repo, ".github"))) all.AddRange(Files(repo, ".github"));

        var dead = patterns.Where(p => !all.Any(p.Regex.IsMatch)).Select(p => p.Source).ToList();
        Assert.True(dead.Count == 0, "sources of tests/segments.txt that match no file: " + string.Join(", ", dead));

        // the code a change touches: every C# file outside the tests themselves (a test file names its segment by its class)
        var unnamed = all.Where(f => f.EndsWith(".cs", StringComparison.Ordinal)
                && !f.StartsWith("tests/Sadk.Tests/", StringComparison.Ordinal)
                && !patterns.Any(p => p.Regex.IsMatch(f)))
            .Select(f => f[..(f.LastIndexOf('/') + 1)]).Distinct().ToList();
        Assert.True(unnamed.Count == 0, "folders with code that no segment of tests/segments.txt names: " + string.Join(", ", unnamed));
    }
}
