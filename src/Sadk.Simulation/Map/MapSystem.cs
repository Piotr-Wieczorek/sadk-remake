using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

/// <summary>
/// The map (<c>NMap::System</c>, map-resources.md §2.2, §2.3; <c>MapModifier</c> §2.4): the seven stored grids exactly as the map
/// file holds them (vertex heights with the water level, pattern ids, grid-state bits, ground resources, territory owners,
/// exploration per player, continents), the per-player construction flags (not stored: computed at the close of the
/// world build's batch by the system that implements the placement rules) and the five object layers (not stored:
/// re-registered by every object's post-load). Nothing in the grids is recomputed when a map is loaded
/// (map-resources.md §7, map-format.md §5.5): maps carry their derived bits.
/// <para>
/// The per-player grids are sized to the match: a player slot has a plane of exploration once something explored a cell for
/// it (the map's or the save's stored cells, a reveal) and a plane of construction flags once they were computed for it (an
/// active player), any slot number; a slot without one reads as nothing explored and no flags, and is neither saved nor
/// hashed (the original keeps eight planes of each, <c>NMap::System</c>, whatever the set-up seats: a remake change of the
/// layout, not of a rule).
/// </para>
/// <para>
/// It is the world's <see cref="IMapView"/>. It is no step of the tick: it comes first in the tick order and its update
/// does nothing; it answers the other systems' calls inside their steps. Its post-load step (empty) runs after the
/// military's, as in <c>NLogic::System::PostLoad</c> S 005273d0. The net tick checksum leaves the map out, as the
/// original's does (logic-core.md §3.6); the state hash (<see cref="WriteState"/>) covers the stored grids.
/// </para>
/// </summary>
[ModApi]
[SimSystem("core.game.map", Before = "core.game.streetplanners")]
[BuildOrder(WorldBuildPhase.PostLoad, After = "core.game.military")]
public sealed partial class MapSystem : SimSystem, IMapView, IMapBatchHandler
{
    int[] heights = Array.Empty<int>(), patterns = Array.Empty<int>(), territory = Array.Empty<int>(), continents = Array.Empty<int>();
    uint[] gridStates = Array.Empty<uint>();
    CellResource[] resources = Array.Empty<CellResource>();
    // the per-player grids by slot, a plane only for a slot something wrote (null: nothing explored, no flags); see the summary
    byte[]?[] exploration = [];
    uint[]?[] construction = [];
    EntityId[][] layers = Enumerable.Range(0, 5).Select(_ => Array.Empty<EntityId>()).ToArray();
    List<ContinentInfo> continentList = new();
    uint landCells;
    int elevationDepth;
    GridRect elevationDirty = GridRect.Empty;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int VertexWidth { get; private set; }
    public int VertexHeight { get; private set; }
    public int WaterLevel { get; private set; } = -100;

    /// <summary>
    /// The map info (<c>NLogic::MapInfo</c>).
    /// </summary>
    public MapInfoState Info { get; } = new();

    /// <summary>
    /// The geometry and grids as the kernels read them (<see cref="MapGrid"/>).
    /// </summary>
    public MapGrid Grid => grid ??= new MapGrid(this);

    TerrainWalk? walk;

    /// <summary>
    /// The world's walking table (<c>terrain.walk</c>, <see cref="TerrainWalks.Of"/>), taken at its first read: the
    /// settlers' steps, the streets' lengths and the free walkers' path searches read it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public TerrainWalk Walk => walk ??= TerrainWalks.Of(World);

    /// <summary>
    /// The per-cell grid the map's A* searches share (<see cref="Kernels.AStarNodes"/>): the free walks, the animals, the ships, the
    /// attacks and fights, the street planner and its preview, each of which reads its path before the next search, instead of
    /// one each (12 bytes a cell, 12 MB on a 1024 × 1024 map); the computer players' searches, whose paths are read again
    /// later, keep their own. A store of the map's current size: after a resize the next searcher made gets a new one.
    /// </summary>
    internal Kernels.AStarNodes SearchNodes =>
        searchNodes is { } s && s.Cells == Width * Height ? s : searchNodes = new Kernels.AStarNodes(Grid);

    Kernels.AStarNodes? searchNodes;
    MapGrid? grid;

    public ReadOnlySpan<int> Heights => heights;
    public ReadOnlySpan<int> Patterns => patterns;
    public ReadOnlySpan<uint> GridStates => gridStates;
    public ReadOnlySpan<int> Territory => territory;

    /// <summary>
    /// The continent list as stored (map-format.md §4.11), and the land cell count.
    /// </summary>
    public IReadOnlyList<ContinentInfo> Continents => continentList;
    public uint LandCellCount => landCells;

    /// <summary>
    /// The whole map as a cell rectangle.
    /// </summary>
    public GridRect All => GridRect.All(Width, Height);

    public bool InMap(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;

    public bool InVertexGrid(FinePos v) => v.X >= 0 && v.Y >= 0 && v.X < VertexWidth && v.Y < VertexHeight;

    int Index(MapPos c) => InMap(c) ? c.Y * Width + c.X : OutsideMap(c);

    public int HeightAt(FinePos v) => InVertexGrid(v) ? heights[v.Y * VertexWidth + v.X] : OutsideVertexGrid(v);

    // the errors apart from the reads, so that the JIT inlines the reads: their messages' code is larger than it inlines
    int OutsideMap(MapPos c) => throw new ArgumentOutOfRangeException(nameof(c), c, $"outside the {Width} × {Height} map");
    int OutsideVertexGrid(FinePos v) => throw new ArgumentOutOfRangeException(nameof(v), v, $"outside the {VertexWidth} × {VertexHeight} vertex grid");

    public int PatternAt(MapPos c) => patterns[Index(c)];
    public uint GridStateAt(MapPos c) => gridStates[Index(c)];
    public bool HasBits(MapPos c, uint mask) => (gridStates[Index(c)] & mask) != 0;
    public CellResource ResourceAt(MapPos c) => resources[Index(c)];
    public int TerritoryAt(MapPos c) => territory[Index(c)];
    /// <summary>
    /// Whether <paramref name="player"/> has explored the cell; false for a slot without a plane of exploration (none explored
    /// yet, a slot no player sits in).
    /// </summary>
    public bool IsExplored(MapPos c, int player)
    {
        int i = Index(c);
        return (uint)player < (uint)exploration.Length && exploration[player] is { } plane && plane[i] != 0;
    }
    public int ContinentAt(MapPos c) => continents[Index(c)];
    /// <summary>
    /// <paramref name="player"/>'s construction flags of the cell; 0 for a slot whose flags were never computed (no active
    /// player sat in it).
    /// </summary>
    public uint ConstructionFlagsAt(MapPos c, int player)
    {
        int i = Index(c);
        return (uint)player < (uint)construction.Length && construction[player] is { } plane ? plane[i] : 0;
    }
    public EntityId ObjectAt(MapPos c, CellLayer layer) => layers[(int)layer][Index(c)];

    /// <summary>
    /// The entity a cell holds in an entity kind's object layer (<see cref="MapLayer.ObjectsOf"/>): the map's own for its kinds,
    /// a declared layer for a mod's (<see cref="GridLayerStore.ObjectsOf"/>); <see cref="EntityId.None"/> for a kind without one.
    /// </summary>
    [ModApi(Since = "0.4")]
    public EntityId ObjectAt(MapPos c, EntityKind kind)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) return layers[(int)own][Index(c)];
        int i = Index(c);
        return World.GridLayers.ObjectsOf(kind) is { } layer ? layer.Values()[i] : EntityId.None;
    }

    /// <summary>
    /// The objects of an entity kind's object layer on the cells of one row, by column (<see cref="ObjectAt(MapPos, EntityKind)"/>);
    /// empty for a kind without a layer.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ReadOnlySpan<EntityId> ObjectsInRow(int y, EntityKind kind)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) return ObjectsInRow(y, own);
        if ((uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(y), y, $"outside the {Width} × {Height} map");
        return World.GridLayers.ObjectsOf(kind) is { } layer ? layer.Values().Slice(y * Width, Width) : ReadOnlySpan<EntityId>.Empty;
    }

    /// <summary>
    /// Puts an entity into a cell's object layer of its kind (<see cref="SetObject(MapPos, CellLayer, EntityId)"/> for the map's
    /// own kinds, S 006737d0..00674040; a mod's kind's declared layer, <see cref="GridLayerStore.ObjectsOf"/>, marked for the grid
    /// patches). An exception for a kind without a layer.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void SetObject(MapPos c, EntityKind kind, EntityId id)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) SetObject(c, own, id);
        else (World.GridLayers.ObjectsOf(kind) ?? throw NoLayer(kind)).Set(c.X, c.Y, id);
    }

    /// <summary>
    /// Empties a cell's object layer of an entity kind (<see cref="SetObject(MapPos, EntityKind, EntityId)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void ClearObject(MapPos c, EntityKind kind)
    {
        if (MapLayer.CellLayerOf(kind) is { } own) ClearObject(c, own);
        else (World.GridLayers.ObjectsOf(kind) ?? throw NoLayer(kind)).Set(c.X, c.Y, EntityId.None);
    }

    static InvalidOperationException NoLayer(EntityKind kind) =>
        new($"the entity kind {kind} has no object layer: a mod declares one as the grid layer {MapLayer.ObjectsOf(kind)} of EntityId");

    /// <summary>
    /// A grid of the map by its name (<see cref="GridLayerStore.Read{T}"/>): one of the map's own or a declared layer
    /// (<see cref="World.GridLayers"/>), a dictionary lookup.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ReadOnlySpan<T> Layer<T>(MapLayer layer, int player = -1) where T : unmanaged => World.GridLayers.Read<T>(layer, player);

    /// <summary>
    /// The objects of a layer on the cells of one row, by column.
    /// </summary>
    public ReadOnlySpan<EntityId> ObjectsInRow(int y, CellLayer layer) => layers[(int)layer].AsSpan(y * Width, Width);

    // ── Writers: the only way other systems change the grids (the original's MapModifier) ──────────────────────────

    public void SetBits(MapPos c, uint mask)
    {
        gridStates[Index(c)] |= mask;
        statesDirty.Mark(c.X, c.Y);
    }

    public void ClearBits(MapPos c, uint mask)
    {
        gridStates[Index(c)] &= ~mask;
        statesDirty.Mark(c.X, c.Y);
    }

    /// <summary>
    /// A cell's grid bits written as a whole, unannounced: the map editor's undo puts a cell back as it was
    /// (<see cref="Editing.MapEditing"/>, a remake addition); everything else sets and clears single bits.
    /// </summary>
    public void SetGridState(MapPos c, uint state)
    {
        gridStates[Index(c)] = state;
        statesDirty.Mark(c.X, c.Y);
    }

    /// <summary>
    /// Puts an entity into a cell's object layer (<c>SetDepositAtCell</c> and its siblings, S 006737d0..00674040).
    /// </summary>
    public void SetObject(MapPos c, CellLayer layer, EntityId id)
    {
        layers[(int)layer][Index(c)] = id;
        objectsDirty[(int)layer].Mark(c.X, c.Y);
    }

    /// <summary>
    /// Empties a cell's object layer.
    /// </summary>
    public void ClearObject(MapPos c, CellLayer layer)
    {
        layers[(int)layer][Index(c)] = EntityId.None;
        objectsDirty[(int)layer].Mark(c.X, c.Y);
    }

    /// <summary>
    /// A player's construction flags of a cell, for the system that computes them.
    /// </summary>
    public void SetConstructionFlags(MapPos c, int player, uint flags)
    {
        int i = Index(c);
        PlaneToWrite(ref construction, player)[i] = flags;
    }

    /// <summary>
    /// The player's plane of a per-player grid to write: made (all zero) at its first write, the slot list grown for a slot
    /// beyond it. [decision: closed — the planes' bookkeeping]
    /// </summary>
    T[] PlaneToWrite<T>(ref T[]?[] planes, int player)
    {
        if (player < 0) throw new ArgumentOutOfRangeException(nameof(player), player, "a player slot is 0 or more");
        if (player >= planes.Length) Array.Resize(ref planes, player + 1);
        return planes[player] ??= new T[checked(Width * Height)];
    }

    /// <summary>
    /// The player slots that have a plane of exploration (<see cref="IsExplored"/>), ascending: the planes a save and the state
    /// hash hold.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IEnumerable<int> ExplorationSlots
    {
        get
        {
            for (int p = 0; p < exploration.Length; p++)
                if (exploration[p] is not null) yield return p;
        }
    }

    /// <summary>
    /// The player slots that have a plane of construction flags (<see cref="ConstructionFlagsAt"/>), ascending.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IEnumerable<int> ConstructionSlots
    {
        get
        {
            for (int p = 0; p < construction.Length; p++)
                if (construction[p] is not null) yield return p;
        }
    }

    public void SetTerritory(MapPos c, int owner) => territory[Index(c)] = owner;

    /// <summary>
    /// A cell's ground resource written as it is, unannounced: the world's build and the original's <c>MapModifier</c> writers
    /// (<see cref="Entities.GroundResources"/>), which announce it themselves. A mod changes a cell with
    /// <see cref="ChangeResource"/>.
    /// </summary>
    public void SetResource(MapPos c, CellResource r) => resources[Index(c)] = r;

    /// <summary>
    /// A cell's ground resource changed and announced (remake addition, the write of the original's <c>MapModifier</c>
    /// operations S 006745e0, S 00674650): when it differs, written and <see cref="MapChanged"/> with
    /// <see cref="MapLayer.GroundResources"/> for the cell, so the geologist's signs, the resource view and the computer
    /// players' searches see it. <see cref="CellResource.None"/> empties the cell; an amount is 1..7
    /// (<see cref="Entities.GroundResources.Cap"/>) or <see cref="Entities.GroundResources.Unlimited"/>.
    /// </summary>
    public void ChangeResource(MapPos c, CellResource r)
    {
        if (ResourceAt(c) == r) return;
        SetResource(c, r);
        World.Emit(new MapChanged(MapLayer.GroundResources, new GridRect(c.X, c.Y, c.X, c.Y)));
    }

    /// <summary>
    /// Several cells' ground resources changed (<see cref="ChangeResource"/>) and announced as one <see cref="MapChanged"/>
    /// over the rectangle of the cells that changed (none: no event).
    /// </summary>
    public void ChangeResources(IEnumerable<(MapPos Cell, CellResource Resource)> changes)
    {
        var rect = GridRect.Empty;
        foreach (var (c, r) in changes)
        {
            if (ResourceAt(c) == r) continue;
            SetResource(c, r);
            rect = rect.Union(new GridRect(c.X, c.Y, c.X, c.Y));
        }
        if (!rect.IsEmpty) World.Emit(new MapChanged(MapLayer.GroundResources, rect));
    }

    /// <summary>
    /// A cell's pattern id, stored as it is; the bits it decides are the caller's (<c>SetCellPattern</c>, map-resources.md §3.4).
    /// </summary>
    public void SetPattern(MapPos c, int pattern) => patterns[Index(c)] = pattern;

    /// <summary>
    /// A vertex's height; the caller reports the change (<see cref="HeightsChanged"/>).
    /// </summary>
    public void SetHeight(FinePos v, int height)
    {
        if (!InVertexGrid(v)) throw new ArgumentOutOfRangeException(nameof(v), v, $"outside the {VertexWidth} × {VertexHeight} vertex grid");
        heights[v.Y * VertexWidth + v.X] = height;
    }

    /// <summary>
    /// Vertices whose heights changed: inside an elevation batch they join its rectangle, flushed when the outermost
    /// batch closes; with none open they are announced at once. The flush grows the rectangle by 16 vertices and clamps
    /// it to the grid before it raises <c>ElevationRectChanged</c> (<c>MapModifier_FlushElevationDirtyRect</c> S 00672df0), here
    /// <see cref="MapChanged"/> with <see cref="MapLayer.Heights"/>.
    /// </summary>
    public void HeightsChanged(GridRect vertices)
    {
        elevationDirty = elevationDirty.Union(vertices);
        if (elevationDepth == 0) FlushElevation();
    }

    void FlushElevation()
    {
        if (elevationDirty.IsEmpty) return;
        var rect = elevationDirty.Inflate(16).Clamp(VertexWidth, VertexHeight);
        elevationDirty = GridRect.Empty;
        if (!rect.IsEmpty) World.Emit(new MapChanged(MapLayer.Heights, rect));
    }

    void IMapBatchHandler.BatchOpened() => elevationDepth++;

    void IMapBatchHandler.BatchClosing()
    {
        if (elevationDepth > 0) elevationDepth--;
        if (elevationDepth == 0) FlushElevation();
    }

    // ── Exploration (map-resources.md §3.7) ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMap::Exploration::HasUnexploredInRadius</c> S 00677670: a cell of the spiral of <c>radius</c> around <c>cell</c>,
    /// inside the map, that <c>player</c> has not explored; false for a player outside the slots.
    /// </summary>
    public bool HasUnexploredInRadius(MapPos cell, int player, int radius)
    {
        if (!PlayerTable.IsSlot(player)) return false;
        foreach (var c in HexGrid.SpiralWalk(cell, radius))
            if (InMap(c) && !IsExplored(c, player)) return true;
        return false;
    }

    /// <summary>
    /// <c>MapModifier::ExploreArea</c> S 00674800 (re-read 2026-10-16): for every active slot 0..7 that is not an enemy of
    /// <c>player</c> (so the player too), the spiral of <c>radius</c> around <c>center</c> is revealed
    /// (<see cref="RevealHexArea"/>) and announced for the rectangle <c>center ± (radius + 1)</c> clamped to the map; then,
    /// walking the same spiral, every in-map cell that has a territory owner and a building (object layer 1) makes every
    /// active player who has the cell explored spot that owner.
    /// </summary>
    public void ExploreArea(MapPos center, int radius, int player)
    {
        var players = World.System<PlayerTable>();
        var who = players[player];
        var rect = new GridRect(
            Math.Clamp(center.X - (radius + 1), 0, Width - 1), Math.Clamp(center.Y - (radius + 1), 0, Height - 1),
            Math.Clamp(center.X + radius + 1, 0, Width - 1), Math.Clamp(center.Y + radius + 1, 0, Height - 1));
        for (int p = 0; p < PlayerTable.SlotCount; p++)
        {
            if (!players[p].Active || !who.SharesSightWith(players[p])) continue;
            RevealHexArea(center, radius, p);
            World.Emit(new MapChanged(MapLayer.Exploration, rect, p));
        }
        foreach (var c in HexGrid.SpiralWalk(center, radius))
        {
            if (!InMap(c)) continue;
            int i = c.Y * Width + c.X;
            int owner = territory[i];
            if (owner == -1 || !layers[(int)CellLayer.Building][i].IsValid) continue;
            for (int p = 0; p < PlayerTable.SlotCount; p++)
                if (p < exploration.Length && exploration[p] is { } plane && plane[i] != 0 && players[p].Active) players[p].SetSpotted(owner);
        }
    }

    /// <summary>
    /// <c>Exploration::RevealHexArea</c> S 00677570: every cell of the spiral with <c>0 &lt; x &lt; W − 2</c> and
    /// <c>0 &lt; y &lt; H − 2</c> becomes explored for the player; column 0, the last two columns, row 0 and the last two rows
    /// never are. The player's plane is made at its first reveal.
    /// </summary>
    public void RevealHexArea(MapPos center, int radius, int player)
    {
        var grid = PlaneToWrite(ref exploration, player);
        foreach (var c in HexGrid.SpiralWalk(center, radius))
            if (c.X > 0 && c.X < Width - 2 && c.Y > 0 && c.Y < Height - 2) grid[c.Y * Width + c.X] = 1;
    }

    // ── Build ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        switch (phase)
        {
            case WorldBuildPhase.LoadMap:
                Load(build.Map, build);
                LoadFixedTribes(build);
                World.Emit(new MapChanged(MapLayer.Reinitialised, All));
                break;
            case WorldBuildPhase.InitAfterMapLoad:
                // MapModifier_InitAfterMapLoad S 00673000 (read 2026-10-16): the whole construction map, TerritoryChanged and
                // PlayerRectChanged over the whole map for the local player. The recomputation is requested from the batch,
                // which is open here, so it runs once when the build's batch closes, after the start buildings; the
                // exploration notice goes to every player: the simulation has no local player.
                World.MapBatch.InvalidateAllConstruction();
                World.Emit(new MapChanged(MapLayer.Territory, All));
                World.Emit(new MapChanged(MapLayer.Exploration, All));
                break;
            case WorldBuildPhase.Started:
                // after the batch closed, for a new game and type 0x65 (S 005ac770): NLogic::MapInfo::SetWinCondition, mapType
                Info.WinCondition = build.Setup.WinCondition;
                Info.MapType = build.Setup.MapType;
                break;
        }
    }

    /// <summary>
    /// The map's <c>MapInfo</c> and <c>MapSystem</c> sections (map-format.md §4.2, §4.4..§4.11), copied: the map object stays
    /// the caller's.
    /// </summary>
    void Load(S2mMap m, WorldBuild build)
    {
        Info.Load(m);
        Width = m.Width;
        Height = m.Height;
        VertexWidth = m.VertexWidth;
        VertexHeight = m.VertexHeight;
        int cells = checked(Width * Height);
        if (VertexWidth != 4 * Width + 1 || VertexHeight != 4 * Height + 1)
            build.Warn($"the height grid is {VertexWidth} × {VertexHeight}, not (4W+1) × (4H+1) for {Width} × {Height} cells");
        WaterLevel = m.MinHeight;
        heights = m.Heights.ToArray();
        patterns = Sized(m.Patterns, cells, -1, "pattern", build);
        gridStates = Sized(m.GridStates, cells, 0u, "grid state", build);
        resources = Sized(m.GroundResources.Select(r => new CellResource(r.Amount, r.Type)).ToArray(), cells, CellResource.None, "ground resource", build);
        territory = Sized(m.Territory, cells, -1, "territory", build);
        // a stored plane with an explored cell is held, an empty or all-zero one is not (the remake's save form stores only those
        // held, S2mReader's Map Exploration v2; a map file and the original's saves store eight)
        exploration = new byte[]?[m.Exploration.Length];
        for (int p = 0; p < m.Exploration.Length; p++)
            if (m.Exploration[p].Length > 0 && Sized(m.Exploration[p], cells, (byte)0, "exploration", build) is var plane
                && plane.AsSpan().ContainsAnyExcept((byte)0))
                exploration[p] = plane;
        continents = Sized(m.Continent, cells, -1, "continent", build);
        continentList = m.Continents.ToList();
        landCells = m.LandCellCount;
        construction = [];
        for (int l = 0; l < layers.Length; l++) layers[l] = Enumerable.Repeat(EntityId.None, cells).ToArray();
        ResizeTracking();
    }

    // a stored grid of another size than W·H (the loaders do not cross-check, map-format.md §4.4): cut or padded
    static T[] Sized<T>(T[] stored, int cells, T fill, string what, WorldBuild build)
    {
        if (stored.Length == cells) return stored.ToArray();
        build.Warn($"the {what} grid has {stored.Length} cells, the map {cells}: cut or padded");
        var a = new T[cells];
        Array.Fill(a, fill);
        Array.Copy(stored, a, Math.Min(cells, stored.Length));
        return a;
    }
}
