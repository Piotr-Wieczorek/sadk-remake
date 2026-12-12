using System.Text;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// A map's C# script files in the editor (docs/remake/map-editor.md §6.2): in the package under <c>script/</c>, and while they are
/// worked on in a folder of the map's own (<see cref="FolderOf"/>), where another program edits them. A package says with
/// <c>scriptApi="csharp-1"</c> in <c>map.xml</c> that it has some.
/// </summary>
[ModApi(Since = "0.3")]
public static class ScriptFiles
{
    /// <summary>
    /// The manifest's <c>scriptApi</c> of a map with a C# script.
    /// </summary>
    public const string Api = "csharp-1";

    /// <summary>
    /// The folder of the files in a package.
    /// </summary>
    public const string PackageFolder = "script/";

    // in the folder: the hash of the files as the map's package last had them
    const string BaseFile = ".saved";

    /// <summary>
    /// Whether a path in a package is a file of its C# script.
    /// </summary>
    public static bool IsCode(string path) =>
        path.StartsWith(PackageFolder, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    internal static bool HasApi(XElement? manifest) => (string?)manifest?.Attribute("scriptApi") == Api;

    /// <summary>
    /// The manifest a package's is made from, with the script API its files have: <see cref="Api"/> with C# files, and no longer that
    /// without any.
    /// </summary>
    internal static XElement? NoteApi(XElement? manifest, IEnumerable<string> files)
    {
        bool code = files.Any(IsCode);
        if (code == HasApi(manifest)) return manifest;
        var noted = manifest is null ? new XElement("Map") : new XElement(manifest);
        noted.SetAttributeValue("scriptApi", code ? Api : null);
        return noted;
    }

    /// <summary>
    /// The folder in which the scripts of the map of a name are worked on, <c>&lt;user data&gt;/map-scripts/&lt;name&gt;</c>.
    /// </summary>
    public static string FolderOf(string map) => Path.Combine(UserData.Root, "map-scripts", map);

    /// <summary>
    /// The script files of a folder by their paths in a package, in path order: every <c>.cs</c> file but those of folders a build
    /// writes (<c>bin</c>, <c>obj</c>) and hidden ones. Null when the folder is not there.
    /// </summary>
    public static List<MapScriptFile>? Read(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var files = new List<MapScriptFile>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (path.Split('/').SkipLast(1).Any(part => part is "bin" or "obj" || part.StartsWith('.')) || Path.GetFileName(path).StartsWith('.')) continue;
            files.Add(new MapScriptFile(PackageFolder + path, File.ReadAllBytes(file)));
        }
        return files.OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The place of a script file in a folder; a path that leads out of it is refused.
    /// </summary>
    internal static string PathIn(string folder, string name)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name[PackageFolder.Length..]));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : throw new InvalidDataException($"{name} leads out of the script's folder");
    }

    internal static void Write(string folder, MapScriptFile file)
    {
        var path = PathIn(folder, file.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, file.Code);
    }

    /// <summary>
    /// Makes the folder hold these files and no other script file.
    /// </summary>
    internal static void WriteAll(string folder, IReadOnlyList<MapScriptFile> files)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Read(folder)!)
            if (files.All(f => f.Name != old.Name)) File.Delete(PathIn(folder, old.Name));
        foreach (var f in files) Write(folder, f);
    }

    /// <summary>
    /// Whether the folder's files were made from these, the files the map's package has: then what differs was written since, and the
    /// folder is the newer one.
    /// </summary>
    public static bool ComesFrom(string folder, IReadOnlyList<MapScriptFile> package)
    {
        var note = Path.Combine(folder, BaseFile);
        return File.Exists(note) && File.ReadAllText(note).Trim() == MatchMaps.HashOf(package);
    }

    /// <summary>
    /// Notes that the map's package has these files now (<see cref="ComesFrom"/>).
    /// </summary>
    internal static void NoteSaved(string folder, IReadOnlyList<MapScriptFile> package) => File.WriteAllText(Path.Combine(folder, BaseFile), MatchMaps.HashOf(package));

    internal static bool Same(IReadOnlyList<MapScriptFile> a, IReadOnlyList<MapScriptFile> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.Code.AsSpan().SequenceEqual(p.Second.Code));

    /// <summary>
    /// A file name's C# file in a package: <c>waves</c> and <c>waves.cs</c> are <c>script/waves.cs</c>; null for a name no file can have.
    /// </summary>
    public static string? NameOf(string text)
    {
        var name = EditorMaps.Sanitize(text);
        if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) name = name[..^3].TrimEnd('.', ' ');
        return name.Length == 0 || name.StartsWith('.') ? null : $"{PackageFolder}{name}.cs";
    }

    /// <summary>
    /// A text as a C# name: its letters and digits, each part with a capital.
    /// </summary>
    internal static string Identifier(string text, string fallback)
    {
        var name = new StringBuilder();
        bool start = true;
        foreach (char ch in text)
        {
            if (!char.IsAsciiLetterOrDigit(ch)) { start = true; continue; }
            name.Append(start ? char.ToUpperInvariant(ch) : ch);
            start = false;
        }
        return name.Length == 0 ? fallback : char.IsAsciiDigit(name[0]) ? "Map" + name : name.ToString();
    }

    /// <summary>
    /// The first script of a map, to be changed: a quest for the first player with the map's first named point as its place, and a
    /// timer that ends it. It compiles and can be played as it is.
    /// </summary>
    /// <param name="map">the map's name, the class's</param>
    /// <param name="points">the names of the map's points</param>
    public static string Template(string map, IReadOnlyList<string> points)
    {
        string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        string place = points.Count > 0 ? $", Place({Quote(points[0])})" : "";
        string known = points.Count > 0
            ? $"// the map's named points: {string.Join(", ", points.Select(p => $"Place({Quote(p)})"))}"
            : "// points that are named in the map editor (the mode Points) are found with Place(\"name\")";
        return $$"""
            // The script of this map. The game makes one object of the class for each match and calls its On… methods; anything
            // later is asked for with After, Every, When and On. Save this file and start a test play to see a change.
            // The guide: sdk/README.md in the game's folder, "A map's script".
            {{known}}
            public sealed class {{Identifier(map, "MyMap")}} : MapScript
            {
                // [Saved]: a saved game keeps it
                [Saved] int minutes;

                protected override void OnStarted()
                {
                    AddQuest("Hold out for five minutes"{{place}});
                    Every(60, MinutePassed);
                }

                void MinutePassed()
                {
                    minutes++;
                    var quest = GetQuest("Hold out for five minutes");
                    quest.Progress = $"{minutes}/5";
                    if (minutes < 5) return;

                    Cancel(MinutePassed);
                    quest.Finish();
                    foreach (int player in HumanPlayers) Win(player);
                }
            }

            """.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// A further file of a script: an empty class.
    /// </summary>
    public static string Empty(string name) => $$"""
        // a class the map's script uses; what a saved game keeps of it is marked [Saved]
        public sealed class {{Identifier(name, "Helper")}}
        {
        }

        """.ReplaceLineEndings("\n");
}
