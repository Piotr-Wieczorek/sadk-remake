using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// A copied part of the map (docs/remake/map-editor.md §4.3, Copy; the original's copy buffer, map-editor-devtools.md §3.7): the
/// vertices of a hexagon on the detailed grid with their heights and the doodad standing exactly there, and the cells under them
/// with their pattern, deposit, first animal, ground resource, ambient sound and animal cave; every place as its offset from the
/// copy's centre (a cell's sample vertex). A copy is put down anywhere (Copy mode); a kept copy has a name and lives in the user folder.
/// <para>
/// The original keeps one record per vertex with the objects of the cell holding it (<c>CopyPasteCell</c>, filled by
/// <c>MapCellInfo_Query</c> S 006011b0), about sixteen records per cell. The remake keeps each cell once, by its sample vertex's
/// offset, so a turned-over copy lands every cell on one cell (the original's per-vertex records land a cell's objects on two
/// cells when flipped in y, where a vertex row of one cell falls into the row of another).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class MapCopy
{
    /// <summary>
    /// The copy's name when it is kept, or empty.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// The copied vertices: offset from the centre, height, and the doodad type at exactly that vertex (null: none).
    /// </summary>
    public List<CopyVertex> Vertices { get; } = new();

    /// <summary>
    /// The copied cells: their sample vertex's offset from the centre, pattern, deposit type, first animal's type, ground
    /// resource, ambient sound and animal cave (null where the cell had none).
    /// </summary>
    public List<CopyCell> Cells { get; } = new();

    /// <summary>
    /// The radius the copy was taken with, in vertex steps.
    /// </summary>
    public int Radius { get; set; }

    /// <summary>
    /// The lowest copied height, the base that Add and Subtract count from.
    /// </summary>
    public int BaseHeight => Vertices.Count == 0 ? 0 : Vertices.Min(v => v.Height);

    /// <summary>
    /// What the copy holds, by layer and type, each with how often it is there (cells; vertices for the doodads), in the layers'
    /// order and by key within a layer: the rows of the tool panel's "What is copied" (<see cref="PasteOptionsPanel"/>). A type
    /// the registry no longer has is left out, as the paste skips it.
    /// </summary>
    public List<CopyContent> Contents(Sadk.Engine.Registry.Registry? registry)
    {
        var counts = new Dictionary<(PasteLayer Layer, RegistryEntry Entry), int>();
        void Count(PasteLayer layer, string kind, string? key)
        {
            if (key is null || registry is null || !registry.TryGet(kind, key, out var e)) return;
            counts[(layer, e)] = counts.GetValueOrDefault((layer, e)) + 1;
        }
        void CountId(PasteLayer layer, string kind, int id)
        {
            // none is −1; a mod's entry may have any other id, negative ones too (its key's hash)
            if (id == -1 || registry is null || !registry.TryGetById(kind, id, out var e)) return;
            counts[(layer, e)] = counts.GetValueOrDefault((layer, e)) + 1;
        }
        foreach (var c in Cells)
        {
            CountId(PasteLayer.Patterns, BaseKinds.Pattern, c.Pattern);
            Count(PasteLayer.Deposits, BaseKinds.Deposit, c.Deposit);
            Count(PasteLayer.Animals, BaseKinds.Animal, c.Animal);
            if (c.Resource is { } r) CountId(PasteLayer.Resources, BaseKinds.Good, r.Type);
            Count(PasteLayer.Ambients, BaseKinds.Sound, c.Ambient);
            Count(PasteLayer.Caves, BaseKinds.SpawnPointType, c.Cave);
        }
        foreach (var v in Vertices)
        {
            if (v.Doodad is not { } key || registry is null || !registry.TryGet(BaseKinds.Doodad, key, out var d)) continue;
            var layer = d.Definition is DoodadDef { Blocking: true } ? PasteLayer.BlockingDoodads : PasteLayer.Doodads;
            counts[(layer, d)] = counts.GetValueOrDefault((layer, d)) + 1;
        }
        foreach (var p in Placed) Count(p.Layer, KindOf(p.Layer), p.Key);
        return counts.Select(kv => new CopyContent(kv.Key.Layer, kv.Key.Entry, kv.Value))
            .OrderBy(c => c.Layer).ThenBy(c => c.Entry.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The capture (<c>nMenu::Debug::Update</c> S 00609130, the copy branch, with <c>MapCellInfo_Query</c> S 006011b0): every
    /// vertex of the hex disc of <paramref name="radius"/> around <paramref name="centre"/> (a cell's sample vertex) that lies in
    /// the vertex grid and that the tools reach (<see cref="IEditorReach"/>), with its height and the doodad at exactly it; and
    /// every cell holding one of them (<c>MapPos::SetFromFinePos</c>), once, with its pattern, its deposit, its first animal, its
    /// ground resource, its ambient sound (the first on the cell, <c>NLogic::Ambients::FindAt</c>) and its animal cave (the
    /// remake's: the original's record keeps no spawn point). The buildings (by their anchor), ships and chests on the cells are
    /// copied too (<see cref="Placed"/>), and with <paramref name="cliffs"/> the drawn cliffs between the copied cells
    /// (<see cref="Edges"/>).
    /// </summary>
    public static MapCopy Capture(World world, IEditorReach reach, FinePos centre, int radius, CliffMarks? cliffs = null) =>
        Capture(world, centre, reach.Vertices(centre, radius), radius, cellsBySample: false, cliffs);

    /// <summary>
    /// The capture of a set of cells (Copy's "Copy the selection", the maintainer, 2026-12-10): every vertex whose cell is one
    /// of them, around <paramref name="centre"/> (the clicked cell's sample vertex), so the copy keeps the cells' places relative
    /// to the click; its radius is the farthest vertex's distance. With <paramref name="cliffs"/> the drawn cliffs between them.
    /// </summary>
    public static MapCopy CaptureCells(World world, FinePos centre, IEnumerable<MapPos> cells, CliffMarks? cliffs = null)
    {
        var map = world.System<MapSystem>();
        var set = cells.ToHashSet();
        if (set.Count == 0) return new MapCopy();
        // the vertices around the cells' sample vertices, kept when their cell is one of the cells
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var c in set)
        {
            var s = c.SampleVertex;
            x0 = Math.Min(x0, s.X); y0 = Math.Min(y0, s.Y); x1 = Math.Max(x1, s.X); y1 = Math.Max(y1, s.Y);
        }
        var vertices = new List<FinePos>();
        int radius = 0;
        for (int y = y0 - 4; y <= y1 + 4; y++)
            for (int x = x0 - 4; x <= x1 + 4; x++)
            {
                var v = new FinePos(x, y);
                if (!map.InVertexGrid(v) || !set.Contains(HexGrid.CellOfVertex(v))) continue;
                vertices.Add(v);
                radius = Math.Max(radius, HexGrid.Distance(v, centre));
            }
        return Capture(world, centre, vertices, radius, cellsBySample: false, cliffs);
    }

    /// <summary>
    /// The capture of <see cref="Capture(World, IEditorReach, FinePos, int, CliffMarks)"/> over any set of vertices around a centre (a cell's
    /// sample vertex): with <paramref name="cellsBySample"/> a cell is copied only when its sample vertex is among them, so the
    /// copies of a region that tiles the map around the centre (Rotate's triangles, <see cref="MapTurn"/>) never share a cell. With
    /// <paramref name="cliffs"/> the drawn cliffs between the copied cells (<see cref="Edges"/>).
    /// </summary>
    public static MapCopy Capture(World world, FinePos centre, IEnumerable<FinePos> vertices, int radius, bool cellsBySample,
        CliffMarks? cliffs = null)
    {
        var read = new Reader(world);
        var map = read.Map;
        var copy = new MapCopy { Radius = radius };
        var seen = new HashSet<MapPos>();
        var all = vertices as IReadOnlyCollection<FinePos> ?? vertices.ToList();
        var set = cellsBySample ? all.ToHashSet() : null;
        foreach (var v in all)
        {
            if (!map.InVertexGrid(v)) continue;
            copy.Vertices.Add(read.Vertex(v, v.X - centre.X, v.Y - centre.Y));
            var cell = HexGrid.CellOfVertex(v);
            if (!map.InMap(cell) || (set is not null && !set.Contains(cell.SampleVertex)) || !seen.Add(cell)) continue;
            var sv = cell.SampleVertex;
            copy.Cells.Add(read.Cell(cell, sv.X - centre.X, sv.Y - centre.Y));
        }
        copy.CapturePlaced(world, seen.ToLookup(c => c, c => (c.SampleVertex.X - centre.X, c.SampleVertex.Y - centre.Y)));
        copy.CaptureCliffs(cliffs, seen.Select(c => (c, (c.SampleVertex.X - centre.X, c.SampleVertex.Y - centre.Y))));
        return copy;
    }

    /// <summary>
    /// A copy read from other places than it is kept at (Mirror, docs/remake/map-editor.md §3.4: a part of the map mirrored, turned
    /// or resampled): each vertex pair's target keeps the source's height and doodad, each cell pair's target sample vertex the
    /// source cell's values, read as <see cref="Capture(World, FinePos, IEnumerable{FinePos}, int, bool, CliffMarks)"/> reads them; the places
    /// are absolute (offsets from the vertex (0, 0)), so <see cref="PasteMapped"/> with no centre puts it down where the targets
    /// are. A source outside the map is skipped. With <paramref name="cliffs"/>, two neighbouring targets take the drawn cliff between
    /// their sources when those are neighbours too (<see cref="Edges"/>).
    /// </summary>
    public static MapCopy CapturePairs(World world, IEnumerable<(FinePos Target, FinePos Source)> vertices,
        IEnumerable<(MapPos Target, MapPos Source)> cells, CliffMarks? cliffs = null)
    {
        var read = new Reader(world);
        var copy = new MapCopy();
        var pairs = cells as IReadOnlyCollection<(MapPos Target, MapPos Source)> ?? cells.ToList();
        foreach (var (t, s) in vertices)
            if (read.Map.InVertexGrid(s)) copy.Vertices.Add(read.Vertex(s, t.X, t.Y));
        foreach (var (t, s) in pairs)
        {
            if (!read.Map.InMap(s)) continue;
            var sv = t.SampleVertex;
            copy.Cells.Add(read.Cell(s, sv.X, sv.Y));
        }
        copy.CapturePlaced(world, pairs.ToLookup(p => p.Source, p => (p.Target.SampleVertex.X, p.Target.SampleVertex.Y)));
        copy.CapturePairCliffs(cliffs, pairs.Where(p => read.Map.InMap(p.Source)));
        return copy;
    }

    // what a capture reads of a vertex and a cell (MapCellInfo_Query S 006011b0, the remake's resource and cave added), kept at
    // the offset given
    sealed class Reader(World world)
    {
        public readonly MapSystem Map = world.System<MapSystem>();
        readonly ResourceSystem resources = world.System<ResourceSystem>();
        readonly DoodadSystem doodads = world.System<DoodadSystem>();
        readonly AmbientSystem ambients = world.System<AmbientSystem>();
        readonly SpawnPointSystem spawns = world.System<SpawnPointSystem>();
        readonly Sadk.Engine.Registry.Registry? registry = world.Registry;

        public CopyVertex Vertex(FinePos v, int x, int y) =>
            doodads.FindAt(v) is { } d ? new(x, y, Map.HeightAt(v), d.Type?.Key, d.Direction) : new(x, y, Map.HeightAt(v), null);

        public CopyCell Cell(MapPos cell, int x, int y)
        {
            var res = Map.ResourceAt(cell);
            int ambient = ambients.FindAt(cell);
            string? sound = ambient >= 0 && registry is not null
                && registry.TryGetById(BaseKinds.Sound, ambients.Ambients[ambient].Sound, out var se) ? se.Key : null;
            var spawn = spawns.FindSpawnAt(cell) is { Type.Definition: SpawnPointTypeDef { Type: SpawnType.Animal } } s ? s : null;
            var deposit = resources.DepositAt(cell);
            var animal = resources.AnimalsAt(cell) is { Count: > 0 } a ? a[0] : null;
            return new CopyCell(x, y, Map.PatternAt(cell), deposit?.Type?.Key, animal?.Type?.Key, res.Type != -1 ? res : null, sound,
                spawn?.Type?.Key)
            {
                DepositDirection = deposit?.Direction, AnimalDirection = animal?.Direction, CaveDirection = spawn?.Direction,
            };
        }
    }

    /// <summary>
    /// An offset of the copy turned over (<see cref="PasteOptions.FlipX"/>, <see cref="PasteOptions.FlipY"/>) on the grid's lattice:
    /// from top to bottom the row is negated; from left to right the place is mirrored through the centre's column, which on a row
    /// offset by half a step (an odd row of vertices) is one vertex further left.
    /// <para>
    /// [original-bug] S 00601300: the original negates the column alone (<c>invertX</c>), so its vertices on odd rows land half a
    /// step beside their mirror place and a copied hill turned over comes out sheared.
    /// </para>
    /// </summary>
    public static (int X, int Y) Turned(int x, int y, PasteOptions o) =>
        (o.FlipX ? -x - (y & 1) : x, o.FlipY ? -y : y);

    /// <summary>
    /// The copy put down with its centre on a cell (<c>nMenu::Debug::PasteCopyBuffer</c> S 00602780 with <c>MapEditor_PasteCell</c>
    /// S 00601300, read 2026-12-10), through the editor's set-up mode so it is one undo step: only what the tools reach from the
    /// centre within the copy's radius (<see cref="IEditorReach"/>), turned over as the options say (<see cref="Turned"/>).
    /// <list type="number">
    /// <item>The heights (unless <see cref="HeightPaste.Off"/>), each vertex in the vertex grid: as copied, or the copy's relief
    /// (its height above its lowest vertex, <see cref="BaseHeight"/>) added to or taken from the ground there; the original adds
    /// or takes the copied heights themselves (S 00601300, <c>heightMode</c> 2 and 3), which lifts a copy of high ground by its
    /// whole height above zero: the remake keeps "a hill on a slope stays a hill" (map-editor.md §4.3).</item>
    /// <item>Each cell in the map: its pattern; its deposit where the cell has none and the deposit may stand there
    /// (<c>GameQuery::CanPlaceDepositAt</c> S 0052eb10); its first animal where the cell has none and is walkable
    /// (<c>Map_IsCellWalkable</c> S 0052df20); its ground resource where the cell can hold it (<c>CanHoldResourceAtCell</c>
    /// S 00674210, the remake's); its ambient sound where the cell has none (<c>useAmbient</c>: <c>NLogic::Ambients::FindAt</c>
    /// S 00536590, <c>Ambients::Add</c> S 00536f40); its animal cave where a spawn point may stand (the remake's, the spawn-point
    /// tool's rule <c>Map_IsCellFreeForSpawn</c> S 0052e4e0).</item>
    /// <item>The doodads, each at its vertex where no doodad stands exactly there (<c>FindDoodadAtFinePos</c>).</item>
    /// </list>
    /// The original handles one vertex record at a time (its height, its cell's objects, its doodad); the remake puts down all
    /// heights first, then the cells, then the doodads. An entry the registry no longer has is skipped, and so is a type the options
    /// leave out (<see cref="PasteOptions.Skipped"/>, the remake's). The buildings, ships and chests (<see cref="Placed"/>) go
    /// down between the patterns and the other objects, as <paramref name="placed"/> says; with <paramref name="cliffs"/> and
    /// <see cref="PasteOptions.Cliffs"/> the drawn cliffs last (<see cref="Edges"/>). Returns how many things were put down.
    /// </summary>
    public int Paste(MapEditing edit, IEditorReach reach, MapPos at, PasteOptions o, PlacedPaste? placed = null, CliffMarks? cliffs = null)
    {
        var reached = reach.Vertices(at.SampleVertex, Radius).ToHashSet();
        return Put(edit, at.SampleVertex, o, (x, y) => Turned(x, y, o), reached.Contains, placed, null, cliffs);
    }

    /// <summary>
    /// The copy put down as <see cref="Paste"/> does, turned about <paramref name="centre"/> (a cell's sample vertex) by
    /// <paramref name="sixths"/> times 60° on the lattice (<see cref="MapTurn.Rotated"/>; Rotate), everywhere in the map: what
    /// would land outside it is cut off. The flips of the options are not used.
    /// </summary>
    public int PasteTurned(MapEditing edit, FinePos centre, PasteOptions o, int sixths, PlacedPaste? placed = null, CliffMarks? cliffs = null) =>
        Put(edit, centre, o, (x, y) => MapTurn.Rotated(x, y, sixths), _ => true, placed, null, cliffs);

    /// <summary>
    /// The copy put down as <see cref="Paste"/> does through any map of the lattice (Mirror, docs/remake/map-editor.md §3.4): each
    /// place's offset from <paramref name="centre"/> moved by <paramref name="place"/> (null: kept), everywhere in the map, what would
    /// land outside it cut off. The flips of the options are not used. Returns how many things were put down.
    /// </summary>
    /// <param name="edit">the world in set-up mode, with an edit open</param>
    /// <param name="centre">the vertex the copy's offsets count from</param>
    /// <param name="o">what is put down</param>
    /// <param name="place">where an offset goes; null: it stays</param>
    /// <param name="placed">whose the copy's buildings and ships become, and what found no place</param>
    /// <param name="turn">how the objects' directions turn; null: as <paramref name="place"/> turns the places (a copy whose places
    /// were moved before, <see cref="CapturePairs"/>, says it)</param>
    /// <param name="cliffs">the drawn cliffs the copy's go into (<see cref="PasteOptions.Cliffs"/>), or null to leave them</param>
    public int PasteMapped(MapEditing edit, FinePos centre, PasteOptions o, Func<int, int, (int X, int Y)>? place = null,
        PlacedPaste? placed = null, DirectionTurn? turn = null, CliffMarks? cliffs = null) =>
        Put(edit, centre, o, place ?? ((x, y) => (x, y)), _ => true, placed, turn, cliffs);

    int Put(MapEditing edit, FinePos centre, PasteOptions o, Func<int, int, (int X, int Y)> place, Func<FinePos, bool> isReached,
        PlacedPaste? placed, DirectionTurn? turned = null, CliffMarks? cliffs = null)
    {
        var turn = turned ?? DirectionTurn.Of(place);
        var world = edit.World;
        var map = edit.Map;
        var registry = world.Registry;
        var resources = world.System<ResourceSystem>();
        var doodads = world.System<DoodadSystem>();
        int done = 0;
        // a type of a layer the options take (PasteOptions.Skipped); a type the registry does not know is not put down anyway
        bool TakesId(string kind, int id) => registry is null || !registry.TryGetById(kind, id, out var e) || o.Takes(e);
        FinePos Target(int x, int y)
        {
            var (tx, ty) = place(x, y);
            return new FinePos(centre.X + tx, centre.Y + ty);
        }
        if (o.Height != HeightPaste.Off)
        {
            // the heights' water and shore bits once, before the cells read them (MapEditing.DeferWater)
            using var water = edit.DeferWater();
            int lowest = BaseHeight;
            foreach (var v in Vertices)
            {
                var t = Target(v.X, v.Y);
                if (!map.InVertexGrid(t) || !isReached(t)) continue;
                int h = o.Height switch
                {
                    HeightPaste.Add => map.HeightAt(t) + (v.Height - lowest),
                    HeightPaste.Subtract => map.HeightAt(t) - (v.Height - lowest),
                    _ => v.Height,
                };
                edit.SetHeight(t, h);
                done++;
            }
        }
        // [original-bug] S 00602780: the original pastes every cell (its height, then its objects, MapEditor_PasteCell S 00601300)
        // and flushes the elevation (MapModifier_FlushDirtyRects) after the last, so a deposit is tested against the cliff
        // markers of the ground before the paste; the remake brings them up to date for the new heights first (MapEditing.Show,
        // the same undo step), so each object is tested against the ground it lands on
        if (o.Height != HeightPaste.Off && done > 0) edit.Show();
        // a cell is put down when one of its copied vertices lands where the tools reach, as the original's records carry their
        // cell's objects with each vertex (a cell at the disc's rim keeps its sample vertex outside it)
        var cells = new HashSet<MapPos>();
        var vertices = new List<FinePos>();
        foreach (var v in Vertices)
        {
            var t = Target(v.X, v.Y);
            if (!map.InVertexGrid(t) || !isReached(t)) continue;
            cells.Add(HexGrid.CellOfVertex(t));
            vertices.Add(t);
        }
        // the cells the copy brings there; a vertex at its rim may lie in a cell of the ground beside it, or past the map's last row
        var brought = new List<(CopyCell From, MapPos Cell)>();
        foreach (var c in Cells)
        {
            var cell = HexGrid.CellOfVertex(Target(c.X, c.Y));
            if (map.InMap(cell) && cells.Contains(cell)) brought.Add((c, cell));
        }
        if (o.Replace) done += Clear(edit, o, brought.Select(b => b.Cell).ToList(), vertices);
        foreach (var (c, cell) in brought)
            if (o.Patterns && c.Pattern != -1 && map.PatternAt(cell) != c.Pattern && TakesId(BaseKinds.Pattern, c.Pattern))
            {
                edit.SetPattern(cell, c.Pattern);
                done++;
            }
        // on the new ground, and before the deposits, which keep clear of them
        done += PutPlaced(edit, o, placed ?? new PlacedPaste(), Target, cells);
        foreach (var (c, cell) in brought)
        {
            if (o.Deposits && c.Deposit is { } dk && registry is not null && registry.TryGet(BaseKinds.Deposit, dk, out var deposit)
                && o.Takes(deposit) && resources.DepositAt(cell) is null && edit.CanPlaceDeposit(cell, deposit))
            {
                edit.Turn(edit.AddDeposit(deposit, cell), turn.Of(c.DepositDirection));
                done++;
            }
            if (o.Animals && c.Animal is { } ak && registry is not null && registry.TryGet(BaseKinds.Animal, ak, out var animal)
                && o.Takes(animal) && resources.AnimalsAt(cell).Count == 0 && map.Grid.IsWalkable(MapGrid.Of(cell)))
            {
                edit.Turn(edit.AddAnimal(animal, cell), turn.Of(c.AnimalDirection));
                done++;
            }
            if (o.Resources && c.Resource is { } r && map.ResourceAt(cell) != r && TakesId(BaseKinds.Good, r.Type)
                && map.CanHoldResourceAt(cell, r.Type))
            {
                edit.SetResource(cell, r);
                done++;
            }
            if (o.Ambients && c.Ambient is { } sk && registry is not null && registry.TryGet(BaseKinds.Sound, sk, out var sound)
                && o.Takes(sound) && edit.CanPlaceAmbient(cell))
            {
                edit.AddAmbient(sound.Id, cell);
                done++;
            }
            if (o.Caves && c.Cave is { } ck && registry is not null && registry.TryGet(BaseKinds.SpawnPointType, ck, out var cave)
                && o.Takes(cave) && edit.CanPlaceSpawn(cell) && edit.AddSpawn(cave, cell) is { IsValid: true } made)
            {
                edit.Turn(made, turn.Of(c.CaveDirection));
                done++;
            }
        }
        if (o.Doodads || o.BlockingDoodads)
            foreach (var v in Vertices)
            {
                if (v.Doodad is not { } key || registry is null || !registry.TryGet(BaseKinds.Doodad, key, out var doodad)) continue;
                bool blocking = doodad.Definition is DoodadDef { Blocking: true };
                if ((blocking ? !o.BlockingDoodads : !o.Doodads) || !o.Takes(doodad)) continue;
                var t = Target(v.X, v.Y);
                if (!map.InVertexGrid(t) || !isReached(t) || doodads.FindAt(t) is not null) continue;
                edit.Turn(edit.AddDoodad(doodad, t), turn.Of(v.Direction));
                done++;
            }
        if (o.Cliffs && cliffs is not null) done += PutCliffs(edit, cliffs, o.Replace, Target, cells);
        return done;
    }

    // Replace what is there (PasteOptions.Replace): the target's objects of the layers put down and of the types taken, away from
    // the cells and vertices the copy brings, never from the ground beside it
    static int Clear(MapEditing edit, PasteOptions o, IReadOnlyCollection<MapPos> cells, IEnumerable<FinePos> vertices)
    {
        var map = edit.Map;
        var world = edit.World;
        var registry = world.Registry;
        var ambients = world.System<AmbientSystem>();
        int done = 0;
        bool Taken(RegistryEntry? type) => type is null || o.Takes(type);
        foreach (var cell in cells)
        {
            if (o.Deposits && edit.DepositAt(cell) is { } d && Taken(d.Type) && edit.Remove(d.Id)) done++;
            if (o.Animals)
                while (edit.AnimalAt(cell) is { } a && Taken(a.Type) && edit.Remove(a.Id)) done++;
            if (o.Resources && map.ResourceAt(cell) is { Type: not -1 } r
                && (registry is null || !registry.TryGetById(BaseKinds.Good, r.Type, out var good) || o.Takes(good)))
            {
                edit.SetResource(cell, CellResource.None);
                done++;
            }
            if (o.Ambients && ambients.FindAt(cell) is >= 0 and var i
                && (registry is null || !registry.TryGetById(BaseKinds.Sound, ambients.Ambients[i].Sound, out var sound) || o.Takes(sound))
                && edit.RemoveAmbientAt(cell))
                done++;
            if (o.Caves && edit.SpawnAt(cell) is { Type: { Definition: SpawnPointTypeDef { Type: SpawnType.Animal } } cave } s
                && o.Takes(cave) && edit.Remove(s.Id))
                done++;
        }
        if (o.Doodads || o.BlockingDoodads)
            foreach (var v in vertices)
                if (edit.DoodadAt(v) is { } dd && (dd.Type?.Definition is DoodadDef { Blocking: true } ? o.BlockingDoodads : o.Doodads)
                    && Taken(dd.Type) && edit.Remove(dd.Id))
                    done++;
        return done + ClearPlaced(edit, o, cells.ToHashSet());
    }

    /// <summary>
    /// The cells the copy covers put down at a cell, turned over as the options say, in the map (the preview at the cursor).
    /// </summary>
    public IEnumerable<MapPos> CellsAt(MapPos at, PasteOptions o, int width, int height)
    {
        var centre = at.SampleVertex;
        foreach (var c in Cells)
        {
            var (tx, ty) = Turned(c.X, c.Y, o);
            var cell = HexGrid.CellOfVertex(new FinePos(centre.X + tx, centre.Y + ty));
            if (cell.X >= 0 && cell.Y >= 0 && cell.X < width && cell.Y < height) yield return cell;
        }
    }

    // ── Kept copies ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The copy as a kept copy's file holds it: <c>&lt;Copy name radius&gt;</c> with <c>&lt;V x y h doodad? direction?/&gt;</c> and
    /// <c>&lt;C x y pattern deposit? animal? resource? amount? ambient? cave?/&gt;</c> and, for the buildings, ships and chests,
    /// <c>&lt;O layer x y type slot? amount?/&gt;</c>, for the drawn cliffs <c>&lt;E ax ay bx by/&gt;</c>; objects by their registry key,
    /// so a copy outlives a change of ids; a cell's objects with a direction add <c>depositdirection</c>, <c>animaldirection</c>,
    /// <c>cavedirection</c>.
    /// </summary>
    public XElement ToXml()
    {
        var root = new XElement("Copy", new XAttribute("name", Name), new XAttribute("radius", Radius));
        foreach (var v in Vertices)
        {
            var e = new XElement("V", new XAttribute("x", v.X), new XAttribute("y", v.Y), new XAttribute("h", v.Height));
            if (v.Doodad is { } d) e.Add(new XAttribute("doodad", d));
            e.SetAttributeValue("direction", v.Direction);
            root.Add(e);
        }
        foreach (var c in Cells)
        {
            var e = new XElement("C", new XAttribute("x", c.X), new XAttribute("y", c.Y), new XAttribute("pattern", c.Pattern));
            if (c.Deposit is { } d) e.Add(new XAttribute("deposit", d));
            if (c.Animal is { } a) e.Add(new XAttribute("animal", a));
            if (c.Resource is { } r)
            {
                e.Add(new XAttribute("resource", r.Type));
                e.Add(new XAttribute("amount", r.Amount));
            }
            if (c.Ambient is { } s) e.Add(new XAttribute("ambient", s));
            if (c.Cave is { } k) e.Add(new XAttribute("cave", k));
            e.SetAttributeValue("depositdirection", c.DepositDirection);
            e.SetAttributeValue("animaldirection", c.AnimalDirection);
            e.SetAttributeValue("cavedirection", c.CaveDirection);
            root.Add(e);
        }
        root.Add(PlacedXml());
        root.Add(EdgesXml());
        return root;
    }

    /// <summary>
    /// A kept copy read back from <see cref="ToXml"/>.
    /// </summary>
    public static MapCopy FromXml(XElement root)
    {
        static int I(XElement e, string name) => int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        var copy = new MapCopy { Name = (string?)root.Attribute("name") ?? "", Radius = I(root, "radius") };
        foreach (var v in root.Elements("V"))
            copy.Vertices.Add(new CopyVertex(I(v, "x"), I(v, "y"), I(v, "h"), (string?)v.Attribute("doodad"), (int?)v.Attribute("direction")));
        foreach (var c in root.Elements("C"))
            copy.Cells.Add(new CopyCell(I(c, "x"), I(c, "y"), I(c, "pattern"), (string?)c.Attribute("deposit"), (string?)c.Attribute("animal"),
                c.Attribute("resource") is null ? null : new CellResource(I(c, "amount"), I(c, "resource")),
                (string?)c.Attribute("ambient"), (string?)c.Attribute("cave"))
            {
                DepositDirection = (int?)c.Attribute("depositdirection"), AnimalDirection = (int?)c.Attribute("animaldirection"),
                CaveDirection = (int?)c.Attribute("cavedirection"),
            });
        copy.ReadPlaced(root);
        copy.ReadEdges(root);
        return copy;
    }

    /// <summary>
    /// The original's copy buffer file <c>copypaste.dat</c> (<c>nMenu::Debug::LoadCopyPasteBuffer</c> S 00606050,
    /// <c>CopyPasteCell::Load</c> S 00601000; map-editor-devtools.md §3.7): <c>u32 1, u32 count</c>, then per record
    /// <c>u32 1</c> and nine <c>i32</c> (dx, dy, height, pattern, deposit, animal, building, doodad, ambient), little-endian, the
    /// ids the original's property ids. Read into a copy as the remake keeps it: each vertex once, each cell once (the first
    /// record of the cell decides, the cell of a vertex by <c>MapPos::SetFromFinePos</c> relative to a centre on an even cell row
    /// [inferred: the file does not keep the centre's row]); the buildings are left out:
    /// the file does not say whose they are, and names each at every cell it covers. Null when the file is not such a file.
    /// </summary>
    public static MapCopy? FromCopyPasteDat(byte[] data, Registry registry, string name)
    {
        if (data.Length < 8) return null;
        int count = BitConverter.ToInt32(data, 4);
        if (count < 0 || data.Length < 8 + count * 40L) return null;
        string? Key(string kind, int id) =>
            id != -1 && registry.TryGetById(kind, id, out var e) ? e.Key : null;
        var copy = new MapCopy { Name = name };
        var seen = new HashSet<MapPos>();
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 40 + 4;
            int F(int k) => BitConverter.ToInt32(data, at + 4 * k);
            int dx = F(0), dy = F(1);
            copy.Vertices.Add(new CopyVertex(dx, dy, F(2), Key(BaseKinds.Doodad, F(7))));
            copy.Radius = Math.Max(copy.Radius, HexGrid.Distance(new FinePos(0, 0), new FinePos(dx, dy)));
            var cell = HexGrid.CellOfVertex(new FinePos(dx, dy));
            if (!seen.Add(cell)) continue;
            var sv = cell.SampleVertex;
            copy.Cells.Add(new CopyCell(sv.X, sv.Y, F(3), Key(BaseKinds.Deposit, F(4)), Key(BaseKinds.Animal, F(5)), null,
                Key(BaseKinds.Sound, F(8))));
        }
        return copy;
    }
}

/// <summary>
/// A copied vertex (<see cref="MapCopy"/>): its offset from the copy's centre, its height, the key of the doodad at exactly it and
/// the direction the map gives that doodad.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyVertex(int X, int Y, int Height, string? Doodad, int? Direction = null);

/// <summary>
/// A copied cell (<see cref="MapCopy"/>): its sample vertex's offset from the copy's centre, its pattern id (−1: none), the keys of
/// its deposit and of its first animal, its ground resource, the keys of its first ambient sound and of its animal cave.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyCell(int X, int Y, int Pattern, string? Deposit, string? Animal, CellResource? Resource,
    string? Ambient = null, string? Cave = null)
{
    /// <summary>
    /// The direction the map gives the deposit, or null.
    /// </summary>
    public int? DepositDirection { get; init; }

    /// <summary>
    /// The direction the map gives the animal, or null.
    /// </summary>
    public int? AnimalDirection { get; init; }

    /// <summary>
    /// The direction the map gives the animal cave, or null.
    /// </summary>
    public int? CaveDirection { get; init; }
}
