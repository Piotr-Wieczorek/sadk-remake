using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The hex geometry of map-resources.md §3.1 (direction table, <c>HexDistance</c>, <c>GetHexDirectionTo</c>) and §2.1 (cell
/// centres, <c>SetFromFinePos</c>), as the tests' implementation of the kernels' grid contract; the integration adapts the
/// engine's <c>HexGrid</c> instead.
/// </summary>
sealed class TestHexGrid(int width, int height) : IHexGrid
{
    static readonly int[] EvenDx = { 1, 0, -1, -1, -1, 0 };
    static readonly int[] OddDx = { 1, 1, 0, -1, 0, 1 };
    static readonly int[] Dy = { 0, -1, -1, 0, 1, 1 };
    static readonly int[] AngleTable = { 5, 0, 1, 2, 3, 4 }; // S 007f8948

    public int Width => width;
    public int Height => height;
    public int FineWidth => 4 * width + 1;
    public int FineHeight => 4 * height + 1;

    public GridCell Step(GridCell c, int dir) => new(c.X + ((c.Y & 1) != 0 ? OddDx : EvenDx)[dir], c.Y + Dy[dir]);

    public FinePoint Step(FinePoint p, int dir) => new(p.X + ((p.Y & 1) != 0 ? OddDx : EvenDx)[dir], p.Y + Dy[dir]);

    public int Distance(GridCell a, GridCell b) => HexDistance(a.X, a.Y, b.X, b.Y);

    public int Distance(FinePoint a, FinePoint b) => HexDistance(a.X, a.Y, b.X, b.Y);

    static int HexDistance(int ax, int ay, int bx, int by)
    {
        int dx = bx - ax, dy = Math.Abs(by - ay), adx = Math.Abs(dx);
        if ((dy & 1) != 0 && (((by & 1) == 0 && dx > 0) || ((by & 1) != 0 && dx < 0))) adx--;
        return adx > dy / 2 ? dy - dy / 2 + adx : dy;
    }

    public int DirectionTo(FinePoint from, FinePoint to)
    {
        double fx = from.X + ((from.Y & 1) != 0 ? 0.5 : 0.0);
        double tx = to.X + ((to.Y & 1) != 0 ? 0.5 : 0.0);
        int angle;
        if (from.Y == to.Y) angle = tx - fx >= 0 ? 90 : 270;
        else
        {
            int a = (int)Math.Truncate(Math.Atan2(from.Y - to.Y, tx - fx) * 1000 / 3.1415926535 * 180 / -1000);
            angle = (90 - a) % 360;
            if (angle < 0) angle += 360;
        }
        return AngleTable[angle / 60 % 6];
    }

    public FinePoint CenterOf(GridCell c) => new(4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    public GridCell CellOf(FinePoint p)
    {
        int cy = p.Y / 4;
        return new GridCell((p.X - 2 * (cy & 1)) / 4, cy);
    }
}

/// <summary>
/// Terrain for the tests: walkability, water and deposit bits per cell, heights per vertex.
/// </summary>
sealed class TestTerrain(TestHexGrid grid) : IWalkTerrain
{
    public readonly HashSet<GridCell> Blocked = new();
    public readonly HashSet<GridCell> Water = new();
    public readonly HashSet<GridCell> Deposits = new();
    public Func<FinePoint, int> Height { get; set; } = _ => 0;

    public bool IsWalkable(GridCell c) => !Blocked.Contains(c) && !Water.Contains(c);
    public bool IsWater(GridCell c) => Water.Contains(c);
    public bool HasDepositBit(GridCell c) => Deposits.Contains(c);
    public int VertexHeight(FinePoint v) => Height(v);

    /// <summary>
    /// Everything blocked except the given cells.
    /// </summary>
    public void OnlyWalkable(IEnumerable<GridCell> open)
    {
        var keep = open.ToHashSet();
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (!keep.Contains(new GridCell(x, y))) Blocked.Add(new GridCell(x, y));
    }
}

/// <summary>
/// Object layers 0 and 1 for the tests: buildings and flags by cell, a building's own flag.
/// </summary>
sealed class TestObjects : IBuildingFlagLookup
{
    public readonly Dictionary<GridCell, long> Buildings = new();
    public readonly Dictionary<GridCell, long> Flags = new();
    public readonly Dictionary<long, long> OwnFlag = new();

    public long BuildingAt(GridCell c) => Buildings.TryGetValue(c, out var b) ? b : -1;
    public long FlagAt(GridCell c) => Flags.TryGetValue(c, out var f) ? f : -1;
    public long FlagOfBuilding(long building) => OwnFlag.TryGetValue(building, out var f) ? f : -1;

    /// <summary>
    /// A building on <paramref name="anchor"/> with its flag one step in direction 1 (village-buildings.md §3.2).
    /// </summary>
    public GridCell AddBuildingWithFlag(IHexGrid grid, GridCell anchor, long building, long flag)
    {
        var flagCell = grid.Step(anchor, 1);
        Buildings[anchor] = building;
        Flags[flagCell] = flag;
        OwnFlag[building] = flag;
        return flagCell;
    }
}

/// <summary>
/// A street net of one straight line of cells with flags at some of them, enough for the route rules: a walker on a street
/// cell walks to the next flag toward its target (kind 1), a walker on a flag to the next flag (kind 3), and the last leg
/// to a street cell is kind 2 (kind 0 on the same street).
/// </summary>
sealed class TestStreetLine(IReadOnlyList<GridCell> line, ISet<int> flagIndices) : IStreetNetwork
{
    public readonly List<(GridCell From, GridCell Waypoint)> Legs = new();

    int IndexOf(GridCell c)
    {
        for (int i = 0; i < line.Count; i++) if (line[i] == c) return i;
        return -1;
    }

    public StreetRoutePlan Plan(GridCell from, GridCell to, long currentStreet)
    {
        int f = IndexOf(from), t = IndexOf(to);
        if (f < 0 || t < 0 || f == t) return StreetRoutePlan.None;
        int step = t > f ? 1 : -1;
        int next = f + step;
        while (next != t && !flagIndices.Contains(next)) next += step;
        bool fromFlag = flagIndices.Contains(f);
        if (next == t && !flagIndices.Contains(t)) return new StreetRoutePlan(true, fromFlag ? 2 : 0, line[t]);
        return new StreetRoutePlan(true, fromFlag ? 3 : 1, line[next]);
    }

    public bool ComputeLeg(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells)
    {
        int f = IndexOf(from), t = IndexOf(waypoint);
        if (f < 0 || t < 0) return false;
        Legs.Add((from, waypoint));
        int step = t >= f ? 1 : -1;
        for (int i = f; ; i += step)
        {
            cells.Add(line[i]);
            if (i == t) break;
        }
        return true;
    }

    public bool HasStreetBit(GridCell c) => IndexOf(c) >= 0;
    public bool HasOwnFlag(GridCell c) => flagIndices.Contains(IndexOf(c));
}

/// <summary>
/// A world of the kernels for one test: grid, terrain, objects, generator and the walking services.
/// </summary>
sealed class KernelWorld
{
    public const float ShippedSpeed = 0.058f; // cfg_setSettlerSpeed in the shipped config.lua

    public KernelWorld(int width = 24, int height = 16, uint seed = 0x5432ACE0)
    {
        Grid = new TestHexGrid(width, height);
        Terrain = new TestTerrain(Grid);
        Objects = new TestObjects();
        Random = new SimRandom(seed);
        Walk = new WalkWorld(Grid, Terrain, new FreePathFinder(Grid, Terrain, Objects, Random));
    }

    public TestHexGrid Grid { get; }
    public TestTerrain Terrain { get; }
    public TestObjects Objects { get; }
    public SimRandom Random { get; }
    public WalkWorld Walk { get; }

    public TestSettler Settler(GridCell cell, long id = 1, float speed = ShippedSpeed) => new(id, Walk, () => speed, cell);
}

/// <summary>
/// A settler of the tests: the kernel core plus one top-level movie and a class step that runs after the base update, as
/// <c>Settler::Update</c> does.
/// </summary>
sealed class TestSettler(long id, WalkWorld world, Func<float> speed, GridCell cell) : SettlerCore(id, 0, world, speed, cell)
{
    /// <summary>
    /// The class state machine of the test: runs after <see cref="SettlerCore.UpdateBody"/> with the tick number.
    /// </summary>
    public Action<int>? ClassUpdate { get; set; }

    public void Update(int tick)
    {
        UpdateBody();
        ClassUpdate?.Invoke(tick);
    }
}
