using System.Text;

namespace Sadk.Convert;

/// <summary>
/// Reads the patch level of an installation and recognises its executable, without running it.
/// </summary>
static class InstallProbe
{
    /// <summary>
    /// The executable by its SHA-256 among the reference editions' executables: (<c>retail</c> | <c>drm-free</c> | <c>unknown</c> |
    /// <c>missing</c>, its build or ""). The build number is the constant <c>g_BuildVersion</c> S 008793c0 of the executable
    /// (app-shell.md §3); the editions record it, so it is not read from the file.
    /// </summary>
    public static (string Kind, string Build) Executable(Installation install)
    {
        var exe = Path.Combine(install.Root, "bin", "SADK.exe");
        if (!File.Exists(exe)) return ("missing", "");
        using var s = File.OpenRead(exe);
        return Reference.ReferenceEdition.FindExecutable(Hashing.Sha256Hex(s)) is { } known ? (known.Kind, known.Build) : ("unknown", "");
    }

    /// <summary>
    /// <c>[Lobby] patchlevel</c> of <c>game/settings/network.ini</c> (formats-inventory.md §3.10). The file starts with a UTF-8
    /// byte order mark, which hides its first section from the original's ini reader; it is stripped here.
    /// </summary>
    public static string? PatchLevel(Installation install)
    {
        var ini = install.FullPath("game/settings/network.ini");
        if (!File.Exists(ini)) return null;
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(ini)).TrimStart('ï', '»', '¿');
        string? section = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
            int eq = line.IndexOf('=');
            if (eq < 0 || !string.Equals(section, "Lobby", StringComparison.OrdinalIgnoreCase)) continue;
            if (line[..eq].Trim().Equals("patchlevel", StringComparison.OrdinalIgnoreCase)) return line[(eq + 1)..].Trim();
        }
        return null;
    }
}
