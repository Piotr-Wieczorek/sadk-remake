using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The presentation reads the simulation only through the world's read-only views between two advances and changes it only
/// by commands (sadk-resurrected <c>docs/remake/sim-boundary.md</c> §4): the client never looks a system up, never holds the
/// concrete <c>World</c> and never casts a view back to it. Once the simulation runs on its own thread (§4.3), every such
/// read would be a race.
/// </summary>
public class ClientBoundaryTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    /// <summary>
    /// The presentation's projects.
    /// </summary>
    static readonly string[] Presentation = ["src/Sadk.Client", "src/Sadk.MainMenu"];

    /// <summary>
    /// A system lookup, a cast to the concrete world, or a field or parameter of that type.
    /// </summary>
    static readonly Regex Reach = new(
        @"\bTryGetSystem<|\.System<|\bas World\b|\bis World\b|\(World\)\s*[\w(]|(?<![\w.])World\s+\w+\s*[;=,)]",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Where the concrete world is allowed: the match builds it (from a map or a save) and summarises the build before it
    /// hands the world to its host and the driver runs.
    /// </summary>
    static readonly (string File, string Text)[] Allowed =
    [
        ("src/Sadk.Client/MatchMode.cs", "void Summarise(LoadedMap loaded, World world)"),
        ("src/Sadk.Client/MatchMode.cs", "Func<(World World, LoadedMap Map)>? PrepareWorld("),
        ("src/Sadk.Client/MatchMode.cs", "(World World, LoadedMap Map)? TakeWorld("),
        ("src/Sadk.Client/MatchView.Save.cs", "static (World World, LoadedMap Map) LoadSave("),
    ];

    [Fact]
    public void ThePresentationReadsTheSimulationOnlyThroughViews()
    {
        var root = Repo();
        var found = new List<string>();
        foreach (var folder in Presentation)
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)
                         .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj")))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var code = lines[i].TrimStart();
                    if (code.StartsWith("//", StringComparison.Ordinal) || !Reach.IsMatch(code)) continue;
                    if (Allowed.Any(a => a.File == rel && code.Contains(a.Text, StringComparison.Ordinal))) continue;
                    found.Add($"{rel}:{i + 1}: {code}");
                }
            }
        Assert.True(found.Count == 0, "the presentation reaches into the simulation:\n" + string.Join("\n", found));
    }
}
