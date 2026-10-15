using System.Security.Cryptography;
using System.Text;
using Sadk.Formats.Container;

namespace Sadk.Convert;

/// A file of the installation: its path relative to `data`, as the installation spells it, with '/'.
public sealed record SourceFile(string Path, long Size, DateTime ModifiedUtc);

/// The player's copy of the original (docs/remake/assets.md §2, §4.1): where it is, which build and language it
/// is, and its files below `data`. Nothing here ever writes to it.
public sealed class Installation
{
    /// The build and patch level the remake knows (the reference installation; compatibility mode needs them).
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

    /// The places an installation is looked for when none is recorded or the recorded one is gone: the
    /// environment variable `SADK_INSTALL`, the retail default folders, `~/sadk_game` (the development copy).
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

    /// The first candidate that holds an installation, in the order given, then the known locations.
    public static Installation? Find(params string?[] candidates)
    {
        foreach (var c in candidates.Concat(KnownLocations()))
            if (LooksLikeInstall(c)) return new Installation(c!);
        return null;
    }

    public SourceFile? Get(string path) => byKey.GetValueOrDefault(path);

    public string FullPath(string path) => Path.Combine(Data, path.Replace('/', Path.DirectorySeparatorChar));

    /// The file's plain bytes: containers are decrypted and their CRCs checked, plain files are returned as stored.
    public byte[] Read(string path) => Read(path, out _);

    /// As `Read`; `plainCrc` is the container header's field +0x08 (the CRC-32 of the plain bytes, which the
    /// original's build checksum XORs) or null for a plain file.
    public byte[] Read(string path, out uint? plainCrc)
    {
        var blob = File.ReadAllBytes(FullPath(path));
        if (!SadkContainer.IsEncrypted(blob)) { plainCrc = null; return blob; }
        plainCrc = BitConverter.ToUInt32(blob, 8);
        return SadkContainer.Decrypt(blob, Path.GetFileName(path));
    }

    /// Where this installation's conversion lives: a hash of its path and its identity, so two installations
    /// (another language, another patch) convert side by side (assets.md §3).
    public string InstallId
    {
        get
        {
            var text = $"{Root.Replace('\\', '/').ToLowerInvariant()}|{Identity.PatchLevel}|{Identity.Language}";
            return Hashing.Sha256Hex(Encoding.UTF8.GetBytes(text))[..16];
        }
    }
}

/// Patch level, language folder and executable of an installation. The executable is recognised by its hash among the
/// reference editions' executables (`retail`, `drm-free`); its build number comes from there. Whether the data files
/// are the original's is decided after the conversion has hashed them (`InstallVerification`).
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
