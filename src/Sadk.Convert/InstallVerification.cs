using System.Text;
using Sadk.Convert.Reference;

namespace Sadk.Convert;

public enum DifferenceKind { Changed, Missing, Added }

public sealed record FileDifference(string Path, DifferenceKind Kind, bool AffectsSimulation)
{
    public override string ToString() => $"{Kind.ToString().ToLowerInvariant()}: {Path}{(AffectsSimulation ? " (simulation)" : "")}";
}

/// <summary>
/// The comparison of an installation with the original (docs/remake/assets.md §4.1): every converted file's hash
/// against the reference edition of its language and patch level. A difference is a warning, not an error: the file
/// was converted if it parses, the player may accept it, and it changes the hash of the base game, which network games
/// compare (mods.md §9.1), so a modified installation cannot pass for an original one.
/// </summary>
public sealed class VerificationResult
{
    /// <summary>
    /// The reference compared against, or null when the remake has none for this installation.
    /// </summary>
    public string? Edition { get; set; }
    public List<FileDifference> Differences { get; set; } = new();

    /// <summary>
    /// SHA-256 over every converted source (path and hash): the base game's content as this installation gives it.
    /// </summary>
    public string ContentHash { get; set; } = "";

    /// <summary>
    /// The same over the files the original's build checksum covers (<c>scripts/**/*.lua</c>, <c>settings/**/*.xml</c>): the
    /// part of the base game that decides simulation results.
    /// </summary>
    public string SimulationHash { get; set; } = "";

    /// <summary>
    /// Whether those equal the reference edition's (an unmodified installation).
    /// </summary>
    public bool ContentIsOriginal { get; set; }
    public bool SimulationIsOriginal { get; set; }

    /// <summary>
    /// A hash of the difference list and the content; the record keeps the one the player accepted, so an accepted
    /// state is not asked about again, and any other is.
    /// </summary>
    public string DifferenceHash => Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n", Differences.Select(d => d.ToString())) + "|" + Edition + "|" + ContentHash));

    public bool HasWarnings => Edition is null || Differences.Count > 0;
}

public static class InstallVerification
{
    /// <summary>
    /// <c>hashes</c>: SHA-256 of every installation file by path (the conversion record's sources). Files the engine's ignore
    /// rules take (<see cref="ConversionKinds.BaseIgnored"/>) are left out: the base game does not convert them, so they do
    /// not change it.
    /// </summary>
    public static VerificationResult Run(Installation install, IReadOnlyDictionary<string, string> hashes, IReadOnlyList<ReferenceEdition>? editions = null)
    {
        editions ??= ReferenceEdition.BuiltIn;
        bool Counts(string path) => !ConversionKinds.BaseIgnored.Any(r => r.Matches(path));
        var mine = hashes.Where(kv => Counts(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var result = new VerificationResult
        {
            ContentHash = HashOf(mine),
            SimulationHash = HashOf(mine.Where(kv => CompatRecord.Applies(kv.Key))),
        };
        // the edition of the same language and patch level; else the one sharing most files
        var edition = editions.FirstOrDefault(e => e.Language == install.Identity.Language && e.PatchLevel == install.Identity.PatchLevel)
                      ?? editions.OrderByDescending(e => e.Files.Count(f => mine.TryGetValue(f.Path, out var h) && h == f.Sha256)).FirstOrDefault();
        if (edition is null) return result;
        result.Edition = edition.Name;
        var reference = edition.Files.Where(f => Counts(f.Path)).ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        foreach (var (path, hash) in reference)
        {
            if (!mine.TryGetValue(path, out var h)) result.Differences.Add(new FileDifference(path, DifferenceKind.Missing, CompatRecord.Applies(path)));
            else if (h != hash) result.Differences.Add(new FileDifference(path, DifferenceKind.Changed, CompatRecord.Applies(path)));
        }
        foreach (var path in mine.Keys.Where(p => !reference.ContainsKey(p)))
            result.Differences.Add(new FileDifference(path, DifferenceKind.Added, CompatRecord.Applies(path)));
        result.Differences.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        result.ContentIsOriginal = result.ContentHash == HashOf(reference);
        result.SimulationIsOriginal = result.SimulationHash == HashOf(reference.Where(kv => CompatRecord.Applies(kv.Key)));
        return result;
    }

    static string HashOf(IEnumerable<KeyValuePair<string, string>> files) =>
        Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Concat(files.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}\t{kv.Value}\n"))));
}
