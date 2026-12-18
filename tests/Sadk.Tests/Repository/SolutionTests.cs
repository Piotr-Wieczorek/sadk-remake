using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The solution holds every project its projects reference. MSBuild builds a referenced project the solution does not list
/// without the solution's configuration, so in its default, Debug: in a Release build of <c>Sadk.sln</c> the test project's
/// copy of the test mods (<c>CopyTestMods</c>, which asks each mod for its Release assembly) then found nothing to copy, and a
/// fresh worktree's first Release build failed with MSB3030 or left the mods out.
/// </summary>
public sealed class SolutionTests
{
    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Sadk.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("no Sadk.sln above the tests");
        return root;
    }

    [Fact]
    public void EveryProjectASolutionProjectReferencesIsInTheSolution()
    {
        string root = Root();
        var listed = Regex.Matches(File.ReadAllText(Path.Combine(root, "Sadk.sln")), "\"([^\"]+\\.csproj)\"")
            .Select(m => Path.GetFullPath(Path.Combine(root, m.Groups[1].Value.Replace('\\', '/'))))
            .ToHashSet();
        Assert.NotEmpty(listed);
        var missing = new List<string>();
        foreach (var project in listed)
        {
            var dir = Path.GetDirectoryName(project)!;
            foreach (Match m in Regex.Matches(File.ReadAllText(project), "ProjectReference\\s+Include=\"([^\"]+)\""))
            {
                var target = Path.GetFullPath(Path.Combine(dir, m.Groups[1].Value.Replace('\\', '/')));
                if (!listed.Contains(target)) missing.Add($"{Path.GetRelativePath(root, project)} -> {Path.GetRelativePath(root, target)}");
            }
        }
        Assert.True(missing.Count == 0, "referenced but not in Sadk.sln (dotnet sln add):\n" + string.Join("\n", missing));
    }
}
