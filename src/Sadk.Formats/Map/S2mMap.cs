namespace Sadk.Formats.Map;

/// <summary>
/// A cell of the map, (x, y) with the index y * W + x; odd rows are shifted half a cell to the right.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.3")]
public readonly record struct Cell(int X, int Y)
{
    public static readonly Cell None = new(-1, -1);
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>
/// The map part of a .s2m (or .sav) file: sadk-resurrected/docs/map-format.md §3-§6. Fine positions are on the (4W+1) x (4H+1)
/// height vertex grid; cell (x, y) samples vertex (4x + 2 * (y &amp; 1), 4y) (§5.2).
/// </summary>
public sealed class S2mMap
{
    /// <summary>
    /// What a map of the remake's format holds beside the <c>.s2m</c> (docs/remake/map-editor.md §6): not part of that file, which
    /// the reader and the writer of this record know alone, but of its package, whose loader fills them in.
    /// </summary>
    public MapSectionList Sections { get; } = new();

    public int GameFileVersion;
    public MapInfo Info = new();

    // The LogicSystem record (§4.3)

    /// <summary>
    /// The next unique id.
    /// </summary>
    public long UidCounter;

    /// <summary>
    /// The running flag.
    /// </summary>
    public bool Running = true;

    /// <summary>
    /// The three timing floats.
    /// </summary>
    public float FrameDelta, NextTickTime, AccumulatedTime;

    /// <summary>
    /// The tick counter.
    /// </summary>
    public uint TickCounter = 0xFFFFFFFF;

    /// <summary>
    /// The version the <c>LogicSystem</c> record was read with (8, which the writer writes; older ones hold fewer fields,
    /// <c>S2mReader</c>).
    /// </summary>
    public int LogicVersion = 8;

    /// <summary>
    /// The records of the obsolete trigger system a <c>LogicSystem</c> before version 8 carries (map-format.md §9.2): read so the
    /// file reads to its end, played and written by nothing (the original has no trigger system).
    /// </summary>
    public List<MapTrigger> Triggers { get; } = new();

    public int Width, Height;

    // Terrain grids (§4.5-§4.11)

    /// <summary>
    /// The simulation's water level (default -100).
    /// </summary>
    public int MinHeight;
    public int VertexWidth, VertexHeight;

    /// <summary>
    /// The height of vertex (vx, vy) at <c>vy * VertexWidth + vx</c>.
    /// </summary>
    public int[] Heights = Array.Empty<int>();

    /// <summary>
    /// The pattern property id per cell.
    /// </summary>
    public int[] Patterns = Array.Empty<int>();
    public uint[] GridStates = Array.Empty<uint>();
    public GroundResource[] GroundResources = Array.Empty<GroundResource>();
    public int[] Territory = Array.Empty<int>();

    /// <summary>
    /// Per player slot, 0 or 1 per cell (§4.10); an empty plane for a slot that has explored nothing (the remake's save form
    /// writes only the planes held, <c>Map Exploration</c> v2). At least the original's eight slots; a match of more seats has
    /// a plane for each of its slots, which only the save form keeps (a map file holds eight).
    /// </summary>
    public byte[][] Exploration = Enumerable.Range(0, 8).Select(_ => Array.Empty<byte>()).ToArray();
    public int[] Continent = Array.Empty<int>();
    public List<ContinentInfo> Continents { get; } = new();
    public uint LandCellCount;

    // Entities
    public int ResourcesVersion;
    public List<Deposit> Deposits { get; } = new();
    public List<Animal> Animals { get; } = new();

    /// <summary>
    /// The constructor's value; maps before resources v6 keep it (map-format.md §4.12).
    /// </summary>
    public int MapTreeType = 100;

    /// <summary>
    /// The animals' roam scheduling (resources v &gt; 3; 0 before).
    /// </summary>
    public int RoamTurn, RoamSearchesThisTick;

    /// <summary>
    /// 0 static, 1 temporary, 2 blocking (§4.13).
    /// </summary>
    public List<Doodad>[] Doodads = { new(), new(), new() };
    public List<Ambient> Ambients { get; } = new();
    public List<MapShip> Ships { get; } = new();
    public List<ShipRoute> Routes { get; } = new();
    public List<Harbor> Harbors { get; } = new();
    public List<Spawn> Spawns { get; } = new();

    public int CellIndex(int x, int y) => y * Width + x;
    public bool InMap(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public int HeightAt(int vx, int vy) => Heights[vy * VertexWidth + vx];
}

public sealed class MapInfo
{
    /// <summary>
    /// The version the record was read with (15, which the writer writes; an older one lacks fields, <c>MapInfo::Load</c>
    /// S 0052bd40).
    /// </summary>
    public int Version = 15;

    public List<Cell> StartPositions { get; } = new();
    public string Name = "";
    public int Width, Height;

    /// <summary>
    /// 0 none, 1 computer, 2 local human, 3 remote.
    /// </summary>
    public int[] PlayerController = new int[8];
    public (int Tribe, int Colour, int Team, int Ai)[] Players = new (int, int, int, int)[8];
    public int WinCondition, WaterPreset, MapType;
    public bool GuidValid;
    public byte[] Guid = new byte[16];
    public bool NetworkGame;
    public string[] PlayerNames = ["", "", "", "", "", "", "", ""];
    public int SaveGeneration;
    public List<Cell> ChestPositions { get; } = new();
    public Dictionary<int, List<(int Good, int Amount)>> InitialGoods { get; } = new();
    public Dictionary<int, List<int>> Sacrifices { get; } = new();
}

/// <summary>
/// A record of the obsolete trigger system (<c>TriggerObject</c> version 1, map-format.md §9.2; the fields after the S2-modders'
/// <c>s2-map-format</c>, <c>src/logic.rs</c>, [inferred]): its id, its type (1, 2, 3 = a win), its cell, a value, whether it is active,
/// its name (what a map script asks for), its owner's slot and a time in seconds.
/// </summary>
public sealed record MapTrigger(long? Id, int Type, Cell Cell, int Value, bool Active, string Name, int Owner, float Time);

/// <summary>
/// A cell's ground resource; empty is (0, -1).
/// </summary>
public readonly record struct GroundResource(int Amount, int Type);

public sealed record ContinentInfo(int Id, bool IsWater, uint CellCount, (int X0, int Y0, int X1, int Y1)? Rect, int[] Neighbours);

public sealed class Deposit
{
    public int PropertyId;
    public long? Id;
    public Cell Cell;
    public long? ReservingBuilding;

    /// <summary>
    /// Vertex coordinates.
    /// </summary>
    public Cell FinePos;
    public float Growth;
    public int DepletedTicks, TtlWithoutOwner = -1;
}

public sealed class Animal
{
    public int PropertyId;
    public long? Id;
    public float TimeStamp;
    public Cell Home, CurrentCell, TargetCell, NextCell;

    /// <summary>
    /// The cell of the animals-by-cell index ("Navy Movement" v1); null before.
    /// </summary>
    public Cell? RegisteredCell;
    public List<Cell> Path { get; } = new();

    /// <summary>
    /// "Movement Path Base": an active path with its validity, index and new flag.
    /// </summary>
    public bool PathActive, PathValid, PathNew;
    public uint PathIndex;

    /// <summary>
    /// "Movement Interpolator": three floats, -1 at rest.
    /// </summary>
    public float InterpolatorProgress = -1, InterpolatorA, InterpolatorB;
    public int State, Counter;

    /// <summary>
    /// The hunter building's reservation (v2).
    /// </summary>
    public long? Hunter;

    /// <summary>
    /// The goods picked up (v3), at +0xb0.
    /// </summary>
    public uint StackIndex;
}

public sealed class Doodad
{
    public int PropertyId;
    public long? Id;

    /// <summary>
    /// Vertex coordinates.
    /// </summary>
    public Cell FinePos;
    public int? Lifetime;
}

/// <summary>
/// An ambient sound: a sounds.lua id at a cell.
/// </summary>
public readonly record struct Ambient(int Type, Cell Cell);

public sealed class ShipRoute
{
    public long? Id, HarborA, HarborB, Street;
    public List<Cell> Path { get; } = new();

    /// <summary>
    /// The route's ship references (<c>Logic ReferncesShip</c>): empty in a map file, the ships serving the route in a save.
    /// </summary>
    public List<long?> Ships { get; } = new();
}

/// <summary>
/// A ship of a save's map part (<c>NNavy::System::Load</c> S 005b4650: i32 owner, then <c>Ship::Load</c> S 005bb0f0; navy.md
/// §7). A map file has none.
/// </summary>
public sealed class MapShip
{
    public int Owner;
    public long? Id;
    // NNavy::Construction::Load S 005ba520
    public float RemainingWork1, RemainingWork2;
    public long? Constructor, Shipyard;
    public Cell BuildCell = new(-1, -1);
    // NNavy::Movement::Load S 005b9460 (its NNavy::Path S 005bd8b0 and NMovement::PathBase::Load S 00772e40, then
    // NMovement::Base::Load S 00772a30)
    public bool PathActive, PathValid, PathNew, Interrupted;
    public List<Cell> Path { get; } = new();
    public uint PathIndex;
    public Cell MarkedTile, Cell, Target, Next;
    public long? TargetHarbor, Route;
    public int AnchorSearchCooldown, MovementState;
    public float InterpolatorProgress, InterpolatorCarryOver, InterpolatorStepRate;
    public int State, StateCountdown;
    // NNavy::Expedition::Load S 005b7d90
    public bool ExpeditionActive;
    public List<long?> ExpeditionOrders { get; } = new();
    public List<(int Good, long? Package)> ExpeditionNeeds { get; } = new();
    public List<long?> ExpeditionUnits { get; } = new();
    public int ExpeditionState;
    public uint ShipNumber;
    // ai::navy::NavyCargo::Deserialize S 005bcb40
    public bool PackagesActive;
    public List<long?> Packages { get; } = new();
    public List<long?> Settlers { get; } = new();
    // NavyCondition::Deserialize S 005bdc00 (ship version > 0), NNavy::Military::Load S 005b9d90 (ship version > 1)
    public int Condition = 100;
    public bool MilitaryActive;
    public List<long?> MilitarySoldiers { get; } = new();
    public long? MilitaryFight;
    public int MilitaryState;
}

public sealed class Harbor
{
    /// <summary>
    /// The harbor's facing (harbors.lua).
    /// </summary>
    public uint PropertyId;
    public long? Id, Flag;
    public int Player;
    public Cell Cell;
    public List<HarborExit> Exits { get; } = new();

    /// <summary>
    /// The harbour's ship references of a record before version 2 (<c>Logic ReferncesShip</c>).
    /// </summary>
    public List<long?> Ships { get; } = new();
}

public sealed class HarborExit
{
    public Cell Cell;
    public long? Route;
    public List<(Cell Cell, long? Ship)> Docks { get; } = new();
}

public sealed record Spawn(int PropertyId, long? Id, Cell Cell);
