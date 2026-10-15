using System.Text;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;

namespace Sadk.Viewer.Map;

/// <summary>
/// Everything a map stores about one cell, for the hover panel.
/// </summary>
public sealed class CellIndex
{
    readonly S2mMap m;
    readonly PropertyScripts props;
    readonly Dictionary<Cell, List<string>> entries = new();

    public CellIndex(S2mMap map, PropertyScripts props)
    {
        m = map; this.props = props;
        foreach (var d in m.Deposits)
            Add(d.Cell, $"deposit [b]{N("dp", d.PropertyId)}[/b] (gfx {props.Get("dp", d.PropertyId)?.GfxName}), growth {d.Growth:0.##}, fine pos {d.FinePos}");
        string[] lists = { "static", "temporary", "blocking" };
        for (int l = 0; l < 3; l++)
            foreach (var d in m.Doodads[l])
                Add(d.NearestCell(), $"doodad {N("dd", d.PropertyId)} ({lists[l]}{(d.Lifetime is { } t ? $", lifetime {t}" : "")})");
        foreach (var a in m.Animals)
        {
            var range = props.Get("an", a.PropertyId)?.Int("setRange");
            Add(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home, $"animal [b]{N("an", a.PropertyId)}[/b], home {a.Home}, roam range {range}, state {a.State}, counter {a.Counter}");
            if (a.CurrentCell != a.Home) Add(a.Home, $"home of a {N("an", a.PropertyId)}");
        }
        foreach (var s in m.Spawns)
        {
            var p = props.Get("sp", s.PropertyId);
            var ids = p?.Setters.GetValueOrDefault("addUniqueId");
            Add(s.Cell, $"spawn point [b]{N("sp", s.PropertyId)}[/b] ({p?.Raw("setType")}{(ids is null ? "" : ", spawns " + string.Join(", ", ids))})");
        }
        foreach (var h in m.Harbors)
        {
            Add(h.Cell, $"harbor [b]{props.Get("hp", unchecked((int)h.PropertyId))?.Name}[/b] id {h.Id}, {h.Exits.Count} exits");
            foreach (var e in h.Exits)
            {
                Add(e.Cell, $"harbor exit of {h.Id}" + (e.Route is { } r ? $", route {r} starts or ends here" : ", no route"));
                foreach (var d in e.Docks) Add(d.Cell, $"dock of harbor {h.Id}");
            }
        }
        foreach (var r in m.Routes)
            for (int i = 0; i < r.Path.Count; i++) Add(r.Path[i], $"ship route {r.Id}, step {i + 1} of {r.Path.Count}");
        for (int i = 0; i < m.Info.StartPositions.Count; i++) Add(m.Info.StartPositions[i], $"[b]start position {i + 1}[/b]");
        foreach (var c in m.Info.ChestPositions) Add(c, "chest candidate cell");
        foreach (var a in m.Ambients) Add(a.Cell, $"ambient sound {N("sn", a.Type)}");
    }

    void Add(Cell c, string s) { if (!entries.TryGetValue(c, out var l)) entries[c] = l = new(); l.Add(s); }
    string N(string kind, int id) => props.Get(kind, id)?.Name ?? $"{unchecked((uint)id):x8}";

    public string Describe(Cell c, MapGeometry g)
    {
        var sb = new StringBuilder();
        int i = m.CellIndex(c.X, c.Y);
        var (vx, vy) = S2mMap.CellVertex(c.X, c.Y);
        int h = m.HeightAt(vx, vy);
        sb.Append($"[b]Cell {c}[/b]  vertex ({vx}, {vy}), height {h}{(h < m.MinHeight ? " (below the water level)" : "")}\n");
        var pa = props.Get("pa", m.Patterns[i]);
        sb.Append($"pattern {pa?.Name ?? $"{m.Patterns[i]:x8}"} (gfx {pa?.GfxName})\n");
        uint bits = m.GridStates[i];
        var names = Overlays.GridBits.Where(b => (bits & b.Bit) != 0).Select(b => b.Title).ToList();
        sb.Append($"grid 0x{bits:x}: {(names.Count > 0 ? string.Join(", ", names) : "-")}\n");
        int cont = m.Continent[i];
        var ci = m.Continents.FirstOrDefault(x => x.Id == cont);
        sb.Append(cont < 0 ? "continent: none\n" : $"continent {cont} ({(ci?.IsWater == true ? "water" : "land")}, {ci?.CellCount} cells)\n");
        var r = m.GroundResources[i];
        if (r.Type != -1) sb.Append($"ground resource {props.Get("gp", r.Type)?.Name ?? $"{r.Type:x8}"} × {r.Amount}\n");
        if (m.Territory[i] != -1) sb.Append($"territory of player {m.Territory[i]}\n");
        if (entries.TryGetValue(c, out var list))
            foreach (var s in list.Take(14)) sb.Append(s + "\n");
        return sb.ToString();
    }
}
