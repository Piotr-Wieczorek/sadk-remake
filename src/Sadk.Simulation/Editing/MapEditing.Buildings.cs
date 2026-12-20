using Core.Game.Map;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// Why a building cannot stand on a cell (<see cref="MapEditing.CheckBuilding"/>).
/// </summary>
[ModApi(Since = "0.3")]
public enum BuildingCheck
{
    /// <summary>It can.</summary>
    Ok,

    /// <summary>The cell lies outside the map.</summary>
    OutsideMap,

    /// <summary>The player has no tribe (<see cref="MapEditing.SetPlayerTribe"/>).</summary>
    NoTribe,

    /// <summary>The player's tribe does not build the type.</summary>
    OtherTribe,

    /// <summary>The land there is another player's.</summary>
    OtherPlayersLand,

    /// <summary>The land there is not the player's, and the building brings none of its own.</summary>
    NotOwnLand,

    /// <summary>Another building that holds land stands within four cells.</summary>
    TooClose,

    /// <summary>The ground does not take a building of this size: slope, water, something in the way, the wrong ground.</summary>
    NoRoom,
}

public sealed partial class MapEditing
{
    VillageSystem? village;

    VillageSystem Village => village ??= World.System<VillageSystem>();

    // ── Buildings (map-editor.md §6, the map's own buildings) ────────────────────────────────────────────────────────

    /// <summary>
    /// The buildings on the map, in the order a match places them.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<Building> Buildings => Village.Buildings;

    /// <summary>
    /// The building that covers a cell with its footprint, or null.
    /// </summary>
    [ModApi(Since = "0.3")]
    public Building? BuildingAt(MapPos cell)
    {
        if (!Map.InMap(cell) || !Map.HasBits(cell, GridBits.Building)) return null;
        // a footprint reaches one cell from its anchor
        foreach (var c in HexGrid.Spiral(cell, 1))
            if (Village.BuildingAt(c) is { } b && b.FootprintCells.Contains(cell)) return b;
        return null;
    }

    /// <summary>
    /// Whether a player slot has buildings on the map; its tribe cannot change while it has (<see cref="SetPlayerTribe"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool HasBuildings(int slot)
    {
        foreach (var b in Village.Buildings)
            if (b.Owner == slot) return true;
        return false;
    }

    /// <summary>
    /// The building types a tribe has for a map (<c>tp_addBuilding</c>'s order): those its players build, and the headquarters. Not a
    /// ship's building site (<see cref="IPlacementClass.ShipSite"/>, the original's size 0x10), whose ship only a constructor makes
    /// (a ship is placed as one), not the types without a placement class (<c>SizeInvalid</c> 0), and not a sacrifice's own
    /// building (<see cref="SacrificeSystem.IsAutomaticClass"/>), which its sacrifice places.
    /// </summary>
    /// <param name="tribe">the tribe</param>
    /// <param name="classes">the map's placement classes (<see cref="MapSystem.PlacementClasses"/>)</param>
    [ModApi(Since = "0.4")]
    public static IReadOnlyList<RegistryEntry> BuildingTypes(TribeDef tribe, PlacementClassSet classes) => tribe.Buildings.Select(r => r.Entry)
        .OfType<RegistryEntry>()
        .Where(e => e.Definition is BuildingDef d && classes.ClassOf(d) is { Id: >= 0, ShipSite: false } && !SacrificeSystem.IsAutomaticClass(d))
        .ToList();

    /// <summary>
    /// The type of another tribe that stands for <paramref name="type"/> there: the type itself when that tribe builds it too, else
    /// its type of the same name and size (each tribe has a <c>GuardHouse</c> of its own); null when it has none. For a building
    /// copied to another player.
    /// </summary>
    /// <param name="tribe">the other tribe</param>
    /// <param name="type">the type that stands there</param>
    /// <param name="classes">the map's placement classes (<see cref="MapSystem.PlacementClasses"/>)</param>
    [ModApi(Since = "0.4")]
    public static RegistryEntry? BuildingTypeFor(TribeDef tribe, RegistryEntry type, PlacementClassSet classes)
    {
        var types = BuildingTypes(tribe, classes);
        if (types.Contains(type)) return type;
        return type.Definition is BuildingDef d
            ? types.FirstOrDefault(t => t.Definition is BuildingDef o && o.Name == d.Name && o.Size == d.Size)
            : null;
    }

    /// <summary>
    /// The tribe of a player slot on this map, or null.
    /// </summary>
    [ModApi(Since = "0.3")]
    public TribeDef? TribeOf(int slot) =>
        slot >= 0 && slot < PlayerSlots.Count && World.Registry is { } r && r.TryGetById(BaseKinds.Tribe, PlayerSlots[slot].Tribe, out var t)
            ? t.Definition as TribeDef : null;

    /// <summary>
    /// Whether a building of a player slot may stand on a cell. The original editor's Buildings tool (<c>nMenu::Debug::HandleToolClick</c>
    /// S 00604dd0, mode 6, read 2026-12-12) asks <c>Village_CanPlaceBuilding</c> S 00557780 (the type not locked, the cell's
    /// building spot takes its size: <see cref="GameQuery.CanPlaceBuildingTypeAt"/>), and else lets a territory building
    /// stand on any walkable cell without another territory building within 4. Here, with a message per refusal:
    /// <list type="bullet">
    /// <item><description>a building that holds land (<c>territoryBuilding</c>: the headquarters and the military ones) stands where
    /// its size fits, whoever's land reaches there later (<see cref="GameQuery.AllOwnedBy"/>), except on another player's land, and
    /// with no other within 4 cells (S 0052dc30), the headquarters too. [original-bug] S 00604dd0: the original lets it stand on
    /// ground its size does not fit, and on an enemy's;</description></item>
    /// <item><description>any other building stands where a match lets its player build it, on the player's own land: elsewhere the
    /// match would tear it down in its first tick (<see cref="VillageSystem.MarkBuildingsOutsideTerritoryNear"/>).</description></item>
    /// </list>
    /// </summary>
    [ModApi(Since = "0.3")]
    public BuildingCheck CheckBuilding(RegistryEntry type, int slot, MapPos cell)
    {
        FlushWater();
        if (!Map.InMap(cell)) return BuildingCheck.OutsideMap;
        if (TribeOf(slot) is not { } tribe) return BuildingCheck.NoTribe;
        if (type.Definition is not BuildingDef d || !BuildingTypes(tribe, Map.PlacementClasses).Contains(type)) return BuildingCheck.OtherTribe;
        bool own = true, foreign = false;
        foreach (var c in Map.PlacementClasses.Footprint(cell, d.Size)) Land(c);
        Land(HexGrid.Step(cell, 1));
        if (foreign) return BuildingCheck.OtherPlayersLand;
        if (d.Military.TerritoryBuilding)
        {
            if (!Map.Query.HasNoTerritoryBuildingWithinRadius4(cell)) return BuildingCheck.TooClose;
            // the ground's rule a new game's map buildings are placed by (VillageSystem.CheckGround)
            return Village.CheckGround(d, slot, cell);
        }
        if (Map.Query.CanPlaceBuildingTypeAt(d, cell, slot)) return BuildingCheck.Ok;
        return own ? BuildingCheck.NoRoom : BuildingCheck.NotOwnLand;

        void Land(MapPos c)
        {
            int owner = Map.InMap(c) ? Map.TerritoryAt(c) : -1;
            if (owner != slot) own = false;
            if (owner != slot && owner != -1) foreign = true;
        }
    }

    /// <summary>
    /// The original editor's Buildings tool, left button (S 00604dd0, mode 6): where it may stand (<see cref="CheckBuilding"/>), the
    /// building placed by the game's own <see cref="VillageSystem.PlaceBuilding"/> S 0055a090 in batch editing, complete at once,
    /// with the levelled ground, its flag and its player's land. Its player's tribe is fixed from now on
    /// (<see cref="Map.FixedTribes"/>). Returns its id, or none when it may not stand there. With <paramref name="level"/> off the
    /// ground stays as it is: it was levelled for this building before (a copy's, a resized map's).
    /// </summary>
    [ModApi(Since = "0.3")]
    public EntityId AddBuilding(RegistryEntry type, int slot, MapPos cell, bool level = true)
    {
        Require();
        return CheckBuilding(type, slot, cell) == BuildingCheck.Ok ? PutBuilding(type, slot, cell, level) : EntityId.None;
    }

    /// <summary>
    /// A building placed without the test (<see cref="CheckBuilding"/>), on the ground as it is or levelled for it: one that stood on
    /// this ground before (a player's renumbered, a map's resized), whose player has a tribe.
    /// </summary>
    [ModApi(Since = "0.3")]
    public EntityId PutBuilding(RegistryEntry type, int slot, MapPos cell, bool level = false)
    {
        Require();
        // the levelling reaches 2 vertices around a neighbour cell's middle and smooths the ring at 3 (S 00674100), the flag's 1
        // around the next cell's: 5 vertices, read and compared with some to spare
        var sample = cell.SampleVertex;
        var around = new GridRect(sample.X - 8, sample.Y - 8, sample.X + 8, sample.Y + 8).Clamp(Map.VertexWidth, Map.VertexHeight);
        var before = level ? HeightsIn(around) : [];
        Map.KeepsGround = !level;
        EntityId id;
        try { id = Track(GridRect.Around(cell, 4), () => Village.PlaceForEditing(slot, type, cell).Id); }
        finally { Map.KeepsGround = false; }
        if (!level) return id;
        // the heights the levelling wrote, made the edit's own: the water, shore and cliff marks follow as after any change of them
        // (a match leaves the marks as they were, map-resources.md §3.3)
        var after = HeightsIn(around);
        int at = 0;
        foreach (var v in VerticesIn(around))
        {
            if (after[at] != before[at]) Map.SetHeight(v, before[at]);
            at++;
        }
        at = 0;
        foreach (var v in VerticesIn(around)) SetHeight(v, after[at++]);
        return id;
    }

    int[] HeightsIn(GridRect vertices) => VerticesIn(vertices).Select(Map.HeightAt).ToArray();

    static IEnumerable<FinePos> VerticesIn(GridRect r)
    {
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++) yield return new FinePos(x, y);
    }

    // a slot whose first building this edit placed keeps its tribe in every match; one whose last building it took is free again
    void SettleFixedTribes(EditRecord r)
    {
        var slots = new SortedSet<int>();
        foreach (var s in r.Steps)
            if (s is EditRecord.ObjectStep step && step.Kind == EntityKind.Building
                && (EditObjectKinds.OwnerOf(step.Token) ?? Village.ById(step.Id)?.Owner) is { } owner) slots.Add(owner);
        foreach (int slot in slots) SetTribeFixed(slot, HasBuildings(slot));
    }
}
