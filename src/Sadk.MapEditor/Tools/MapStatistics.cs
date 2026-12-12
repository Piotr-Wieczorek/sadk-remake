using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// A row of the map's statistics: its group, what it counts, and the counts: index 0 the whole map, index 1 + i the start area
/// of start position i, and with a selection a last index for what lies in it. The groups: <c>cells</c> (land, water, the
/// building spots by size), <c>resources</c> (ground resources, cells), <c>resources.water</c> (of those, the cells that are
/// water: a good's ground), <c>amounts</c> (ground resources, amount; unlimited counts once), <c>textures</c> (cells by ground
/// pattern), <c>deposits</c>, <c>doodads</c>, <c>blockingdoodads</c>, <c>animals</c>, <c>caves</c> (animal spawn points),
/// <c>ambients</c> (ambient sounds by sound), <c>buildings</c> (the map's own buildings by name), <c>objects</c> (other spawn points,
/// harbours, chest places, ship routes, the map's own ships and chests).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record StatisticsRow(string Group, string Name, long[] Counts);

/// <summary>
/// The heights of a map for one scope of the statistics (the whole map, a start area, the selection): the lowest, highest and
/// mean height of its vertices and how many lie in each bin of the map's whole range (<see cref="HeightStatistics"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record HeightScope(int Min, int Max, double Mean, long Vertices, long[] Bins);

/// <summary>
/// The heights of a map (Tools, Statistics: its heights' distribution): the range all scopes share (<see cref="Low"/> ..
/// <see cref="High"/>, split into equal bins), the water level, and per scope as the rows' counts are indexed
/// (<see cref="StatisticsRow"/>) the figures (<see cref="HeightScope"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record HeightStatistics(int Low, int High, int WaterLevel, IReadOnlyList<HeightScope> Scopes)
{
    /// <summary>
    /// The lowest height of a bin of <paramref name="bins"/>.
    /// </summary>
    public double BinStart(int bin, int bins) => Low + (High - Low + 1) * (double)bin / bins;
}

/// <summary>
/// Tools, Statistics (docs/remake/map-editor.md §3): the map's figures, objects by kind, resources and deposits, textures and
/// heights, for the whole map and per player's start area. A cell belongs to the start area of the start position nearest to it
/// (<see cref="EditorStatus.NearestStart"/>, the Player area of the status bar).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapStatistics
{
    /// <summary>
    /// The scope of every cell, as the counts are indexed: 1 + the nearest start position's index, 0 without start positions.
    /// </summary>
    static int[] Areas(S2mMap m, MapSystem map)
    {
        var starts = m.Info.StartPositions.Select(MapDataLayers.Pos).ToList();
        var area = new int[map.Width * map.Height];
        if (starts.Count > 0)
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    area[y * map.Width + x] = 1 + EditorStatus.NearestStart(starts, new MapPos(x, y))!.Value.Player;
        return area;
    }

    /// <summary>
    /// The figures of a map as Save would write it (<paramref name="m"/>) over the world's grids (<paramref name="map"/>): the
    /// groups of <see cref="StatisticsRow"/>. With <paramref name="selected"/> the counts get one more column, last: what lies in
    /// the selection (the maintainer, 2026-12-10).
    /// </summary>
    public static List<StatisticsRow> Compute(S2mMap m, MapSystem map, Registry registry, Func<MapPos, bool>? selected = null)
    {
        int columns = m.Info.StartPositions.Count + 1 + (selected is null ? 0 : 1);
        var area = Areas(m, map);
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
        var patternNames = new Dictionary<int, string>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                bool water = map.HasBits(cell, GridBits.Water);
                Add("cells", water ? "water" : "land", cell);
                string spot = EditorStatus.SpotKey(EditorOverlays.SpotFlags(query, cell));
                if (spot is not ("none" or "flag")) Add("cells", "spot." + spot, cell);
                int pattern = map.PatternAt(cell);
                if (!patternNames.TryGetValue(pattern, out var patternName))
                    patternNames[pattern] = patternName = MapDataLayers.Name(registry, BaseKinds.Pattern, pattern);
                Add("textures", patternName, cell);
                var r = map.ResourceAt(cell);
                if (r.Type == -1 || r.Amount == 0) continue;
                string good = MapDataLayers.GoodName(registry, r.Type);
                Add("resources", good, cell);
                if (water) Add("resources.water", good, cell);
                Add("amounts", good, cell, r.Amount >= 1000 ? 1 : r.Amount);
            }
        foreach (var d in m.Deposits) Add("deposits", MapDataLayers.Name(registry, BaseKinds.Deposit, d.PropertyId), MapDataLayers.Pos(d.Cell));
        foreach (var list in m.Doodads)
            foreach (var d in list)
            {
                bool blocking = MapDataLayers.Def<DoodadDef>(registry, BaseKinds.Doodad, d.PropertyId) is { Blocking: true };
                Add(blocking ? "blockingdoodads" : "doodads", MapDataLayers.Name(registry, BaseKinds.Doodad, d.PropertyId), MapDataLayers.DoodadCell(m, d));
            }
        foreach (var a in m.Animals)
            Add("animals", MapDataLayers.Name(registry, BaseKinds.Animal, a.PropertyId), MapDataLayers.Pos(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home));
        foreach (var s in m.Spawns)
        {
            string name = MapDataLayers.Name(registry, BaseKinds.SpawnPointType, s.PropertyId);
            if (MapDataLayers.Def<SpawnPointTypeDef>(registry, BaseKinds.SpawnPointType, s.PropertyId) is { Type: SpawnType.Animal })
                Add("caves", name, MapDataLayers.Pos(s.Cell));
            else Add("objects", "spawn." + name, MapDataLayers.Pos(s.Cell));
        }
        foreach (var h in m.Harbors) Add("objects", "harbour", MapDataLayers.Pos(h.Cell));
        foreach (var c in m.Info.ChestPositions.Distinct()) Add("objects", "chest", MapDataLayers.Pos(c));
        foreach (var a in m.Ambients) Add("ambients", MapDataLayers.Name(registry, BaseKinds.Sound, a.Type), MapDataLayers.Pos(a.Cell));
        Add("objects", "route", new MapPos(-1, -1), m.Routes.Count);
        foreach (var (group, name, cell) in PlacedNames.Count(m, registry)) Add(group, name, cell);

        string[] order = ["cells", "resources", "resources.water", "amounts", "textures", "deposits", "doodads", "blockingdoodads",
            "animals", "caves", "ambients", "buildings", "objects"];
        string[] cells = ["land", "water", "spot.large", "spot.medium", "spot.small", "spot.mine", "spot.harbour"];
        return rows.OrderBy(r => Array.IndexOf(order, r.Key.Group)).ThenBy(r => Array.IndexOf(cells, r.Key.Name))
            .ThenBy(r => r.Key.Name, StringComparer.Ordinal)
            .Select(r => new StatisticsRow(r.Key.Group, r.Key.Name, r.Value)).ToList();
    }

    /// <summary>
    /// The heights of every vertex, in <paramref name="bins"/> equal bins over the map's whole range, for the whole map, each
    /// start area (a vertex belongs to its nearest cell's) and, with <paramref name="selected"/>, the selection: the scopes in the
    /// order of <see cref="Compute"/>'s counts. A scope without vertices has its range's ends as 0.
    /// </summary>
    public static HeightStatistics Heights(S2mMap m, MapSystem map, int bins, Func<MapPos, bool>? selected = null)
    {
        int columns = m.Info.StartPositions.Count + 1 + (selected is null ? 0 : 1);
        var area = Areas(m, map);
        int low = int.MaxValue, high = int.MinValue;
        for (int vy = 0; vy < map.VertexHeight; vy++)
            for (int vx = 0; vx < map.VertexWidth; vx++)
            {
                int h = map.HeightAt(new FinePos(vx, vy));
                low = Math.Min(low, h);
                high = Math.Max(high, h);
            }
        if (low > high) low = high = 0;
        var min = Enumerable.Repeat(int.MaxValue, columns).ToArray();
        var max = Enumerable.Repeat(int.MinValue, columns).ToArray();
        var sum = new double[columns];
        var count = new long[columns];
        var counts = Enumerable.Range(0, columns).Select(_ => new long[bins]).ToArray();
        double width = (high - low + 1) / (double)bins;
        void Add(int column, int h, int bin)
        {
            min[column] = Math.Min(min[column], h);
            max[column] = Math.Max(max[column], h);
            sum[column] += h;
            count[column]++;
            counts[column][bin]++;
        }
        for (int vy = 0; vy < map.VertexHeight; vy++)
            for (int vx = 0; vx < map.VertexWidth; vx++)
            {
                var v = new FinePos(vx, vy);
                int h = map.HeightAt(v);
                int bin = Math.Clamp((int)((h - low) / width), 0, bins - 1);
                var cell = HexGrid.NearestCell(v, map.Width, map.Height);
                Add(0, h, bin);
                if (area[cell.Y * map.Width + cell.X] is var a and > 0) Add(a, h, bin);
                if (selected is not null && selected(cell)) Add(columns - 1, h, bin);
            }
        var scopes = Enumerable.Range(0, columns).Select(i => count[i] == 0
            ? new HeightScope(0, 0, 0, 0, counts[i])
            : new HeightScope(min[i], max[i], sum[i] / count[i], count[i], counts[i])).ToList();
        return new HeightStatistics(low, high, map.WaterLevel, scopes);
    }
}
