// Parses every .s2m of an installation with Sadk.Formats and prints what it holds.
// Usage: dotnet run --project tools/MapCheck -- <game data folder>
using Sadk.Formats.Map;
using Sadk.Formats.Properties;

if (args.Length < 1) { Console.Error.WriteLine("usage: MapCheck <data folder>"); return 2; }
var props = PropertyScripts.Load(Path.Combine(args[0], "game", "scripts", "properties"));
foreach (var (k, v) in props.Kinds.OrderBy(k => k.Key)) Console.Write($"{k}:{v.Count} ");
Console.WriteLine();
bool HasLifetime(int id) => (props.Get("dd", id)?.Int("setLifeTime") ?? -1) >= 0;
int bad = 0, ok = 0;
var resourceCells = new SortedDictionary<string, int>(StringComparer.Ordinal);   // ground resource good -> cells, all maps
foreach (var path in Directory.EnumerateFiles(args[0], "*.s2m", SearchOption.AllDirectories).Order())
{
    try
    {
        var m = S2mReader.Load(path, HasLifetime);
        ok++;
        var unknown = new List<string>();
        if (m.Patterns.Distinct().Any(p => props.Get("pa", p) is null)) unknown.Add("pattern");
        if (m.Deposits.Any(d => props.Get("dp", d.PropertyId) is null)) unknown.Add("deposit");
        if (m.Animals.Any(a => props.Get("an", a.PropertyId) is null)) unknown.Add("animal");
        if (m.Doodads.SelectMany(l => l).Any(d => props.Get("dd", d.PropertyId) is null)) unknown.Add("doodad");
        if (m.Spawns.Any(s => props.Get("sp", s.PropertyId) is null)) unknown.Add("spawn");
        foreach (var r in m.GroundResources.Where(r => r.Amount != 0 && r.Type != -1))
        {
            var g = props.Get("gp", r.Type);
            var key = $"{g?.Variable ?? "?"} ({g?.Name ?? "?"}, {unchecked((uint)r.Type):x8})";
            resourceCells[key] = resourceCells.GetValueOrDefault(key) + 1;
        }
        Console.WriteLine($"OK {Path.GetRelativePath(args[0], path)}: {m.Info.Name} {m.Width}x{m.Height}, deposits {m.Deposits.Count}, animals {m.Animals.Count}, "
            + $"doodads {m.Doodads[0].Count}/{m.Doodads[1].Count}/{m.Doodads[2].Count}, harbors {m.Harbors.Count}, routes {m.Routes.Count}, "
            + $"spawns {m.Spawns.Count}, ambients {m.Ambients.Count}, continents {m.Continents.Count}, water preset {m.Info.WaterPreset}, "
            + $"slot tribes {string.Join("/", m.Info.Players.Take(m.Info.StartPositions.Count).Select(p => props.Get("tp", p.Tribe)?.Name ?? $"{unchecked((uint)p.Tribe):x8}").Distinct())}"
            + (unknown.Count > 0 ? $"; unknown ids: {string.Join(", ", unknown)}" : ""));
    }
    catch (Exception e) { bad++; Console.WriteLine($"BAD {Path.GetRelativePath(args[0], path)}: {e.Message}"); }
}
Console.WriteLine("ground resources (cells with an amount, all maps): "
    + string.Join(", ", resourceCells.Select(k => $"{k.Key} {k.Value}")));
Console.WriteLine($"{ok} maps parsed to the end, {bad} failed");
return bad == 0 ? 0 : 1;
