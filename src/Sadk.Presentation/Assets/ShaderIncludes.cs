using System.Text;
using System.Text.RegularExpressions;
using Sadk.Engine.Assets;

namespace Sadk.Presentation.Assets;

/// <summary>
/// Expands a shader's <c>#include "…"</c> lines through the virtual file system (docs/remake/renderer.md §7.2): Godot's own
/// include resolution goes through its resource loader, which sees neither the converted installation nor a mod's
/// files, so a mod could not replace an include. A path names a logical path (<c>shaders/sadk/light.gdshaderinc</c>);
/// one starting with <c>./</c> or <c>../</c> is relative to the including file. Every file is expanded once per shader,
/// where it is first included, so includes may include their own dependencies freely.
/// </summary>
public static partial class ShaderIncludes
{
    [GeneratedRegex("""^\s*#include\s+"([^"]+)"\s*$""")]
    private static partial Regex IncludeLine();

    /// <summary>
    /// The shader's code with every include expanded; an include that is not found is an error naming the file and line.
    /// </summary>
    public static string Expand(VirtualFileSystem vfs, VfsEntry entry)
    {
        var done = new HashSet<string>(StringComparer.Ordinal) { entry.Key };
        var sb = new StringBuilder();
        Append(vfs, entry.Path, Encoding.UTF8.GetString(vfs.ReadAllBytes(entry)), done, sb, 0);
        return sb.ToString();
    }

    static void Append(VirtualFileSystem vfs, string path, string code, HashSet<string> done, StringBuilder sb, int depth)
    {
        if (depth > 32) throw new InvalidDataException($"{path}: includes nested more than 32 deep");
        var lines = code.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var m = IncludeLine().Match(lines[i]);
            if (!m.Success) { sb.Append(lines[i]).Append('\n'); continue; }
            var name = m.Groups[1].Value;
            var target = name.StartsWith("./", StringComparison.Ordinal) || name.StartsWith("../", StringComparison.Ordinal)
                ? Relative(LogicalPath.Directory(path), name)
                : name.StartsWith("res://", StringComparison.Ordinal) ? name[6..] : name;
            var included = (target is null ? null : vfs.Find(target))
                           ?? throw new InvalidDataException($"{path}:{i + 1}: include \"{name}\" not found");
            if (!done.Add(included.Key)) { sb.Append("// (already included) ").Append(name).Append('\n'); continue; }
            sb.Append("// ---- ").Append(included.Path).Append('\n');
            Append(vfs, included.Path, Encoding.UTF8.GetString(vfs.ReadAllBytes(included)), done, sb, depth + 1);
            sb.Append("// ---- end of ").Append(included.Path).Append('\n');
        }
    }

    /// <summary>
    /// A path relative to a folder, its <c>.</c> and <c>..</c> segments resolved; null when it leaves the tree.
    /// </summary>
    static string? Relative(string dir, string name)
    {
        var parts = new List<string>(dir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var s in name.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (s == ".") continue;
            if (s != "..") { parts.Add(s); continue; }
            if (parts.Count == 0) return null;
            parts.RemoveAt(parts.Count - 1);
        }
        return string.Join('/', parts);
    }
}
