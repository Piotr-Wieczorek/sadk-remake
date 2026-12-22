using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// A world in set-up mode, as the map editor edits it (docs/remake/map-editor.md §1, §5): the original's batch editing
/// (<c>NLogic::Edit</c> with the logic tick stopped, map-editor-devtools.md §3.2), which the original's notes for a
/// reimplementation ask to keep as an explicit set-up mode of the simulation core (§9 there). The world runs no tick while it is
/// edited and is held by one thread (the map editor's: the main thread); it is changed here, not by commands, since no match
/// runs: nothing is sent, logged or checksummed. Every change goes through the simulation's own rules (the pattern's bits, the
/// water and cliff passes, the systems' constructors), so a map the editor makes is a map the game runs, and it emits the
/// world's events, so the presentation follows it as it follows a match.
/// <para>
/// An edit is opened (<see cref="Begin"/>), made of the operations below, and closed (<see cref="End"/>), which runs the flush
/// of the original's <c>MapModifier</c> and returns the <see cref="EditRecord"/>: the heights and cell values it touched before
/// and after, the entities it added and removed, the changes noted. <see cref="Undo"/> and <see cref="Redo"/> apply a record
/// the other way; they restore the values exactly, so the derived bits are not computed again.
/// </para>
/// <code><![CDATA[
/// var edit = new MapEditing(world);
/// edit.Begin("!core.mapeditor.mode.heights");
/// edit.SetHeight(new FinePos(40, 40), 1200);
/// var record = edit.End();     // record.Changed: how many places changed
/// edit.Undo(record);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class MapEditing
{
    readonly ResourceSystem resources;
    readonly DoodadSystem doodads;
    readonly List<EntityId> found = new();
    readonly List<(IEditObjectKind Kind, EntityId Id, object Token)> before = new();
    EditRecord? open;
    GridRect elevationDirty = GridRect.Empty;

    /// <param name="world">a world built from a map that runs no tick while it is edited</param>
    public MapEditing(World world)
    {
        World = world;
        Map = world.System<MapSystem>();
        resources = world.System<ResourceSystem>();
        doodads = world.System<DoodadSystem>();
        Bits = new GridBitPasses(world) { Rule = CliffRule.Symmetric };
    }

    /// <summary>
    /// Every cliff mark rebuilt by the rule of <see cref="Bits"/> (<see cref="GridBitPasses.RebuildCliffsAll"/>) and the whole
    /// map's construction flags recomputed, as the save does (<see cref="RefreshForSave"/>). The editor runs it when it opens a
    /// map, so the marks the map was saved with (by the original editor's rule, <see cref="CliffRule.Original"/>) do not meet the
    /// rule's own at the edge of an edit. Inside an open edit its record keeps the cells' values; outside one nothing is kept.
    /// </summary>
    public void RebuildCliffs()
    {
        if (open is not null) CaptureCells(Map.All);
        Bits.RebuildCliffsAll();
        Map.RecomputeConstruction(Map.All);
    }

    public World World { get; }
    public MapSystem Map { get; }

    /// <summary>
    /// The grid-bit passes over the world's map.
    /// </summary>
    public GridBitPasses Bits { get; }

    /// <summary>
    /// The open edit, or null.
    /// </summary>
    public EditRecord? Open => open;

    // ── An edit ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens an edit: the operations until <see cref="End"/> make one record (one undo step). The world's map-update bracket is
    /// opened with it, so the height changes are announced once, at the end.
    /// </summary>
    /// <param name="name">what the edit is: a text key or a plain name</param>
    public void Begin(string name)
    {
        if (open is not null) throw new InvalidOperationException($"an edit is open already ({open.Name})");
        open = new EditRecord(name);
        World.MapBatch.Begin();
    }

    /// <summary>
    /// Shows the open edit's changes so far and keeps it open, as the original's brushes do after every application
    /// (<c>FlushDirtyRects()</c> at the end of <c>ApplyElevationBrush</c> S 00601a40 and <c>SmoothElevationBrush</c> S 00601c00):
    /// the elevation flush runs as at <see cref="End"/> and the map-update bracket closes and opens again, so the heights are
    /// announced now. A brush held down calls it after each application; the record stays one undo step.
    /// </summary>
    public void Show()
    {
        var r = Require();
        FlushElevation();
        TakeOffObstructedDoodads(r);
        World.MapBatch.End();
        World.MapBatch.Begin();
    }

    /// <summary>
    /// Closes the open edit and returns its record. The elevation half of <c>MapModifier_FlushDirtyRects</c> S 006730e0 (read
    /// 2026-12-10) runs first: the vertices whose heights changed, grown by 16 and clamped to the vertex grid, as cells
    /// (<c>MapPos::SetFromFinePos</c>, clamped to the map); their cliff markers updated (<see cref="GridBitPasses.UpdateCliffs"/>,
    /// half-open as the original's) and the construction flags of the cells recomputed. Then the map-update bracket closes, which
    /// announces the heights (grown by 16 again, <see cref="MapSystem.HeightsChanged"/>).
    /// </summary>
    public EditRecord End()
    {
        var r = Require();
        FlushElevation();
        TakeOffObstructedDoodads(r);
        SettleFixedTribes(r);
        World.MapBatch.End();
        open = null;
        int changed = 0;
        for (int i = 0; i < r.HeightIndex.Count; i++)
        {
            int h = Map.Heights[r.HeightIndex[i]];
            r.HeightAfter.Add(h);
            if (h != r.HeightBefore[i]) changed++;
        }
        for (int i = 0; i < r.CellIndex.Count; i++)
        {
            var now = ValuesAt(CellOf(r.CellIndex[i]));
            r.CellAfter.Add(now);
            if (now != r.CellBefore[i]) changed++;
        }
        r.Changed = changed + r.Steps.Count;
        return r;
    }

    /// <summary>
    /// The doodads the bracket's close takes off by the original's rule (<c>DoodadSystem.RemoveObstructedAll</c> after a deposit
    /// was created inside it, as the original's paste S 00602780 does; <c>RemoveObstructedInRect</c> over the marked cells), taken
    /// off here first through the doodad kind, so the record holds them and an undo puts them back.
    /// [decision: closed — a step of an edit's close; which doodads go is the doodads' rule]
    /// </summary>
    void TakeOffObstructedDoodads(EditRecord r)
    {
        var batch = World.MapBatch;
        if (!batch.AllDoodadsPending && batch.PendingDoodadCells.IsEmpty) return;
        if (EditObjectKinds.Of(EntityKind.Doodad) is not { } kind) return;
        foreach (var d in doodads.Obstructed(batch.AllDoodadsPending, batch.PendingDoodadCells))
        {
            if (kind.Capture(World, d.Id) is not { } token) continue;
            CaptureCells(GridRect.Around(d.Cell, 2).Clamp(Map.Width, Map.Height));
            kind.Detach(World, token);
            r.Steps.Add(new EditRecord.ObjectStep(kind, d.Id, added: false, token));
        }
    }

    /// <summary>
    /// The elevation half of <c>MapModifier_FlushDirtyRects</c> S 006730e0 over the heights changed since the last flush.
    /// [decision: closed — a step of the set-up mode's flush]
    /// </summary>
    void FlushElevation()
    {
        if (elevationDirty.IsEmpty) return;
        var v = elevationDirty.Inflate(16).Clamp(Map.VertexWidth, Map.VertexHeight);
        var c0 = ClampCell(HexGrid.CellOfVertex(new FinePos(v.X0, v.Y0)));
        var c1 = ClampCell(HexGrid.CellOfVertex(new FinePos(v.X1, v.Y1)));
        var cells = new GridRect(c0.X, c0.Y, c1.X, c1.Y);
        // the cliff pass runs over [c0, c1) but marks a neighbour of a cell it resolves (CliffMarker::ResolveCell S 0067bca0),
        // one cell beyond it: kept for the undo too (inclusive up to c1 covers the high side)
        CaptureCells(new GridRect(c0.X - 1, c0.Y - 1, c1.X, c1.Y));
        Bits.UpdateCliffs(c0.X, c0.Y, c1.X, c1.Y);
        Map.RecomputeConstruction(cells);
        elevationDirty = GridRect.Empty;
    }

    // ── Heights ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MapModifier::SetVertexElevation(vertex, height, deferred = 1)</c> S 006736a0 (read 2026-12-10): nothing when the height
    /// is the same; else stored, and when it crossed the water level the water and shore bits refreshed around the vertex
    /// (<see cref="GridBitPasses.RefreshWaterAround"/>), or, inside <see cref="DeferWater"/>, once for all such vertices when
    /// the scope ends; the vertex joins the edit's elevation rectangle, flushed at <see cref="End"/>. A vertex outside the grid
    /// is skipped.
    /// </summary>
    public void SetHeight(FinePos v, int height)
    {
        OpenRecord();
        if (!Map.InVertexGrid(v)) return;
        int old = Map.HeightAt(v);
        if (old == height) return;
        CaptureHeight(v);
        Map.SetHeight(v, height);
        int level = Map.WaterLevel;
        if (old < level != height < level)
        {
            var c = HexGrid.CellOfVertex(v);
            if (deferWater > 0) Defer(c);
            else
            {
                // the water pass's [cx − 2, cx + 2) and the shore pass's ring around one cell wider, with the neighbours it marks
                CaptureCells(WaterCapture(c));
                Bits.RefreshWaterAround(v);
            }
        }
        var at = new GridRect(v.X, v.Y, v.X, v.Y);
        elevationDirty = elevationDirty.Union(at);
        Map.HeightsChanged(at);
    }

    // ── Cells ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A cell's pattern through <c>MapModifier::SetCellPattern</c> S 00674360 (<see cref="ResourceSystem.SetCellPattern"/>): the
    /// bits the pattern decides follow it, a bit that changes empties the ground resource, the change is announced. With
    /// <see cref="PaintKeepsResources"/> the cell then gets back the resource it held, where it can still hold it.
    /// </summary>
    public void SetPattern(MapPos c, int pattern)
    {
        Require();
        if (!Map.InMap(c) || Map.PatternAt(c) == pattern) return;
        CaptureCell(c);
        var held = Map.ResourceAt(c);
        resources.SetCellPattern(c, pattern);
        if (PaintKeepsResources && held.Type != -1 && Map.ResourceAt(c) != held && Map.CanHoldResourceAt(c, held.Type))
            Map.ChangeResource(c, held);
    }

    /// <summary>
    /// Whether painting a texture (<see cref="SetPattern"/>) keeps the ground resource a cell holds wherever the cell can still
    /// hold it (<c>MapModifier::CanHoldResourceAtCell</c> S 00674210). The original's <c>SetCellPattern</c> S 00674360 empties
    /// the cell whenever a pattern bit (mining, building, ship ground) changes, so its editor takes the fish away where another
    /// texture is painted over sea ground; the maintainer's tester calls that a bug (issue #8). Water and shore come from the
    /// heights, not the texture, so fish always stays; a mining resource goes where the new texture is not for mining, as the
    /// cell can no longer hold it. Off in a world of its own (the game's rule); the map editor turns it on.
    /// </summary>
    public bool PaintKeepsResources { get; set; }

    /// <summary>
    /// A cell's ground resource (<see cref="MapSystem.ChangeResource"/>); whether the cell can hold it is the caller's rule
    /// (<c>MapModifier::CanHoldResourceAtCell</c>, map-resources.md §3.8).
    /// </summary>
    public void SetResource(MapPos c, CellResource resource)
    {
        Require();
        if (!Map.InMap(c) || Map.ResourceAt(c) == resource) return;
        CaptureCell(c);
        Map.ChangeResource(c, resource);
    }

    // ── Entities ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A deposit through <c>NResources::System::CreateDeposit</c> S 00540b40 (<see cref="ResourceSystem.CreateDeposit"/>), full
    /// (grown) unless told otherwise; the rule whether it may stand there (<see cref="ResourceSystem.CanPlaceDepositAt"/>,
    /// map-editor-devtools.md §3.10) is the caller's.
    /// </summary>
    public EntityId AddDeposit(RegistryEntry type, MapPos cell, bool full = true) =>
        Track(GridRect.Around(cell, 1), () =>
        {
            var d = resources.CreateDeposit(type, cell, full);
            // a type with a lifetime (a field: dp_setLifeTime) counts down from the largest one instead (EndlessLifetimes)
            if (EndlessLifetimes && d.TtlWithoutOwner > 0) d.TtlWithoutOwner = int.MaxValue;
            return d.Id;
        });

    /// <summary>
    /// A doodad through <c>System::AddDoodadAtFinePos</c> S 00544e00 (<see cref="DoodadSystem.Add"/>).
    /// </summary>
    public EntityId AddDoodad(RegistryEntry type, FinePos at) =>
        Track(GridRect.Around(HexGrid.NearestCell(at, Map.Width, Map.Height), 2), () =>
        {
            var d = doodads.Add(type, at);
            // a temporary doodad (a sign: dd_setLifeTime) counts down from the largest lifetime instead (EndlessLifetimes)
            if (EndlessLifetimes && d.Lifetime > 0) d.Lifetime = int.MaxValue;
            return d.Id;
        });

    /// <summary>
    /// Deposits and doodads whose type has a lifetime (<c>dp_setLifeTime</c>, <c>dd_setLifeTime</c>: the fields, the signs) get the
    /// largest one, <see cref="int.MaxValue"/> ticks, when <see cref="AddDeposit"/> and <see cref="AddDoodad"/> put them down
    /// (the maintainer's tester, issue #8: what the map's author places stays). The remaining lifetime is the count the map
    /// file carries for each (the deposit's <c>ttlWithoutOwner</c>, the temporary doodad's <c>lifetime</c>; map-format.md), so
    /// the original reads such a map too. Off in a world of its own; the map editor turns it on.
    /// </summary>
    public bool EndlessLifetimes { get; set; }

    /// <summary>
    /// An animal through <c>NResources::System::SpawnAnimal</c> S 00540f40 (<see cref="ResourceSystem.SpawnAnimal"/>).
    /// </summary>
    public EntityId AddAnimal(RegistryEntry type, MapPos cell) =>
        Track(GridRect.Around(cell, 1), () => resources.SpawnAnimal(type, cell, AddReason.Placed).Id);

    /// <summary>
    /// Takes an entity of a registered kind (<see cref="EditObjectKinds"/>) off the map; false when there is none or its kind is
    /// not registered.
    /// </summary>
    public bool Remove(EntityId id)
    {
        Require();
        if (!World.TryGet<IEntityView>(id, out var view) || EditObjectKinds.Of(view.Kind) is not { } kind) return false;
        return Track(GridRect.Around(view.Cell, 2), () =>
        {
            if (kind.Capture(World, id) is not { } token) return false;
            kind.Detach(World, token);
            return true;
        });
    }

    /// <summary>
    /// An edit of entities made through a system's own method (a harbour's constructor, a spawn point's): the cell values of
    /// <paramref name="cells"/> are kept, and the entities of the registered kinds there (<see cref="EditObjectKinds"/>) compared
    /// before and after, so the record holds what the method added and removed in them, side effects included.
    /// </summary>
    /// <param name="cells">every cell whose values or entities the method may change</param>
    /// <param name="edit">the method</param>
    public T Track<T>(GridRect cells, Func<T> edit)
    {
        var r = Require();
        cells = cells.Clamp(Map.Width, Map.Height);
        CaptureCells(cells);
        before.Clear();
        foreach (var kind in EditObjectKinds.All)
        {
            found.Clear();
            World.Query(kind.Kind, cells, found);
            foreach (var id in found)
                if (kind.Capture(World, id) is { } token) before.Add((kind, id, token));
        }
        var result = edit();
        // a kind's entities stand together in before, by their ids as the query gives them: both lists are walked side by side
        int next = 0;
        foreach (var kind in EditObjectKinds.All)
        {
            found.Clear();
            World.Query(kind.Kind, cells, found);
            int first = next;
            while (next < before.Count && before[next].Kind == kind) next++;
            for (int i = first; i < next; i++)
                if (found.BinarySearch(before[i].Id) < 0) r.Steps.Add(new EditRecord.ObjectStep(kind, before[i].Id, added: false, before[i].Token));
            int at = first;
            foreach (var id in found)
            {
                while (at < next && before[at].Id.CompareTo(id) < 0) at++;
                if (at == next || before[at].Id != id) r.Steps.Add(new EditRecord.ObjectStep(kind, id, added: true, null));
            }
        }
        before.Clear();
        return result;
    }

    /// <summary>
    /// Adds a change that undoes and redoes itself to the open edit, after it was made.
    /// </summary>
    public void Note(IEditChange change) => Require().Steps.Add(new EditRecord.ChangeStep(change));

    // ── Undo and redo ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Puts the world back as it was before the record's edit: its steps undone last first (an added entity taken off, a removed
    /// one put back, a noted change undone), then the heights and the cell values written as they were; the changes announced.
    /// The world must be as the edit left it (the records are undone in the reverse order they were made).
    /// </summary>
    public void Undo(EditRecord record)
    {
        if (open is not null) throw new InvalidOperationException($"an edit is open ({open.Name})");
        World.MapBatch.Begin();
        for (int i = record.Steps.Count - 1; i >= 0; i--) record.Steps[i].Undo(World);
        Write(record, after: false);
        World.MapBatch.End();
    }

    /// <summary>
    /// Makes the record's edit again after <see cref="Undo"/>: its steps redone in order, then the heights and the cell values
    /// written as the edit left them; the changes announced.
    /// </summary>
    public void Redo(EditRecord record)
    {
        if (open is not null) throw new InvalidOperationException($"an edit is open ({open.Name})");
        World.MapBatch.Begin();
        foreach (var s in record.Steps) s.Redo(World);
        Write(record, after: true);
        World.MapBatch.End();
    }

    // the record's heights and cell values, before or after, written and announced; the construction flags around recomputed
    void Write(EditRecord r, bool after)
    {
        var heights = after ? r.HeightAfter : r.HeightBefore;
        for (int i = 0; i < r.HeightIndex.Count; i++) Map.SetHeight(VertexOf(r.HeightIndex[i]), heights[i]);
        var cells = after ? r.CellAfter : r.CellBefore;
        for (int i = 0; i < r.CellIndex.Count; i++)
        {
            var c = CellOf(r.CellIndex[i]);
            var v = cells[i];
            Map.SetPattern(c, v.Pattern);
            // the border marks follow the players' land, which the steps gave back
            Map.SetGridState(c, v.GridState & ~GridBits.Border | Map.GridStateAt(c) & GridBits.Border);
            Map.SetResource(c, v.Resource);
        }
        if (!r.Vertices.IsEmpty) Map.HeightsChanged(r.Vertices);
        if (!r.Cells.IsEmpty)
        {
            World.Emit(new MapChanged(MapLayer.Patterns, r.Cells));
            World.Emit(new MapChanged(MapLayer.GroundResources, r.Cells));
            Map.RecomputeConstruction(r.Cells.Inflate(4).Clamp(Map.Width, Map.Height));
        }
    }

    // ── Before the map is saved ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What the original's editor recomputes before it saves (map-editor-devtools.md §3.9 steps 1 and 2, <c>Save</c> S 00609130):
    /// the water, shore and cliff bits of the whole map and its construction flags
    /// (<see cref="GridBitPasses.RefreshWaterAndCliffsAll"/>), then the continents. Inside an open edit, whose record keeps every
    /// cell's values (the continents are derived and not kept).
    /// </summary>
    public void RefreshForSave()
    {
        Require();
        CaptureCells(Map.All);
        Bits.RefreshWaterAndCliffsAll();
        Map.RebuildContinents();
    }

    // ── Keeping the values ───────────────────────────────────────────────────────────────────────────────────────────

    // the open edit, the deferred water and shore bits brought up to date first (every operation but SetHeight)
    EditRecord Require()
    {
        var r = OpenRecord();
        FlushWater();
        return r;
    }

    EditRecord OpenRecord() => open ?? throw new InvalidOperationException("no edit is open (MapEditing.Begin)");

    void CaptureHeight(FinePos v)
    {
        var r = OpenRecord();
        int index = v.Y * Map.VertexWidth + v.X;
        if (!r.HeightSeen.Add(index)) return;
        r.HeightIndex.Add(index);
        r.HeightBefore.Add(Map.Heights[index]);
        r.Vertices = r.Vertices.Union(new GridRect(v.X, v.Y, v.X, v.Y));
    }

    void CaptureCell(MapPos c)
    {
        var r = OpenRecord();
        int index = c.Y * Map.Width + c.X;
        if (!r.CellSeen.Add(index)) return;
        r.CellIndex.Add(index);
        r.CellBefore.Add(ValuesAt(c));
        r.Cells = r.Cells.Union(new GridRect(c.X, c.Y, c.X, c.Y));
    }

    void CaptureCells(GridRect rect)
    {
        rect = rect.Clamp(Map.Width, Map.Height);
        if (rect.IsEmpty) return;
        for (int y = rect.Y0; y <= rect.Y1; y++)
            for (int x = rect.X0; x <= rect.X1; x++) CaptureCell(new MapPos(x, y));
    }

    CellValues ValuesAt(MapPos c) => new(Map.PatternAt(c), Map.GridStateAt(c), Map.ResourceAt(c));

    MapPos CellOf(int index) => new(index % Map.Width, index / Map.Width);

    FinePos VertexOf(int index) => new(index % Map.VertexWidth, index / Map.VertexWidth);

    MapPos ClampCell(MapPos c) => new(Math.Clamp(c.X, 0, Map.Width - 1), Math.Clamp(c.Y, 0, Map.Height - 1));
}
