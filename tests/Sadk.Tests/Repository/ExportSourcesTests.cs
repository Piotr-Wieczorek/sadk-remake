using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Sadk.Tests.Repository;

/// <summary>
/// The release export (<c>tools/export-game.sh</c>, run by <c>.github/workflows/release.yml</c>) builds the game from a
/// scratch copy that holds only the source folders the script names. A project the game references that is not among them
/// (a new library, a source generator) makes the copy's build fail, and with it every release: the script's list holds
/// every project <c>Sadk.Game</c> references, directly or through another project.
/// </summary>
public sealed class ExportSourcesTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    /// <summary>
    /// The folders the script copies: the path arguments of its <c>tar -c</c> (everything under <c>src/</c> and
    /// <c>tests/</c> that is not an <c>--exclude</c>).
    /// </summary>
    static List<string> CopiedFolders(string script)
    {
        var text = File.ReadAllText(script).Replace("\\\n", " ");
        var tar = Regex.Match(text, @"tar -c (?<args>[^|)]*)");
        Assert.True(tar.Success, "the script's tar -c of the sources");
        return tar.Groups["args"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(a => a.StartsWith("src/", StringComparison.Ordinal) || a.StartsWith("tests/", StringComparison.Ordinal))
            .ToList();
    }

    [Fact]
    public void TheExportCopiesEveryProjectTheGameReferences()
    {
        var root = Repo();
        var copied = CopiedFolders(Path.Combine(root, "tools", "export-game.sh"));
        Assert.Contains("src/Sadk.Game", copied);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var todo = new Stack<string>();
        todo.Push(Path.Combine(root, "src", "Sadk.Game", "Sadk.Game.csproj"));
        while (todo.Count > 0)
        {
            var project = Path.GetFullPath(todo.Pop());
            if (!seen.Add(project)) continue;
            Assert.True(File.Exists(project), $"{Path.GetRelativePath(root, project)} is referenced and missing");
            foreach (var reference in XDocument.Load(project).Descendants("ProjectReference"))
                if (reference.Attribute("Include")?.Value is { Length: > 0 } include && !include.Contains("$(", StringComparison.Ordinal))
                    todo.Push(Path.Combine(Path.GetDirectoryName(project)!, include.Replace('\\', '/')));
        }

        var missing = seen.Select(p => Path.GetRelativePath(root, Path.GetDirectoryName(p)!).Replace('\\', '/'))
            .Where(folder => !copied.Any(c => folder == c || folder.StartsWith(c + "/", StringComparison.Ordinal)))
            .Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "tools/export-game.sh does not copy: " + string.Join(", ", missing));
    }
}
