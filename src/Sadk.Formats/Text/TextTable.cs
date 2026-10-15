namespace Sadk.Formats.Text;

/// <summary>
/// A language text table read with the original's rules (<c>LoadTextFile</c> S 004966d0, <c>SetText</c> S 004963a0;
/// formats-inventory.md §3.9): with CR LF line ends every CR goes, CR-only text has its CRs turned into LF; empty
/// lines and lines starting with <c>;</c>, <c>#</c> or <c>//</c> are skipped; the key is the text before the first TAB, the value
/// the text after the last TAB; a line without a TAB is key and value at once; an empty key is skipped; the two
/// characters <c>\n</c> become a line break; a later key replaces an earlier one.
/// </summary>
public static class TextTable
{
    public static IEnumerable<(string Key, string Value)> Entries(string text)
    {
        text = text.Contains("\r\n") ? text.Replace("\r", "") : text.Replace('\r', '\n');
        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0 || line[0] is ';' or '#' || line.StartsWith("//", StringComparison.Ordinal)) continue;
            int first = line.IndexOf('\t'), last = line.LastIndexOf('\t');
            var key = first < 0 ? line : line[..first];
            if (key.Length == 0) continue;
            var value = last < 0 ? line : line[(last + 1)..];
            yield return (key, value.Replace("\\n", "\n"));
        }
    }

    /// <summary>
    /// Every key with its last value.
    /// </summary>
    public static Dictionary<string, string> Parse(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in Entries(text)) d[k] = v;
        return d;
    }
}
