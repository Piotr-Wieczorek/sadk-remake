using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// The original's placement predicates (<c>ai::game::GameQuery</c>, village-buildings.md §3.1, streets-transport.md §3.1,
/// map-resources.md §3.5) over the map's grids, the buildings' anchors (object layer 1) and the flags (object layer 0), each
/// re-read in Ghidra 2026-10-16. The construction flags are computed from them; the commands that place buildings and flags
/// ask them. <c>player</c> is a player index; <c>altPlayer</c> −1 stands for the original's null second player.
/// </summary>
public sealed class GameQuery
{
    readonly MapSystem map;
    VillageSystem? village;
    StreetNetSystem? net;
    bool resolved;

    internal GameQuery(MapSystem map) => this.map = map;

    // >= 0: every cell counts as this player's territory (AllOwnedBy)
    int owner = -1;

    /// <summary>
    /// The placement predicates as the map editor asks them (docs/remake/map-editor.md §3, View, Building spots): every cell
    /// counts as <paramref name="player"/>'s territory, so <see cref="ComputeCellFlags"/> says what the ground allows wherever a
    /// player's land will reach. The remake's own; the rules are the original's otherwise.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static GameQuery AllOwnedBy(MapSystem map, int player) => new(map) { owner = player };

    int OwnerAt(MapPos cell) => owner >= 0 ? owner : map.TerritoryAt(cell);

    VillageSystem? Village { get { Resolve(); return village; } }
    StreetNetSystem? Net { get { Resolve(); return net; } }

    void Resolve()
    {
        if (resolved) return;
        village = map.World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        net = map.World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
        resolved = true;
    }

    /// <summary>
    /// <c>IsPlayerTerritoryCell(cell, player, allowWater, allowBorder)</c> S 0052f270: inside the map, none of cliff 0x40 and
    /// logic object 0x400, not water 0x4 unless <c>allowWater</c>, not border 0x20 unless <c>allowBorder</c>, and owned by the player.
    /// </summary>
    public bool IsPlayerTerritoryCell(MapPos cell, int player, bool allowWater, bool allowBorder)
    {
        if (!map.InMap(cell)) return false;
        uint s = map.GridStateAt(cell);
        if (!allowBorder && (s & GridBits.Border) != 0) return false;
        if (!allowWater && (s & GridBits.Water) != 0) return false;
        if ((s & (GridBits.Cliff | GridBits.LogicObject)) != 0) return false;
        return OwnerAt(cell) == player;
    }

    /// <summary>
    /// <c>IsOwnedCellFree(cell, player, allowBorder)</c> S 0052f3d0: a territory cell of the player without water and none of
    /// blocked 0x1, deposit 0x80, building footprint 0x100. The original indexes the grid before its bounds test; a cell
    /// outside the map is not free here.
    /// </summary>
    public bool IsOwnedCellFree(MapPos cell, int player, bool allowBorder)
    {
        if (!IsPlayerTerritoryCell(cell, player, false, allowBorder)) return false;
        return (map.GridStateAt(cell) & (GridBits.Blocked | GridBits.Deposit | GridBits.Building)) == 0;
    }

    /// <summary>
    /// <c>CanPlaceFlagAt(cell, player, allowBorder)</c> S 0052f8a0: a free owned cell, no flag on the cell or a neighbour
    /// (<c>AnyObjectInHexRange(layer 0, radius 1)</c>), no neighbour with the harbour bit 0x2000.
    /// </summary>
    public bool CanPlaceFlagAt(MapPos cell, int player, bool allowBorder = false)
    {
        if (!IsOwnedCellFree(cell, player, allowBorder)) return false;
        if (map.ObjectAt(cell, CellLayer.Flag).IsValid) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.ObjectAt(n, CellLayer.Flag).IsValid) return false;
        }
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.HasBits(n, GridBits.Harbour)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>CanUseEntranceFlagCell</c> S 0052fa00: the cell is in the map; size 8 needs the mining bit 0x10, any other size the
    /// buildable bit 0x200 (size 0x10 also passes without the mining bit); a flag already there must be the player's,
    /// else a flag must fit (<see cref="CanPlaceFlagAt"/>).
    /// </summary>
    public bool CanUseEntranceFlagCell(MapPos cell, int player, int size, bool allowBorder) =>
        map.InMap(cell) && IsEntranceGround(map.GridStateAt(cell), size) && HasOrTakesFlag(cell, player, allowBorder);

    // the two halves of CanUseEntranceFlagCell, what depends on the size and what does not
    static bool IsEntranceGround(uint s, int size) =>
        size == 8 ? (s & GridBits.Mining) != 0 : (s & GridBits.Buildable) != 0 || (size == 0x10 && (s & GridBits.Mining) == 0);

    bool HasOrTakesFlag(MapPos cell, int player, bool allowBorder) =>
        map.ObjectAt(cell, CellLayer.Flag).IsValid ? Net?.FindFlagAt(player, cell) is not null : CanPlaceFlagAt(cell, player, allowBorder);

    /// <summary>
    /// <c>HasNoTerritoryBuildingWithinRadius4</c> S 0052dc30: no in-map cell of the spiral of radius 4 is the anchor of a
    /// building (a site too) whose type has a territory range above 0 (the type's own value, +0x94).
    /// </summary>
    [ModApi]
    public bool HasNoTerritoryBuildingWithinRadius4(MapPos cell)
    {
        // the spiral's cells row by row: whether there is one does not depend on the order
        for (int y = Math.Max(0, cell.Y - 4); y <= Math.Min(map.Height - 1, cell.Y + 4); y++)
        {
            var row = map.ObjectsInRow(y, CellLayer.Building);
            var (x0, x1) = HexGrid.RowWithin(cell, 4, y);
            for (int x = Math.Max(0, x0); x <= x1 && x < row.Length; x++)
                if (row[x].IsValid && BuildingTypeAt(new MapPos(x, y)) is { Military.TerritoryRange: > 0 }) return false;
        }
        return true;
    }

    /// <summary>
    /// The type of the building anchored on a cell (<c>NVillage::System::FindBuildingAtOrNearest(cell, 0)</c> S 00558890: the id
    /// in object layer 1, looked up in the village).
    /// </summary>
    BuildingDef? BuildingTypeAt(MapPos c)
    {
        var id = map.ObjectAt(c, CellLayer.Building);
        return id.IsValid ? Village?.ById(id)?.Definition : null;
    }

    /// <summary>
    /// <c>GameQueryHelper::SumOwnBuildingWeightAround(building)</c> S 005327f0 ([known]: disassembly S 005328a4..005328bd;
    /// ai-player.md §3.13): the defensive weight the attack execution orders its candidates by
    /// (<c>AttackExecution::Update</c> S 005a0dd0, <see cref="AI.Military.AiMilitarySystem.UpdateAttackExecution"/>). The original's spiral
    /// of rings 0..10 around the building's anchor (the walk of <see cref="HexGrid.Spiral(MapPos, int)"/>, each cell once
    /// with its ring as the counter), for every in-map cell whose building lookup <c>FindBuildingAtOrNearest(cell, 0)</c>
    /// S 00558890 finds a building of the same owner, adds <c>aiScore / (ring − 3 &gt; 1.0 ? ring − 3 : 1.0)</c> (the double
    /// 1.0 of S 007d8a08) to a float sum, at the x87's 24-bit precision (<c>FILD; FDIV float; FADD float; FSTP float</c>).
    /// The lookup reads object layer 1, which holds a building only on its anchor (<c>MapModifier::SetBuildingAtCell</c>
    /// S 006737d0 is called with the anchor by its only callers <c>ctor_Place</c> S 0055d980, <c>ctor_Transfer</c>
    /// S 0055d4e0, <c>PostLoad</c> S 0055c260 and <c>dtor</c> S 0055ce70), so a building counts once, at its anchor's ring,
    /// whatever its footprint; the building itself counts at ring 0.
    /// </summary>
    public float SumOwnBuildingWeightAround(Building building)
    {
        float sum = 0f;
        if (Village is not { } village) return sum;
        for (int ring = 0; ring <= 10; ring++)
            foreach (var c in HexGrid.Ring(building.Cell, ring))
            {
                if (village.BuildingAt(c) is not { } b || b.Owner != building.Owner) continue;
                float r = ring - 3;
                float divisor = r <= 1f ? 1f : r;
                sum = b.Definition.Ai.Score / divisor + sum;
            }
        return sum;
    }

    /// <summary>
    /// <c>BuildingSize_IsLarge</c> S 0052d900: bit 4 without bits 1 and 2 (<c>SizeLarge</c> 4 and the large military 0x44).
    /// </summary>
    public static bool IsLarge(int size) => (size & 4) != 0 && (size & 3) == 0;

    /// <summary>
    /// <c>IsOwnedCellFree_NoStreet_GridBit10</c> S 0052f820: a free owned cell without street 0x2 and with the mining bit 0x10.
    /// </summary>
    public bool IsFreeMiningCell(MapPos cell, int player, bool allowBorder) =>
        IsOwnedCellFree(cell, player, allowBorder) && (map.GridStateAt(cell) & (GridBits.Street | GridBits.Mining)) == GridBits.Mining;

    /// <summary>
    /// <c>IsBuildingFootprintFree</c> S 0052f460: every footprint cell (<see cref="Footprint"/>; with <c>ignoreCentre</c> without
    /// the anchor) is in the map, holds no flag, is free owned ground of the player (or of <c>altPlayer</c>), has no street and
    /// carries the buildable bit 0x200 (the ship-ground bit 0x20000 for size 0x10).
    /// </summary>
    public bool IsBuildingFootprintFree(int size, MapPos anchor, int player, bool ignoreCentre, int altPlayer, bool allowBorder)
    {
        bool first = true;
        foreach (var c in Footprint.Walk(anchor, size))
        {
            if (first && ignoreCentre) { first = false; continue; }
            first = false;
            if (!map.InMap(c) || map.ObjectAt(c, CellLayer.Flag).IsValid) return false;
            if (!IsOwnedCellFree(c, player, allowBorder) && (altPlayer < 0 || !IsOwnedCellFree(c, altPlayer, allowBorder))) return false;
            uint s = map.GridStateAt(c);
            if ((s & GridBits.Street) != 0) return false;
            if ((s & (size == 0x10 ? GridBits.ShipGround : GridBits.Buildable)) == 0) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>Map_HasShoreAndFreeWaterNeighbour</c> S 0052e610: among the in-map neighbours one is shore 0x8 and one is water 0x4
    /// without a ship tile 0x10000.
    /// </summary>
    public bool HasShoreAndFreeWaterNeighbour(MapPos cell)
    {
        bool shore = false, water = false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!map.InMap(n)) continue;
            uint s = map.GridStateAt(n);
            if ((s & GridBits.Shore) != 0) shore = true;
            if ((s & GridBits.Water) != 0 && (s & GridBits.ShipTile) == 0) water = true;
        }
        return shore && water;
    }

    /// <summary>
    /// <c>GameQuery::CanPlaceBuildingTypeAt</c> S 005301c0: <see cref="CanPlaceBuildingAt"/> with the type's raw size mask; then
    /// the type's placement rules (<see cref="PlacementRules.Allow"/>, mods.md §14.1, asked for <paramref name="player"/>), which
    /// no type of the original has.
    /// </summary>
    [ModApi]
    public bool CanPlaceBuildingTypeAt(BuildingDef type, MapPos cell, int player, bool ignoreCentre = false, int altPlayer = -1, bool allowBorder = false) =>
        CanPlaceBuildingAt(type.Size, cell, player, ignoreCentre, altPlayer, allowBorder) && PlacementRules.Allow(map.World, type, cell, player);

    /// <summary>
    /// <c>GameQuery::CanPlaceBuildingAt(size, cell, player, ignoreCentre, altPlayer, allowBorder)</c> S 0052fbe0 (read in the
    /// disassembly 2026-10-16), the rules in the original's order (village-buildings.md §3.1):
    /// <list type="number">
    /// <item><description>the anchor's territory owner is the player or <c>altPlayer</c>;</description></item>
    /// <item><description><c>size &amp; 0x40</c> without <c>ignoreCentre</c>: <see cref="HasNoTerritoryBuildingWithinRadius4"/>;</description></item>
    /// <item><description>the entrance flag cell (anchor + direction 1): <see cref="CanUseEntranceFlagCell"/>;</description></item>
    /// <item><description>the in-map cells of the spiral of radius 1 (without the anchor with <c>ignoreCentre</c>) carry neither
    /// blocked 0x1 nor logic object 0x400;</description></item>
    /// <item><description><c>size &amp; 1</c> or <c>size &amp; 8</c>: the in-map land neighbours have a slope class −3..+3 against
    /// the average height of radius 2 (radius 1 when bit 1 is clear);</description></item>
    /// <item><description><c>size &amp; 8</c>: the anchor is a free mining cell (<see cref="IsFreeMiningCell"/>; the player is asked
    /// without border allowance, <c>altPlayer</c> with it) and nothing more is checked;</description></item>
    /// <item><description><see cref="IsBuildingFootprintFree"/>;</description></item>
    /// <item><description>large types (<see cref="IsLarge"/>): the cells of the spiral of radius 2 are in the map and none is
    /// the anchor of a large building; then the cells of hex ring 3 have a slope class −3..+3 against the average of radius 2,
    /// a cell outside the map failing, water not skipped. <c>HexRing3Iterator</c> (S 0052db50 / S 0052db80) is advanced once
    /// before the loop and the step that ends the walk is not tested, so the 17 cells after the start corner are tested and
    /// the corner three steps in direction 4 is not;</description></item>
    /// <item><description><c>(size &amp; 6) != 0</c> and <c>(size &amp; 1) == 0</c>: the cells of the spiral of radius 2 without the
    /// anchor are in the map and have a slope class −3..+3 against the average of radius 2, water not skipped; this
    /// returns;</description></item>
    /// <item><description>otherwise <c>size &amp; 0x10</c>: <see cref="HasShoreAndFreeWaterNeighbour"/>.</description></item>
    /// </list>
    /// The original reads the anchor's owner without a bounds test; an anchor outside the map fails here.
    /// </summary>
    [ModApi]
    public bool CanPlaceBuildingAt(int size, MapPos cell, int player, bool ignoreCentre = false, int altPlayer = -1, bool allowBorder = false)
    {
        if (!map.InMap(cell)) return false;
        // 1
        int anchorOwner = OwnerAt(cell);
        if (anchorOwner != player && (altPlayer < 0 || anchorOwner != altPlayer)) return false;
        // 2
        if ((size & 0x40) != 0 && !ignoreCentre && !HasNoTerritoryBuildingWithinRadius4(cell)) return false;
        // 3
        var flagCell = HexGrid.Step(cell, 1);
        if (!CanUseEntranceFlagCell(flagCell, player, size, allowBorder) && (altPlayer < 0 || !CanUseEntranceFlagCell(flagCell, altPlayer, size, allowBorder)))
            return false;
        // 4
        return IsOpenAround(cell, ignoreCentre) && FitsGround(size, cell, player, ignoreCentre, altPlayer, allowBorder);
    }

    // rule 4 of CanPlaceBuildingAt, the same for every size
    bool IsOpenAround(MapPos cell, bool ignoreCentre)
    {
        uint closed = GridBits.Blocked | GridBits.LogicObject;
        if (!ignoreCentre && map.InMap(cell) && map.HasBits(cell, closed)) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.HasBits(n, closed)) return false;
        }
        return true;
    }

    // rules 5 to 10 of CanPlaceBuildingAt
    bool FitsGround(int size, MapPos cell, int player, bool ignoreCentre, int altPlayer, bool allowBorder)
    {
        // 5
        if ((size & 1) != 0 || (size & 8) != 0)
        {
            int average = map.AverageHeightInRadius(cell, (size & 1) != 0 ? 2 : 1);
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(cell, dir);
                if (!map.InMap(n) || map.HasBits(n, GridBits.Water)) continue;
                int slope = map.SlopeClassFrom(average, n);
                if (slope > 3 || slope < -3) return false;
            }
        }
        // 6
        if ((size & 8) != 0)
            return IsFreeMiningCell(cell, player, false) || (altPlayer >= 0 && IsFreeMiningCell(cell, altPlayer, allowBorder));
        // 7
        if (!IsBuildingFootprintFree(size, cell, player, ignoreCentre, altPlayer, allowBorder)) return false;
        // the average of rules 8 and 9 (a large type is one of rule 9's)
        bool level = (size & 6) != 0 && (size & 1) == 0;
        int averageOf2 = level ? map.AverageHeightInRadius(cell, 2) : 0;
        // 8
        if (IsLarge(size))
        {
            bool skip = ignoreCentre;
            foreach (var c in HexGrid.SpiralWalk(cell, 2))
            {
                if (skip) { skip = false; continue; }
                if (!map.InMap(c)) return false;
                if (BuildingTypeAt(c) is { } other && IsLarge(other.Size)) return false;
            }
            if (!RingSlopeWithin(cell, averageOf2)) return false;
        }
        // 9
        if (level)
        {
            bool centre = true;
            foreach (var c in HexGrid.SpiralWalk(cell, 2))
            {
                if (centre) { centre = false; continue; }
                if (!map.InMap(c)) return false;
                int slope = map.SlopeClassFrom(averageOf2, c);
                if (slope > 3 || slope < -3) return false;
            }
            return true;
        }
        // 10
        if ((size & 0x10) != 0) return HasShoreAndFreeWaterNeighbour(cell);
        return true;
    }

    /// <summary>
    /// The ring-3 slope test of rule 8: the walker starts on the corner three steps in direction 4 and steps three times in
    /// each direction 0..5; the first step happens before the loop and the eighteenth (back onto the corner) ends it untested.
    /// </summary>
    bool RingSlopeWithin(MapPos cell, int average)
    {
        var p = HexGrid.Step(cell, 4, 3);
        for (int step = 0; step < 17; step++)
        {
            p = HexGrid.Step(p, step / 3);
            if (!map.InMap(p)) return false;
            int slope = map.SlopeClassFrom(average, p);
            if (slope > 3 || slope < -3) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>ConstructionMap_ComputeCellFlags(cell, player)</c> S 00675610 (read 2026-10-16): the sizes 4, 2, 1, 8 and 0x10 probed
    /// in that order with <see cref="CanPlaceBuildingAt"/> (no <c>ignoreCentre</c>, no second player, no border allowance); the
    /// first that fits stores 7, 3, 1, 8 or 0x10; +0x20 when a flag fits (<see cref="CanPlaceFlagAt"/>); +0x40 when bit 1 is set
    /// and <see cref="HasNoTerritoryBuildingWithinRadius4"/> holds. Every change of the map asks this for a few hundred cells and
    /// each player, so what the five sizes share (rules 1, 3 without the ground bits, and 4; rule 2 is none of theirs) is asked
    /// once.
    /// </summary>
    public uint ComputeCellFlags(MapPos cell, int player)
    {
        if (OwnerAt(cell) != player) return 0;
        uint flags = 0;
        var flagCell = HexGrid.Step(cell, 1);
        if (map.InMap(flagCell) && IsOpenAround(cell, false) && HasOrTakesFlag(flagCell, player, false))
        {
            uint entrance = map.GridStateAt(flagCell);
            if (Fits(4)) flags = 7;
            else if (Fits(2)) flags = 3;
            else if (Fits(1)) flags = 1;
            else if (Fits(8)) flags = 8;
            else if (Fits(0x10)) flags = 0x10;
            bool Fits(int size) => IsEntranceGround(entrance, size) && FitsGround(size, cell, player, false, -1, false);
        }
        if (CanPlaceFlagAt(cell, player)) flags += 0x20;
        if ((flags & 1) != 0 && HasNoTerritoryBuildingWithinRadius4(cell)) flags += 0x40;
        return flags;
    }
}

/// <summary>
/// The cells a building stands on (<c>ai::village::FootprintIter</c>, <c>Next</c> S 0055ac80, <c>StepMultiCell</c> S 0055ac20):
/// the anchor; when the size mask has none of the bits 0x1b, three more, each one step from the cell before in the
/// directions 3, 5 and 0 (anchor, its direction-3 neighbour, that one's direction-5 neighbour, that one's direction-0
/// neighbour). So small, medium, mine and ship sites cover one cell, large ones (4 and 0x44) four.
/// </summary>
public static class Footprint
{
    /// <summary>
    /// The cells of a building of the size mask <paramref name="size"/> (<see cref="BuildingDef.Size"/>) anchored on
    /// <paramref name="anchor"/>, in the iterator's order.
    /// </summary>
    [ModApi]
    public static IEnumerable<MapPos> Cells(MapPos anchor, int size)
    {
        foreach (var c in Walk(anchor, size)) yield return c;
    }

    /// <summary>
    /// The cells of <see cref="Cells"/> as a value that <c>foreach</c> walks without allocating (the construction map asks for
    /// every cell it recomputes).
    /// </summary>
    internal static FootprintWalk Walk(MapPos anchor, int size) => new(anchor, size);

    /// <summary>
    /// The walk of <c>FootprintIter::Next</c> S 0055ac80: the anchor, then, for a size without the bits 0x1b, the steps in the
    /// directions 3, 5 and 0.
    /// </summary>
    internal readonly struct FootprintWalk(MapPos anchor, int size)
    {
        public Enumerator GetEnumerator() => new(anchor, size);

        internal struct Enumerator(MapPos anchor, int size)
        {
            int index = -1;
            MapPos current;

            public readonly MapPos Current => current;

            public bool MoveNext()
            {
                index++;
                if (index == 0)
                {
                    current = anchor;
                    return true;
                }
                if ((size & 0x1b) != 0 || index > 3) return false;
                current = HexGrid.Step(current, index == 1 ? 3 : index == 2 ? 5 : 0);
                return true;
            }
        }
    }

    /// <summary>
    /// The bounding rectangle of the footprint.
    /// </summary>
    public static GridRect Bounds(MapPos anchor, int size)
    {
        var r = GridRect.Empty;
        foreach (var c in Walk(anchor, size)) r = r.Include(c);
        return r;
    }
}
