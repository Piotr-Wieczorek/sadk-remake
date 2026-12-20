using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// The passes that derive grid bits from the heights and the patterns (<c>ai::map::MapCellUpdater</c> and
/// <c>ai::map::CliffMarker</c>, map-resources.md §3.3, map-format.md §5.7), as the original's editor runs them through
/// <c>MapModifier</c> (map-editor-devtools.md §3.3): the water bit 0x4 and the shore bit 0x8 from the heights, the bits 0x1,
/// 0x10, 0x200 and 0x20000 from the patterns, the cliff bit 0x40 from the slopes. None of them runs in a match (maps carry the
/// bits, map-format.md §5.5); the map editor runs them while it edits and over the whole map before it saves.
/// <para>
/// A pass that changes one of the bits 0x4, 0x10, 0x200 or 0x20000 empties the cell's ground resource, as the original's do.
/// The rectangles are the original's: half-open (<c>x0 &lt;= x &lt; x1</c>) for the water, shore and cliff passes.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class GridBitPasses
{
    readonly MapSystem map;
    readonly ResourceSystem? resources;
    readonly Registry? registry;
    static readonly PatternDef NoPattern = new();

    /// <param name="world">the world whose map the passes write</param>
    public GridBitPasses(World world)
    {
        map = world.System<MapSystem>();
        resources = world.TryGetSystem<ResourceSystem>(out var r) ? r : null;
        registry = world.Registry;
    }

    // ── Water and shore (map-resources.md §3.3) ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MapCellUpdater::RefreshBit2FromElevation(x0, y0, x1, y1)</c> S 0067b390 (read 2026-12-10): y outer, x inner over the
    /// half-open rectangle, cells outside the map skipped; each cell's shore bit 0x8 cleared, then its water bit 0x4 set when the
    /// height of its sample vertex lies below the water level, else cleared; a water bit that changes empties the ground resource.
    /// </summary>
    public void RefreshWater(int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) RefreshWaterAt(new MapPos(x, y));
    }

    /// <summary>
    /// The water pass of <see cref="RefreshWater"/> on one cell (nothing outside the map): its shore bit cleared, its water bit
    /// from its sample vertex's height.
    /// </summary>
    public void RefreshWaterAt(MapPos c)
    {
        if (!map.InMap(c)) return;
        map.ClearBits(c, GridBits.Shore);
        Refresh(c, GridBits.Water, map.SampleHeight(c) < map.WaterLevel);
    }

    /// <summary>
    /// <c>MapCellUpdater::RefreshBit3RingAroundBit2(x0, y0, x1, y1)</c> S 0067b150 (read 2026-12-10): y outer, x inner over the
    /// half-open rectangle; every in-map neighbour (directions 0..5) of a water cell that has neither the water nor the shore bit
    /// gets the shore bit.
    /// </summary>
    public void RefreshShore(int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) RefreshShoreAt(new MapPos(x, y));
    }

    /// <summary>
    /// The shore pass of <see cref="RefreshShore"/> on one cell: when it is water, each in-map neighbour without the water and
    /// the shore bit gets the shore bit.
    /// </summary>
    public void RefreshShoreAt(MapPos c)
    {
        if (!map.InMap(c) || !map.HasBits(c, GridBits.Water)) return;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (map.InMap(n) && !map.HasBits(n, GridBits.Water | GridBits.Shore)) map.SetBits(n, GridBits.Shore);
        }
    }

    /// <summary>
    /// The water and shore bits around a vertex whose height crossed the water level, as <c>MapModifier::SetVertexElevation</c>
    /// S 006736a0 (read 2026-12-10) refreshes them: the water pass over the vertex's cell ± 2 (half-open: <c>[cx − 2, cx + 2)</c>),
    /// then the shore pass.
    /// <para>
    /// [original-bug] S 006736a0: the original runs the shore pass over the same rectangle, so a cell at the rectangle's edge
    /// whose shore bit the water pass cleared gets it back only from a water neighbour inside the rectangle; one whose water
    /// neighbour lies just outside it stays without the bit. The remake runs the shore pass over the rectangle grown by one cell
    /// on every side, which marks only cells that are shore (a land neighbour of a water cell) and so leaves the cells outside
    /// the rectangle as they were.
    /// </para>
    /// </summary>
    public void RefreshWaterAround(FinePos vertex)
    {
        var cell = HexGrid.CellOfVertex(vertex);
        int x0 = cell.X - 2, y0 = cell.Y - 2, x1 = cell.X + 2, y1 = cell.Y + 2;
        RefreshWater(x0, y0, x1, y1);
        RefreshShore(x0 - 1, y0 - 1, x1 + 1, y1 + 1);
    }

    // ── Pattern bits (map-resources.md §3.3) ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MapModifier_RefreshPatternBitsAll</c> S 00673050 (read 2026-12-10): y outer, x inner over the whole map, each cell's
    /// bits 0x200, 0x10, 0x1 and 0x20000 in that order (<see cref="RefreshPatternBits(MapPos)"/>).
    /// </summary>
    public void RefreshPatternBitsAll()
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++) RefreshPatternBits(new MapPos(x, y));
    }

    /// <summary>
    /// One cell's pattern bits, in the order of S 00673050: <c>RefreshBit9FromPattern</c> S 0067b820 (0x200 iff the pattern is
    /// <c>forBuilding</c> and neither <c>forMining</c> nor <c>blocked</c>), <c>RefreshBit4FromPattern</c> S 0067b740 (0x10 iff
    /// <c>forMining</c>), <c>RefreshBit0FromPattern</c> S 0067b2c0 (<see cref="RefreshBlocked"/>), <c>RefreshBit17FromPattern</c>
    /// S 0067b650 (0x20000 iff <c>forShip</c> and neither <c>forBuilding</c> nor <c>blocked</c>). A change of 0x200, 0x10 or
    /// 0x20000 empties the ground resource (read in S 0067b820; [known] for the other two from map-resources.md §3.3).
    /// </summary>
    public void RefreshPatternBits(MapPos c) => RefreshPatternBits(c, PatternOf(map.PatternAt(c)));

    /// <summary>
    /// One cell's pattern bits as <see cref="RefreshPatternBits(MapPos)"/> makes them, from the flags of the pattern given instead of
    /// the cell's own: what the cell's texture gives once its flags change (a texture of the map's own changed in the map editor before
    /// the registry has the new flags, map-editor.md §4.4).
    /// </summary>
    public void RefreshPatternBits(MapPos c, PatternDef p)
    {
        Refresh(c, GridBits.Buildable, p.ForBuilding && !p.ForMining && !p.Blocked);
        Refresh(c, GridBits.Mining, p.ForMining);
        RefreshBlocked(c, p);
        Refresh(c, GridBits.ShipGround, p.ForShip && !p.ForBuilding && !p.Blocked);
    }

    /// <summary>
    /// <c>MapCellUpdater::RefreshBit0FromPattern</c> S 0067b2c0 (read 2026-12-10): the blocked bit made equal to the pattern's
    /// <c>blocked</c>, except that a cell with a blocking deposit (bit 0x80 and a deposit whose type is <c>blocking</c>) is left
    /// alone and the bit is never cleared while a building holds the cell (object layer 1). It does not touch the ground resource.
    /// [decision: closed — a step of the pattern-bit pass; the bits follow the pattern's data]
    /// </summary>
    void RefreshBlocked(MapPos c, PatternDef p)
    {
        if (map.HasBits(c, GridBits.Deposit) && resources?.DepositAt(c) is { Definition.Blocking: true }) return;
        bool blocked = map.HasBits(c, GridBits.Blocked);
        if (blocked == p.Blocked) return;
        if (blocked)
        {
            if (!map.ObjectAt(c, EntityKind.Building).IsValid) map.ClearBits(c, GridBits.Blocked);
        }
        else map.SetBits(c, GridBits.Blocked);
    }

    // ── Cliffs (map-format.md §5.7) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>CliffMarker_RebuildAll</c>: <see cref="UpdateCliffs"/> over the whole map (map-format.md §5.7, reproduced against every
    /// shipped map's stored bits).
    /// </summary>
    public void RebuildCliffsAll() => UpdateCliffs(0, 0, map.Width, map.Height);

    /// <summary>
    /// <c>CliffMarker::UpdateRect</c> S 0067be50 (read 2026-12-10): <c>ClearBitsInRect</c> S 0067ba20 (the cliff bit 0x40 cleared
    /// over the half-open rectangle, x outer, y inner), then <c>ResolveRect</c> S 0067bdf0 (<see cref="ResolveCell"/> for every
    /// cell of it, x outer, y inner).
    /// </summary>
    public void UpdateCliffs(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0); x1 = Math.Min(x1, map.Width); y1 = Math.Min(y1, map.Height);
        for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++) map.ClearBits(new MapPos(x, y), GridBits.Cliff);
        if (Rule == CliffRule.Symmetric)
        {
            for (int x = x0; x < x1; x++)
                for (int y = y0; y < y1; y++)
                    if (Marks(new MapPos(x, y))) map.SetBits(new MapPos(x, y), GridBits.Cliff);
            return;
        }
        for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++) ResolveCell(new MapPos(x, y));
    }

    /// <summary>
    /// How <see cref="UpdateCliffs"/> chooses the cell of a steep step it marks; <see cref="CliffRule.Original"/> at first (the
    /// map editor's <see cref="MapEditing"/> sets <see cref="CliffRule.Symmetric"/>). The marks of one rule meet those of another
    /// at the edge of a rectangle: <see cref="RebuildCliffsAll"/> first when the map's marks were made by another rule.
    /// </summary>
    public CliffRule Rule { get; set; } = CliffRule.Original;

    // ── CliffRule.Symmetric: a cell's mark is a function of the heights and the water within three cells of it ──────────

    // whether the cell gets the mark: chosen by one of its steep steps, and not one whose every steep neighbour is chosen too,
    // unless a lower steep neighbour is such a cell as well (of two such cells the higher keeps its mark, so no step loses both)
    bool Marks(MapPos c)
    {
        if (!Chosen(c)) return false;
        if (!Covered(c)) return true;
        int h = map.SampleHeight(c);
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (IsSteep(c, n) && map.SampleHeight(n) < h && Covered(n)) return true;
        }
        return false;
    }

    // chosen by a steep step around it
    bool Chosen(MapPos c)
    {
        if (!map.InMap(c) || map.HasBits(c, GridBits.Water)) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (IsSteep(c, n) && Takes(c, n)) return true;
        }
        return false;
    }

    // chosen, and every steep neighbour chosen too
    bool Covered(MapPos c)
    {
        if (!Chosen(c)) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (IsSteep(c, n) && !Chosen(n)) return false;
        }
        return true;
    }

    // of the steep step from c to n, whether c is the cell taken: the one with more steep steps around it, the higher on a tie
    bool Takes(MapPos c, MapPos n)
    {
        int sc = Steps(c), sn = Steps(n);
        return sc != sn ? sc > sn : map.SampleHeight(c) > map.SampleHeight(n);
    }

    // a steep step between two in-map cells, neither of them water
    bool IsSteep(MapPos c, MapPos n) =>
        map.InMap(n) && !map.HasBits(n, GridBits.Water) && !map.HasBits(c, GridBits.Water) && IsCliffStep(c, n);

    // the steep steps around a cell
    int Steps(MapPos c)
    {
        int count = 0;
        for (int dir = 0; dir < 6; dir++)
            if (IsSteep(c, HexGrid.Step(c, dir))) count++;
        return count;
    }

    /// <summary>
    /// <c>CliffMarker::ResolveCell</c> S 0067bca0 (read 2026-12-10): for a cell with neither the cliff nor the water bit, each
    /// in-map neighbour (directions 0..5) without either bit at slope class ±4 (<c>GetSlopeClassBetween</c> S 00676200) is
    /// marked on trial and the cliff edges around the cell counted (<see cref="CountEdges"/>); then the cell is marked instead
    /// and counted again. Fewer edges with the cell marked: the cell keeps the mark and the pass ends; else the neighbour does.
    /// [decision: closed — a step of the cliff pass]
    /// </summary>
    void ResolveCell(MapPos c)
    {
        if (map.HasBits(c, GridBits.Cliff | GridBits.Water)) return;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (!map.InMap(n) || map.HasBits(n, GridBits.Cliff | GridBits.Water) || !IsCliffStep(c, n)) continue;
            map.SetBits(n, GridBits.Cliff);
            int ifNeighbour = CountEdges(c);
            map.ClearBits(n, GridBits.Cliff);
            map.SetBits(c, GridBits.Cliff);
            int ifSelf = CountEdges(c);
            if (ifSelf < ifNeighbour) return;
            map.ClearBits(c, GridBits.Cliff);
            map.SetBits(n, GridBits.Cliff);
        }
    }

    /// <summary>
    /// <c>CountCliffEdgeCellsInRadius2</c> S 0067bbd0: the cells of the radius-2 spiral around a cell (19 cells, those outside
    /// the map skipped) that are an unresolved cliff edge (S 0067bab0: neither the cliff nor the water bit, and a neighbour
    /// without either at slope class ±4).
    /// [decision: closed — a step of ResolveCell, a step of the cliff pass]
    /// </summary>
    int CountEdges(MapPos center)
    {
        int count = 0;
        foreach (var c in HexGrid.SpiralWalk(center, 2))
            if (map.InMap(c) && IsEdge(c)) count++;
        return count;
    }

    bool IsEdge(MapPos c)
    {
        if (map.HasBits(c, GridBits.Cliff | GridBits.Water)) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (map.InMap(n) && !map.HasBits(n, GridBits.Cliff | GridBits.Water) && IsCliffStep(c, n)) return true;
        }
        return false;
    }

    bool IsCliffStep(MapPos from, MapPos to) => IsCliffStep(map, from, to);

    /// <summary>
    /// The step between two cells is a cliff's: their sample heights differ by slope class ±4 (more than 2400,
    /// <c>GetSlopeClassBetween</c> S 00676200), the test of <c>CliffMarker::ResolveCell</c> S 0067bca0.
    /// </summary>
    public static bool IsCliffStep(MapSystem map, MapPos from, MapPos to) =>
        Math.Abs(SlopeRules.SlopeClass(map.SampleHeight(to) - map.SampleHeight(from))) == 4;

    /// <summary>
    /// The edge between two neighbouring cells in the map is one the cliff pass marks (<see cref="UpdateCliffs"/>): neither cell
    /// is water (0x4) and the step between them is a cliff's (<see cref="IsCliffStep(MapSystem, MapPos, MapPos)"/>).
    /// </summary>
    public static bool IsCliffEdge(MapSystem map, MapPos a, MapPos b) =>
        map.InMap(a) && map.InMap(b) && !map.HasBits(a, GridBits.Water) && !map.HasBits(b, GridBits.Water) && IsCliffStep(map, a, b);

    // ── Whole map ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MapModifier::RefreshWaterAndCliffsAll</c> S 00672f30 (read 2026-12-10), as the original's editor runs it before it saves
    /// (map-editor-devtools.md §3.9): the water and shore passes over the whole map, every cliff marker rebuilt, the construction
    /// flags of the whole map recomputed.
    /// </summary>
    public void RefreshWaterAndCliffsAll()
    {
        RefreshWater(0, 0, map.Width, map.Height);
        RefreshShore(0, 0, map.Width, map.Height);
        RebuildCliffsAll();
        map.RecomputeConstruction(map.All);
    }

    /// <summary>
    /// A bit made equal to <paramref name="on"/>; a change empties the ground resource (S 0067b390, S 0067b820).
    /// [decision: closed — a step of the water and pattern-bit passes]
    /// </summary>
    void Refresh(MapPos c, uint bit, bool on)
    {
        if (map.HasBits(c, bit) == on) return;
        if (on) map.SetBits(c, bit);
        else map.ClearBits(c, bit);
        map.SetResource(c, CellResource.None);
    }

    PatternDef PatternOf(int id) =>
        registry is not null && registry.TryGetById(BaseKinds.Pattern, id, out var e) && e.Definition is PatternDef p ? p : NoPattern;
}

/// <summary>
/// How the cliff pass chooses which cell of a steep step (<see cref="GridBitPasses.IsCliffStep(MapSystem, MapPos, MapPos)"/>, two
/// cells neither of them water) it marks with the cliff bit 0x40: the mark blocks walking, building, flags, streets and
/// deposits on the cell, so the marks make the cliff a wall one cell thick (map-format.md §5.7).
/// </summary>
[ModApi(Since = "0.3")]
public enum CliffRule
{
    /// <summary>
    /// The original editor's (<c>CliffMarker::ResolveCell</c> S 0067bca0): cell by cell in the pass's order, the cell of the two
    /// that leaves fewer unmarked steps around; it gives the shipped maps' stored bits back, but the marks depend on the order, so
    /// a mirrored map's marks are not mirrored.
    /// </summary>
    Original,

    /// <summary>
    /// The remake's editor's (2026-12-11): every cell's mark follows from the heights and the water within three cells of it,
    /// whatever the order of the pass, so a mirrored map's marks are mirrored and an edit's marks are those of a whole rebuild.
    /// Of a steep step the cell with more steep steps around it is taken (the higher on a tie), as the original's choice favours
    /// the mark that covers more steps at once; a taken cell every steep neighbour of which is taken too gives its mark up, unless
    /// a lower steep neighbour is such a cell as well (of two such cells the higher keeps its mark). Every steep step keeps a mark. On the
    /// twenty shipped free-game maps it makes 10980 marks to the original's 10890, 4240 cells marked otherwise
    /// [PROVEN: <c>MapEditingTests.TheSymmetricCliffRuleOnTheShippedMaps</c>].
    /// </summary>
    Symmetric,
}
