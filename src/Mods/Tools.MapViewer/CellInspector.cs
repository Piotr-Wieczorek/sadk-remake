using System.Text;
using Core.Game.Rendering;
using Sadk.Engine.Content;
using Sadk.Formats.Map;
using static Tools.MapViewer.Overlays;
using FinePos = Sadk.Engine.Simulation.FinePos;
using HexGrid = Sadk.Engine.Simulation.HexGrid;
using MapPos = Sadk.Engine.Simulation.MapPos;

namespace Tools.MapViewer;

/// <summary>
/// Everything a map stores about one cell, for the inspector: the cell's own grids (height, pattern, grid bits,
/// continent, ground resource, territory) and every listed thing on it (deposits, doodads, animals and their homes, spawn
/// points, harbours, exits, docks, route steps, start and chest positions, ambient sounds), indexed by cell once.
/// </summary>
public sealed class CellInspector
{
    readonly S2mMap m;
    readonly Overlays names;
    readonly Dictionary<Cell, List<string>> entries = new();

    /// <summary>
    /// Indexes the listed things of <paramref name="map"/>; <paramref name="names"/> gives their names.
    /// </summary>
    public CellInspector(MapData map, Overlays names)
    {
        m = map.Map;
        this.names = names;
        foreach (var d in m.Deposits)
            Add(d.Cell, T("!tools.mapviewer.cell.deposit", N(BaseKinds.Deposit, d.PropertyId),
                names.Def<DepositDef>(BaseKinds.Deposit, d.PropertyId)?.GfxName, d.Growth.ToString("0.##"), d.FinePos));
        string[] lists = { T("!tools.mapviewer.cell.static"), T("!tools.mapviewer.cell.temporary"), T("!tools.mapviewer.cell.blocking") };
        for (int l = 0; l < 3; l++)
            foreach (var d in m.Doodads[l])
                Add(DoodadCell(m, d), T("!tools.mapviewer.cell.doodad", N(BaseKinds.Doodad, d.PropertyId), lists[l],
                    d.Lifetime is { } t ? T("!tools.mapviewer.cell.lifetime", t) : ""));
        foreach (var a in m.Animals)
        {
            var range = names.Def<AnimalDef>(BaseKinds.Animal, a.PropertyId)?.Range;
            Add(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home, T("!tools.mapviewer.cell.animal", N(BaseKinds.Animal, a.PropertyId), a.Home, range, a.State, a.Counter));
            if (a.CurrentCell != a.Home) Add(a.Home, T("!tools.mapviewer.cell.animalhome", N(BaseKinds.Animal, a.PropertyId)));
        }
        foreach (var s in m.Spawns)
        {
            var p = names.Def<SpawnPointTypeDef>(BaseKinds.SpawnPointType, s.PropertyId);
            var ids = p is null || p.UniqueIds.Count == 0 ? "" : T("!tools.mapviewer.cell.spawns", string.Join(", ", p.UniqueIds.Select(r => r.Key)));
            Add(s.Cell, T("!tools.mapviewer.cell.spawn", N(BaseKinds.SpawnPointType, s.PropertyId), p?.Type, ids));
        }
        foreach (var h in m.Harbors)
        {
            Add(h.Cell, T("!tools.mapviewer.cell.harbour", N(BaseKinds.Harbour, unchecked((int)h.PropertyId)), h.Id, h.Exits.Count));
            foreach (var e in h.Exits)
            {
                Add(e.Cell, T("!tools.mapviewer.cell.exit", h.Id) + (e.Route is { } r ? T("!tools.mapviewer.cell.exitroute", r) : T("!tools.mapviewer.cell.exitnoroute")));
                foreach (var d in e.Docks) Add(d.Cell, T("!tools.mapviewer.cell.dock", h.Id));
            }
        }
        foreach (var r in m.Routes)
            for (int i = 0; i < r.Path.Count; i++) Add(r.Path[i], T("!tools.mapviewer.cell.route", r.Id, i + 1, r.Path.Count));
        for (int i = 0; i < m.Info.StartPositions.Count; i++) Add(m.Info.StartPositions[i], T("!tools.mapviewer.cell.start", i + 1));
        foreach (var c in m.Info.ChestPositions) Add(c, T("!tools.mapviewer.cell.chest"));
        foreach (var a in m.Ambients) Add(a.Cell, T("!tools.mapviewer.cell.ambient", N(BaseKinds.Sound, a.Type)));
    }

    /// <summary>
    /// The cell a doodad belongs to: the nearest cell to its vertex, the original's rule (<see cref="HexGrid.NearestCell"/>).
    /// </summary>
    internal static Cell DoodadCell(S2mMap map, Doodad d)
    {
        var c = HexGrid.NearestCell(new FinePos(d.FinePos.X, d.FinePos.Y), map.Width, map.Height);
        return new Cell(c.X, c.Y);
    }

    void Add(Cell c, string s) { if (!entries.TryGetValue(c, out var l)) entries[c] = l = new(); l.Add(s); }
    string N(string kind, int id) => names.Name(kind, id);

    /// <summary>
    /// The inspector's text (BBCode) for cell <paramref name="c"/>.
    /// </summary>
    public string Describe(Cell c)
    {
        var sb = new StringBuilder();
        int i = m.CellIndex(c.X, c.Y);
        var (vx, vy) = HexGrid.SampleVertex(new MapPos(c.X, c.Y));
        int h = m.HeightAt(vx, vy);
        sb.Append(T("!tools.mapviewer.cell.head", c, vx, vy, h)).Append(h < m.MinHeight ? T("!tools.mapviewer.cell.underwater") : "").Append('\n');
        sb.Append(T("!tools.mapviewer.cell.pattern", N(BaseKinds.Pattern, m.Patterns[i]), names.Def<PatternDef>(BaseKinds.Pattern, m.Patterns[i])?.GfxName)).Append('\n');
        uint bits = m.GridStates[i];
        var set = GridBits.Where(b => (bits & b.Bit) != 0).Select(b => Sadk.Engine.Text.Locale.Fetch($"!tools.mapviewer.layer.{b.Key}")).ToList();
        sb.Append(T("!tools.mapviewer.cell.grid", bits.ToString("x"), set.Count > 0 ? string.Join(", ", set) : "-")).Append('\n');
        int cont = m.Continent[i];
        var ci = m.Continents.FirstOrDefault(x => x.Id == cont);
        sb.Append(cont < 0 ? T("!tools.mapviewer.cell.nocontinent")
            : T("!tools.mapviewer.cell.continent", cont, ci?.IsWater == true ? T("!tools.mapviewer.cell.water") : T("!tools.mapviewer.cell.land"), ci?.CellCount)).Append('\n');
        var r = m.GroundResources[i];
        if (r.Type != -1) sb.Append(T("!tools.mapviewer.cell.resource", names.GoodName(r.Type), r.Amount)).Append('\n');
        if (m.Territory[i] != -1) sb.Append(T("!tools.mapviewer.cell.territory", m.Territory[i])).Append('\n');
        if (entries.TryGetValue(c, out var list))
            foreach (var s in list.Take(14)) sb.Append(s).Append('\n');
        return sb.ToString();
    }
}
