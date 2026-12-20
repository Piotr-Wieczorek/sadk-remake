using Core.Game.Chests;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── Chests (map-editor.md §6, the map's own chests) ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The chests on the map, in their order.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<Chest> Chests => World.System<ChestSystem>().Chests;

    /// <summary>
    /// The chest on a cell, or null (<c>LogicChestSystem::FindChestAt</c> S 0052d250).
    /// </summary>
    [ModApi(Since = "0.3")]
    public Chest? ChestAt(MapPos cell) => World.System<ChestSystem>().FindAt(cell);

    /// <summary>
    /// <c>Map_CanPlaceChestAt</c>, the chest tool's rule (S 00604dd0 mode 19, read 2026-12-12): no chest on the cell and the cell
    /// walkable (<see cref="IsWalkable"/>, S 0052df20).
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool CanPlaceChest(MapPos cell) => Map.InMap(cell) && ChestAt(cell) is null && IsWalkable(cell);

    /// <summary>
    /// The original editor's Chests tool, left button (S 00604dd0 mode 19): where one may stand (<see cref="CanPlaceChest"/>), a
    /// chest of the good (<see cref="ChestSystem.AddChest(int, Sadk.Engine.Simulation.MapPos)"/> S 0052d560, <see cref="Chest.SetContentGood"/> S 005391e0), which takes
    /// the deposit and the doodad of its cell away. The original puts 10 of the good in; here the amount is the caller's. Returns its
    /// id, or none.
    /// </summary>
    [ModApi(Since = "0.3")]
    public EntityId AddChest(RegistryEntry good, int amount, MapPos cell)
    {
        Require();
        if (amount < 1 || !CanPlaceChest(cell)) return EntityId.None;
        return Track(GridRect.Around(cell, 2), () => World.System<ChestSystem>().PlaceForEditing(good, amount, cell).Id);
    }

    // ── Ships (map-editor.md §6, the map's own ships) ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ships on the map, in their order.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<Ship> Ships => World.System<NavySystem>().Ships;

    /// <summary>
    /// The ship on a cell, or null (<c>NNavy::System::FindShipAtPosition</c> S 005b3960).
    /// </summary>
    [ModApi(Since = "0.3")]
    public Ship? ShipAt(MapPos cell) => World.System<NavySystem>().FindShipAtPosition(cell);

    /// <summary>
    /// Whether a ship may be put on a cell: water without a ship and without an object that blocks it.
    /// [original-bug] S 00604dd0 mode 18: the original asks only for the ship and puts one on land too.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool CanPlaceShip(MapPos cell) => Settle() && World.System<NavySystem>().CanLieAt(cell);

    /// <summary>
    /// The original editor's Ships tool, left button (S 00604dd0 mode 18): where one may lie (<see cref="CanPlaceShip"/>), a finished
    /// ship of a player slot (<see cref="NavySystem.CreateShip"/> S 005b42f0). Returns its id, or none.
    /// </summary>
    [ModApi(Since = "0.3")]
    public EntityId AddShip(int slot, MapPos cell)
    {
        Require();
        if (!PlayerTable.IsSlot(slot) || !CanPlaceShip(cell)) return EntityId.None;
        return Track(GridRect.Around(cell, 1), () => World.System<NavySystem>().PlaceShipForEditing(slot, cell).Id);
    }

    /// <summary>
    /// How far a ship without an anchorage looks for one over the water (<c>Movement</c>'s <c>FloodSearchShipTile(cell, 30, owner)</c>
    /// S 005b4430, <see cref="CoastQueries.FloodSearchShipTile"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public const int AnchorageReach = 30;

    /// <summary>
    /// Whether a ship of a player slot finds an anchorage in a match: water at a shore cell of its player's land
    /// (<see cref="CoastQueries.IsWaterCellAtPlayerCoast"/> S 0052f0c0) within <see cref="AnchorageReach"/> cells over the water. One
    /// that finds none, and has no ship route, loses a point of its 100 every tick and sinks (<c>NavyCondition::Update</c>
    /// S 005bdc30). The player's land is that of its buildings here and, without a headquarters on the map, that of the one the
    /// match gives it at its start position, taken as every cell within its range that nobody owns.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool ShipFindsAnchorage(int slot, MapPos cell)
    {
        FlushWater();
        if (!Map.InMap(cell)) return false;
        var lands = new HashSet<int>();
        bool headquarters = false;
        foreach (var b in Village.Buildings)
        {
            if (b.Owner != slot || b.TerritoryRange <= 0) continue;
            lands.Add(Map.ContinentAt(b.Cell));
            headquarters |= VillageSystem.IsHeadquartersType(b.Definition);
        }
        MapPos? start = !headquarters && slot < StartPositions.Count && Map.InMap(StartPositions[slot]) ? StartPositions[slot] : null;
        int range = start is null ? 0 : HeadquartersRange(slot);
        int startLand = start is { } s ? Map.ContinentAt(s) : -1;
        var navy = World.System<NavySystem>();
        var seen = new HashSet<MapPos> { cell };
        var next = new Queue<MapPos>();
        next.Enqueue(cell);
        while (next.TryDequeue(out var c))
        {
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(c, dir);
                if (!Map.InMap(n)) continue;
                if (Map.HasBits(n, GridBits.Shore) && IsLand(n)) return true;
                if (HexGrid.Distance(n, cell) <= AnchorageReach && navy.IsFreeWaterCell(n) && seen.Add(n)) next.Enqueue(n);
            }
        }
        return false;

        bool IsLand(MapPos n) => Map.TerritoryAt(n) == slot
            ? !Map.HasBits(n, GridBits.Border) && lands.Contains(Map.ContinentAt(n))
            : start is { } at && Map.TerritoryAt(n) == -1 && HexGrid.Distance(n, at) < range && Map.ContinentAt(n) == startLand;
    }

    // the land the headquarters of a slot's tribe holds; of any tribe while the slot has none
    int HeadquartersRange(int slot) =>
        (TribeOf(slot) is { } own ? [own] : World.Registry?.EntriesById(BaseKinds.Tribe).Select(e => e.Definition).OfType<TribeDef>() ?? [])
        .SelectMany(t => t.Buildings).Select(b => b.Entry?.Definition).OfType<BuildingDef>()
        .Where(VillageSystem.IsHeadquartersType).Select(d => d.Military.TerritoryRange).FirstOrDefault();
}
