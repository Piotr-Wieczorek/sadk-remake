using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sadk.Convert.Reference;

/// <summary>
/// A file of an original installation: its path below <c>data</c>, its size and SHA-256.
/// </summary>
public sealed record ReferenceFile(string Path, long Size, string Sha256);

/// <summary>
/// An executable the remake knows: <c>retail</c> (with SecuROM) or <c>drm-free</c>, and the build it is.
/// </summary>
public sealed record ReferenceExecutable(string Kind, string Sha256, string Build);

/// <summary>
/// The fingerprint of an unmodified original installation: every file below <c>data</c> by hash, and the executables of
/// that edition (docs/remake/assets.md §4.1). The remake ships these fingerprints, never the files; an installation
/// is compared against them after each conversion (<c>InstallVerification</c>).
/// </summary>
public sealed class ReferenceEdition
{
    /// <summary>
    /// Short id, also the resource name: <c>de-retail-9212</c>.
    /// </summary>
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string PatchLevel { get; set; } = "";
    public string Language { get; set; } = "";
    public List<ReferenceExecutable> Executables { get; set; } = new();
    public List<ReferenceFile> Files { get; set; } = new();

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// The editions built into the converter (embedded <c>Reference/*.json.gz</c>).
    /// </summary>
    public static IReadOnlyList<ReferenceEdition> BuiltIn { get; } = LoadBuiltIn();

    static List<ReferenceEdition> LoadBuiltIn()
    {
        var asm = typeof(ReferenceEdition).Assembly;
        var list = new List<ReferenceEdition>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("reference/") && n.EndsWith(".json.gz")).Order(StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(name)!;
            list.Add(Read(s));
        }
        return list;
    }

    public static ReferenceEdition Read(Stream gzipJson)
    {
        using var z = new GZipStream(gzipJson, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<ReferenceEdition>(z, Options) ?? throw new InvalidDataException("empty reference edition");
    }

    /// <summary>
    /// Gzipped JSON with a fixed time stamp, so the same edition gives the same bytes.
    /// </summary>
    public byte[] Write()
    {
        Files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var json = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        using var ms = new MemoryStream();
        using (var z = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true)) z.Write(json);
        return ms.ToArray();
    }

    /// <summary>
    /// The fingerprint of an installation known to be unmodified: every file below <c>data</c> hashed. <c>executables</c>
    /// names the executables of the edition with their kind (the installation's own <c>bin/SADK.exe</c> and, for example,
    /// the DRM-free one).
    /// </summary>
    public static ReferenceEdition Create(Installation install, string name, string description, IEnumerable<(string Kind, string Path)> executables)
    {
        var files = install.Files.AsParallel().Select(f =>
        {
            using var s = File.OpenRead(install.FullPath(f.Path));
            return new ReferenceFile(f.Path, f.Size, Hashing.Sha256Hex(s));
        }).ToList();
        var exes = executables.Select(e =>
        {
            using var s = File.OpenRead(e.Path);
            return new ReferenceExecutable(e.Kind, Hashing.Sha256Hex(s), Installation.KnownBuild);
        }).ToList();
        return new ReferenceEdition
        {
            Name = name, Description = description, PatchLevel = install.Identity.PatchLevel, Language = install.Identity.Language,
            Executables = exes, Files = files,
        };
    }

    /// <summary>
    /// The executable a hash belongs to, in any built-in edition.
    /// </summary>
    public static ReferenceExecutable? FindExecutable(string sha256) =>
        BuiltIn.SelectMany(e => e.Executables).FirstOrDefault(x => x.Sha256 == sha256);
}
