namespace Sadk.Engine.Assets;

/// Logical paths of the virtual file system (docs/remake/assets.md §5.2): forward slashes, rooted like the original's
/// data tree (`game/buildings/pb_b_bowmaker01.kex`), no `[data]` prefix, compared case-insensitively.
public static class LogicalPath
{
    /// The path in its canonical spelling: backslashes become slashes, a leading `[data]` and leading slashes go, `.`
    /// segments go and doubled slashes collapse. `..` is refused: a reference never leaves the tree. A leading `data/`
    /// stays: it is a real folder in a mod (`data/data.lua`); the original's few references written `data\...` are
    /// resolved by its bare-name rule (assets.md §5.4), not here.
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

    /// The key a path is compared by: canonical and lower case (the original's lookup ignores case, Linux does not).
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

    /// The extension with its dot, lower case; `.pfx.json` counts as one extension.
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
