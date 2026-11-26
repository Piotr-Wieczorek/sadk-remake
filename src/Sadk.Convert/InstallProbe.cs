using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Sadk.Convert;

/// <summary>
/// Reads the patch level of an installation and recognises its executable, without running it.
/// </summary>
static class InstallProbe
{
    const ushort ImageFileLargeAddressAware = 0x0020;

    /// <summary>
    /// The executable by its SHA-256 among the reference editions' executables: (<c>retail</c> | <c>drm-free</c> | <c>unknown</c> |
    /// <c>missing</c>, its build or ""). The build number is the constant <c>g_BuildVersion</c> S 008793c0 of the executable
    /// (app-shell.md §3); the editions record it, so it is not read from the file.
    /// <para>
    /// Also recognises large-address-aware (<c>IMAGE_FILE_LARGE_ADDRESS_AWARE</c> 0x0020) patches of a known executable
    /// (such as <c>SADK_laa.exe</c>, docs/BINARY_PATCHES.md): when the raw hash is unknown and the PE LAA bit is set,
    /// the bit is cleared (and, if needed, the PE header checksum recomputed) and checked again.
    /// </para>
    /// </summary>
    public static (string Kind, string Build) Executable(Installation install)
    {
        var exe = Path.Combine(install.Root, "bin", "SADK.exe");
        if (!File.Exists(exe)) return ("missing", "");
        return IdentifyExecutable(File.ReadAllBytes(exe));
    }

    internal static (string Kind, string Build) IdentifyExecutable(byte[] bytes)
    {
        if (Reference.ReferenceEdition.FindExecutable(Sha256Hex(bytes)) is { } direct)
            return (direct.Kind, direct.Build);

        if (TryClearLargeAddressAware(bytes, recomputePeChecksum: false, out var withoutLaa)
            && Reference.ReferenceEdition.FindExecutable(Sha256Hex(withoutLaa)) is { } laa)
            return (laa.Kind, laa.Build);

        if (TryClearLargeAddressAware(bytes, recomputePeChecksum: true, out var withoutLaaChecksum)
            && Reference.ReferenceEdition.FindExecutable(Sha256Hex(withoutLaaChecksum)) is { } laaChecksum)
            return (laaChecksum.Kind, laaChecksum.Build);

        return ("unknown", "");
    }

    static bool TryClearLargeAddressAware(byte[] bytes, bool recomputePeChecksum, out byte[] normalized)
    {
        normalized = Array.Empty<byte>();
        if (bytes.Length < 0x40 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z') return false;
        int pe = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x3C));
        if (pe < 0 || pe + 92 > bytes.Length) return false;
        if (bytes[pe] != (byte)'P' || bytes[pe + 1] != (byte)'E' || bytes[pe + 2] != 0 || bytes[pe + 3] != 0) return false;
        ushort characteristics = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pe + 22));
        if ((characteristics & ImageFileLargeAddressAware) == 0) return false;

        normalized = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(normalized.AsSpan(pe + 22), (ushort)(characteristics & ~ImageFileLargeAddressAware));
        if (recomputePeChecksum && BinaryPrimitives.ReadUInt16LittleEndian(normalized.AsSpan(pe + 24)) == 0x010B)
            BinaryPrimitives.WriteUInt32LittleEndian(normalized.AsSpan(pe + 88), ComputePeChecksum(normalized, pe + 88));
        return true;
    }

    static uint ComputePeChecksum(byte[] bytes, int checksumOffset)
    {
        ulong sum = 0;
        int len = bytes.Length;
        for (int i = 0; i < len; i += 2)
        {
            if (i == checksumOffset || i == checksumOffset + 2) continue;
            uint word = i + 1 < len ? (uint)(bytes[i] | (bytes[i + 1] << 8)) : bytes[i];
            sum += word;
            sum = (sum & 0xFFFF) + (sum >> 16);
        }
        sum = (sum & 0xFFFF) + (sum >> 16);
        return (uint)(sum + (ulong)len);
    }

    static string Sha256Hex(byte[] bytes) => System.Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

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
