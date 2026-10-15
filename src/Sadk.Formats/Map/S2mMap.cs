namespace Sadk.Formats.Map;

// The map part of a .s2m (or .sav) file: sadk-resurrected/docs/map-format.md §3-§6. Cells are (x, y) with the
// index y * W + x; odd rows are shifted half a cell to the right. Fine positions are on the (4W+1) x (4H+1)
// height vertex grid; cell (x, y) samples vertex (4x + 2 * (y & 1), 4y) (§5.2).

public readonly record struct Cell(int X, int Y)
{
    public static readonly Cell None = new(-1, -1);
    public override string ToString() => $"({X}, {Y})";
}

public sealed class S2mMap
{
    public int GameFileVersion;
    public MapInfo Info = new();

    // The LogicSystem record (§4.3): the next unique id, the running flag, the three timing floats, the tick counter
    public long UidCounter;
    public bool Running = true;
    public float FrameDelta, NextTickTime, AccumulatedTime;
    public uint TickCounter = 0xFFFFFFFF;

    public int Width, Height;

    // Terrain grids (§4.5-§4.11)
    public int MinHeight;                       // the simulation's water level (default -100)
    public int VertexWidth, VertexHeight;
    public int[] Heights = Array.Empty<int>();  // vy * VertexWidth + vx
    public int[] Patterns = Array.Empty<int>(); // pattern property id per cell
    public uint[] GridStates = Array.Empty<uint>();
    public GroundResource[] GroundResources = Array.Empty<GroundResource>();
    public int[] Territory = Array.Empty<int>();
    public byte[][] Exploration = Enumerable.Range(0, 8).Select(_ => Array.Empty<byte>()).ToArray();   // per player slot, 0 or 1 per cell (§4.10)
    public int[] Continent = Array.Empty<int>();
    public List<ContinentInfo> Continents { get; } = new();
    public uint LandCellCount;

    // Entities
    public int ResourcesVersion;
    public List<Deposit> Deposits { get; } = new();
    public List<Animal> Animals { get; } = new();
    public int MapTreeType = 100;                // the constructor's value; maps before resources v6 keep it (map-format.md §4.12)
    public int RoamTurn, RoamSearchesThisTick;  // the animals' roam scheduling (resources v > 3; 0 before)
    public List<Doodad>[] Doodads = { new(), new(), new() };   // 0 static, 1 temporary, 2 blocking (§4.13)
    public List<Ambient> Ambients { get; } = new();
    public List<ShipRoute> Routes { get; } = new();
    public List<Harbor> Harbors { get; } = new();
    public List<Spawn> Spawns { get; } = new();

    public int CellIndex(int x, int y) => y * Width + x;
    public bool InMap(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    /// <summary>
    /// The vertex a cell samples its height at (the reader's copy of the engine's <c>HexGrid.SampleVertex</c>).
    /// </summary>
    public static (int vx, int vy) CellVertex(int x, int y) => (4 * x + 2 * (y & 1), 4 * y);
    public int HeightAt(int vx, int vy) => Heights[vy * VertexWidth + vx];
}

public sealed class MapInfo
{
    public List<Cell> StartPositions { get; } = new();
    public string Name = "";
    public int Width, Height;
    public int[] PlayerController = new int[8];                    // 0 none, 1 computer, 2 local human, 3 remote
    public (int Tribe, int Colour, int Team, int Ai)[] Players = new (int, int, int, int)[8];
    public int WinCondition, WaterPreset, MapType;
    public bool GuidValid;
    public byte[] Guid = new byte[16];
    public bool NetworkGame;
    public string[] PlayerNames = new string[8];
    public int SaveGeneration;
    public List<Cell> ChestPositions { get; } = new();
    public Dictionary<int, List<(int Good, int Amount)>> InitialGoods { get; } = new();
    public Dictionary<int, List<int>> Sacrifices { get; } = new();
}

public readonly record struct GroundResource(int Amount, int Type);   // empty = (0, -1)

public sealed record ContinentInfo(int Id, bool IsWater, uint CellCount, (int X0, int Y0, int X1, int Y1)? Rect, int[] Neighbours);

public sealed class Deposit
{
    public int PropertyId;
    public long? Id;
    public Cell Cell;
    public long? ReservingBuilding;
    public Cell FinePos;               // vertex coordinates
    public float Growth;
    public int DepletedTicks, TtlWithoutOwner = -1;
}

public sealed class Animal
{
    public int PropertyId;
    public long? Id;
    public float TimeStamp;
    public Cell Home, CurrentCell, TargetCell, NextCell;
    public Cell? RegisteredCell;                 // the cell of the animals-by-cell index ("Navy Movement" v1); null before
    public List<Cell> Path { get; } = new();
    public bool PathActive, PathValid, PathNew;  // "Movement Path Base": an active path with its validity, index and new flag
    public uint PathIndex;
    public float InterpolatorProgress = -1, InterpolatorA, InterpolatorB;   // "Movement Interpolator": three floats, -1 at rest
    public int State, Counter;
    public long? Hunter;                         // the hunter building's reservation (v2)
    public uint StackIndex;                      // +0xb0, goods picked up (v3)
}

public sealed class Doodad
{
    public int PropertyId;
    public long? Id;
    public Cell FinePos;               // vertex coordinates
    public int? Lifetime;

    /// <summary>
    /// The fallback branch of <c>ai::map::FinePos::ToNearestPatternCursor</c> S 00675500 (map-format.md §4.13): the cell of the
    /// truncating vertex-to-cell formula. The original's doodad cell is the nearest cell's sample vertex
    /// (<c>Sadk.Engine.Simulation.HexGrid.NearestCell</c>), which this formula misses for a vertex left of or above its
    /// sample vertex; the testbed viewer's overlays use it.
    /// </summary>
    public Cell NearestCell() { int cy = FinePos.Y / 4; return new((FinePos.X - 2 * (cy & 1)) / 4, cy); }
}

public readonly record struct Ambient(int Type, Cell Cell);   // a sounds.lua id at a cell

public sealed class ShipRoute
{
    public long? Id, HarborA, HarborB, Street;
    public List<Cell> Path { get; } = new();
}

public sealed class Harbor
{
    public uint PropertyId;            // the harbor's facing (harbors.lua)
    public long? Id, Flag;
    public int Player;
    public Cell Cell;
    public List<HarborExit> Exits { get; } = new();
}

public sealed class HarborExit
{
    public Cell Cell;
    public long? Route;
    public List<(Cell Cell, long? Ship)> Docks { get; } = new();
}

public sealed record Spawn(int PropertyId, long? Id, Cell Cell);
