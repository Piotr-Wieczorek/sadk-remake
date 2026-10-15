using System.Security.Cryptography;
using System.Text;

namespace Sadk.Convert;

/// Reads the build number and patch level of an installation without running it.
static class InstallProbe
{
    /// The build number is no file or resource of its own: it is the constant `g_BuildVersion` S 008793c0 of the
    /// executable (app-shell.md §3, window title "SAdK Build 34688"), at a different file offset in each executable.
    /// Known executables by MD5, with the offset of that constant.
    static readonly Dictionary<string, long> KnownExecutables = new()
    {
        ["d4832bc5103c14f5445471af29b8d778"] = 0x4793C0,   // DRM-free SADK.exe, 5,316,608 bytes
        ["b74bda5a770dd4ad88fa9396b023423c"] = 0x47BA6C,   // retail SADK.exe with SecuROM
    };

    public static string? Build(Installation install)
    {
        var exe = Path.Combine(install.Root, "bin", "SADK.exe");
        if (!File.Exists(exe)) return null;
        byte[] bytes = File.ReadAllBytes(exe);
        var md5 = System.Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
        if (!KnownExecutables.TryGetValue(md5, out var offset) || offset + 4 > bytes.Length) return null;
        return BitConverter.ToUInt32(bytes, (int)offset).ToString();
    }

    /// `[Lobby] patchlevel` of `game/settings/network.ini` (formats-inventory.md §3.10). The file starts with a UTF-8
    /// byte order mark, which hides its first section from the original's ini reader; it is stripped here.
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
