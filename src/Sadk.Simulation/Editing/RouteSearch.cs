using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// What a cell costs the editor's route search (<see cref="RouteSearch"/>) when a route enters it: the cost system of the DnG
/// map converter's route generator (DnG-AdK-Mapedit, <c>HexPathfinding.cs</c>, S2-modders; the maintainer, 2026-12-11). A mod
/// changes the values on <see cref="Default"/>, or gives one editor (<see cref="MapEditing.RouteCosts"/>) costs of its own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class RouteCosts
{
    /// <summary>
    /// The costs every editor starts with.
    /// </summary>
    public static RouteCosts Default { get; } = new();

    /// <summary>
    /// Every cell entered: 1.
    /// </summary>
    public int Base { get; set; } = 1;

    /// <summary>
    /// A step in another direction than the step before it: 1, so a route keeps straight.
    /// </summary>
    public int Turn { get; set; } = 1;

    /// <summary>
    /// A cell of shallow water, where a waterway may be built (DnG: higher than −4000), or next to land: 2.
    /// </summary>
    public int Shallow { get; set; } = 2;

    /// <summary>
    /// A cell next to land, on top of <see cref="Shallow"/>: 1.
    /// </summary>
    public int Coast { get; set; } = 1;

    /// <summary>
    /// A cell within <see cref="EdgeMargin"/> cells of the map's edge: 2.
    /// </summary>
    public int Edge { get; set; } = 2;

    /// <summary>
    /// How many rows and columns along each edge of the map cost <see cref="Edge"/>: 2.
    /// </summary>
    public int EdgeMargin { get; set; } = 2;

    /// <summary>
    /// A cell that is another harbour exit (one that is not the route's own end) or next to one: 12, so routes keep clear of
    /// other harbours and pass an exit without a route only where there is no other way.
    /// </summary>
    public int ForeignEnd { get; set; } = 12;
}

/// <summary>
/// One leg of a route the search found: its cells from start to end, what the cheapest way the search found costs (its cells
/// and its turns, <see cref="RouteCosts"/>; the straightened cells, <see cref="RouteSearch.Straighten"/>, cost no more without
/// the turns) and the direction of the last step (−1 for a leg of one cell).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record RouteLeg(List<MapPos> Cells, int Cost, int Heading);

/// <summary>
/// The editor's route search (map-editor.md §4.3, Routes), after the DnG map converter's route generator (DnG-AdK-Mapedit,
/// <c>HexPathfinding.cs</c>; the maintainer, 2026-12-11): an A* over a cell and the direction it was entered from, so a
/// change of direction costs (<see cref="RouteCosts"/>).
/// <list type="bullet">
/// <item>A route enters only free water (water 0x4 without a logic object 0x400): DnG's land is a cell whose sample vertex is
/// at or above the water level, and it counts cells with spawn points and blocking doodads as land; the game's water bit is
/// exactly that test. It never enters another route's cell (0x8000, the route being reshaped excepted; so never an exit that
/// has a route, DnG's start and target of every other connection) or its own start again; its target it always may. An exit
/// without a route it may cross, at <see cref="RouteCosts.ForeignEnd"/> (the maintainer, 2026-12-11: a narrow channel past an
/// empty exit stays open); the exit then lies on the route and gets none of its own.</item>
/// <item>Each cell entered costs <see cref="RouteCosts.Base"/>; <see cref="RouteCosts.Shallow"/> when a waterway may be built
/// there (core.game's <c>Map_IsShallowWaterCell</c> S 0052e550 with the data's <c>cfg_setMaxWaterStreetWaterDepth</c>, 4000
/// in the shipped data: DnG's −4000 measured from the map's water level) or when it is next to land (a neighbour in the map
/// that is not free water), and <see cref="RouteCosts.Coast"/> more next to land; <see cref="RouteCosts.Edge"/> near the
/// map's edge; <see cref="RouteCosts.ForeignEnd"/> on or next to another harbour exit; <see cref="RouteCosts.Turn"/> when
/// the step turns.</item>
/// </list>
/// For the editor it takes the place of the original route tool's search (<c>DebugShipRouteTool::AddPoint</c> S 0078d960
/// over <c>NNavy::ShipRouteAStar</c>, <c>GetStepCost</c> S 005bb9d0 and S 005bba90: 1 per cell, 2 next to land or the edge,
/// 12 on a dock, its path read back at random), which hugs coasts and other harbours. Ships in a match still search with the
/// original's costs (<see cref="ShipStepCost"/>). DnG also routes all of a map's connections together, so that they share no
/// cell at the least total cost; this search makes one route at a time, and "Recompute all paths" lays them all together as DnG
/// does (<see cref="JointRouteSearch"/>, with DnG's own rules for exits without a route).
/// <para>
/// <b>Straight lines</b> (<see cref="Straighten"/>; the maintainer's tester, 2026-12-14): on the hex grid a line at an angle
/// between two of the six directions is a zig-zag, which the turn cost makes dearer than two straight legs of as many cells,
/// so the search alone bends a route into an L along a hex axis (as DnG's does). After the search each stretch of the way is
/// replaced by the straight line of cells between its ends (<see cref="HexGrid.Line(MapPos, MapPos)"/>), the longest first,
/// where the line enters only cells the route may enter, crosses neither itself nor the route before it, and costs no more
/// without turns than the stretch it replaces: open water gets straight lines at any angle, a way around shallow water or a
/// coast stays around it.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class RouteSearch
{
    readonly MapSystem map;
    readonly RouteCosts costs;
    readonly int maxDepth;
    readonly HashSet<MapPos> exits = new();
    readonly HashSet<MapPos> ends;
    readonly HashSet<MapPos> foreignZone = new();
    readonly IReadOnlySet<MapPos>? own;
    readonly int[] staticCost;

    // the search's state arrays, one slot per cell and entry direction (−1..5), valid where their stamp is the search's
    int[] g = [];
    int[] parent = [];
    int[] seen = [];
    int[] done = [];
    int stamp;

    /// <summary>
    /// Whether <see cref="Find"/> straightens the way it found (see the class; default true). False gives the search's way
    /// itself, as DnG's converter lays it.
    /// </summary>
    public bool Straighten { get; init; } = true;

    /// <param name="world">the editor's world</param>
    /// <param name="costs">the costs</param>
    /// <param name="ends">the route's own two ends (harbour exits that cost nothing extra)</param>
    /// <param name="own">the cells of the route being reshaped, which do not stop it, or null</param>
    public RouteSearch(World world, RouteCosts costs, IEnumerable<MapPos> ends, IReadOnlySet<MapPos>? own = null)
    {
        map = world.System<MapSystem>();
        this.costs = costs;
        this.own = own;
        this.ends = ends.ToHashSet();
        maxDepth = world.TryGetSystem<StreetNetSystem>(out var net) ? net.MaxWaterStreetDepth : 0;
        if (world.TryGetSystem<NavySystem>(out var navy))
            foreach (var h in navy.Harbours)
                foreach (var e in h.Exits)
                    exits.Add(e.Cell);
        foreach (var e in exits)
        {
            if (this.ends.Contains(e)) continue;
            foreignZone.Add(e);
            for (int dir = 0; dir < 6; dir++)
                if (HexGrid.Step(e, dir) is var n && map.InMap(n)) foreignZone.Add(n);
        }
        staticCost = new int[map.Width * map.Height];
        Array.Fill(staticCost, -1);
    }

    bool IsFreeWater(MapPos c) => map.InMap(c) && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water;

    /// <summary>
    /// Whether a route may enter the cell on its way (not as its target).
    /// </summary>
    public bool Enterable(MapPos c, IReadOnlySet<MapPos>? blocked = null) =>
        IsFreeWater(c)
        && (!map.HasBits(c, GridBits.ShipRoute) || own?.Contains(c) == true)
        && blocked?.Contains(c) != true;

    /// <summary>
    /// What entering the cell costs, the turn aside.
    /// </summary>
    public int StepCost(MapPos c)
    {
        int i = c.Y * map.Width + c.X;
        if (staticCost[i] < 0)
        {
            bool coast = false;
            for (int dir = 0; dir < 6 && !coast; dir++)
                if (HexGrid.Step(c, dir) is var n && map.InMap(n) && !IsFreeWater(n)) coast = true;
            int cost = 0;
            if (coast || StreetRules.IsShallowWaterCell(map, c, maxDepth)) cost += costs.Shallow;
            if (coast) cost += costs.Coast;
            int m = costs.EdgeMargin;
            if (c.X < m || c.Y < m || c.X >= map.Width - m || c.Y >= map.Height - m) cost += costs.Edge;
            staticCost[i] = cost;
        }
        return costs.Base + staticCost[i] + (foreignZone.Contains(c) ? costs.ForeignEnd : 0);
    }

    /// <summary>
    /// The cheapest way from <paramref name="start"/> to <paramref name="target"/>, entered from <paramref name="heading"/>
    /// (the last step's direction, −1 at a route's start), never through <paramref name="blocked"/>. Null when there is none.
    /// </summary>
    public RouteLeg? Find(MapPos start, MapPos target, int heading = -1, IReadOnlySet<MapPos>? blocked = null)
    {
        if (!map.InMap(start) || !map.InMap(target)) return null;
        if (start == target) return new RouteLeg([start], 0, heading);
        int size = map.Width * map.Height * 7;
        if (g.Length != size)
        {
            g = new int[size];
            parent = new int[size];
            seen = new int[size];
            done = new int[size];
            stamp = 0;
        }
        stamp++;
        int H(MapPos c) => HexGrid.Distance(c, target) * Math.Max(0, costs.Base);
        int State(MapPos c, int h) => (c.Y * map.Width + c.X) * 7 + h + 1;
        MapPos CellOf(int s) => new(s / 7 % map.Width, s / 7 / map.Width);

        var open = new PriorityQueue<int, (int F, int H)>();
        int first = State(start, heading);
        g[first] = 0;
        seen[first] = stamp;
        parent[first] = -1;
        open.Enqueue(first, (H(start), H(start)));
        int end = -1;
        while (open.TryDequeue(out int s, out _))
        {
            if (done[s] == stamp) continue;
            done[s] = stamp;
            var cell = CellOf(s);
            if (cell == target)
            {
                end = s;
                break;
            }
            int from = s % 7 - 1;
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(cell, dir);
                if (!map.InMap(n) || n == start) continue;
                if (n != target && !Enterable(n, blocked)) continue;
                int next = State(n, dir);
                if (done[next] == stamp) continue;
                int cost = g[s] + StepCost(n) + (from != -1 && from != dir ? costs.Turn : 0);
                if (seen[next] == stamp && g[next] <= cost) continue;
                seen[next] = stamp;
                g[next] = cost;
                parent[next] = s;
                int h = H(n);
                open.Enqueue(next, (cost + h, h));
            }
        }
        if (end < 0) return null;
        var cells = new List<MapPos>();
        for (int s = end; s >= 0; s = parent[s]) cells.Add(CellOf(s));
        cells.Reverse();
        if (!Straighten || cells.Count < 3) return new RouteLeg(cells, g[end], end % 7 - 1);
        var straight = Straightened(cells, target, blocked);
        return new RouteLeg(straight, g[end], DirectionOf(straight[^2], straight[^1]));
    }

    /// <summary>
    /// The way with its stretches replaced by straight lines (see the class): from each cell, the farthest later cell of the way
    /// whose line may replace the stretch between them, else the next cell. The way itself when a cell would come twice.
    /// </summary>
    List<MapPos> Straightened(List<MapPos> way, MapPos target, IReadOnlySet<MapPos>? blocked)
    {
        // the turn-free cost of the way's cells (i, j]: sum[j] − sum[i]
        var sum = new int[way.Count];
        for (int k = 1; k < way.Count; k++) sum[k] = sum[k - 1] + StepCost(way[k]);
        var result = new List<MapPos> { way[0] };
        var used = new HashSet<MapPos> { way[0] };
        var line = new List<MapPos>();
        int i = 0;
        while (i < way.Count - 1)
        {
            int next = i + 1;
            for (int j = way.Count - 1; j > i + 1; j--)
            {
                // every cell costs at least the base: a line that long cannot be as cheap
                if (HexGrid.Distance(way[i], way[j]) * costs.Base > sum[j] - sum[i]) continue;
                HexGrid.Line(way[i], way[j], line);
                if (LineMayReplace(line, sum[j] - sum[i], target, blocked, used))
                {
                    next = j;
                    break;
                }
            }
            if (next == i + 1)
            {
                if (!used.Add(way[next])) return way;
                result.Add(way[next]);
            }
            else
                for (int k = 1; k < line.Count; k++)
                {
                    used.Add(line[k]);
                    result.Add(line[k]);
                }
            i = next;
        }
        return result;
    }

    // a line from a cell of the way to a later one: every cell after the first new to the route and one it may enter (the
    // target only as the last), its cells costing no more than the stretch of the way it replaces
    bool LineMayReplace(List<MapPos> line, int stretchCost, MapPos target, IReadOnlySet<MapPos>? blocked, HashSet<MapPos> used)
    {
        int cost = 0;
        for (int k = 1; k < line.Count; k++)
        {
            var c = line[k];
            if (used.Contains(c)) return false;
            if (k < line.Count - 1 && (c == target || !Enterable(c, blocked))) return false;
            cost += StepCost(c);
            if (cost > stretchCost) return false;
        }
        return true;
    }

    static int DirectionOf(MapPos from, MapPos to)
    {
        for (int dir = 0; dir < 6; dir++)
            if (HexGrid.Step(from, dir) == to) return dir;
        return -1;
    }
}
