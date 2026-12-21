using Sadk.Engine;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// Step 12 of the tick: doodads (<c>NDoodads::System</c>, map-resources.md §2.7, §3.11): three id-keyed containers (static:
/// permanent and not blocking; temporary: with a lifetime; blocking: permanent and blocking) and the vertex indices of the
/// static and the blocking ones. Each tick the temporary doodads age and expire; when a map-update batch closes, the
/// doodads something now stands on are removed (<see cref="IMapBatchHandler"/>). A doodad's cell is the nearest cell to its
/// vertex (<see cref="HexGrid.NearestCell"/>, the rule of <c>FinePos::ToNearestPatternCursor</c> S 00675500).
/// <para>
/// The net tick checksum leaves the doodads out, as the original's does (logic-core.md §3.6); the state hash covers them.
/// </para>
/// </summary>
[SimSystem("core.game.doodads", After = "core.game.resources")]
public sealed partial class DoodadSystem : SimSystem, IEntityProvider, IMapBatchHandler
{
    readonly EntityTable<Doodad>[] classes = { new(), new(), new() };
    // the vertex indices (+0x10 static, +0x34 blocking): key fineY * (4W + 1) + fineX, one doodad per vertex, the last wins
    readonly SortedDictionary<int, Doodad> staticAt = new(), blockingAt = new();

    public bool Initialized { get; private set; }

    /// <summary>
    /// The doodads of a class by ascending id.
    /// </summary>
    public IReadOnlyCollection<Doodad> Of(DoodadClass c) => classes[(int)c].Values;

    public int Count => classes.Sum(c => c.Count);

    [ModApi]
    public Doodad? ById(EntityId id)
    {
        foreach (var c in classes)
            if (c.TryGetValue(id, out var d)) return d;
        return null;
    }

    /// <summary>
    /// <c>NDoodads::System::FindDoodadAtFinePos</c> S 00544080 (read 2026-10-16): the static doodad on the vertex, else the first
    /// temporary one there by ascending id, else the blocking one; null when none.
    /// </summary>
    public Doodad? At(FinePos v)
    {
        var map = World.System<MapSystem>();
        int key = v.Y * map.VertexWidth + v.X;
        if (staticAt.TryGetValue(key, out var s)) return s;
        foreach (var d in classes[(int)DoodadClass.Temporary].Values)
            if (d.FinePos == v) return d;
        return blockingAt.GetValueOrDefault(key);
    }

    public bool TryGetEntity(EntityId id, out object entity)
    {
        var d = ById(id);
        entity = d!;
        return d is not null;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Doodad) return;
        foreach (var c in classes) c.Query(cells, into);
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap) Load(build);
        else if (phase == WorldBuildPhase.PostLoad)
            // NDoodads::System's post-load (vtable slot 3, S 00543f50): every doodad's post-load, the static, the temporary and
            // the blocking ones, each by ascending id; each raises "doodad added"
            foreach (var c in classes)
                foreach (var d in c.Values) World.Emit(d.Added(AddReason.Loaded));
    }

    /// <summary>
    /// <c>NDoodads::System::Load</c> S 00544ef0 (read 2026-10-16): the three lists into their id maps, the static and the
    /// blocking ones also into their vertex index; each doodad's cell from its vertex. Grid bit 0x400 of a blocking doodad
    /// is not set: the map stores it. The list a record is in decides its class (the property would decide when a doodad
    /// is created; map-format.md §4.13 found every stored doodad in its property's list).
    /// </summary>
    void Load(WorldBuild build)
    {
        var m = build.Map;
        Initialized = true;
        for (int list = 0; list < 3; list++)
            foreach (var s in m.Doodads[list])
            {
                var type = StoredIds.Type(build, BaseKinds.Doodad, s.PropertyId, "a doodad");
                if (type is null) continue;
                var fine = StoredIds.Fine(s.FinePos);
                var d = new Doodad
                {
                    Id = StoredIds.Of(s.Id), Type = type, TypeId = s.PropertyId, FinePos = fine, Class = (DoodadClass)list,
                    Cell = HexGrid.NearestCell(fine, m.Width, m.Height), Lifetime = s.Lifetime ?? -1,
                };
                StoredIds.Put(build, classes[list], d, $"a {d.Class.ToString().ToLowerInvariant()} doodad");
                int key = fine.Y * m.VertexWidth + fine.X;
                if (d.Class == DoodadClass.Static) staticAt[key] = d;
                else if (d.Class == DoodadClass.Blocking) blockingAt[key] = d;
            }
        StoredIds.CheckCounter(build, classes.SelectMany(c => c.Keys), "doodad");
    }

    /// <summary>
    /// <c>NDoodads::System::Update</c> S 005446c0: every temporary doodad by ascending id counts its lifetime down while it is
    /// positive and goes when <see cref="ShouldBeRemoved"/> holds.
    /// </summary>
    public override void Update()
    {
        VisitTemporary(null);
    }

    List<Doodad>? temporarySnapshot = new();

    // A tick ages every temporary doodad. A vertex check visits only that vertex, without ageing.
    // Removal changes the table and may trigger a nested check. Each walk keeps its own ordered snapshot.
    void VisitTemporary(FinePos? vertex)
    {
        var temporary = classes[(int)DoodadClass.Temporary];
        if (temporary.Count == 0) return;
        var snapshot = temporarySnapshot ?? new List<Doodad>();
        temporarySnapshot = null;
        try
        {
            foreach (var d in temporary.Values) snapshot.Add(d);
            foreach (var d in snapshot)
            {
                if (vertex is { } v)
                {
                    if (d.FinePos == v && ShouldBeRemoved(d)) Remove(d, RemoveReason.Obstructed);
                    continue;
                }
                if (d.Lifetime > 0) d.Lifetime--;
                if (ShouldBeRemoved(d)) Remove(d, d.Lifetime == 0 ? RemoveReason.Expired : RemoveReason.Obstructed);
            }
        }
        finally
        {
            snapshot.Clear();
            temporarySnapshot = snapshot;
        }
    }

    /// <summary>
    /// <c>NDoodads::Object::ShouldBeRemoved</c> S 005454f0 (read 2026-10-16): never when indestructible; removed when its type
    /// is deleted by streets and its cell has the street bit, when its cell has the building bit, when its cell has the
    /// deposit bit and that deposit is drawn at the doodad's vertex, or when a flag stands on its cell; else when its
    /// lifetime reached 0 (a permanent doodad's is −1).
    /// </summary>
    public bool ShouldBeRemoved(Doodad d)
    {
        var def = d.Definition;
        if (def?.Indestructible == true) return false;
        var map = World.System<MapSystem>();
        if (!map.InMap(d.Cell)) return d.Lifetime == 0;
        uint bits = map.GridStateAt(d.Cell);
        if ((def?.DeleteByStreet ?? true) && (bits & GridBits.Street) != 0) return true;
        if ((bits & GridBits.Building) != 0) return true;
        if ((bits & GridBits.Deposit) != 0 && World.System<ResourceSystem>().DepositAt(d.Cell) is { } deposit && deposit.FinePos == d.FinePos) return true;
        if (map.ObjectAt(d.Cell, EntityKind.Flag).IsValid) return true;
        return d.Lifetime == 0;
    }

    /// <summary>
    /// <c>RemoveDoodad</c> S 00544480: from its container and index; a blocking doodad clears grid bit 0x400; "doodad
    /// destroyed".
    /// </summary>
    [ModApi]
    public void Remove(Doodad d, RemoveReason reason)
    {
        if (!classes[(int)d.Class].Remove(d.Id)) return;
        var map = World.System<MapSystem>();
        int key = d.FinePos.Y * map.VertexWidth + d.FinePos.X;
        var index = d.Class == DoodadClass.Static ? staticAt : d.Class == DoodadClass.Blocking ? blockingAt : null;
        if (index is not null && index.TryGetValue(key, out var at) && at == d) index.Remove(key);
        if (d.Class == DoodadClass.Blocking && map.InMap(d.Cell)) map.ClearBits(d.Cell, GridBits.LogicObject);
        World.Emit(d.Removed(reason));
    }

    /// <summary>
    /// <c>System::AddDoodadAtFinePos</c> S 00544e00: a new doodad of a type at a vertex: a new unique id, the nearest cell, a
    /// blocking type snapped to its cell's sample vertex; then by type: a lifetime of at least 1 makes it temporary, else
    /// not blocking static, else blocking with grid bit 0x400 on its cell; "doodad added".
    /// </summary>
    [ModApi]
    public Doodad Add(Sadk.Engine.Registry.RegistryEntry type, FinePos at, AddReason reason = AddReason.Placed)
    {
        var def = type.Definition as DoodadDef ?? throw new ArgumentException($"{type} is not a doodad type", nameof(type));
        var map = World.System<MapSystem>();
        var cell = HexGrid.NearestCell(at, map.Width, map.Height);
        var cls = def.LifeTime >= 1 ? DoodadClass.Temporary : !def.Blocking ? DoodadClass.Static : DoodadClass.Blocking;
        if (def.Blocking) at = cell.SampleVertex;
        var d = new Doodad
        {
            Id = World.Ids.NewId(), Type = type, TypeId = type.Id, FinePos = at, Cell = cell, Class = cls, Lifetime = def.LifeTime,
        };
        classes[(int)cls].Put(d);
        int key = at.Y * map.VertexWidth + at.X;
        if (cls == DoodadClass.Static) staticAt[key] = d;
        else if (cls == DoodadClass.Blocking)
        {
            blockingAt[key] = d;
            map.SetBits(cell, GridBits.LogicObject);
        }
        World.Emit(d.Added(reason));
        return d;
    }

    /// <summary>
    /// <c>NDoodads::System::FindDoodadAtFinePos</c> S 00544080 (read 2026-10-16): the static doodad indexed at the vertex, else the
    /// first temporary one (ascending id) drawn there, else the blocking one indexed there; null when none.
    /// </summary>
    [ModApi]
    public Doodad? FindAt(FinePos v)
    {
        var map = World.System<MapSystem>();
        int key = v.Y * map.VertexWidth + v.X;
        if (staticAt.TryGetValue(key, out var s)) return s;
        foreach (var d in classes[(int)DoodadClass.Temporary].Values)
            if (d.FinePos == v) return d;
        return blockingAt.GetValueOrDefault(key);
    }

    /// <summary>
    /// <c>NDoodads::System::FindDoodadAtCell(cell, type)</c> S 00543dc0 (map-resources.md §3.11): every test compares with the
    /// cell's sample vertex. Type <see cref="DoodadType.Landscape"/> (0): the static index, then the temporary doodads of type 0,
    /// then the blocking index; another type: only the temporary doodads of that type (the geologist's sign test).
    /// </summary>
    [ModApi]
    public Doodad? FindAtCell(MapPos cell, DoodadType type)
    {
        var map = World.System<MapSystem>();
        var v = cell.SampleVertex;
        int key = v.Y * map.VertexWidth + v.X;
        if (type == DoodadType.Landscape && staticAt.TryGetValue(key, out var s)) return s;
        foreach (var d in classes[(int)DoodadClass.Temporary].Values)
            if (d.FinePos == v && (d.Definition?.Type ?? DoodadType.Landscape) == type) return d;
        return type == DoodadType.Landscape ? blockingAt.GetValueOrDefault(key) : null;
    }

    /// <summary>
    /// <c>AddDoodadAtCell</c> S 00545150: <see cref="Add"/> at the cell's sample vertex.
    /// </summary>
    public Doodad AddAtCell(Sadk.Engine.Registry.RegistryEntry type, MapPos cell, AddReason reason = AddReason.Placed) => Add(type, cell.SampleVertex, reason);

    /// <summary>
    /// The skeleton a dying settler leaves (<c>NSettlers::Settler::Update</c> S 00656ec0, state 5, exactly 14.0 into its death
    /// animation): the game config's <c>settlerSkeletonDoodad</c> at the settler's fine position (its fine mover's current
    /// position, else its cell's sample vertex, which the caller passes), only when the config names one and no doodad stands
    /// on that vertex (<see cref="FindAt"/>). Null when none was made.
    /// </summary>
    public Doodad? AddSkeletonAt(FinePos v)
    {
        if (World.Config<GameConfigDef>(BaseKinds.GameConfigKey) is not { SettlerSkeletonDoodad.Entry: { } skeleton }) return null;
        return FindAt(v) is null ? Add(skeleton, v) : null;
    }

    /// <summary>
    /// <c>RemoveObstructedInRect</c> S 00544b70 (read 2026-10-16): the cell rectangle as a vertex rectangle with a margin of
    /// two (<c>MapRect::CellToElevationRect</c> S 00676620: corners <c>(4·minX (+2 on an odd minY) − 2, 4·minY − 2)</c> and
    /// <c>(4·maxX (+2 on an odd maxY) + 2, 4·maxY + 2)</c>; a first corner with a negative x leaves only the second corner),
    /// every vertex of it x outer, y inner, looked up in the static index by <c>y·(4W + 1) + x</c> without a range check;
    /// then the temporary doodads by ascending id whose cell lies in the cell rectangle.
    /// </summary>
    public void RemoveObstructedInRect(GridRect cells)
    {
        foreach (var d in Obstructed(all: false, cells)) Remove(d, RemoveReason.Obstructed);
    }

    /// <summary>
    /// <c>RemoveObstructedAll</c>: every static and temporary doodad that should go (a batch whose closing checks all, after a
    /// deposit was created inside it); the blocking ones are never checked.
    /// </summary>
    public void RemoveObstructedAll()
    {
        foreach (var d in Obstructed(all: true, GridRect.Empty)) Remove(d, RemoveReason.Obstructed);
    }

    /// <summary>
    /// The doodads <see cref="RemoveObstructedAll"/> (<paramref name="all"/>) or <see cref="RemoveObstructedInRect"/> would take
    /// off, in their order, without taking them off: the map editor takes them off itself so its undo can put them back. Taking
    /// one off changes no other's rule (<see cref="ShouldBeRemoved"/> reads bits a static or temporary doodad does not set).
    /// </summary>
    [ModApi(Since = "0.3")]
    public List<Doodad> Obstructed(bool all, GridRect cells)
    {
        var found = new List<Doodad>();
        if (all)
        {
            foreach (var cls in new[] { DoodadClass.Static, DoodadClass.Temporary })
                foreach (var d in classes[(int)cls].Values)
                    if (ShouldBeRemoved(d)) found.Add(d);
            return found;
        }
        if (cells.IsEmpty) return found;
        var map = World.System<MapSystem>();
        int ax = 4 * cells.X0 + ((cells.Y0 & 1) != 0 ? 2 : 0) - 2, ay = 4 * cells.Y0 - 2;
        int bx = 4 * cells.X1 + ((cells.Y1 & 1) != 0 ? 2 : 0) + 2, by = 4 * cells.Y1 + 2;
        var fine = ax < 0 ? new GridRect(bx, by, bx, by) : new GridRect(Math.Min(ax, bx), Math.Min(ay, by), Math.Max(ax, bx), Math.Max(ay, by));
        for (int x = fine.X0; x <= fine.X1; x++)
            for (int y = fine.Y0; y <= fine.Y1; y++)
                if (staticAt.TryGetValue(map.VertexWidth * y + x, out var d) && ShouldBeRemoved(d)) found.Add(d);
        foreach (var d in classes[(int)DoodadClass.Temporary].Values)
            if (cells.Contains(d.Cell) && ShouldBeRemoved(d)) found.Add(d);
        return found;
    }

    /// <summary>
    /// <c>RemoveObstructedAtFinePos</c> S 00544ad0: the static doodad on the vertex, then the temporary ones on it.
    /// </summary>
    public void RemoveObstructedAt(FinePos v)
    {
        var map = World.System<MapSystem>();
        if (staticAt.TryGetValue(v.Y * map.VertexWidth + v.X, out var s) && ShouldBeRemoved(s)) Remove(s, RemoveReason.Obstructed);
        VisitTemporary(v);
    }

    void IMapBatchHandler.FlushDoodads(MapBatchFlush flush)
    {
        if (flush.AllDoodads) RemoveObstructedAll();
        else if (!flush.DoodadCells.IsEmpty) RemoveObstructedInRect(flush.DoodadCells);
    }

    void IMapBatchHandler.CheckDoodadsAt(FinePos v) => RemoveObstructedAt(v);
}
