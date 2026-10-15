namespace Sadk.Formats.Install;

/// The original's file lookup (docs/remake/assets.md §5.4): a request is found by its bare file name through an
/// index of every file below `data`; the folders a request names only decide between files of the same name.
/// The remake applies the rule once, in the converter, to every reference of the shipped data, and in the Lua
/// host's compatibility resolver.
///
/// [provisional] The choice between several files of one name is refined after formats-inventory §3.1
/// (`FileScan::ResolvePath` S 006ef8a0, `PickCandidateByParentDir` S 006ef680).
public sealed class BareNameIndex
{
    readonly Dictionary<string, List<string>> byName = new(StringComparer.OrdinalIgnoreCase);

    /// `paths`: relative to `data`, '/' separated.
    public BareNameIndex(IEnumerable<string> paths)
    {
        foreach (var p in paths.OrderBy(p => p, StringComparer.Ordinal))
        {
            var name = FileName(p);
            if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<string>();
            list.Add(p);
        }
    }

    /// Every file with this bare name, in ordinal path order.
    public IReadOnlyList<string> Candidates(string reference) =>
        byName.TryGetValue(FileName(Normalize(reference)), out var l) ? l : Array.Empty<string>();

    /// The file a reference resolves to, as `data`-relative path, or null.
    public string? Resolve(string reference) => Resolve(reference, out _);

    /// As `Resolve`; `candidates` is how many files carry the bare name (more than one = a duplicate name, which
    /// the conversion report lists).
    public string? Resolve(string reference, out int candidates)
    {
        var r = Normalize(reference);
        var list = Candidates(r);
        candidates = list.Count;
        if (list.Count == 0) return null;
        if (list.Count == 1) return list[0];
        var folder = LastFolder(r);
        if (folder.Length > 0)
            foreach (var c in list)
                if (LastFolder(c).Contains(folder, StringComparison.OrdinalIgnoreCase)) return c;
        return list[0];
    }

    static string Normalize(string reference)
    {
        var r = reference.Replace('\\', '/').Trim();
        if (r.StartsWith("[data]", StringComparison.OrdinalIgnoreCase)) r = r[6..];
        return r.TrimStart('/');
    }

    static string FileName(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }

    static string LastFolder(string path)
    {
        int i = path.LastIndexOf('/');
        if (i <= 0) return "";
        var dir = path[..i];
        int j = dir.LastIndexOf('/');
        return j < 0 ? dir : dir[(j + 1)..];
    }
}
