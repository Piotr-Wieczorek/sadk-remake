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

    /// <summary>
    /// The placement classes of the world (<see cref="MapSystem.PlacementClasses"/>).
    /// </summary>
    public PlacementClassSet Classes => classes ??= map.PlacementClasses;

    PlacementClassSet? classes;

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
        if (map.ObjectAt(cell, EntityKind.Flag).IsValid) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.ObjectAt(n, EntityKind.Flag).IsValid) return false;
        }
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.HasBits(n, GridBits.Harbour)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>CanUseEntranceFlagCell</c> S 0052fa00: the cell is in the map and passes the entrance rule of the size mask's class
    /// (<see cref="PlacementClass.IsEntranceGround"/>: a mine needs the mining bit 0x10, any other class the buildable bit 0x200,
    /// a ship site also passes without the mining bit); a flag already there must be the player's, else a flag must fit
    /// (<see cref="CanPlaceFlagAt"/>).
    /// </summary>
    public bool CanUseEntranceFlagCell(MapPos cell, int player, int size, bool allowBorder) =>
        map.InMap(cell) && Classes.ClassOf(size).IsEntranceGround(map.GridStateAt(cell)) && HasOrTakesFlag(cell, player, allowBorder);

    // the half of CanUseEntranceFlagCell that does not depend on the class
    bool HasOrTakesFlag(MapPos cell, int player, bool allowBorder) =>
        map.ObjectAt(cell, EntityKind.Flag).IsValid ? Net?.FindFlagAt(player, cell) is not null : CanPlaceFlagAt(cell, player, allowBorder);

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
            var row = map.ObjectsInRow(y, EntityKind.Building);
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
        var id = map.ObjectAt(c, EntityKind.Building);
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
    /// <c>IsBuildingFootprintFree</c> S 0052f460: every footprint cell of the size mask's class
    /// (<see cref="PlacementClassSet.Footprint"/>; with <c>ignoreCentre</c> without the anchor) is in the map, holds no flag, is
    /// free owned ground of the player (or of <c>altPlayer</c>), carries none of the class's forbidden bits (the street 0x2) and
    /// one of its ground bits (the buildable bit 0x200, the ship-ground bit 0x20000 for a ship site).
    /// </summary>
    public bool IsBuildingFootprintFree(int size, MapPos anchor, int player, bool ignoreCentre, int altPlayer, bool allowBorder) =>
        IsFootprintFree(Classes.ClassOf(size), anchor, player, ignoreCentre, altPlayer, allowBorder);

    bool IsFootprintFree(PlacementClass c, MapPos anchor, int player, bool ignoreCentre, int altPlayer, bool allowBorder)
    {
        if (c.Steps.Length == 0) return ignoreCentre || IsFootprintCellFree(c, anchor, player, altPlayer, allowBorder);
        bool first = true;
        foreach (var cell in new FootprintWalk(anchor, c.Steps))
        {
            if (first && ignoreCentre) { first = false; continue; }
            first = false;
            if (!IsFootprintCellFree(c, cell, player, altPlayer, allowBorder)) return false;
        }
        return true;
    }

    bool IsFootprintCellFree(PlacementClass c, MapPos cell, int player, int altPlayer, bool allowBorder)
    {
        if (!map.InMap(cell) || map.ObjectAt(cell, EntityKind.Flag).IsValid) return false;
        if (!IsOwnedCellFree(cell, player, allowBorder) && (altPlayer < 0 || !IsOwnedCellFree(cell, altPlayer, allowBorder))) return false;
        uint s = map.GridStateAt(cell);
        return (s & c.FootprintForbidden) == 0 && (s & c.FootprintGround) != 0;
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
    /// disassembly 2026-10-16), the rules in the original's order (village-buildings.md §3.1) over the values of the size mask's
    /// placement class (<see cref="PlacementClassSet.ClassOf(int)"/>, <see cref="IPlacementClass"/>); the original tests the
    /// mask's bits, which for every mask of its data name the same rules as its class:
    /// <list type="number">
    /// <item><description>the anchor's territory owner is the player or <c>altPlayer</c>;</description></item>
    /// <item><description>the military bit 0x40 without <c>ignoreCentre</c>: <see cref="HasNoTerritoryBuildingWithinRadius4"/>;</description></item>
    /// <item><description>the entrance flag cell (anchor + direction 1): <see cref="CanUseEntranceFlagCell"/>;</description></item>
    /// <item><description>the in-map cells of the spiral of radius 1 (without the anchor with <c>ignoreCentre</c>) carry neither
    /// blocked 0x1 nor logic object 0x400;</description></item>
    /// <item><description>a class with a <see cref="IPlacementClass.NeighbourAverageRadius"/> (small: 2, mine: 1): the in-map land
    /// neighbours have a slope class within the limit (−3..+3) against the average height of that radius;</description></item>
    /// <item><description><see cref="IPlacementClass.MiningAnchor"/> (the mine): the anchor is a free mining cell
    /// (<see cref="IsFreeMiningCell"/>; the player is asked without border allowance, <c>altPlayer</c> with it) and nothing more is
    /// checked;</description></item>
    /// <item><description><see cref="IsBuildingFootprintFree"/>;</description></item>
    /// <item><description>a class with a <see cref="IPlacementClass.Clearance"/> (large: 2): the cells of the spiral of that radius
    /// are in the map and none is the anchor of a building whose class has a clearance too; then the cells of the
    /// <see cref="IPlacementClass.SlopeRing"/> (large: hex ring 3) have a slope class within the limit against the average of
    /// radius 2, a cell outside the map failing, water not skipped. <c>HexRing3Iterator</c> (S 0052db50 / S 0052db80) is
    /// advanced once before the loop and the step that ends the walk is not tested, so the 17 cells after the start corner are
    /// tested and the corner three steps in direction 4 is not;</description></item>
    /// <item><description>a class with a <see cref="IPlacementClass.LevelRadius"/> (medium and large: 2): the cells of the spiral of
    /// that radius without the anchor are in the map and have a slope class within the limit against the average of radius 2,
    /// water not skipped;</description></item>
    /// <item><description><see cref="IPlacementClass.Shore"/> (the ship site): <see cref="HasShoreAndFreeWaterNeighbour"/>. The
    /// original returns after rule 9, so a class with both is not of its data.</description></item>
    /// </list>
    /// The original reads the anchor's owner without a bounds test; an anchor outside the map fails here.
    /// </summary>
    [ModApi]
    public bool CanPlaceBuildingAt(int size, MapPos cell, int player, bool ignoreCentre = false, int altPlayer = -1, bool allowBorder = false)
    {
        if (!map.InMap(cell)) return false;
        var c = Classes.ClassOf(size);
        // 1
        int anchorOwner = OwnerAt(cell);
        if (anchorOwner != player && (altPlayer < 0 || anchorOwner != altPlayer) && !Waived(SiteTests.Territory, c, cell, player, size)) return false;
        // 2
        if (((uint)size & PlacementClassSet.MilitaryBit) != 0 && !ignoreCentre && !HasNoTerritoryBuildingWithinRadius4(cell)
            && !Waived(SiteTests.MilitarySpacing, c, cell, player, size)) return false;
        // 3
        var flagCell = HexGrid.Step(cell, 1);
        if (!map.InMap(flagCell)) return false;
        if ((!c.IsEntranceGround(map.GridStateAt(flagCell))
            || !HasOrTakesFlag(flagCell, player, allowBorder) && (altPlayer < 0 || !HasOrTakesFlag(flagCell, altPlayer, allowBorder)))
            && !Waived(SiteTests.Entrance, c, cell, player, size))
            return false;
        // 4
        if (!IsOpenAround(cell, ignoreCentre) && !Waived(SiteTests.OpenAround, c, cell, player, size)) return false;
        Averages averages = default;
        return FitsGround(c, cell, player, ignoreCentre, altPlayer, allowBorder, ref averages, size);
    }

    ISiteTestRule? siteTest;
    bool siteTestResolved;

    /// <summary>
    /// A failed sub-test of a site is waived by the match's <c>map.siteTest</c> (<see cref="ISiteTestRule"/>): never while the
    /// rule is the base game's alone, which costs one test of a field per failed sub-test.
    /// </summary>
    bool Waived(int test, PlacementClass c, MapPos cell, int player, int size) =>
        WaiverPossible && siteTest!.Waives(new SiteTestQuery(player, cell, size, c, test));

    // rule 4 of CanPlaceBuildingAt, the same for every class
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

    /// <summary>
    /// The average heights around one anchor (<c>GetAverageHeightInRadius</c> S 00675f40) as the classes ask them, each radius
    /// computed once: a pure function of the map, shared between the classes a cell is probed for.
    /// </summary>
    struct Averages
    {
        int radius1, radius2;
        bool has1, has2;

        public int Of(MapSystem map, MapPos cell, int radius)
        {
            switch (radius)
            {
                case 1:
                    if (!has1) { radius1 = map.AverageHeightInRadius(cell, 1); has1 = true; }
                    return radius1;
                case 2:
                    if (!has2) { radius2 = map.AverageHeightInRadius(cell, 2); has2 = true; }
                    return radius2;
                default:
                    return map.AverageHeightInRadius(cell, radius);
            }
        }
    }

    // rules 5 to 10 of CanPlaceBuildingAt over a class's values; a failed rule ends the test unless map.siteTest waives it
    // (size: the size mask the site is asked for, for the rule's query)
    bool FitsGround(PlacementClass c, MapPos cell, int player, bool ignoreCentre, int altPlayer, bool allowBorder, ref Averages averages, int size)
    {
        int limit = c.SlopeLimit;
        // 5
        if (c.NeighbourAverageRadius > 0 && !NeighbourSlopeWithin(cell, averages.Of(map, cell, c.NeighbourAverageRadius), limit)
            && !Waived(SiteTests.NeighbourSlope, c, cell, player, size)) return false;
        // 6
        if (c.MiningAnchor)
            return IsFreeMiningCell(cell, player, false) || (altPlayer >= 0 && IsFreeMiningCell(cell, altPlayer, allowBorder))
                || Waived(SiteTests.MiningAnchor, c, cell, player, size);
        // 7
        if (!IsFootprintFree(c, cell, player, ignoreCentre, altPlayer, allowBorder) && !Waived(SiteTests.Footprint, c, cell, player, size)) return false;
        // 8
        if (c.Clearance > 0)
        {
            var clear = HasClearance(c, cell, ignoreCentre);
            if (clear is null) return false;                // a cell of the spiral outside the map
            if (clear == false && !Waived(SiteTests.Clearance, c, cell, player, size)) return false;
        }
        if (c.SlopeRing > 0)
        {
            var ring = RingSlopeWithin(cell, c.SlopeRing, averages.Of(map, cell, c.LevelAverageRadius), limit);
            if (ring is null) return false;
            if (ring == false && !Waived(SiteTests.Clearance, c, cell, player, size)) return false;
        }
        // 9
        if (c.LevelRadius > 0)
        {
            var level = LevelSlopeWithin(c, cell, averages.Of(map, cell, c.LevelAverageRadius), limit);
            if (level is null) return false;
            if (level == false && !Waived(SiteTests.LevelSlope, c, cell, player, size)) return false;
        }
        // 10
        return !c.Shore || HasShoreAndFreeWaterNeighbour(cell) || Waived(SiteTests.Shore, c, cell, player, size);
    }

    // rule 5: the in-map land neighbours' slope classes against the average within the limit
    bool NeighbourSlopeWithin(MapPos cell, int average, int limit)
    {
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!map.InMap(n) || map.HasBits(n, GridBits.Water)) continue;
            int slope = map.SlopeClassFrom(average, n);
            if (slope > limit || slope < -limit) return false;
        }
        return true;
    }

    // rule 8's spacing: null when a cell of the spiral lies outside the map, false when one is the anchor of a building whose
    // class has a clearance too
    bool? HasClearance(PlacementClass c, MapPos cell, bool ignoreCentre)
    {
        bool skip = ignoreCentre;
        bool clear = true;
        foreach (var n in HexGrid.SpiralWalk(cell, c.Clearance))
        {
            if (skip) { skip = false; continue; }
            if (!map.InMap(n)) return null;
            if (clear && BuildingTypeAt(n) is { } other && Classes.ClassOf(other.Size).Clearance > 0)
            {
                if (!WaiverPossible) return false;
                clear = false;
            }
        }
        return clear;
    }

    // rule 9: null when a cell of the spiral lies outside the map, false when one's slope class is beyond the limit
    bool? LevelSlopeWithin(PlacementClass c, MapPos cell, int average, int limit)
    {
        bool centre = true;
        bool within = true;
        foreach (var n in HexGrid.SpiralWalk(cell, c.LevelRadius))
        {
            if (centre) { centre = false; continue; }
            if (!map.InMap(n)) return null;
            int slope = map.SlopeClassFrom(average, n);
            if (within && (slope > limit || slope < -limit))
            {
                if (!WaiverPossible) return false;
                within = false;
            }
        }
        return within;
    }

    // a layer of map.siteTest may waive a failed rule, so a rule whose failure would end the test with the original's
    // verdict reads on to tell a cell outside the map (never waived) from the failure
    bool WaiverPossible
    {
        get
        {
            if (!siteTestResolved)
            {
                var slot = map.World.Rules.Slot<ISiteTestRule>();
                siteTest = slot.IsBase ? null : slot.Top;
                siteTestResolved = true;
            }
            return siteTest is not null;
        }
    }

    /// <summary>
    /// The ring slope test of rule 8: the walker starts on the corner <paramref name="ring"/> steps in direction 4 and steps
    /// <paramref name="ring"/> times in each direction 0..5; the first step happens before the loop and the last (back onto the
    /// corner) ends it untested, so <c>6 · ring − 1</c> cells are tested (17 of ring 3).
    /// </summary>
    bool? RingSlopeWithin(MapPos cell, int ring, int average, int limit)
    {
        var p = HexGrid.Step(cell, 4, ring);
        int steps = 6 * ring - 1;
        bool within = true;
        for (int step = 0; step < steps; step++)
        {
            p = HexGrid.Step(p, step / ring);
            if (!map.InMap(p)) return null;
            int slope = map.SlopeClassFrom(average, p);
            if (within && (slope > limit || slope < -limit))
            {
                if (!WaiverPossible) return false;
                within = false;
            }
        }
        return within;
    }

    /// <summary>
    /// <c>ConstructionMap_ComputeCellFlags(cell, player)</c> S 00675610 (read 2026-10-16): the classes of the probe
    /// (<see cref="IPlacementClass.Probe"/>: the original's large, medium, small, mine and ship) asked in its order with
    /// <see cref="CanPlaceBuildingAt"/> (no <c>ignoreCentre</c>, no second player, no border allowance), the first that fits
    /// storing its plot (7, 3, 1, 8 or 0x10); a mod's class asked on its own adds its plot where it fits; +0x20 when a flag fits
    /// (<see cref="CanPlaceFlagAt"/>); +0x40 when the bit of a class that marks it is set (the small class's bit 1) and
    /// <see cref="HasNoTerritoryBuildingWithinRadius4"/> holds. Every change of the map asks this for a few hundred cells and
    /// each player, so what the classes share (rules 1, 3 without the ground bits, and 4; rule 2 is none of theirs; the average
    /// heights) is asked once.
    /// </summary>
    public uint ComputeCellFlags(MapPos cell, int player)
    {
        if (WaiverPossible) return ComputeCellFlagsWaived(cell, player);
        if (OwnerAt(cell) != player) return 0;
        uint flags = 0;
        var classes = Classes;
        var flagCell = HexGrid.Step(cell, 1);
        if (map.InMap(flagCell) && IsOpenAround(cell, false) && HasOrTakesFlag(flagCell, player, false))
        {
            uint entrance = map.GridStateAt(flagCell);
            Averages averages = default;
            foreach (var c in classes.Probed)
                if (c.IsEntranceGround(entrance) && FitsGround(c, cell, player, false, -1, false, ref averages, (int)c.Plot))
                {
                    flags = c.Plot;
                    break;
                }
            foreach (var c in classes.OnTheirOwn)
                if (c.IsEntranceGround(entrance) && FitsGround(c, cell, player, false, -1, false, ref averages, (int)c.Plot)) flags |= c.Plot;
        }
        if (CanPlaceFlagAt(cell, player)) flags += PlacementClassSet.FlagBit;
        if ((flags & classes.MilitaryMarks) != 0 && HasNoTerritoryBuildingWithinRadius4(cell)) flags += PlacementClassSet.MilitaryBit;
        return flags;
    }

    // ComputeCellFlags while a layer of map.siteTest may waive a failed sub-test: the shared rules 1, 3 and 4 asked per
    // class (a waiver names the class), the military mark's spacing too; the same flags as the original's pass otherwise
    uint ComputeCellFlagsWaived(MapPos cell, int player)
    {
        bool owner = OwnerAt(cell) == player;
        uint flags = 0;
        var classes = Classes;
        var flagCell = HexGrid.Step(cell, 1);
        if (map.InMap(flagCell))
        {
            uint entrance = map.GridStateAt(flagCell);
            bool open = IsOpenAround(cell, false), takes = HasOrTakesFlag(flagCell, player, false);
            Averages averages = default;
            foreach (var c in classes.Probed)
                if (FitsSharedRules(c, cell, player, owner, open, takes, entrance) && FitsGround(c, cell, player, false, -1, false, ref averages, (int)c.Plot))
                {
                    flags = c.Plot;
                    break;
                }
            foreach (var c in classes.OnTheirOwn)
                if (FitsSharedRules(c, cell, player, owner, open, takes, entrance) && FitsGround(c, cell, player, false, -1, false, ref averages, (int)c.Plot))
                    flags |= c.Plot;
        }
        if (owner && CanPlaceFlagAt(cell, player)) flags += PlacementClassSet.FlagBit;
        if ((flags & classes.MilitaryMarks) != 0
            && (HasNoTerritoryBuildingWithinRadius4(cell) || Waived(SiteTests.MilitarySpacing, classes.ClassOf((int)flags), cell, player, (int)flags)))
            flags += PlacementClassSet.MilitaryBit;
        return flags;
    }

    // rules 1, 3 and 4 of a class with their waivers
    bool FitsSharedRules(PlacementClass c, MapPos cell, int player, bool owner, bool open, bool takes, uint entrance)
    {
        int size = (int)c.Plot;
        if (!owner && !Waived(SiteTests.Territory, c, cell, player, size)) return false;
        if ((!c.IsEntranceGround(entrance) || !takes) && !Waived(SiteTests.Entrance, c, cell, player, size)) return false;
        return open || Waived(SiteTests.OpenAround, c, cell, player, size);
    }
}
