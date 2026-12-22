using System.Text.RegularExpressions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The shader sources of core.game and the engine as Godot's preprocessor sees them: a shader's text with its includes
/// expanded and, for one renderer, its <c>#if CURRENT_RENDERER == RENDERER_COMPATIBILITY</c> branches resolved.
/// </summary>
static partial class ShaderSources
{
    [GeneratedRegex("^\\s*#include\\s+\"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex Include();

    /// <summary>
    /// The renderers a shader is checked for: Godot's <c>RENDERER_COMPATIBILITY</c> and <c>RENDERER_FORWARD_PLUS</c>.
    /// </summary>
    public static readonly string[] Renderers = { "compatibility", "forward_plus" };

    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Base", "core.game", "assets"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    // the layers a shader's includes resolve through, top first: core.game's assets over the engine's
    static readonly string[] Layers =
    {
        Path.Combine(Repo(), "src", "Base", "core.game", "assets"),
        Path.Combine(Repo(), "src", "Sadk.Presentation", "assets"),
    };

    static string? Find(string logical) =>
        Layers.Select(l => Path.Combine(l, logical)).FirstOrDefault(File.Exists);

    /// <summary>
    /// A shader's text with its includes expanded, each file once (as Godot's preprocessor includes it).
    /// </summary>
    public static string Expand(string logical) => Expand(logical, new HashSet<string>());

    static string Expand(string logical, HashSet<string> seen)
    {
        if (!seen.Add(logical)) return "";
        var path = Find(logical) ?? throw new FileNotFoundException(logical);
        var text = File.ReadAllText(path);
        var dir = Path.GetDirectoryName(logical)!.Replace('\\', '/');
        return Include().Replace(text, m =>
        {
            var target = m.Groups[1].Value;
            var resolved = target.StartsWith("vfs://", StringComparison.Ordinal)
                ? target["vfs://".Length..]
                : Normalize(dir + "/" + target);
            return Expand(resolved, seen);
        });
    }

    /// <summary>
    /// A logical path with its <c>.</c> and <c>..</c> parts resolved, by text alone: a logical path is no path of the
    /// machine's file system (on Windows a rooted path gets a drive letter).
    /// </summary>
    static string Normalize(string logical)
    {
        var parts = new List<string>();
        foreach (var part in logical.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    /// <summary>
    /// The expanded text for one renderer (<see cref="Renderers"/>), comments removed: the lines of a
    /// <c>#if CURRENT_RENDERER == RENDERER_COMPATIBILITY</c> (or <c>!=</c>) block that the renderer does not compile are
    /// dropped, the directives too. Other preprocessor lines stay as they are.
    /// </summary>
    public static string For(string logical, string renderer)
    {
        bool compat = renderer == "compatibility";
        var keep = new Stack<(bool Renderer, bool Active)>();
        var lines = new List<string>();
        foreach (var raw in Regex.Replace(Expand(logical), "//[^\n]*", "").Split('\n'))
        {
            var line = raw.Trim();
            var m = Regex.Match(line, @"^#if\s+CURRENT_RENDERER\s*(==|!=)\s*RENDERER_COMPATIBILITY\s*$");
            if (m.Success) { keep.Push((true, (m.Groups[1].Value == "==") == compat)); continue; }
            if (line.StartsWith("#if", StringComparison.Ordinal)) { keep.Push((false, true)); lines.Add(raw); continue; }
            if (line == "#else" && keep.Count > 0 && keep.Peek().Renderer) { var k = keep.Pop(); keep.Push((true, !k.Active)); continue; }
            if (line == "#endif" && keep.Count > 0)
            {
                if (!keep.Pop().Renderer) lines.Add(raw);
                continue;
            }
            if (keep.All(k => k.Active)) lines.Add(raw);
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Every spatial shader file of core.game and the engine (logical paths).
    /// </summary>
    public static IEnumerable<string> SpatialShaders() =>
        Layers.SelectMany(l => Directory.EnumerateFiles(Path.Combine(l, "shaders"), "*.gdshader", SearchOption.AllDirectories)
                                        .Select(f => Path.GetRelativePath(l, f).Replace('\\', '/')))
              .Distinct()
              .Where(s => File.ReadAllText(Find(s)!).Contains("shader_type spatial", StringComparison.Ordinal))
              .Order(StringComparer.Ordinal);

    /// <summary>
    /// The render modes a text declares (all <c>render_mode</c> statements together).
    /// </summary>
    public static HashSet<string> RenderModes(string text) =>
        Regex.Matches(text, @"\brender_mode\s+([^;]*);")
             .SelectMany(m => m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
             .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The <c>stencil_mode</c> statements of a text, each as its comma-separated parts.
    /// </summary>
    public static List<string[]> StencilModes(string text) =>
        Regex.Matches(text, @"\bstencil_mode\s+([^;]*);")
             .Select(m => m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
             .ToList();
}
