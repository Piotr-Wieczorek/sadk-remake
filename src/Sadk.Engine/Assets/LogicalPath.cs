namespace Sadk.Engine.Assets;

/// <summary>
/// Logical paths of the virtual file system (docs/remake/assets.md §5.2): forward slashes, rooted like the original's
/// data tree (<c>game/buildings/pb_b_bowmaker01.kex</c>), no <c>[data]</c> prefix, compared case-insensitively.
/// </summary>
public static class LogicalPath
{
    /// <summary>
    /// The path in its canonical spelling: backslashes become slashes, a leading <c>[data]</c> and leading slashes go, <c>.</c>
    /// segments go and doubled slashes collapse. <c>..</c> is refused: a reference never leaves the tree. A leading <c>data/</c>
    /// stays: it is a real folder in a mod (<c>data/data.lua</c>); the original's few references written <c>data\...</c> are
    /// resolved by its bare-name rule (assets.md §5.4), not here.
    /// </summary>
    public static string Normalize(string path)
    {
        var p = path.Replace('\\', '/').Trim();
        if (p.StartsWith("[data]", StringComparison.OrdinalIgnoreCase)) p = p[6..];
        p = p.TrimStart('/');
        if (!p.Contains("//") && !p.Contains("./") && !p.EndsWith("/.") && p != ".") return p;
        var parts = new List<string>();
        foreach (var s in p.Split('/'))
        {
            if (s.Length == 0 || s == ".") continue;
            if (s == "..") throw new ArgumentException($"logical path leaves the tree: {path}");
            parts.Add(s);
        }
        return string.Join('/', parts);
    }

    /// <summary>
    /// The key a path is compared by: canonical and lower case (the original's lookup ignores case, Linux does not).
    /// </summary>
    public static string Key(string path) => Normalize(path).ToLowerInvariant();

    public static string FileName(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }

    public static string Directory(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? "" : path[..i];
    }

    public static string Combine(string dir, string name) => dir.Length == 0 ? name : dir + "/" + name;

    /// <summary>
    /// The extension with its dot, lower case; <c>.pfx.json</c> counts as one extension.
    /// </summary>
    public static string Extension(string path)
    {
        var name = FileName(path).ToLowerInvariant();
        if (name.EndsWith(".pfx.json")) return ".pfx.json";
        int i = name.LastIndexOf('.');
        return i <= 0 ? "" : name[i..];
    }

    public static string WithoutExtension(string path)
    {
        var ext = Extension(path);
        return ext.Length == 0 ? path : path[..^ext.Length];
    }
}
