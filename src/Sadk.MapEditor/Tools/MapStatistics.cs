using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// A row of the map's statistics: its group (<c>cells</c>, <c>resources</c>, <c>deposits</c>, <c>doodads</c>, <c>animals</c>,
/// <c>objects</c>), what it counts, and the counts: index 0 the whole map, index 1 + i the start area of start position i.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record StatisticsRow(string Group, string Name, long[] Counts);

/// <summary>
/// Tools, Statistics (docs/remake/map-editor.md §3): the map's figures, objects by kind, resources and deposits, for the whole map
/// and per player's start area. A cell belongs to the start area of the start position nearest to it
/// (<see cref="EditorStatus.NearestStart"/>, the Player area of the status bar).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapStatistics
{
    /// <summary>
    /// The figures of a map as Save would write it (<paramref name="m"/>) over the world's grids (<paramref name="map"/>):
    /// land, water and building-spot cells, the ground resources by good (cells and amount; an unlimited resource, amount 1000 or
    /// more, counts once), the deposits, doodads and animals by type, the spawn points, harbours, chest places and ambient sounds.
    /// With <paramref name="selected"/> the counts get one more column, last: what lies in the selection (the maintainer,
    /// 2026-12-10).
    /// </summary>
    public static List<StatisticsRow> Compute(S2mMap m, MapSystem map, Registry registry, Func<MapPos, bool>? selected = null)
    {
        var starts = m.Info.StartPositions.Select(MapDataLayers.Pos).ToList();
        int columns = starts.Count + 1 + (selected is null ? 0 : 1);
        // the start area of every cell: 1 + the nearest start position, 0 without start positions
        var area = new int[map.Width * map.Height];
        if (starts.Count > 0)
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    area[y * map.Width + x] = 1 + EditorStatus.NearestStart(starts, new MapPos(x, y))!.Value.Player;
        int AreaOf(MapPos c) => map.InMap(c) ? area[c.Y * map.Width + c.X] : 0;

        var rows = new Dictionary<(string Group, string Name), long[]>();
        void Add(string group, string name, MapPos cell, long count = 1)
        {
            if (!rows.TryGetValue((group, name), out var counts)) rows[(group, name)] = counts = new long[columns];
            counts[0] += count;
            if (AreaOf(cell) is var a and > 0) counts[a] += count;
            if (selected is not null && map.InMap(cell) && selected(cell)) counts[^1] += count;
        }

        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                Add("cells", map.HasBits(cell, GridBits.Water) ? "water" : "land", cell);
                string spot = EditorStatus.SpotKey(EditorOverlays.SpotFlags(query, cell));
                if (spot is not ("none" or "flag")) Add("cells", "spot." + spot, cell);
                var r = map.ResourceAt(cell);
                if (r.Type == -1 || r.Amount == 0) continue;
                string good = MapDataLayers.GoodName(registry, r.Type);
                Add("resources", good, cell);
                Add("amounts", good, cell, r.Amount >= 1000 ? 1 : r.Amount);
            }
        foreach (var d in m.Deposits) Add("deposits", MapDataLayers.Name(registry, BaseKinds.Deposit, d.PropertyId), MapDataLayers.Pos(d.Cell));
        foreach (var list in m.Doodads)
            foreach (var d in list) Add("doodads", MapDataLayers.Name(registry, BaseKinds.Doodad, d.PropertyId), MapDataLayers.DoodadCell(m, d));
        foreach (var a in m.Animals)
            Add("animals", MapDataLayers.Name(registry, BaseKinds.Animal, a.PropertyId), MapDataLayers.Pos(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home));
        foreach (var s in m.Spawns) Add("objects", "spawn." + MapDataLayers.Name(registry, BaseKinds.SpawnPointType, s.PropertyId), MapDataLayers.Pos(s.Cell));
        foreach (var h in m.Harbors) Add("objects", "harbour", MapDataLayers.Pos(h.Cell));
        foreach (var c in m.Info.ChestPositions.Distinct()) Add("objects", "chest", MapDataLayers.Pos(c));
        foreach (var a in m.Ambients) Add("objects", "ambient", MapDataLayers.Pos(a.Cell));
        Add("objects", "route", new MapPos(-1, -1), m.Routes.Count);

        string[] order = ["cells", "resources", "amounts", "deposits", "doodads", "animals", "objects"];
        string[] cells = ["land", "water", "spot.large", "spot.medium", "spot.small", "spot.mine", "spot.harbour"];
        return rows.OrderBy(r => Array.IndexOf(order, r.Key.Group)).ThenBy(r => Array.IndexOf(cells, r.Key.Name))
            .ThenBy(r => r.Key.Name, StringComparer.Ordinal)
            .Select(r => new StatisticsRow(r.Key.Group, r.Key.Name, r.Value)).ToList();
    }
}
