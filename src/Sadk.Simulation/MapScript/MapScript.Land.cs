using Core.Game.Chests;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The room a building needs (<see cref="MapScript.FindPlace"/>).
/// </summary>
[ModApi(Since = "0.3")]
public enum PlaceSize
{
    /// <summary>A flag.</summary>
    Flag,

    /// <summary>A small building.</summary>
    Small,

    /// <summary>A building of medium size.</summary>
    Medium,

    /// <summary>A large building.</summary>
    Large,

    /// <summary>A mine.</summary>
    Mine,

    /// <summary>A harbour.</summary>
    Harbour,
}

/// <remarks>
/// <para>
/// The land and what stands on it, ships and settlers.
/// </para>
/// </remarks>
public abstract partial class MapScript
{
    // a cell of the map; one outside of it is the script's mistake (the original's functions do nothing then)
    MapPos OnMap(MapPos cell) => World.Map is { } map && cell.X >= 0 && cell.Y >= 0 && cell.X < map.Width && cell.Y < map.Height
        ? cell : throw new ArgumentException($"the cell {cell} is not on the map");

    int Continent(MapPos cell) => World.System<MapSystem>().ContinentAt(OnMap(cell));

    /// <summary>
    /// The player whose land the cell is, −1 for nobody's.
    /// </summary>
    public int OwnerOf(MapPos cell) => World.System<MapSystem>().TerritoryAt(OnMap(cell));

    /// <summary>
    /// Whether one can walk from one cell to the other: they are on one continent.
    /// </summary>
    public bool AreConnected(MapPos from, MapPos to) => Continent(from) is >= 0 and var c && c == Continent(to);

    /// <summary>
    /// The cells the player's land has, as the statistics count them.
    /// </summary>
    public int CountLand(int player) => PlayerOf(player) is null ? 0 : System<Statistics.StatisticsSystem>()?[player].RegionSize ?? 0;

    /// <summary>
    /// Uncovers the land around a cell for the player and its allies.
    /// </summary>
    public void Explore(int player, MapPos around, int radius)
    {
        if (PlayerOf(player) is not null) World.System<MapSystem>().ExploreArea(OnMap(around), Radius(radius), player);
    }

    /// <summary>
    /// The place nearest to a cell where the player may build something of a size, null when there is none within the radius.
    /// </summary>
    /// <param name="player">the player</param>
    /// <param name="near">where the search begins</param>
    /// <param name="radius">how many steps from it at most</param>
    /// <param name="size">the room it needs</param>
    /// <param name="military">only where a building that claims land may stand</param>
    public MapPos? FindPlace(int player, MapPos near, int radius, PlaceSize size, bool military = false)
    {
        if (PlayerOf(player) is null) return null;
        uint mask = size switch
        {
            PlaceSize.Flag => ConstructionBits.Flag,
            PlaceSize.Small => ConstructionBits.Small,
            PlaceSize.Medium => ConstructionBits.Medium,
            PlaceSize.Large => ConstructionBits.Large,
            PlaceSize.Mine => ConstructionBits.Mine,
            PlaceSize.Harbour => ConstructionBits.Ship,
            _ => throw new ArgumentException($"there is no size {size}"),
        } | (military ? ConstructionBits.Military : 0);
        var map = World.System<MapSystem>();
        foreach (var c in HexGrid.Spiral(OnMap(near), Radius(radius)))
            if (map.InMap(c) && LogicLibrary.MatchesPlaceKind(map.ConstructionFlagsAt(c, player), mask)) return c;
        return null;
    }

    static int Radius(int radius) => radius >= 0 ? radius : throw new ArgumentException($"a radius cannot be {radius}");

    /// <summary>
    /// Gives the ground in the rectangle of two corners another pattern wherever it has the first one.
    /// </summary>
    public void ChangeGround(MapPos corner, MapPos opposite, string from, string to)
    {
        int old = Entry(BaseKinds.Pattern, "ground pattern", from).Id, wanted = Entry(BaseKinds.Pattern, "ground pattern", to).Id;
        OnMap(corner);
        OnMap(opposite);
        System<ResourceSystem>()?.ExchangePatternInRect(Math.Min(corner.X, opposite.X), Math.Min(corner.Y, opposite.Y),
            Math.Max(corner.X, opposite.X), Math.Max(corner.Y, opposite.Y), old, wanted);
    }

    /// <summary>
    /// Sets a doodad on a cell; one that blocks the way may part a continent, and takes a street away that runs there.
    /// </summary>
    public void AddDoodad(string doodad, MapPos at) => MapOperations.CreateDoodad(World, Entry(BaseKinds.Doodad, "doodad", doodad), OnMap(at));

    /// <summary>
    /// Takes the doodads of one type around a cell away.
    /// </summary>
    public void RemoveDoodads(string doodad, MapPos around, int radius) =>
        MapOperations.RemoveDoodads(World, Entry(BaseKinds.Doodad, "doodad", doodad).Id, OnMap(around), Radius(radius));

    /// <summary>
    /// The cells around one that have a doodad of the type, the nearest first.
    /// </summary>
    public IReadOnlyList<MapPos> FindDoodads(string doodad, MapPos around, int radius) =>
        MapOperations.DoodadCells(World, Entry(BaseKinds.Doodad, "doodad", doodad).Id, OnMap(around), Radius(radius));

    /// <summary>
    /// Sets a deposit on a cell: a tree, stone, ore, fish; a full one, or one as it starts to grow.
    /// </summary>
    public void AddDeposit(string deposit, MapPos at, bool full = true) =>
        System<ResourceSystem>()?.CreateDepositFromScript(Entry(BaseKinds.Deposit, "deposit", deposit), OnMap(at), full);

    /// <summary>
    /// Takes the deposits in the rectangle of two corners away; those of one type when <paramref name="deposit"/> names it.
    /// </summary>
    public void RemoveDeposits(MapPos corner, MapPos opposite, string? deposit = null) =>
        MapOperations.KillDeposits(World, OnMap(corner), OnMap(opposite), deposit is null ? -1 : Entry(BaseKinds.Deposit, "deposit", deposit).Id);

    /// <summary>
    /// Sets a chest with goods on a cell, for the first player whose land it comes to lie on.
    /// </summary>
    public void AddChest(MapPos at, string good, int amount)
    {
        int id = GoodEntry(good).Id;
        System<ChestSystem>()?.AddChest(Chest.GoodsContent, OnMap(at)).SetContentGood(id, amount);
    }

    // ── Ships ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The player's finished ships.
    /// </summary>
    public IReadOnlyList<Ship> Ships(int player) =>
        PlayerOf(player) is null || System<NavySystem>() is not { } navy ? Array.Empty<Ship>() : navy.Ships.Where(s => s.Finished && s.Owner == player).ToList();

    /// <summary>
    /// The ship on the cell, whoever's it is, or null.
    /// </summary>
    public Ship? ShipAt(MapPos cell) => System<NavySystem>()?.FindShipAtPosition(OnMap(cell));

    /// <summary>
    /// The player's ship that serves the sea route through the cell, or null.
    /// </summary>
    public Ship? ShipOnRoute(int player, MapPos cell) =>
        PlayerOf(player) is not null && System<NavySystem>() is { } navy && navy.FindRouteByPathCell(OnMap(cell)) is { } route && navy.HasPlayerShip(route, player)
            ? navy.PlayerShipOn(route, player) : null;

    /// <summary>
    /// A new ship for the player on a cell, which should be water: nobody looks.
    /// </summary>
    public Ship? AddShip(int player, MapPos at) => PlayerOf(player) is null ? null : System<NavySystem>()?.CreateShip(player, OnMap(at));

    /// <summary>
    /// The ship sails to a cell.
    /// </summary>
    public void SendShip(Ship ship, MapPos to) => System<NavySystem>()?.MoveToTile(ship, OnMap(to));

    /// <summary>
    /// The ship goes down, with what it carries.
    /// </summary>
    public void SinkShip(Ship ship)
    {
        if (!NavySystem.IsSinkingOrSunk(ship)) System<NavySystem>()?.ScheduleSinkingNoDelay(ship);
    }

    /// <summary>
    /// Takes the ship off the map at once.
    /// </summary>
    public void RemoveShip(Ship ship) => System<NavySystem>()?.EraseShip(ship.Id);

    // ── Settlers ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new settler of the player on a cell; its profession is a good (<c>"carrier"</c> and its like). One without work goes home.
    /// </summary>
    public Settler? AddSettler(int player, string profession, MapPos at)
    {
        var good = GoodEntry(profession);
        return PlayerOf(player) is null ? null : System<SettlerSystem>()?.CreateFromScript(player, good, OnMap(at));
    }

    /// <summary>
    /// The settler of the player and profession that stands on the cell, or null.
    /// </summary>
    public Settler? SettlerAt(int player, string profession, MapPos cell)
    {
        int id = GoodEntry(profession).Id;
        OnMap(cell);
        return PlayerOf(player) is null || System<SettlerSystem>() is not { } settlers ? null
            : AllSettlers(settlers).FirstOrDefault(s => s.Player == player && s.Profession.Id == id && s.Cell == cell);
    }

    static IEnumerable<Settler> AllSettlers(SettlerSystem settlers)
    {
        for (var kind = SettlerType.Worker; kind <= SettlerType.Npc; kind++)
            foreach (var s in settlers.Of(kind)) yield return s;
    }

    /// <summary>
    /// A settler of the story walks to a cell: one whose profession the data makes an NPC, which no work calls away.
    /// </summary>
    public void SendNpc(Npc npc, MapPos to) => npc.SetMoveTargetCell(OnMap(to));

    /// <summary>
    /// The settler turns to a cell.
    /// </summary>
    public void LookAt(Settler settler, MapPos at) => settler.LookAt = OnMap(at);
}
