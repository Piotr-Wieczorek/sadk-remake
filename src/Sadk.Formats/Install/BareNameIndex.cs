namespace Sadk.Formats.Install;

/// <summary>
/// The original's file lookup (docs/remake/assets.md §5.4; formats-inventory.md §3.1): an index of every file below
/// <c>data</c>, built once, keyed by the lower-case file name; the folders a request names only decide between files of
/// the same name. <c>FileScan::ResolvePath</c> S 006ef8a0:
/// <list type="number">
/// <item><description><c>/</c> becomes <c>\</c>, the request is lower-cased, the name is the part after the last <c>\</c>;</description></item>
/// <item><description>no file of that name: nothing;</description></item>
/// <item><description>one: that file, whatever folders the request names (<c>[data]\scripts\campaignMaps\C02_11bigBUILD.lua</c> finds
/// the file in <c>maps\campaignMaps</c>);</description></item>
/// <item><description>several, and the request has no <c>\</c>: nothing;</description></item>
/// <item><description>several: the first candidate in scan order whose last folder name plus <c>\</c> occurs anywhere in the request,
/// as a plain substring (<c>PickCandidateByParentDir</c> S 006ef680; <c>maps\</c> also matches <c>campaignmaps\</c>); none:
/// nothing.</description></item>
/// </list>
/// <para>
/// The scan order is the file system's (<c>FindFirstFile</c>); NTFS sorts names upper-cased, which this index imitates
/// folder by folder. It only matters when two candidates pass the test, which no shipped reference does.
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class BareNameIndex
{
    readonly Dictionary<string, List<string>> byName = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>paths</c>: relative to <c>data</c>, '/' separated, as the installation spells them.
    /// </summary>
    public BareNameIndex(IEnumerable<string> paths)
    {
        foreach (var p in paths.OrderBy(p => p, ScanOrder.Instance))
        {
            var name = FileName(p.Replace('\\', '/')).ToLowerInvariant();
            if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<string>();
            list.Add(p);
        }
    }

    /// <summary>
    /// Every file with the request's bare name, in scan order.
    /// </summary>
    public IReadOnlyList<string> Candidates(string request) =>
        byName.TryGetValue(FileName(request.Replace('\\', '/')).ToLowerInvariant(), out var l) ? l : Array.Empty<string>();

    /// <summary>
    /// The file a request resolves to (<c>data</c>-relative), or null where the original finds nothing.
    /// </summary>
    public string? Resolve(string request) => Resolve(request, out _);

    /// <summary>
    /// As <c>Resolve</c>; <c>candidates</c> is how many files carry the bare name (more than one = a duplicate name, which the
    /// conversion report lists).
    /// </summary>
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

    /// <summary>
    /// Folder by folder, names compared upper-cased (NTFS order).
    /// </summary>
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
