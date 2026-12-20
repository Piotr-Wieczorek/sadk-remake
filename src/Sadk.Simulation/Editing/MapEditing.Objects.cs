using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <remarks>
/// <para>
/// The map editor's object tools (docs/remake/map-editor.md §4.2, §4.3: Add, Remove, Brushes, Fill): the original editor's
/// placement rules (map-editor-devtools.md §3.10), which decide whether an object may stand on a place, and the operations
/// its tools call besides the foundation's (<see cref="AddDeposit"/>, <see cref="AddDoodad"/>, <see cref="AddAnimal"/>,
/// <see cref="Remove"/>): ground resources, ambient sounds and spawn points, each recorded for undo. The rules are the
/// game's own queries, so a map the editor accepts is a map the game runs.
/// </para>
/// </remarks>
public sealed partial class MapEditing
{
    // ── What lies on the map (the editor reads the world through these, not through the world itself) ──────────────────

    /// <summary>
    /// The entities of a kind whose cells lie in a rectangle, by ascending id, with their views.
    /// </summary>
    public List<IEntityView> ObjectsIn(EntityKind kind, GridRect cells)
    {
        found.Clear();
        World.Query(kind, cells.Clamp(Map.Width, Map.Height), found);
        var result = new List<IEntityView>(found.Count);
        foreach (var id in found)
            if (World.TryGet<IEntityView>(id, out var view)) result.Add(view);
        found.Clear();
        return result;
    }

    /// <summary>
    /// The deposit on a cell (<c>NResources::System::GetResourceAt</c> S 0053ec20), or null.
    /// </summary>
    public IEntityView? DepositAt(MapPos cell) => Map.InMap(cell) ? resources.DepositAt(cell) : null;

    /// <summary>
    /// The first animal on a cell (<c>NResources::System::GetFirstAnimalAt</c> S 0053ef20), or null.
    /// </summary>
    public IEntityView? AnimalAt(MapPos cell) => Map.InMap(cell) && resources.AnimalsAt(cell) is { Count: > 0 } a ? a[0] : null;

    /// <summary>
    /// The doodad at a vertex (<c>NDoodads::System::FindDoodadAtFinePos</c> S 00544080), or null.
    /// </summary>
    public IEntityView? DoodadAt(FinePos v) => Map.InVertexGrid(v) ? doodads.FindAt(v) : null;

    /// <summary>
    /// The spawn point on a cell (<c>LogicSpawnSystem::FindSpawnAt</c> S 0052ca70), or null.
    /// </summary>
    public IEntityView? SpawnAt(MapPos cell) => World.System<SpawnPointSystem>().FindSpawnAt(cell);

    /// <summary>
    /// The map's ambient sounds, in their order.
    /// </summary>
    public IReadOnlyList<Ambient> Ambients => World.System<AmbientSystem>().Ambients;

    // ── The placement rules (map-editor-devtools.md §3.10) ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Map_IsCellWalkable</c> S 0052df20: in the map and none of the bits blocked, water, cliff, building footprint, logic
    /// object; the rule of animals, spawn points and chests.
    /// </summary>
    public bool IsWalkable(MapPos cell) => Settle() && Map.InMap(cell) && Map.Grid.IsWalkable(MapGrid.Of(cell));

    /// <summary>
    /// Where a tree or a stone may be put down: with <see cref="DepositsOnAnyLand"/> on any land (<see cref="CanPlaceDepositOnLand(MapPos, DepositDef?)"/>),
    /// else by the original editor's rule (<see cref="CanPlaceDepositAsOriginal"/>).
    /// </summary>
    public bool CanPlaceDeposit(MapPos cell, RegistryEntry type) =>
        DepositsOnAnyLand ? Settle() && type.Definition is DepositDef def && CanPlaceDepositOnLand(cell, def) : CanPlaceDepositAsOriginal(cell, type);

    /// <summary>
    /// <c>GameQuery::CanPlaceDepositAt</c> S 0052eb10 (<see cref="ResourceSystem.CanPlaceDepositAt"/>), the rule of the original
    /// editor's Trees and Stones tools (S 00604dd0 modes 2, 3): no shore, no pattern for mining (the mountains), a pattern with a tree
    /// type for a tree. The generators keep it, since they choose the trees by the ground.
    /// </summary>
    public bool CanPlaceDepositAsOriginal(MapPos cell, RegistryEntry type) =>
        Settle() && type.Definition is DepositDef def && resources.CanPlaceDepositAt(cell, def);

    /// <summary>
    /// Trees and stones on any land (the maintainer's tester, 2026-12-12: on the mountains and the coast too): <see cref="CanPlaceDeposit"/>
    /// takes <see cref="CanPlaceDepositOnLand(MapPos, DepositDef?)"/> in place of the original's rule. Off in a world of its own; the map
    /// editor turns it on unless its setting says otherwise. A match keeps such a deposit as it keeps every one
    /// (<c>NResources::System::Load</c> S 00540fd0 checks no place).
    /// </summary>
    public bool DepositsOnAnyLand { get; set; }

    /// <summary>
    /// A cell of land a deposit of any type may stand on (<see cref="CanPlaceDepositOnLand(MapPos, DepositDef?)"/> for a type that may be
    /// drawn beside its cell's centre).
    /// </summary>
    public bool CanPlaceDepositOnLand(MapPos cell) => CanPlaceDepositOnLand(cell, null);

    /// <summary>
    /// A cell of land a deposit may stand on: in the map, no flag, none of the bits street, water, cliff (0x40: a steep step's mark,
    /// "blocked heights"), deposit, building footprint, logic object, harbour; a pattern neither blocked (a blocking texture: the
    /// water, the border) nor for ships; and not under water: no vertex the deposit may be drawn at lies below the water level (its
    /// cell's sample vertex, and the six beside it for a type of a random offset, <see cref="ResourceSystem.CreateDeposit"/>), so a tree
    /// on the shore does not stand in the sea (the maintainer's tester, 2026-12-16). The original's rule
    /// (<see cref="ResourceSystem.CanPlaceDepositAt"/>) without what keeps the shore, the mountains' patterns for mining and the patterns
    /// without a tree type free.
    /// </summary>
    /// <param name="cell">the cell</param>
    /// <param name="type">the deposit's type, or null for one of any type (every vertex it could be drawn at is tested)</param>
    public bool CanPlaceDepositOnLand(MapPos cell, DepositDef? type)
    {
        if (!Settle() || !Map.InMap(cell) || Map.ObjectAt(cell, EntityKind.Flag).IsValid) return false;
        uint taken = GridBits.Street | GridBits.Deposit | GridBits.Building | GridBits.LogicObject | GridBits.Harbour;
        return (Map.GridStateAt(cell) & taken) == 0 && WhyNotDeposit(cell, type) is null;
    }

    /// <summary>
    /// Why the ground of a cell cannot carry a deposit, by the rule <see cref="CanPlaceDepositOnLand(MapPos, DepositDef?)"/> asks (it
    /// asks this and what stands on the cell): <c>"water"</c> (the water bit), <c>"underwater"</c> (a vertex the deposit may be drawn
    /// at lies below the water level, <see cref="DepositUnderWater"/>), <c>"cliff"</c> (the cliff bit 0x40), <c>"blockedtexture"</c>
    /// (a pattern that is blocked, or for ships only), or null when the ground fits. What stands on the cell (a flag, a street, a
    /// building footprint, another deposit) is not asked, so the answer holds for the cell of a deposit that already stands there:
    /// Check map asks it of the saved ones.
    /// </summary>
    /// <param name="cell">the cell</param>
    /// <param name="type">the deposit's type, or null for one of any type</param>
    /// <param name="stands">the vertex a deposit that already stands there is drawn at: then only that vertex is tested for the
    /// water level, not every vertex the type could be drawn at; null for a deposit still to place</param>
    public string? WhyNotDeposit(MapPos cell, DepositDef? type, FinePos? stands = null)
    {
        if (!Settle() || !Map.InMap(cell)) return "outside";
        if (Map.HasBits(cell, GridBits.Water)) return "water";
        if (stands is { } at ? Map.InVertexGrid(at) && Map.HeightAt(at) < Map.WaterLevel : DepositUnderWater(cell, type)) return "underwater";
        if (Map.HasBits(cell, GridBits.Cliff)) return "cliff";
        var p = resources.PatternOf(Map.PatternAt(cell));
        return p.Blocked || p.ForShip ? "blockedtexture" : null;
    }

    /// <summary>
    /// Why a cell cannot hold an animal, by the rule <see cref="CanPlaceAnimal"/> asks (the walkable cell, <see cref="IsWalkable"/>):
    /// <c>"water"</c>, <c>"cliff"</c>, <c>"blockedtexture"</c> (a blocked pattern), <c>"blocked"</c> (another of the bits blocked,
    /// building footprint or logic object), or null when it fits. Another animal on the cell is not asked.
    /// </summary>
    public string? WhyNotAnimal(MapPos cell)
    {
        if (!Settle() || !Map.InMap(cell)) return "outside";
        if (Map.HasBits(cell, GridBits.Water)) return "water";
        if (Map.HasBits(cell, GridBits.Cliff)) return "cliff";
        if (resources.PatternOf(Map.PatternAt(cell)).Blocked) return "blockedtexture";
        return Map.HasBits(cell, GridBits.Blocked | GridBits.Building | GridBits.LogicObject) ? "blocked" : null;
    }

    /// <summary>
    /// Whether a deposit of the type (null: of any type) on the cell could be drawn under water: a vertex it may stand on (the cell's
    /// sample vertex; with a random offset, <c>Deposit::ctor_AtCell</c> S 005432d0, also each of the six beside it in the vertex grid)
    /// lies below the water level.
    /// </summary>
    public bool DepositUnderWater(MapPos cell, DepositDef? type)
    {
        var sample = cell.SampleVertex;
        int level = Map.WaterLevel;
        if (Map.HeightAt(sample) < level) return true;
        if (type is { RandomFinePosOffsetState: false }) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var v = HexGrid.Step(sample, dir);
            if (Map.InVertexGrid(v) && Map.HeightAt(v) < level) return true;
        }
        return false;
    }

    /// <summary>
    /// The doodad tool's rule (S 00604dd0 mode 8): a vertex in the grid without a doodad (<c>FindDoodadAtFinePos</c> S 00544080),
    /// and for a blocking type also no doodad of its type on the cell's sample vertex (<c>FindDoodadAtCell</c> S 00543dc0). It asks
    /// nothing of the ground: every doodad goes into the water too (the maintainer's tester, 2026-12-16: water plants, ice floes,
    /// stones on the sea floor).
    /// </summary>
    public bool CanPlaceDoodad(RegistryEntry type, FinePos at)
    {
        if (!Settle() || type.Definition is not DoodadDef def || !Map.InVertexGrid(at)) return false;
        if (def.Blocking && doodads.FindAtCell(HexGrid.NearestCell(at, Map.Width, Map.Height), def.Type) is not null) return false;
        return doodads.FindAt(def.Blocking ? HexGrid.NearestCell(at, Map.Width, Map.Height).SampleVertex : at) is null;
    }

    /// <summary>
    /// The animal tool's rule (S 00604dd0 mode 10): a walkable cell (<see cref="IsWalkable"/>) without an animal
    /// (<c>GetFirstAnimalAt</c> S 0053ef20). Walkable keeps animals off a blocking texture (its pattern sets bit 0x1), blocked heights
    /// (the cliff bit 0x40) and the water (0x4), as the maintainer's tester asks (2026-12-16).
    /// </summary>
    public bool CanPlaceAnimal(MapPos cell) => WhyNotAnimal(cell) is null && resources.AnimalsAt(cell).Count == 0;

    /// <summary>
    /// <c>Map_IsCellFreeForSpawn</c> S 0052e4e0, the spawn-point tool's rule (S 00604dd0 mode 17): no spawn point on the cell
    /// and the cell walkable.
    /// </summary>
    public bool CanPlaceSpawn(MapPos cell) => Map.InMap(cell) && World.System<SpawnPointSystem>().FindSpawnAt(cell) is null && IsWalkable(cell);

    /// <summary>
    /// The ambient tool's rule (S 00604dd0 mode 13): no ambient on the cell (<c>NLogic::Ambients::FindAt</c> S 00536590).
    /// </summary>
    public bool CanPlaceAmbient(MapPos cell) => Map.InMap(cell) && World.System<AmbientSystem>().FindAt(cell) < 0;

    // ── Ground resources ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MapModifier::AddResourceAtCell(cell, type, n)</c> S 006745e0 (<see cref="GroundResources.AddResourceAt"/>): only where
    /// the cell may hold the type, an empty cell takes it, a cell of the type gets up to 7 more; the original editor's Resources
    /// tool adds 2 (<c>MapEditor_AddResourceAtCell</c> S 006010f0), the remake's puts a chosen amount (<see cref="PutResource"/>).
    /// </summary>
    public void AddResource(MapPos cell, int type, int n)
    {
        Require();
        if (!Map.InMap(cell)) return;
        CaptureCell(cell);
        Map.AddResourceAt(cell, type, n);
    }

    /// <summary>
    /// <c>MapModifier::ConsumeResourceAtCell</c> S 00674650 (<see cref="GroundResources.ConsumeResourceAt"/>): one unit less of
    /// the type, the cell empty at 0; the original's Resources tool's right button (S 00604dd0 mode 7).
    /// </summary>
    public void ConsumeResource(MapPos cell, int type)
    {
        Require();
        if (!Map.InMap(cell)) return;
        CaptureCell(cell);
        Map.ConsumeResourceAt(cell, type);
    }

    /// <summary>
    /// The object list's way to put a ground resource down (the maintainer's tester, 2026-12-12): the cell holds exactly
    /// <paramref name="amount"/> (1 to <see cref="GroundResources.Cap"/>) of the type afterwards. Only where the cell may hold the
    /// type (<see cref="GroundResources.CanHoldResourceAt"/>); a cell that holds a resource already, the same one with another
    /// amount too, is left as it is unless <paramref name="replace"/>. Whether the cell changed.
    /// </summary>
    public bool PutResource(MapPos cell, int type, int amount, bool replace)
    {
        Require();
        if (!Map.InMap(cell) || !Map.CanHoldResourceAt(cell, type)) return false;
        var before = Map.ResourceAt(cell);
        var after = new CellResource(Math.Clamp(amount, 1, GroundResources.Cap), type);
        if (before == after || before.Type != -1 && !replace) return false;
        SetResource(cell, after);
        return true;
    }

    /// <summary>
    /// Empties a cell of its ground resource, whatever its amount (an unlimited one too). Whether it held one.
    /// </summary>
    public bool ClearResource(MapPos cell)
    {
        Require();
        if (!Map.InMap(cell) || Map.ResourceAt(cell).Type == -1) return false;
        SetResource(cell, new CellResource(0, -1));
        return true;
    }

    // ── Spawn points ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A spawn point through <c>LogicSpawnSystem::AddSpawn</c> S 0052cf50 (<see cref="SpawnPointSystem.AddSpawn"/>); the rule
    /// (<see cref="CanPlaceSpawn"/>) is the caller's. Undone through <see cref="SpawnPointEditKind"/>, which the editor registers.
    /// </summary>
    public EntityId AddSpawn(RegistryEntry type, MapPos cell) =>
        Track(GridRect.Around(cell, 1), () => World.System<SpawnPointSystem>().AddSpawn(type, cell)?.Id ?? EntityId.None);

    // ── Ambient sounds ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// An ambient sound through <c>NLogic::Ambients::Add</c> S 00536f40 (<see cref="AmbientSystem.Add"/>); the rule
    /// (<see cref="CanPlaceAmbient"/>) is the caller's.
    /// </summary>
    public void AddAmbient(int sound, MapPos cell)
    {
        Require();
        var ambients = World.System<AmbientSystem>();
        ambients.Add(sound, cell);
        Note(new AmbientChange(ambients.Ambients.Count - 1, new Ambient(sound, cell), Added: true));
    }

    /// <summary>
    /// The first ambient sound on the cell taken away (<c>NLogic::Ambients::RemoveAt</c> S 00536970); false when there is none.
    /// </summary>
    public bool RemoveAmbientAt(MapPos cell)
    {
        Require();
        var ambients = World.System<AmbientSystem>();
        int index = ambients.FindAt(cell);
        if (index < 0) return false;
        var a = ambients.Ambients[index];
        ambients.RemoveIndex(index);
        Note(new AmbientChange(index, a, Added: false));
        return true;
    }

    /// <summary>
    /// An ambient added at or removed from an index of the list, undone and redone exactly.
    /// </summary>
    sealed record AmbientChange(int Index, Ambient Ambient, bool Added) : IEditChange
    {
        public void Undo(World world) => Apply(world, !Added);
        public void Redo(World world) => Apply(world, Added);

        void Apply(World world, bool add)
        {
            var ambients = world.System<AmbientSystem>();
            if (add) ambients.Insert(Index, Ambient);
            else ambients.RemoveIndex(Index);
        }
    }
}
