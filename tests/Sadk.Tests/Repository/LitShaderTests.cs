using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// Every shader the game lights with a <c>light()</c> of its own compiles Godot's ambient light, reflections and, while the
/// sun casts no shadows, the shadow maps' sampling out of its pixel shader: it reaches <c>shaders/sadk/lit.gdshaderinc</c>
/// (docs/remake/renderer.md §7.3, §20: together 8 ms of a 44 ms frame on integrated graphics). A new lit shader that misses
/// the include draws the same picture and pays for the code again, which nothing else would show. The main menu's lobby
/// shaders are left out: their environment sets an ambient light of its own.
/// </summary>
public sealed class LitShaderTests
{
    static readonly string[] Roots =
    {
        "src/Base/core.game/assets", "src/Base/core.mainmenu/assets", "src/Base/core.mapeditor/assets", "src/Sadk.Presentation/assets",
    };

    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    // a logical path's file in the first layer that has it
    static string? Find(string repo, string logical) =>
        Roots.Select(r => Path.Combine(repo, r, logical)).FirstOrDefault(File.Exists);

    // the file's code with its includes expanded, as the layers resolve them (vfs:// a logical path, anything else relative
    // to the including file's logical folder); the logical paths it reached go into seen
    static string Expand(string repo, string logical, HashSet<string> seen)
    {
        if (!seen.Add(logical)) return "";
        var file = Find(repo, logical);
        Assert.True(file is not null, $"the include {logical} exists in a layer");
        var code = new System.Text.StringBuilder();
        foreach (var line in File.ReadLines(file!))
        {
            var m = Regex.Match(line, "^\\s*#include\\s+\"([^\"]+)\"");
            if (!m.Success) { code.AppendLine(line); continue; }
            string inc = m.Groups[1].Value;
            string next = inc.StartsWith("vfs://", StringComparison.Ordinal)
                ? inc["vfs://".Length..]
                : Path.GetRelativePath("/", Path.GetFullPath(Path.Combine("/", Path.GetDirectoryName(logical) ?? "", inc))).Replace('\\', '/');
            code.Append(Expand(repo, next, seen));
        }
        return code.ToString();
    }

    [Fact]
    public void EveryShaderWithItsOwnLightLeavesGodotsAmbientOut()
    {
        var repo = Repo();
        var missing = new List<string>();
        int lit = 0;
        foreach (var root in Roots)
        {
            var folder = Path.Combine(repo, root);
            foreach (var file in Directory.EnumerateFiles(folder, "*.gdshader", SearchOption.AllDirectories))
            {
                string logical = Path.GetRelativePath(folder, file).Replace('\\', '/');
                if (logical.StartsWith("shaders/lobby/", StringComparison.Ordinal)) continue;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                string code = Expand(repo, logical, seen);
                if (!Regex.IsMatch(code, @"^shader_type\s+spatial", RegexOptions.Multiline) || !code.Contains("void light()")) continue;
                lit++;
                if (!seen.Contains("shaders/sadk/lit.gdshaderinc")) missing.Add(logical);
            }
        }
        Assert.True(lit > 40, $"the game's lit shaders were found ({lit})");
        Assert.True(missing.Count == 0, "lit shaders that do not include shaders/sadk/lit.gdshaderinc: " + string.Join(", ", missing));
    }
}
