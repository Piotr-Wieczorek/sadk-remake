using Sadk.Formats.Kex;

namespace Sadk.Viewer;

/// <summary>
/// The player's installation: where it is, its .KEX files, its textures by name, and which files belong together.
/// </summary>
public sealed class GameInstall
{
    public string Root { get; }
    public string Data { get; }
    public List<string> KexFiles { get; }                 // relative to Data, '/' separated, sorted
    readonly Dictionary<string, string> texturesByName;   // lower-case file name → full path

    GameInstall(string root)
    {
        Root = root;
        Data = Path.Combine(root, "data");
        var all = Directory.EnumerateFiles(Data, "*", SearchOption.AllDirectories).ToList();
        KexFiles = all.Where(p => p.EndsWith(".kex", StringComparison.OrdinalIgnoreCase))
                      .Select(Rel).Order(StringComparer.OrdinalIgnoreCase).ToList();
        texturesByName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var p in all.Where(p => p.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
                                      || p.EndsWith(".tga", StringComparison.OrdinalIgnoreCase)).Order())
            texturesByName.TryAdd(Path.GetFileName(p), p);
    }

    /// <summary>
    /// <c>--install=&lt;folder&gt;</c> first, then the usual places; null when none holds a <c>data</c> folder.
    /// </summary>
    public static GameInstall? Find(string? given)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            given,
            Environment.GetEnvironmentVariable("SADK_INSTALL"),
            @"E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen",
            @"C:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen",
            Path.Combine(home, "sadk_game"),
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && Directory.Exists(Path.Combine(c, "data")))
                return new GameInstall(c);
        return null;
    }

    public string Full(string rel) => Path.Combine(Data, rel.Replace('/', Path.DirectorySeparatorChar));
    string Rel(string full) => Path.GetRelativePath(Data, full).Replace('\\', '/');

    /// <summary>
    /// A texture by the file name a material names; a .tga entry falls back to the .dds of the same name and back.
    /// </summary>
    public string? Texture(string fileName)
    {
        if (texturesByName.TryGetValue(fileName, out var p)) return p;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        foreach (var ext in new[] { ".dds", ".tga" })
            if (texturesByName.TryGetValue(stem + ext, out p)) return p;
        return null;
    }

    // ── Companion files ──────────────────────────────────────────────────────────────────────────────────────
    // Meshes, skeletons and animations of one object often sit in different files (settler meshes in
    // character/meshes, the skeleton in character/models, the animations in character/animations). The
    // viewer looks in the model's own folder and in the sibling folders of its parent.

    public sealed record Summary(string Rel, List<HashSet<string>> Skeletons, List<AnimInfo> Animations);
    public sealed record AnimInfo(string Rel, int Index, string Name, float Length, int KeyCount, string[] Bones);

    readonly Dictionary<string, Summary?> summaries = new();

    public Summary? Summarize(string rel)
    {
        lock (summaries)
            if (summaries.TryGetValue(rel, out var s)) return s;
        Summary? made = null;
        try
        {
            var f = KexReader.Parse(File.ReadAllBytes(Full(rel)), bake: false);
            made = new Summary(rel,
                f.Skeletons.Select(k => k.Bones.Select(b => b.Name).ToHashSet()).ToList(),
                f.Animations.Select((a, i) => new AnimInfo(rel, i, a.Name, a.Length, a.KeyCount,
                                                           a.Tracks.Select(t => t.Bone).ToArray())).ToList());
        }
        catch (Exception) { }
        lock (summaries) summaries[rel] = made;
        return made;
    }

    public IEnumerable<string> Neighbours(string rel)
    {
        string dir = DirOf(rel), parent = DirOf(dir);
        // A building's state animations sit in a folder named after it (buildings/PB_B_Bakery01/door_open.KEX).
        string own = (dir.Length == 0 ? "" : dir + "/") + Path.GetFileNameWithoutExtension(rel);
        var inOwn = KexFiles.Where(r => DirOf(r).Equals(own, StringComparison.OrdinalIgnoreCase));
        return inOwn.Concat(KexFiles.Where(r => DirOf(r) == dir || dir.Length != 0 && (DirOf(r) == parent || DirOf(DirOf(r)) == parent))
                       .OrderBy(r => DirOf(r) == dir ? 0 : 1).ThenBy(r => r, StringComparer.OrdinalIgnoreCase));
    }

    static string DirOf(string rel) { int i = rel.LastIndexOf('/'); return i < 0 ? "" : rel[..i]; }
}
