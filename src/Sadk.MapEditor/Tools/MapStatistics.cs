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
    /// What counts the rows (<see cref="StatisticsSource"/>), each source asked in its order: core.mapeditor's the cells (water and
    /// land, building spots, textures, ground resources and their amounts), the objects of the map file (deposits, doodads, animals,
    /// caves and other spawn points, harbours, chest positions, ambient sounds, routes) and the buildings, ships and chests.
    /// <code><![CDATA[
    /// ctx.Register(MapStatistics.Sources, new StatisticsSource("mymod.beacons", 1000, n =>
    /// {
    ///     foreach (var b in Beacons.Of(n.Map)) n.Add("mymod.beacons", b.Name, b.Cell);
    /// }));
    /// ctx.Register(MapStatistics.Groups, new StatisticsGroup("mymod.beacons", 1000, "!mymod.stats.beacons") { Card = 1000 });
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<StatisticsSource> Sources = EditorEntries.Key<StatisticsSource>("core.mapeditor.statisticsSources");

    /// <summary>
    /// The groups of the rows (<see cref="StatisticsGroup"/>): their order, their names and which the window shows as a card. A row of
    /// a group not registered comes after the registered ones and has no card.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<StatisticsGroup> Groups = EditorEntries.Key<StatisticsGroup>("core.mapeditor.statisticsGroups");

    /// <summary>
    /// core.mapeditor's sources (<see cref="Sources"/>).
    /// </summary>
    public static IReadOnlyList<StatisticsSource> OwnSources { get; } =
    [
        new("core.mapeditor.statistics.cells", 100, CountCells),
        new("core.mapeditor.statistics.objects", 200, CountObjects),
        new("core.mapeditor.statistics.placed", 300, n =>
        {
            foreach (var (group, name, cell) in PlacedNames.Count(n.Map, n.Registry)) n.Add(group, name, cell);
        }),
    ];

    /// <summary>
    /// core.mapeditor's groups (<see cref="Groups"/>) in the rows' order; the window's cards in the order of
    /// <see cref="StatisticsGroup.Card"/>.
    /// </summary>
    public static IReadOnlyList<StatisticsGroup> OwnGroups { get; } =
    [
        new("cells", 100, "!core.mapeditor.stats.group.cells") { First = ["land", "water", "spot.large", "spot.medium", "spot.small", "spot.mine", "spot.harbour"] },
        new("resources", 200, "!core.mapeditor.stats.group.resources") { Card = 600 },
        new("resources.water", 300, "!core.mapeditor.stats.group.resources.water"),
        new("amounts", 400, "!core.mapeditor.stats.group.amounts"),
        new("textures", 500, "!core.mapeditor.stats.group.textures") { Card = 800 },
        new("deposits", 600, "!core.mapeditor.stats.group.deposits") { Card = 300 },
        new("doodads", 700, "!core.mapeditor.stats.group.doodads") { Card = 100 },
        new("blockingdoodads", 800, "!core.mapeditor.stats.group.blockingdoodads") { Card = 200 },
        new("animals", 900, "!core.mapeditor.stats.group.animals") { Card = 400 },
        new("caves", 1000, "!core.mapeditor.stats.group.caves") { Card = 500 },
        new("ambients", 1100, "!core.mapeditor.stats.group.ambients") { Card = 700 },
        new("buildings", 1200, "!core.mapeditor.stats.group.buildings") { Card = 900 },
        new("objects", 1300, "!core.mapeditor.stats.group.objects") { Card = 1000 },
    ];

    /// <summary>
    /// The figures of a map as Save would write it (<paramref name="m"/>) over the world's grids (<paramref name="map"/>): the
    /// rows every source counts (<see cref="Sources"/>), by their groups' order (<see cref="Groups"/>), within a group the names it
    /// puts first, then by name. With <paramref name="selected"/> the counts get one more column, last: what lies in the selection
    /// (the maintainer, 2026-12-10).
    /// </summary>
    public static List<StatisticsRow> Compute(S2mMap m, MapSystem map, Registry registry, Func<MapPos, bool>? selected = null)
    {
        int columns = m.Info.StartPositions.Count + 1 + (selected is null ? 0 : 1);
        var area = Areas(m, map);
        int AreaOf(MapPos c) => map.InMap(c) ? area[c.Y * map.Width + c.X] : 0;

        var rows = new Dictionary<(string Group, string Name), long[]>();
        void Add(string group, string name, MapPos cell, long count)
        {
            if (!rows.TryGetValue((group, name), out var counts)) rows[(group, name)] = counts = new long[columns];
            counts[0] += count;
            if (AreaOf(cell) is var a and > 0) counts[a] += count;
            if (selected is not null && map.InMap(cell) && selected(cell)) counts[^1] += count;
        }
        var counter = new StatisticsCount(m, map, registry, Add);
        foreach (var source in Sources.All()) source.Count(counter);

        var groups = Groups.All().ToList();
        int GroupOrder(string group) => groups.FindIndex(g => g.Id == group) is var i and >= 0 ? i : groups.Count;
        int NameOrder(string group, string name) => groups.Find(g => g.Id == group)?.First is { } first ? Array.IndexOf(first.ToArray(), name) : -1;
        return rows.OrderBy(r => GroupOrder(r.Key.Group)).ThenBy(r => NameOrder(r.Key.Group, r.Key.Name))
            .ThenBy(r => r.Key.Name, StringComparer.Ordinal)
            .Select(r => new StatisticsRow(r.Key.Group, r.Key.Name, r.Value)).ToList();
    }

    // the cells: water or land, the building spots, the textures, the ground resources and their amounts
    static void CountCells(StatisticsCount n)
    {
        var (map, registry) = (n.Grid, n.Registry);
        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        var patternNames = new Dictionary<int, string>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                bool water = map.HasBits(cell, GridBits.Water);
                n.Add("cells", water ? "water" : "land", cell);
                string spot = EditorStatus.SpotKey(EditorOverlays.SpotFlags(query, cell));
                if (spot is not ("none" or "flag")) n.Add("cells", "spot." + spot, cell);
                int pattern = map.PatternAt(cell);
                if (!patternNames.TryGetValue(pattern, out var patternName))
                    patternNames[pattern] = patternName = MapDataLayers.Name(registry, BaseKinds.Pattern, pattern);
                n.Add("textures", patternName, cell);
                var r = map.ResourceAt(cell);
                if (r.Type == -1 || r.Amount == 0) continue;
                string good = MapDataLayers.GoodName(registry, r.Type);
                n.Add("resources", good, cell);
                if (water) n.Add("resources.water", good, cell);
                n.Add("amounts", good, cell, r.Amount >= 1000 ? 1 : r.Amount);
            }
    }

    // the objects of the map file
    static void CountObjects(StatisticsCount n)
    {
        var (m, registry) = (n.Map, n.Registry);
        foreach (var d in m.Deposits) n.Add("deposits", MapDataLayers.Name(registry, BaseKinds.Deposit, d.PropertyId), MapDataLayers.Pos(d.Cell));
        foreach (var list in m.Doodads)
            foreach (var d in list)
            {
                bool blocking = MapDataLayers.Def<DoodadDef>(registry, BaseKinds.Doodad, d.PropertyId) is { Blocking: true };
                n.Add(blocking ? "blockingdoodads" : "doodads", MapDataLayers.Name(registry, BaseKinds.Doodad, d.PropertyId), MapDataLayers.DoodadCell(m, d));
            }
        foreach (var a in m.Animals)
            n.Add("animals", MapDataLayers.Name(registry, BaseKinds.Animal, a.PropertyId), MapDataLayers.Pos(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home));
        foreach (var s in m.Spawns)
        {
            string name = MapDataLayers.Name(registry, BaseKinds.SpawnPointType, s.PropertyId);
            if (MapDataLayers.Def<SpawnPointTypeDef>(registry, BaseKinds.SpawnPointType, s.PropertyId) is { Type: SpawnType.Animal })
                n.Add("caves", name, MapDataLayers.Pos(s.Cell));
            else n.Add("objects", "spawn." + name, MapDataLayers.Pos(s.Cell));
        }
        foreach (var h in m.Harbors) n.Add("objects", "harbour", MapDataLayers.Pos(h.Cell));
        foreach (var c in m.Info.ChestPositions.Distinct()) n.Add("objects", "chest", MapDataLayers.Pos(c));
        foreach (var a in m.Ambients) n.Add("ambients", MapDataLayers.Name(registry, BaseKinds.Sound, a.Type), MapDataLayers.Pos(a.Cell));
        n.Add("objects", "route", new MapPos(-1, -1), m.Routes.Count);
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

/// <summary>
/// A source of Tools, Statistics' rows (<see cref="MapStatistics.Sources"/>): its id, its order, and what it counts on a map.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record StatisticsSource(string Id, int Order, Action<StatisticsCount> Count) : IEditorEntry;

/// <summary>
/// A group of Tools, Statistics' rows (<see cref="MapStatistics.Groups"/>): its id (the rows' <see cref="StatisticsRow.Group"/>),
/// its order among the rows, the text key of its card's heading, the names put first within it, and where the window shows its
/// card (null: no card).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record StatisticsGroup(string Id, int Order, string Text) : IEditorEntry
{
    /// <summary>The names put first within the group, in this order.</summary>
    public IReadOnlyList<string>? First { get; init; }

    /// <summary>The card's place among the window's cards; null: the group has no card.</summary>
    public int? Card { get; init; }
}

/// <summary>
/// What a statistics source counts into (<see cref="StatisticsSource.Count"/>): the map as Save would write it, the world's grids,
/// the registry, and the rows' counter, by group, name and the cell it lies on (the start area and the selection it counts for).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StatisticsCount
{
    readonly Action<string, string, MapPos, long> add;

    internal StatisticsCount(S2mMap map, MapSystem grid, Registry registry, Action<string, string, MapPos, long> add)
    {
        (Map, Grid, Registry, this.add) = (map, grid, registry, add);
    }

    /// <summary>The map as Save would write it.</summary>
    public S2mMap Map { get; }

    /// <summary>The world's grids.</summary>
    public MapSystem Grid { get; }

    /// <summary>The registry the names come from.</summary>
    public Registry Registry { get; }

    /// <summary>
    /// Counts <paramref name="count"/> of a row (a group and a name) on a cell (one outside the map counts for the whole map only).
    /// </summary>
    public void Add(string group, string name, MapPos cell, long count = 1) => add(group, name, cell, count);
}
