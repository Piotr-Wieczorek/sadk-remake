using System.Globalization;
using System.Text.RegularExpressions;
using Sadk.Formats.Container;

namespace Sadk.Formats.Properties;

/// The ids, names and plain setter arguments of the original's property scripts
/// (`data/game/scripts/properties/*.lua`), read by pattern matching, not by running them.
///
/// This is a stopgap for tools: it sees `var = properties.xx_create("hex")` and
/// `properties.xx_setY(var, args)` calls written out in the files, nothing that a Lua helper function sets
/// (the pattern flags of `setMeadow` and friends). The remake builds its registry by running the scripts
/// (remake-architecture.md §8).
public sealed class PropertyScripts
{
    /// Records by kind prefix ("pa", "dp", "dd", "an", "sp", "hp", "gp", "sn", "tp", "sf", ...) and signed id.
    public Dictionary<string, Dictionary<int, PropertyRecord>> Kinds { get; } = new();
    readonly Dictionary<string, PropertyRecord> byVariable = new();

    public static PropertyScripts Load(string propertiesFolder)
    {
        var p = new PropertyScripts();
        var files = Directory.EnumerateFiles(propertiesFolder, "*.lua").Order(StringComparer.OrdinalIgnoreCase).ToList();
        var sources = files.Select(f => StripComments(System.Text.Encoding.Latin1.GetString(SadkContainer.ReadFile(f)))).ToList();
        // Creates first in every file, then setters: some ids are created in one file and set in another.
        foreach (var s in sources)
            foreach (Match m in Create.Matches(s))
            {
                var rec = new PropertyRecord(m.Groups[2].Value, m.Groups[1].Value,
                    unchecked((int)uint.Parse(m.Groups[3].Value, NumberStyles.HexNumber)));
                if (!p.Kinds.TryGetValue(rec.Kind, out var kind)) p.Kinds[rec.Kind] = kind = new();
                kind[rec.Id] = rec;
                p.byVariable[rec.Variable] = rec;
            }
        foreach (var s in sources)
            foreach (Match m in Setter.Matches(s))
                if (p.byVariable.TryGetValue(m.Groups[3].Value, out var rec))
                {
                    var key = m.Groups[2].Value;
                    if (!rec.Setters.TryGetValue(key, out var list)) rec.Setters[key] = list = new();
                    list.Add(m.Groups[4].Value.Trim());
                }
        return p;
    }

    public PropertyRecord? Get(string kind, int id) =>
        Kinds.TryGetValue(kind, out var k) && k.TryGetValue(id, out var r) ? r : null;

    public PropertyRecord? ByVariable(string name) => byVariable.GetValueOrDefault(name);

    static readonly Regex Create = new(@"(\w+)\s*=\s*properties\.(\w+?)_create\s*\(\s*""([0-9a-fA-F]+)""\s*\)", RegexOptions.Compiled);
    static readonly Regex Setter = new(@"properties\.(\w+?)_(\w+)\s*\(\s*(\w+)\s*(?:,([^)]*))?\)", RegexOptions.Compiled);
    /// Removes Lua comments (`-- …` to the end of the line, `--[[ … ]]`), leaving string literals alone: names
    /// such as "--SnowFirC straight pos" start with two dashes.
    static string StripComments(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '"' or '\'')
            {
                int j = i + 1;
                while (j < s.Length && s[j] != c && s[j] != '\n') j += s[j] == '\\' ? 2 : 1;
                j = Math.Min(j, s.Length - 1);
                sb.Append(s, i, j - i + 1);
                i = j;
            }
            else if (c == '-' && i + 1 < s.Length && s[i + 1] == '-')
            {
                int end = string.CompareOrdinal(s, i, "--[[", 0, 4) == 0 ? s.IndexOf("]]", i + 4, StringComparison.Ordinal) : -1;
                if (end >= 0) i = end + 1;
                else { int nl = s.IndexOf('\n', i); i = nl < 0 ? s.Length : nl - 1; }
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

public sealed class PropertyRecord
{
    public string Kind { get; }
    public string Variable { get; }
    public int Id { get; }
    /// Setter name ("setGfxName") → the raw argument text after the record, one entry per call.
    public Dictionary<string, List<string>> Setters { get; } = new();

    public PropertyRecord(string kind, string variable, int id) { Kind = kind; Variable = variable; Id = id; }

    public string? Raw(string setter) => Setters.TryGetValue(setter, out var l) ? l[0] : null;
    /// The first argument as a string literal ("Wheatfield" of `dp_setGfxName(field_01, "Wheatfield", 0)`).
    public string? Text(string setter)
    {
        var raw = Raw(setter);
        if (raw is null) return null;
        var m = Regex.Match(raw, "^\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : null;
    }
    public int? Int(string setter) =>
        int.TryParse(Raw(setter)?.Split(',')[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;
    public bool Flag(string setter) => Raw(setter)?.Split(',')[0].Trim() == "true";

    public string Name => Text("setName") ?? Variable;
    public string? GfxName => Text("setGfxName");
    public override string ToString() => Name;
}
