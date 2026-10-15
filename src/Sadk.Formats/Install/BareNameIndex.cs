namespace Sadk.Formats.Install;

/// The original's file lookup (docs/remake/assets.md §5.4; formats-inventory.md §3.1): an index of every file below
/// `data`, built once, keyed by the lower-case file name; the folders a request names only decide between files of
/// the same name. `FileScan::ResolvePath` S 006ef8a0:
///
/// 1. `/` becomes `\`, the request is lower-cased, the name is the part after the last `\`;
/// 2. no file of that name: nothing;
/// 3. one: that file, whatever folders the request names (`[data]\scripts\campaignMaps\C02_11bigBUILD.lua` finds
///    the file in `maps\campaignMaps`);
/// 4. several, and the request has no `\`: nothing;
/// 5. several: the first candidate in scan order whose last folder name plus `\` occurs anywhere in the request,
///    as a plain substring (`PickCandidateByParentDir` S 006ef680; `maps\` also matches `campaignmaps\`); none:
///    nothing.
///
/// The scan order is the file system's (`FindFirstFile`); NTFS sorts names upper-cased, which this index imitates
/// folder by folder. It only matters when two candidates pass the test, which no shipped reference does.
public sealed class BareNameIndex
{
    readonly Dictionary<string, List<string>> byName = new(StringComparer.Ordinal);

    /// `paths`: relative to `data`, '/' separated, as the installation spells them.
    public BareNameIndex(IEnumerable<string> paths)
    {
        foreach (var p in paths.OrderBy(p => p, ScanOrder.Instance))
        {
            var name = FileName(p.Replace('\\', '/')).ToLowerInvariant();
            if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<string>();
            list.Add(p);
        }
    }

    /// Every file with the request's bare name, in scan order.
    public IReadOnlyList<string> Candidates(string request) =>
        byName.TryGetValue(FileName(request.Replace('\\', '/')).ToLowerInvariant(), out var l) ? l : Array.Empty<string>();

    /// The file a request resolves to (`data`-relative), or null where the original finds nothing.
    public string? Resolve(string request) => Resolve(request, out _);

    /// As `Resolve`; `candidates` is how many files carry the bare name (more than one = a duplicate name, which the
    /// conversion report lists).
    public string? Resolve(string request, out int candidates)
    {
        var list = Candidates(request);
        candidates = list.Count;
        if (list.Count == 0) return null;
        if (list.Count == 1) return list[0];
        var r = request.Replace('/', '\\').ToLowerInvariant();
        if (!r.Contains('\\')) return null;
        foreach (var c in list)
        {
            var folder = LastFolder(c).ToLowerInvariant();
            if (folder.Length > 0 && r.Contains(folder + "\\", StringComparison.Ordinal)) return c;
        }
        return null;
    }

    static string FileName(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }

    static string LastFolder(string path)
    {
        var p = path.Replace('\\', '/');
        int i = p.LastIndexOf('/');
        if (i <= 0) return "";
        var dir = p[..i];
        int j = dir.LastIndexOf('/');
        return j < 0 ? dir : dir[(j + 1)..];
    }

    /// Folder by folder, names compared upper-cased (NTFS order).
    sealed class ScanOrder : IComparer<string>
    {
        public static readonly ScanOrder Instance = new();

        public int Compare(string? a, string? b)
        {
            var x = a!.Replace('\\', '/').Split('/');
            var y = b!.Replace('\\', '/').Split('/');
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                int c = string.CompareOrdinal(x[i].ToUpperInvariant(), y[i].ToUpperInvariant());
                if (c != 0) return c;
            }
            return x.Length.CompareTo(y.Length);
        }
    }
}
