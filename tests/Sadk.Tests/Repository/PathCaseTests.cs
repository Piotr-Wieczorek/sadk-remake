namespace Sadk.Tests.Repository;

/// <summary>
/// The working tree is synced to Windows (Syncthing) and opened there in the Godot editor: Windows keeps one of two paths
/// that differ only in case and drops the other (2026-10-26: the code folder <c>Sadk.Presentation/Assets</c> next to the
/// data folder <c>assets</c> left the Windows build without its asset loaders).
/// </summary>
public class PathCaseTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    [Fact]
    public void NoTwoPathsDifferOnlyInCase()
    {
        var root = Repo();
        // the build and editor folders are each system's own and not synced (.stignore-shared)
        static bool Skipped(string name) => name is ".git" or "bin" or "obj" or ".godot";
        var clashes = new List<string>();
        var folders = new Stack<string>(new[] { root });
        while (folders.Count > 0)
        {
            var folder = folders.Pop();
            var entries = Directory.EnumerateFileSystemEntries(folder).Where(e => !Skipped(Path.GetFileName(e))).ToList();
            clashes.AddRange(entries.GroupBy(e => Path.GetFileName(e), StringComparer.OrdinalIgnoreCase)
                                    .Where(g => g.Count() > 1).Select(g => string.Join(" <-> ", g.Select(e => Path.GetRelativePath(root, e)))));
            foreach (var e in entries)
                if (Directory.Exists(e) && !File.GetAttributes(e).HasFlag(FileAttributes.ReparsePoint)) folders.Push(e);
        }
        Assert.True(clashes.Count == 0, "paths that differ only in case: " + string.Join("; ", clashes));
    }
}
