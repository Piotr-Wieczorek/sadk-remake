using System.Globalization;

namespace Sadk.Engine.Mods;

/// <summary>
/// A semantic version <c>major.minor.patch[-prerelease]</c> (mods.md §3); build metadata after <c>+</c> is ignored.
/// </summary>
public readonly record struct SemVer(int Major, int Minor, int Patch, string Prerelease = "") : IComparable<SemVer>
{
    public static SemVer Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"not a version: \"{text}\"");

    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        int plus = t.IndexOf('+');
        if (plus >= 0) t = t[..plus];
        string pre = "";
        int dash = t.IndexOf('-');
        if (dash >= 0) { pre = t[(dash + 1)..]; t = t[..dash]; }
        var parts = t.Split('.');
        if (parts.Length is < 1 or > 3) return false;
        var n = new int[3];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return false;
        version = new SemVer(n[0], n[1], n[2], pre);
        return true;
    }

    /// <summary>
    /// Release &gt; pre-release of the same numbers; pre-releases compare field by field (numeric fields as numbers).
    /// </summary>
    public int CompareTo(SemVer o)
    {
        int c = Major.CompareTo(o.Major);
        if (c == 0) c = Minor.CompareTo(o.Minor);
        if (c == 0) c = Patch.CompareTo(o.Patch);
        if (c != 0) return c;
        if (Prerelease == o.Prerelease) return 0;
        if (Prerelease.Length == 0) return 1;
        if (o.Prerelease.Length == 0) return -1;
        var a = Prerelease.Split('.');
        var b = o.Prerelease.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool na = int.TryParse(a[i], out int ia), nb = int.TryParse(b[i], out int ib);
            c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Prerelease.Length > 0 ? "-" + Prerelease : "");
}

/// <summary>
/// A version range in the npm/Cargo syntax (mods.md §3): <c>^1.2</c>, <c>~1.2.3</c>, <c>&gt;=1.2 &lt;2</c>, <c>1.x</c>, <c>1.*</c>, <c>*</c>, <c>=1.2.3</c>,
/// a bare version (= <c>^version</c>, Cargo's rule), and alternatives with <c>||</c>.
/// </summary>
public sealed class VersionRange
{
    readonly List<List<(string Op, SemVer V)>> alternatives = new();
    public string Text { get; }

    VersionRange(string text) => Text = text;

    public static VersionRange Any { get; } = Parse("*");

    public static VersionRange Parse(string text)
    {
        var range = new VersionRange(text.Trim());
        foreach (var alt in range.Text.Split("||"))
        {
            var conds = new List<(string, SemVer)>();
            foreach (var raw in alt.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                conds.AddRange(Expand(raw));
            range.alternatives.Add(conds);
        }
        return range;
    }

    static IEnumerable<(string, SemVer)> Expand(string token)
    {
        if (token is "*" or "x" or "X") yield break;
        string op = "";
        foreach (var o in new[] { ">=", "<=", ">", "<", "=", "^", "~" })
            if (token.StartsWith(o, StringComparison.Ordinal)) { op = o; token = token[o.Length..]; break; }
        var parts = token.Split('.');
        int given = parts.TakeWhile(p => p is not ("x" or "X" or "*")).Count();
        var v = SemVer.Parse(string.Join('.', parts.Take(Math.Max(1, given))));
        if (op is "" && given < 3 && parts.Length > given) op = "x";      // 1.x, 1.2.*
        switch (op)
        {
            case "" or "^":
                yield return (">=", v);
                yield return ("<", v.Major > 0 || given == 1 ? new SemVer(v.Major + 1, 0, 0)
                                  : v.Minor > 0 || given == 2 ? new SemVer(0, v.Minor + 1, 0) : new SemVer(0, 0, v.Patch + 1));
                break;
            case "~":
                yield return (">=", v);
                yield return ("<", given >= 2 ? new SemVer(v.Major, v.Minor + 1, 0) : new SemVer(v.Major + 1, 0, 0));
                break;
            case "x":
                yield return (">=", v);
                yield return ("<", given == 1 ? new SemVer(v.Major + 1, 0, 0) : new SemVer(v.Major, v.Minor + 1, 0));
                break;
            case "=":
                yield return ("=", v);
                break;
            default:
                yield return (op, v);
                break;
        }
    }

    /// <summary>
    /// The range holds every version: <c>*</c>, <c>x</c>, or an alternative without a bound (a dependency written without a
    /// <c>version</c> is <see cref="Any"/>).
    /// </summary>
    public bool Unbounded => alternatives.Count == 0 || alternatives.Exists(conds => conds.Count == 0);

    public bool Contains(SemVer v) => alternatives.Count == 0 || alternatives.Any(conds => conds.All(c => c.Op switch
    {
        ">=" => v >= c.V, ">" => v > c.V, "<=" => v <= c.V, "<" => v < c.V, "=" => v.CompareTo(c.V) == 0,
        _ => false,
    }));

    public override string ToString() => Text;
}
