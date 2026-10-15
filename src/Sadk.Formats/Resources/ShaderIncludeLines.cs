using System.Text.RegularExpressions;

namespace Sadk.Formats.Resources;

/// <summary>
/// The <c>#include "…"</c> lines of Godot shader code. Godot's preprocessor resolves a relative include against the
/// including file's path (servers/rendering/shader_preprocessor.cpp, <c>process_include</c>), which a shader only has once
/// it is cached under it; <see cref="MakeAbsolute"/> writes them against the file's folder beforehand, so the code
/// compiles the same whatever path the shader object has while its code is set.
/// </summary>
public static partial class ShaderIncludeLines
{
    [GeneratedRegex("""^([ \t]*#include[ \t]+")([^"]*)("[ \t]*)$""", RegexOptions.Multiline)]
    private static partial Regex IncludeLine();

    /// <summary>
    /// The code with every relative include joined to <c>folder</c> (a path with a scheme, <c>vfs://shaders/terrain</c>),
    /// <c>.</c> and <c>..</c> resolved; an include that would leave the root stays as it is. <c>changed</c> counts the rewritten
    /// lines.
    /// </summary>
    public static string MakeAbsolute(string code, string folder, out int changed)
    {
        int n = 0;
        var result = IncludeLine().Replace(code.Replace("\r\n", "\n"), m =>
        {
            var path = m.Groups[2].Value;
            if (!TextResourcePaths.IsRelative(path) || TextResourcePaths.Join(folder, path) is not { } joined) return m.Value;
            n++;
            return m.Groups[1].Value + joined + m.Groups[3].Value;
        });
        changed = n;
        return result;
    }
}
