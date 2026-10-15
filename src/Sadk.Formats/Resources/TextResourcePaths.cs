using System.Text;
using System.Text.RegularExpressions;

namespace Sadk.Formats.Resources;

/// <summary>
/// The external-resource paths of Godot's text resources (<c>.tres</c>, <c>.tscn</c>): the <c>path="…"</c> of each
/// <c>[ext_resource …]</c> tag. Godot resolves a relative one against the folder of the file it reads
/// (<c>ResourceLoaderText</c>, scene/resources/resource_format_text.cpp). The game reads such a file from a copy when its
/// layer has no file on disk (a zip), so a relative path would point into the copy's folder; <see cref="MakeAbsolute"/>
/// writes it against the file's own folder in the virtual file system instead.
/// </summary>
public static partial class TextResourcePaths
{
    [GeneratedRegex("""^(\s*\[ext_resource\b[^\]\n]*?\bpath=")([^"]*)(")""", RegexOptions.Multiline)]
    private static partial Regex ExtResourcePath();

    /// <summary>
    /// Whether a path is relative in Godot's sense: no scheme (<c>res://</c>, <c>vfs://</c>, <c>uid://</c>) and not rooted.
    /// </summary>
    public static bool IsRelative(string path) =>
        path.Length > 0 && !path.Contains(":/", StringComparison.Ordinal) && !path.Contains(":\\", StringComparison.Ordinal)
        && path[0] != '/' && path[0] != '\\';

    /// <summary>
    /// The text with every relative external-resource path joined to <c>folder</c> (a path with a scheme, such as
    /// <c>vfs://mods/x/materials</c>), its <c>.</c> and <c>..</c> segments resolved. A path that would leave the folder's
    /// root stays as it is, so Godot reports it as missing. <c>changed</c> counts the rewritten paths.
    /// </summary>
    public static string MakeAbsolute(string text, string folder, out int changed)
    {
        int n = 0;
        var result = ExtResourcePath().Replace(text, m =>
        {
            var path = m.Groups[2].Value;
            if (!IsRelative(path) || Join(folder, path) is not { } joined) return m.Value;
            n++;
            return m.Groups[1].Value + joined + m.Groups[3].Value;
        });
        changed = n;
        return result;
    }

    /// <summary>
    /// <c>folder</c> (<c>scheme://a/b</c>) joined with a relative path, <c>.</c> and <c>..</c> resolved; null when the path
    /// leaves the root.
    /// </summary>
    public static string? Join(string folder, string relative)
    {
        int s = folder.IndexOf("://", StringComparison.Ordinal);
        string root = s < 0 ? "" : folder[..(s + 3)];
        var parts = new List<string>((s < 0 ? folder : folder[(s + 3)..]).Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var p in relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (p == ".") continue;
            if (p != "..") { parts.Add(p); continue; }
            if (parts.Count == 0) return null;
            parts.RemoveAt(parts.Count - 1);
        }
        var sb = new StringBuilder(root);
        sb.Append(string.Join('/', parts));
        return sb.ToString();
    }
}
