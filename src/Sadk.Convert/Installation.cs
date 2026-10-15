using System.Security.Cryptography;
using System.Text;
using Sadk.Formats.Container;

namespace Sadk.Convert;

/// <summary>
/// A file of the installation: its path relative to <c>data</c>, as the installation spells it, with '/'.
/// </summary>
public sealed record SourceFile(string Path, long Size, DateTime ModifiedUtc);

/// <summary>
/// The player's copy of the original (docs/remake/assets.md §2, §4.1): where it is, which build and language it
/// is, and its files below <c>data</c>. Nothing here ever writes to it.
/// </summary>
public sealed class Installation
{
    /// <summary>
    /// The build and patch level the remake knows (the reference installation; compatibility mode needs them).
    /// </summary>
    public const string KnownBuild = "34688";
    public const string KnownPatchLevel = "9212";

    public string Root { get; }
    public string Data { get; }
    public IReadOnlyList<SourceFile> Files { get; }
    readonly Dictionary<string, SourceFile> byKey;

    public InstallIdentity Identity { get; }

    Installation(string root)
    {
        Root = Path.GetFullPath(root);
        Data = Path.Combine(Root, "data");
        Files = Directory.EnumerateFiles(Data, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(i => new SourceFile(Path.GetRelativePath(Data, i.FullName).Replace('\\', '/'), i.Length, i.LastWriteTimeUtc))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();
        byKey = new(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Files) byKey.TryAdd(f.Path, f);
        Identity = InstallIdentity.Read(this);
    }

    public static bool LooksLikeInstall(string? root) =>
        !string.IsNullOrEmpty(root) && Directory.Exists(Path.Combine(root, "data", "game"));

    public static Installation Open(string root)
    {
        if (!LooksLikeInstall(root)) throw new DirectoryNotFoundException($"no installation in {root} (expected data/game)");
        return new Installation(root);
    }

    /// <summary>
    /// The places an installation is looked for when none is recorded or the recorded one is gone: the
    /// environment variable <c>SADK_INSTALL</c>, the retail default folders, <c>~/sadk_game</c> (the development copy).
    /// </summary>
    public static IEnumerable<string> KnownLocations()
    {
        if (Environment.GetEnvironmentVariable("SADK_INSTALL") is { Length: > 0 } env) yield return env;
        foreach (var drive in new[] { "C", "D", "E", "F" })
        {
            yield return $@"{drive}:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen";
            yield return $@"{drive}:\Program Files\Ubisoft\Die Siedler - Aufbruch der Kulturen";
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_game");
    }

    /// <summary>
    /// The first candidate that holds an installation, in the order given, then the known locations.
    /// </summary>
    public static Installation? Find(params string?[] candidates)
    {
        foreach (var c in candidates.Concat(KnownLocations()))
            if (LooksLikeInstall(c)) return new Installation(c!);
        return null;
    }

    public SourceFile? Get(string path) => byKey.GetValueOrDefault(path);

    public string FullPath(string path) => Path.Combine(Data, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// The file's plain bytes: containers are decrypted and their CRCs checked, plain files are returned as stored.
    /// </summary>
    public byte[] Read(string path) => Read(path, out _);

    /// <summary>
    /// As <c>Read</c>; <c>plainCrc</c> is the container header's field +0x08 (the CRC-32 of the plain bytes, which the
    /// original's build checksum XORs) or null for a plain file.
    /// </summary>
    public byte[] Read(string path, out uint? plainCrc)
    {
        var blob = File.ReadAllBytes(FullPath(path));
        if (!SadkContainer.IsEncrypted(blob)) { plainCrc = null; return blob; }
        plainCrc = BitConverter.ToUInt32(blob, 8);
        return SadkContainer.Decrypt(blob, Path.GetFileName(path));
    }

    /// <summary>
    /// Where this installation's conversion lives: a hash of its path and its identity, so two installations
    /// (another language, another patch) convert side by side (assets.md §3).
    /// </summary>
    public string InstallId
    {
        get
        {
            var text = $"{Root.Replace('\\', '/').ToLowerInvariant()}|{Identity.PatchLevel}|{Identity.Language}";
            return Hashing.Sha256Hex(Encoding.UTF8.GetBytes(text))[..16];
        }
    }
}

/// <summary>
/// Patch level, language folder and executable of an installation. The executable is recognised by its hash among the
/// reference editions' executables (<c>retail</c>, <c>drm-free</c>); its build number comes from there. Whether the data files
/// are the original's is decided after the conversion has hashed them (<c>InstallVerification</c>).
/// </summary>
public sealed record InstallIdentity(string PatchLevel, string Language, string Executable, string Build)
{
    public bool IsKnown => Build == Installation.KnownBuild && PatchLevel == Installation.KnownPatchLevel;

    public override string ToString() =>
        $"patch level {Show(PatchLevel)}, language {Show(Language)}, executable {Executable}" + (Build.Length > 0 ? $" (build {Build})" : "");

    static string Show(string s) => s.Length == 0 ? "?" : s;

    internal static InstallIdentity Read(Installation install)
    {
        var language = install.Files.Select(f => f.Path.Split('/'))
            .Where(p => p.Length > 3 && p[0].Equals("game", StringComparison.OrdinalIgnoreCase)
                        && p[1].Equals("language", StringComparison.OrdinalIgnoreCase))
            .Select(p => p[2].ToLowerInvariant()).Distinct().Order().FirstOrDefault() ?? "";
        var (exe, build) = InstallProbe.Executable(install);
        return new InstallIdentity(InstallProbe.PatchLevel(install) ?? "", language, exe, build);
    }
}
