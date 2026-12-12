using System.Text.RegularExpressions;
using Sadk.Engine.Text;

namespace Sadk.Engine.Mods;

/// <summary>
/// What a map brings and needs of mods, said to the player before the map is entered (<see cref="MapGate.Look(string)"/>;
/// docs/remake/map-editor.md §6.1): the map lists, the match setup, the lobby.
/// </summary>
/// <param name="Map">what the package brings</param>
/// <param name="Set">the mod set for it with its code, and what it requires that is missing (<see cref="MapModSet.Missing"/>)</param>
/// <param name="Catalog">the player's mods</param>
[ModApi(Since = "0.3")]
public sealed record MapOutlook(MapBrings Map, MapModSet Set, ModCatalog Catalog)
{
    /// <summary>
    /// The map cannot be entered with the player's mods as they are.
    /// </summary>
    public bool Refused => Map.Problems.HasErrors || Set.Problems.HasErrors;

    /// <summary>
    /// Why it cannot, a line each, in the game's language where the reason is a missing mod.
    /// </summary>
    public IReadOnlyList<string> Reasons =>
        Set.Missing.Select(m => m.Text).Concat(Map.Problems.Errors.Select(p => p.Message)).ToList();

    /// <summary>
    /// One short line; empty for a map that brings and needs nothing.
    /// </summary>
    public string Line
    {
        get
        {
            if (!Map.Any) return "";
            if (Set.Missing.Count > 0) return Locale.Format("!engine.map.line.missing", string.Join(", ", Set.Missing.Select(m => TitleOf(m.Need.Id))));
            if (Map.Problems.HasErrors) return Locale.Fetch("!engine.map.line.broken");
            var mods = string.Join(", ", Map.Mods.Select(m => m.Source.Manifest.Title).Concat(Map.Required.Select(r => TitleOf(r.Id))));
            return mods.Length == 0 ? Locale.Fetch("!engine.map.line.script")
                : Locale.Format(Map.Scripts.Count > 0 ? "!engine.map.line.modsandscript" : "!engine.map.line.mods", mods);
        }
    }

    /// <summary>
    /// The whole of it, a line each; empty for a map that brings and needs nothing.
    /// </summary>
    public string Full
    {
        get
        {
            var lines = new List<string>();
            foreach (var m in Map.Mods)
            {
                var own = Catalog.Find(m.Source.Id);
                bool copy = own is null || Set.Catalog.Find(m.Source.Id)?.Origin == ModOrigin.Map;
                lines.Add(copy ? Locale.Format("!engine.map.full.carried", m.Source.Manifest.Title, m.Source.Manifest.Version)
                    : Locale.Format("!engine.map.full.installed", m.Source.Manifest.Title, own!.Manifest.Version));
            }
            foreach (var r in Map.Required)
                lines.Add(Set.Missing.FirstOrDefault(x => x.Need.Id == r.Id) is { } missing ? missing.Text
                    : Locale.Format("!engine.map.full.required", TitleOf(r.Id), Catalog.Find(r.Id)?.Manifest.Version.ToString() ?? ""));
            foreach (var s in Map.Scripts) lines.Add(Locale.Format("!engine.mapcode.script", Path.GetFileName(s.Name)));
            lines.AddRange(Map.Problems.Errors.Select(p => p.Message));
            return string.Join("\n", lines);
        }
    }

    string TitleOf(string id) => Catalog.Find(id)?.Manifest.Title ?? id;
}

/// <summary>
/// A version range in plain words, in the game's language (docs/remake/map-editor.md §6.1): <c>^1.2</c> is "1.2 and later, before 2.0".
/// A range of another form than one condition is given as it is written.
/// </summary>
public static partial class VersionWords
{
    [GeneratedRegex(@"^(\^|~|=|>=)?\s*(\d+)(?:\.(\d+))?(?:\.(\d+))?$")]
    private static partial Regex Simple();

    public static string Of(VersionRange range)
    {
        var text = range.Text;
        if (text is "" or "*" or "x" or "X") return Locale.Fetch("!engine.versions.any");
        if (Simple().Match(text) is not { Success: true } m) return text;
        var version = text[m.Groups[1].Length..].Trim();
        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        int major = Part(2), minor = Part(3), patch = Part(4);
        string Before(string next) => Locale.Format("!engine.versions.before", version, next);
        return m.Groups[1].Value switch
        {
            "=" => Locale.Format("!engine.versions.only", version),
            ">=" => Locale.Format("!engine.versions.from", version),
            "~" => Before(m.Groups[3].Success ? $"{major}.{minor + 1}" : $"{major + 1}.0"),
            _ => Before(major > 0 || !m.Groups[3].Success ? $"{major + 1}.0" : minor > 0 || !m.Groups[4].Success ? $"0.{minor + 1}" : $"0.0.{patch + 1}"),
        };
    }
}
