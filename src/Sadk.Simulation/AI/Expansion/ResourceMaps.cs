using Core.Game.AI.Save;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// <c>NAI::ResourceMapElement</c> (0x14; ai-player.md §2.2; <c>ctor_Init</c> S 0059c010): one resource of a resource cell. Source
/// kind 2 is a resource object (deposit) standing on a map cell, kind 1 the map's per-cell resource table; the area is the
/// continent of the map cell.
/// </summary>
public readonly record struct ResourceMapElement(int ResourceId, int SourceKind, int Amount, int AreaId);

/// <summary>
/// <c>NAI::ResourceMapElements</c> (ai-player.md §2.2): the element list of one resource cell, merged by resource, kind and area.
/// </summary>
public sealed class ResourceMapElements
{
    readonly List<ResourceMapElement> items = new();

    public IReadOnlyList<ResourceMapElement> Items => items;

    public void Clear() => items.Clear();

    /// <summary>
    /// <c>ResourceMapElements::Add</c> S 0059c910 (read 2026-10-16): the amount added to the entry of the same resource, kind and
    /// area, else the element appended.
    /// </summary>
    public void Add(ResourceMapElement e)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it.ResourceId == e.ResourceId && it.SourceKind == e.SourceKind && it.AreaId == e.AreaId)
            {
                items[i] = it with { Amount = it.Amount + e.Amount };
                return;
            }
        }
        items.Add(e);
    }

    /// <summary>
    /// <c>ResourceMapElements::GetTotalAmount</c> S 0059c330: the amounts of a resource over every kind and area.
    /// </summary>
    public int GetTotalAmount(int resourceId)
    {
        int total = 0;
        foreach (var e in items)
            if (e.ResourceId == resourceId) total += e.Amount;
        return total;
    }

    /// <summary>
    /// <c>ResourceMapElements::GetAmount(resource, area, kind)</c> S 0059c240 (read 2026-10-16): the amounts of the entries of the
    /// resource whose kind is <c>kind</c> (any kind for 0) and whose area is <c>area</c>; for kind 1 and the resource the original
    /// names by id (<c>fish</c> 0x4012e5a3; [known] S 0059c240: the literal test, carried as
    /// <see cref="GoodRulesDef.GroundResourceOnWater"/>, which <c>GoodRulesDef.AttachOriginalRules</c> attaches to exactly that id)
    /// an entry counts when the continent of its area (a water body) has <c>area</c> as a neighbour ([known]
    /// <c>NMap::Continent::HasNeighbour</c> S 00677120: membership of the id in the continent's neighbour list +0x20, filled by
    /// <c>AddNeighbour</c> S 00677420 from <c>FloodFillContinent</c> S 00678d70, i.e. the map's continent neighbour list); an area
    /// off the continent list does not count ([deviation: crash] S 0059c240: a fault in the original,
    /// <c>_invalid_parameter_noinfo</c>).
    /// </summary>
    public int GetAmount(ComputerPlayerSystem ai, int resourceId, int area, int kind)
    {
        int total = 0;
        bool onWater = kind == 1 && ai.Data.Good(resourceId) is { } g && GoodRulesDef.Of(g) is { GroundResourceOnWater: true };
        foreach (var e in items)
        {
            if (e.ResourceId != resourceId || (kind != 0 && kind != e.SourceKind)) continue;
            if (onWater)
            {
                var continents = ai.Map.Continents;
                if (e.AreaId >= 0 && e.AreaId < continents.Count && continents[e.AreaId].Neighbours.Contains(area)) total += e.Amount;
            }
            else if (e.AreaId == area) total += e.Amount;
        }
        return total;
    }

    /// <summary>
    /// <c>ResourceMapElements::Store</c> S 0059c1a0: the tag <c>AI ResourceMapElements</c> v0, the count, each element.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ResourceMapElements", 0);
        w.Count(items.Count);
        foreach (var e in items) SaveElement(w, e);
    }

    /// <summary>
    /// <c>ResourceMapElements::Load</c> S 0059c990: the list as saved (appended, not merged).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ResourceMapElements", 0);
        items.Clear();
        int n = r.Count(28);
        for (int i = 0; i < n; i++) items.Add(LoadElement(r));
    }

    /// <summary>
    /// <c>ResourceMapElement::Store</c> S 0059c040: the tag <c>AI ResourceMapElement</c> v0, resource, kind, amount, area.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal static void SaveElement(SaveWriter w, ResourceMapElement e)
    {
        w.Section("AI ResourceMapElement", 0);
        w.Int32(e.ResourceId);
        w.Int32(e.SourceKind);
        w.Int32(e.Amount);
        w.Int32(e.AreaId);
    }

    /// <summary>
    /// <c>ResourceMapElement::Load</c> S 0059c090.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal static ResourceMapElement LoadElement(SaveReader r)
    {
        r.Section("AI ResourceMapElement", 0);
        return new ResourceMapElement(r.Int32(), r.Int32(), r.Int32(), r.Int32());
    }
}

/// <summary>
/// <c>NAI::ResourceMap</c> (<c>NAI::System+0x84</c>; ai-player.md §2.2, §4): the shared 4 x 4 resource grid. Sized at the map's
/// load (<c>ResizeForMap</c> S 00588aa0: <c>(mapW + 3) / 4</c> x <c>(mapH + 3) / 4</c> cells, <c>cellsPerStep = max(1, cells /
/// 600)</c>, both scan cursors at 0, the block size <c>(w + 3) / 4</c> x <c>(h + 3) / 4</c> of <c>InitLowResSize</c> S 00587490)
/// and filled whole (<c>RebuildAll</c> S 00588330, x outer); then every AI tick <c>UpdateStep</c> S 00588300 rebuilds
/// <c>cellsPerStep</c> cells at the scan cursor (<c>AdvanceScanPosition</c> S 00587550: 4 x 4 cells block by block).
/// </summary>
public sealed class ResourceMap
{
    ResourceMapElements[] cells = Array.Empty<ResourceMapElements>();

    public bool Initialized { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>
    /// +0x24: the scan cursor (a resource cell) and +0x30 its block (a low-res resource cell, +0x40/+0x44 the block grid).
    /// </summary>
    public GridPos Scan { get; private set; }
    public GridPos ScanBlock { get; private set; }
    public int BlocksX { get; private set; }
    public int BlocksY { get; private set; }

    /// <summary>
    /// +0x48.
    /// </summary>
    public int CellsPerStep { get; private set; }

    public bool IsValid(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    /// <summary>
    /// <c>NAI_Grid_GetCellElements</c> S 00588d40 (row-major); the caller tests <see cref="IsValid"/>.
    /// </summary>
    public ResourceMapElements At(GridPos p) => cells[p.Y * Width + p.X];

    /// <summary>
    /// S 00588aa0 with S 00587490.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void ResizeForMap(int mapWidth, int mapHeight)
    {
        Width = (mapWidth + 3) / 4;
        Height = (mapHeight + 3) / 4;
        cells = Enumerable.Range(0, Width * Height).Select(_ => new ResourceMapElements()).ToArray();
        CellsPerStep = Math.Max(1, Width * Height / 600);
        Scan = new GridPos(0, 0);
        ScanBlock = new GridPos(0, 0);
        BlocksX = (Width + 3) / 4;
        BlocksY = (Height + 3) / 4;
        Initialized = true;
    }

    /// <summary>
    /// S 00588330: every cell, x outer, y inner.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void RebuildAll(ComputerPlayerSystem ai)
    {
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++) UpdateCell(ai, new GridPos(x, y));
    }

    /// <summary>
    /// S 00588300.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateStep(ComputerPlayerSystem ai)
    {
        for (int i = 0; i < CellsPerStep; i++)
        {
            UpdateCell(ai, Scan);
            AdvanceScanPosition();
        }
    }

    /// <summary>
    /// S 00587550: x + 1 inside the block, then the next row of the block; past the block the next block (x fastest,
    /// wrapping to block (0, 0)) from its first cell; repeated while the cursor lies off the grid.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void AdvanceScanPosition()
    {
        int x = Scan.X, y = Scan.Y, bx = ScanBlock.X, by = ScanBlock.Y;
        do
        {
            int originX = bx * 4, originY = by * 4;
            x++;
            if (x == originX + 4)
            {
                y++;
                x = originX;
            }
            if (originY + 4 <= y)
            {
                bx++;
                if (bx == BlocksX)
                {
                    by++;
                    bx = 0;
                }
                if (BlocksY <= by) by = 0;
                x = bx * 4;
                y = by * 4;
            }
        }
        while (x < 0 || Width <= x || y < 0 || Height <= y);
        Scan = new GridPos(x, y);
        ScanBlock = new GridPos(bx, by);
    }

    /// <summary>
    /// <c>NAI::ResourceMap::UpdateCell</c> S 00587e90 (read 2026-10-16): the cell's list cleared; for every map cell of the 4 x 4
    /// block on the map (x outer, y inner): a resource object on the cell (object layer 3, <c>NResources::System::GetResourceAt</c>
    /// S 0053ec20) gives kind 2 with the good of its deposit type and the number of stages of its deposit chain
    /// (<c>Properties_DepositProperty_CountChainStages</c> S 00532480: 1 + the <c>nextDeposit</c> links); without one the map's
    /// resource table gives kind 1 (amount 1000 stored as 7), skipping a cell without a resource and the goods the original
    /// skips by id ([known] S 00587e90: the literal <c>water</c> 0xa9676263, carried as
    /// <see cref="GoodRulesDef.FoundOnBuildableGround"/>, attached to exactly that id: the resource a scholar finds on any buildable
    /// ground is no located resource). Each element carries the continent of its cell.
    /// <para>
    /// A deposit type without a good gives resource −1 (the original reads the id of a null property and would fault). A
    /// cyclic deposit chain, an endless loop in the original, is cut after 1000 links.
    /// </para>
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateCell(ComputerPlayerSystem ai, GridPos pos)
    {
        var list = At(pos);
        list.Clear();
        var map = ai.Map;
        ai.World.TryGetSystem<ResourceSystem>(out var resources);
        int x0 = pos.X * 4, y0 = pos.Y * 4;
        for (int x = x0; x < x0 + 4; x++)
            for (int y = y0; y < y0 + 4; y++)
            {
                var c = new MapPos(x, y);
                if (!map.InMap(c)) continue;
                int area = map.ContinentAt(c);
                if (resources?.DepositAt(c) is { } deposit)
                {
                    var def = deposit.Definition;
                    int good = AiData.IdOf(def?.Good);
                    list.Add(new ResourceMapElement(good, 2, ChainStages(def), area));
                    continue;
                }
                var r = map.ResourceAt(c);
                if (r.Type == -1 || IsUnlocatedResource(ai, r.Type)) continue;
                list.Add(new ResourceMapElement(r.Type, 1, r.Amount == 1000 ? 7 : r.Amount, area));
            }
    }

    static int ChainStages(DepositDef? d)
    {
        int stages = 1;
        var next = d?.NextDeposit;
        for (int guard = 0; next is { IsResolved: true } && guard < 1000; guard++)
        {
            stages++;
            next = (next.Entry!.Definition as DepositDef)?.NextDeposit;
        }
        return stages;
    }

    static bool IsUnlocatedResource(ComputerPlayerSystem ai, int good) =>
        ai.Data.Good(good) is { } g && GoodRulesDef.Of(g) is { FoundOnBuildableGround: true };

    /// <summary>
    /// <c>NAI::ResourceMap::HasKind1ResourceInRadius(pos, radius)</c> S 00587600: any map-table element (kind 1) in the square
    /// of ±<c>radius</c> resource cells around <c>pos</c> (x outer) whose resource is not the one the original excludes by id
    /// ([known] S 00587600: the literal <c>fish</c> 0x4012e5a3, carried as <see cref="GoodRulesDef.GroundResourceOnWater"/>,
    /// attached to exactly that id: a ground resource on water does not count for a site on land).
    /// </summary>
    public bool HasKind1ResourceInRadius(ComputerPlayerSystem ai, GridPos pos, int radius)
    {
        for (int x = pos.X - radius; x <= pos.X + radius; x++)
            for (int y = pos.Y - radius; y <= pos.Y + radius; y++)
            {
                var p = new GridPos(x, y);
                if (!IsValid(p)) continue;
                foreach (var e in At(p).Items)
                    if (e.SourceKind == 1 && !(ai.Data.Good(e.ResourceId) is { } g && GoodRulesDef.Of(g) is { GroundResourceOnWater: true }))
                        return true;
            }
        return false;
    }

    /// <summary>
    /// <c>NAI::ResourceMap::Store</c> S 00587750: the tag <c>Ai ResourceMap</c> v1; initialized; width; height; every cell's list
    /// (no count); the scan position; the block position; <c>cellsPerStep</c>.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ResourceMap", 1);
        w.Bool(Initialized);
        w.Int32(Width);
        w.Int32(Height);
        foreach (var c in cells) c.Save(w);
        AiSave.Grid(w, Scan);
        AiSave.Grid(w, ScanBlock);
        w.Int32(CellsPerStep);
    }

    /// <summary>
    /// <c>NAI::ResourceMap::Load</c> S 00588b70: the cells resized to width × height; version 0 holds one element per cell, added
    /// (<see cref="ResourceMapElements.Add"/>) when its resource is not −1; from version 1 each cell's list; then the two scan
    /// positions, <c>cellsPerStep</c> and the block grid recomputed (<c>InitLowResSize</c> S 00587490).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("Ai ResourceMap", 0, 1);
        Initialized = r.Bool();
        Width = r.Int32();
        Height = r.Int32();
        cells = Enumerable.Range(0, Math.Max(0, Width * Height)).Select(_ => new ResourceMapElements()).ToArray();
        foreach (var c in cells)
        {
            if (v == 0)
            {
                var e = ResourceMapElements.LoadElement(r);
                if (e.ResourceId != -1) c.Add(e);
            }
            else c.Load(r);
        }
        Scan = AiSave.Grid(r);
        ScanBlock = AiSave.Grid(r);
        CellsPerStep = r.Int32();
        BlocksX = (Width + 3) / 4;
        BlocksY = (Height + 3) / 4;
    }
}

/// <summary>
/// <c>NAI::LowResResourceMap</c> (<c>NAI::System+0x88</c>; ai-player.md §2.2): the merged sums of 4 x 4 resource cells (16 x 16
/// map cells). <c>ResizeForMap</c> S 00589220: <c>(resW + 3) / 4</c> x <c>(resH + 3) / 4</c>, cursor at 0; <c>RebuildAll</c>
/// S 005890c0 (x outer); <c>UpdateStep</c> S 00589080: one cell at the cursor, row-major, wrapping.
/// </summary>
public sealed class LowResResourceMap
{
    ResourceMapElements[] cells = Array.Empty<ResourceMapElements>();

    public bool Initialized { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>
    /// +0x24: the update cursor.
    /// </summary>
    public GridPos Cursor { get; private set; }

    public bool IsValid(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    public ResourceMapElements At(GridPos p) => cells[p.Y * Width + p.X];

    internal void ResizeForMap(ResourceMap parent)
    {
        Width = (parent.Width + 3) / 4;
        Height = (parent.Height + 3) / 4;
        cells = Enumerable.Range(0, Width * Height).Select(_ => new ResourceMapElements()).ToArray();
        Cursor = new GridPos(0, 0);
        Initialized = true;
    }

    internal void RebuildAll(ResourceMap parent)
    {
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++) UpdateCell(parent, new GridPos(x, y));
    }

    /// <summary>
    /// S 00589080.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateStep(ResourceMap parent)
    {
        UpdateCell(parent, Cursor);
        int x = Cursor.X + 1, y = Cursor.Y;
        if (x == Width)
        {
            y++;
            x = 0;
        }
        if (Height <= y) y = 0;
        Cursor = new GridPos(x, y);
    }

    /// <summary>
    /// <c>NAI::LowResResourceMap::UpdateCell</c> S 00588ea0: the list cleared, then every element of the 4 x 4 resource cells
    /// (x outer, y inner, valid cells only) merged into it in list order (<see cref="ResourceMapElements.Add"/>).
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateCell(ResourceMap parent, GridPos pos)
    {
        var list = At(pos);
        list.Clear();
        for (int x = pos.X * 4; x < pos.X * 4 + 4; x++)
            for (int y = pos.Y * 4; y < pos.Y * 4 + 4; y++)
            {
                var r = new GridPos(x, y);
                if (!parent.IsValid(r)) continue;
                var items = parent.At(r).Items;             // by index: an interface's enumerator is an allocation
                for (int i = 0; i < items.Count; i++) list.Add(items[i]);
            }
    }

    /// <summary>
    /// <c>NAI::LowResResourceMap::Store</c> S 00588d90: the tag <c>Ai LowResResourceMap</c> v0; initialized; width; height; every
    /// cell's list; the cursor.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai LowResResourceMap", 0);
        w.Bool(Initialized);
        w.Int32(Width);
        w.Int32(Height);
        foreach (var c in cells) c.Save(w);
        AiSave.Grid(w, Cursor);
    }

    /// <summary>
    /// <c>NAI::LowResResourceMap::Load</c> S 005892c0, the mirror of <see cref="Save"/>.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai LowResResourceMap", 0);
        Initialized = r.Bool();
        Width = r.Int32();
        Height = r.Int32();
        cells = Enumerable.Range(0, Math.Max(0, Width * Height)).Select(_ => new ResourceMapElements()).ToArray();
        foreach (var c in cells) c.Load(r);
        Cursor = AiSave.Grid(r);
    }
}
