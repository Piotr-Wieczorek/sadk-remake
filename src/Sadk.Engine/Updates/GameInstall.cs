using System.Formats.Tar;
using System.IO.Compression;

namespace Sadk.Engine.Updates;

/// <summary>
/// Unpacks a release's archive and installs the game folder it holds over a game folder (docs/development.md "Releases"). The
/// new build's own entries replace the old ones: every top-level file and folder it has (the executable or app bundle, its
/// <c>.pck</c>, the <c>data_</c> folder with the assemblies, <c>engine/</c>, <c>base/</c>, <c>sdk/</c>, <c>build.json</c>),
/// every <c>data_</c> folder of the old build, and in <c>mods/</c> each mod it ships and the <see cref="RetiredMods"/>. The
/// player's stay: <c>settings.xml</c>, <c>profiles/</c>, every other mod (their own, the received ones), and whatever else
/// the folder holds; as <c>tools/export-game.sh</c> replaces a game folder.
/// </summary>
public static class GameInstall
{
    /// <summary>
    /// The folder in the game folder an update is downloaded, unpacked and installed from; the next start deletes it.
    /// </summary>
    public const string StagingFolder = ".update";

    /// <summary>
    /// The file in the staging folder that holds why the last install failed, for the next start to say.
    /// </summary>
    public const string FailureFile = "failed.txt";

    /// <summary>
    /// The mods an older build shipped that are gone or part of the engine now: the export plugin's <c>RETIRED_MODS</c>
    /// (<c>src/Sadk.Game/addons/sadk_export/game_folders.gd</c>; <c>Updates/UpdateTests</c> keeps the two equal).
    /// </summary>
    public static IReadOnlyList<string> RetiredMods { get; } = new[] { "core.game", "core.mainmenu", "core.mapeditor", "refined", "tools.mapviewer" };

    // the player's top-level entries, which no build owns (mods/ is merged mod by mod)
    static readonly string[] PlayerEntries = { "settings.xml", "profiles", "mods", StagingFolder };

    /// <summary>
    /// Unpacks a release's archive (<c>.zip</c> or <c>.tar.gz</c>, the files' Unix modes kept) into a new folder and returns
    /// the game folder in it: the archive's one top-level folder.
    /// </summary>
    public static string Unpack(string archive, string into)
    {
        if (Directory.Exists(into)) Directory.Delete(into, true);
        Directory.CreateDirectory(into);
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            ZipFile.ExtractToDirectory(archive, into, overwriteFiles: false);
        else if (archive.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            using var file = File.OpenRead(archive);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gzip, into, overwriteFiles: false);
        }
        else throw new NotSupportedException($"{Path.GetFileName(archive)}: not a .zip or .tar.gz");
        var folders = Directory.GetDirectories(into);
        if (folders.Length != 1 || Directory.GetFiles(into).Length != 0)
            throw new InvalidDataException($"{Path.GetFileName(archive)} does not hold one game folder");
        return folders[0];
    }

    /// <summary>
    /// Installs the game folder <paramref name="staged"/> over <paramref name="target"/>. The old build's entries are first
    /// moved into the staging folder's <c>previous/</c>; when a copy fails, the copied entries are removed and the old ones
    /// moved back, so the game folder is the old game again, and the failure is thrown.
    /// </summary>
    /// <param name="staged">the new game folder (<see cref="Unpack"/>'s)</param>
    /// <param name="target">the game folder to update</param>
    /// <param name="copy">how an entry is copied (a file or a folder, from, to); the default keeps Unix modes</param>
    public static void Install(string staged, string target, Action<string, string>? copy = null)
    {
        copy ??= CopyEntry;
        var previous = Path.Combine(target, StagingFolder, "previous");
        if (Directory.Exists(previous)) Directory.Delete(previous, true);
        Directory.CreateDirectory(Path.Combine(previous, "mods"));

        var top = Names(staged).Where(n => !PlayerEntries.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        var oldTop = top.Concat(Names(target).Where(n => n.StartsWith("data_", StringComparison.Ordinal))).Distinct().ToList();
        var newMods = Folders(Path.Combine(staged, "mods"));
        var oldMods = newMods.Concat(RetiredMods).Distinct().ToList();

        var moved = new List<(string From, string To)>();
        var placed = new List<string>();
        try
        {
            foreach (var name in oldTop) MoveAside(Path.Combine(target, name), Path.Combine(previous, name), moved);
            foreach (var id in oldMods) MoveAside(Path.Combine(target, "mods", id), Path.Combine(previous, "mods", id), moved);
            foreach (var name in top)
            {
                placed.Add(Path.Combine(target, name));
                copy(Path.Combine(staged, name), Path.Combine(target, name));
            }
            foreach (var id in newMods)
            {
                Directory.CreateDirectory(Path.Combine(target, "mods"));
                placed.Add(Path.Combine(target, "mods", id));
                copy(Path.Combine(staged, "mods", id), Path.Combine(target, "mods", id));
            }
        }
        catch
        {
            foreach (var path in placed) Delete(path);
            for (int i = moved.Count - 1; i >= 0; i--) Move(moved[i].To, moved[i].From);
            throw;
        }
        try { Directory.Delete(previous, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the next start removes the staging folder
    }

    static IEnumerable<string> Names(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)!) : Enumerable.Empty<string>();

    static List<string> Folders(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Select(p => Path.GetFileName(p)!).ToList() : new List<string>();

    static void MoveAside(string from, string to, List<(string, string)> moved)
    {
        if (!File.Exists(from) && !Directory.Exists(from)) return;
        Move(from, to);
        moved.Add((from, to));
    }

    static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    static void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>
    /// Copies a file, or a folder with everything in it (File.Copy keeps a file's Unix mode, so an executable stays one).
    /// </summary>
    public static void CopyEntry(string from, string to)
    {
        if (File.Exists(from)) { File.Copy(from, to, overwrite: false); return; }
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.EnumerateDirectories(from)) CopyEntry(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
