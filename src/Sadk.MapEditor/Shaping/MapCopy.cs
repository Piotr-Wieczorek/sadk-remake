using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Objects;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// A copied part of the map (docs/remake/map-editor.md §4.3, Copy; the original's copy buffer, map-editor-devtools.md §3.7): the
/// vertices of a hexagon on the detailed grid with their heights, the cells under them, and what the object list's sections hold
/// there (<see cref="Parts"/>: the patterns, deposits, first animals, ground resources, ambient sounds, animal caves, doodads,
/// buildings, ships and chests of core.mapeditor's sections, and what a mod's section copies, <see cref="ObjectSection.Capture"/>);
/// every place as its offset from the copy's centre (a cell's sample vertex). A copy is put down anywhere (Copy mode); a kept copy has
/// a name and lives in the user folder.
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
    /// The copied vertices: offset from the centre and height.
    /// </summary>
    public List<CopyVertex> Vertices { get; } = new();

    /// <summary>
    /// The copied cells, each by its sample vertex's offset from the centre.
    /// </summary>
    public List<CopyCell> Cells { get; } = new();

    /// <summary>
    /// What the sections hold on the copied places, one part per section that copied something, in the sections' order.
    /// </summary>
    public List<CopyPart> Parts { get; } = new();

    /// <summary>
    /// The radius the copy was taken with, in vertex steps.
    /// </summary>
    public int Radius { get; set; }

    /// <summary>
    /// The lowest copied height, the base that Add and Subtract count from.
    /// </summary>
    public int BaseHeight => Vertices.Count == 0 ? 0 : Vertices.Min(v => v.Height);

    /// <summary>
    /// The copied objects of a section (none when it copied nothing).
    /// </summary>
    public IReadOnlyList<CopyObject> ObjectsOf(string section) => Parts.Find(p => p.Section == section)?.Objects ?? [];

    /// <summary>
    /// What the copy holds, by section and type, each with how often it is there (cells; vertices for the doodads), in the sections'
    /// order and by key within a section: the rows of the tool panel's "What is copied" (<see cref="PasteOptionsPanel"/>). A type the
    /// registry no longer has is left out, as the paste skips it; so is the part of a section that is not registered.
    /// </summary>
    public List<CopyContent> Contents(Registry? registry)
    {
        var rows = new List<CopyContent>();
        if (registry is null) return rows;
        foreach (var section in ObjectParts.Sections.All())
        {
            var counts = new Dictionary<RegistryEntry, int>();
            foreach (var o in ObjectsOf(section.Id))
                if (section.TypeOf(registry, o) is { } e) counts[e] = counts.GetValueOrDefault(e) + 1;
            rows.AddRange(counts.Select(kv => new CopyContent(section.Id, kv.Key, kv.Value)).OrderBy(c => c.Entry.Key, StringComparer.Ordinal));
        }
        return rows;
    }

    /// <summary>
    /// The capture (<c>nMenu::Debug::Update</c> S 00609130, the copy branch, with <c>MapCellInfo_Query</c> S 006011b0): every
    /// vertex of the hex disc of <paramref name="radius"/> around <paramref name="centre"/> (a cell's sample vertex) that lies in
    /// the vertex grid and that the tools reach (<see cref="IEditorReach"/>), with its height; every cell holding one of them
    /// (<c>MapPos::SetFromFinePos</c>), once; what the sections hold there (<see cref="ObjectSection.Capture"/>: core.mapeditor's
    /// read a vertex's doodad, a cell's pattern, deposit, first animal, ground resource, ambient sound (the first on the cell,
    /// <c>NLogic::Ambients::FindAt</c>) and animal cave (the remake's: the original's record keeps no spawn point), and the
    /// buildings (by their anchor), ships and chests on the cells); and with <paramref name="cliffs"/> the drawn cliffs between the
    /// copied cells (<see cref="Edges"/>).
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
        var map = world.System<MapSystem>();
        var copy = new MapCopy { Radius = radius };
        var seen = new HashSet<MapPos>();
        var all = vertices as IReadOnlyCollection<FinePos> ?? vertices.ToList();
        var set = cellsBySample ? all.ToHashSet() : null;
        var cellPlaces = new List<(MapPos, int, int)>();
        var vertexPlaces = new List<(FinePos, int, int)>();
        foreach (var v in all)
        {
            if (!map.InVertexGrid(v)) continue;
            copy.Vertices.Add(new CopyVertex(v.X - centre.X, v.Y - centre.Y, map.HeightAt(v)));
            vertexPlaces.Add((v, v.X - centre.X, v.Y - centre.Y));
            var cell = HexGrid.CellOfVertex(v);
            if (!map.InMap(cell) || (set is not null && !set.Contains(cell.SampleVertex)) || !seen.Add(cell)) continue;
            var sv = cell.SampleVertex;
            copy.Cells.Add(new CopyCell(sv.X - centre.X, sv.Y - centre.Y));
            cellPlaces.Add((cell, sv.X - centre.X, sv.Y - centre.Y));
        }
        copy.CaptureSections(world, cellPlaces, vertexPlaces);
        copy.CaptureCliffs(cliffs, seen.Select(c => (c, (c.SampleVertex.X - centre.X, c.SampleVertex.Y - centre.Y))));
        return copy;
    }

    /// <summary>
    /// A copy read from other places than it is kept at (Mirror, docs/remake/map-editor.md §3.4: a part of the map mirrored, turned
    /// or resampled): each vertex pair's target keeps the source's height, each cell pair's target sample vertex what the sections
    /// read on the source cell, as <see cref="Capture(World, FinePos, IEnumerable{FinePos}, int, bool, CliffMarks)"/> reads them; the
    /// places are absolute (offsets from the vertex (0, 0)), so <see cref="PasteMapped"/> with no centre puts it down where the
    /// targets are. A source outside the map is skipped. With <paramref name="cliffs"/>, two neighbouring targets take the drawn cliff
    /// between their sources when those are neighbours too (<see cref="Edges"/>).
    /// </summary>
    public static MapCopy CapturePairs(World world, IEnumerable<(FinePos Target, FinePos Source)> vertices,
        IEnumerable<(MapPos Target, MapPos Source)> cells, CliffMarks? cliffs = null)
    {
        var map = world.System<MapSystem>();
        var copy = new MapCopy();
        var pairs = cells as IReadOnlyCollection<(MapPos Target, MapPos Source)> ?? cells.ToList();
        var cellPlaces = new List<(MapPos, int, int)>();
        var vertexPlaces = new List<(FinePos, int, int)>();
        foreach (var (t, s) in vertices)
            if (map.InVertexGrid(s))
            {
                copy.Vertices.Add(new CopyVertex(t.X, t.Y, map.HeightAt(s)));
                vertexPlaces.Add((s, t.X, t.Y));
            }
        foreach (var (t, s) in pairs)
        {
            if (!map.InMap(s)) continue;
            var sv = t.SampleVertex;
            copy.Cells.Add(new CopyCell(sv.X, sv.Y));
            cellPlaces.Add((s, sv.X, sv.Y));
        }
        copy.CaptureSections(world, cellPlaces, vertexPlaces);
        copy.CapturePairCliffs(cliffs, pairs.Where(p => map.InMap(p.Source)));
        return copy;
    }

    // what every section that copies holds on the places, a part each, in the sections' order
    void CaptureSections(World world, List<(MapPos, int, int)> cells, List<(FinePos, int, int)> vertices)
    {
        var capture = new CopyCapture(world, cells, vertices);
        foreach (var section in ObjectParts.Sections.All())
        {
            if (section.CopyText is null) continue;
            section.Capture(capture);
            if (capture.Take() is { Count: > 0 } objects) Parts.Add(new CopyPart(section.Id, objects));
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
    /// <item>With <see cref="PasteOptions.Replace"/>, what the sections hold on the places the copy brings goes first
    /// (<see cref="ObjectSection.Clear"/>, by <see cref="ObjectSection.ClearOrder"/>).</item>
    /// <item>The sections' objects, by their passes (<see cref="ObjectSection.PasteOrder"/>), each where its section's rule allows
    /// it (<see cref="ObjectSection.Put"/>). core.mapeditor's: each cell's pattern; the buildings, ships and chests (between the
    /// patterns and the other objects); then cell by cell its deposit where the cell has none and the deposit may stand there
    /// (<c>GameQuery::CanPlaceDepositAt</c> S 0052eb10), its first animal where the cell has none and is walkable
    /// (<c>Map_IsCellWalkable</c> S 0052df20), its ground resource where the cell can hold it (<c>CanHoldResourceAtCell</c>
    /// S 00674210, the remake's), its ambient sound where the cell has none (<c>useAmbient</c>: <c>NLogic::Ambients::FindAt</c>
    /// S 00536590, <c>Ambients::Add</c> S 00536f40), its animal cave where a spawn point may stand (the remake's, the spawn-point
    /// tool's rule <c>Map_IsCellFreeForSpawn</c> S 0052e4e0); then vertex by vertex the doodads, each where no doodad stands
    /// exactly there (<c>FindDoodadAtFinePos</c>).</item>
    /// </list>
    /// The original handles one vertex record at a time (its height, its cell's objects, its doodad); the remake puts down all
    /// heights first, then the sections' passes. An entry the registry no longer has is skipped, and so is a section the options
    /// switch off or a type they leave out (<see cref="PasteOptions.Skipped"/>, the remake's). With <paramref name="cliffs"/> and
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
        var map = edit.Map;
        int done = 0;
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
        var paste = new CopyPaste(edit, this, o, placed ?? new PlacedPaste(), turn, Target, cells, isReached);
        var sections = ObjectParts.Sections.All().Where(s => s.CopyText is not null).ToList();
        if (o.Replace)
        {
            // the cells the copy brings there; a vertex at its rim may lie in a cell of the ground beside it, or past the map's last row
            var brought = new List<MapPos>();
            foreach (var c in Cells)
            {
                var cell = HexGrid.CellOfVertex(Target(c.X, c.Y));
                if (map.InMap(cell) && cells.Contains(cell)) brought.Add(cell);
            }
            var held = brought.ToHashSet();
            done += Clear(sections, new CopyClear(edit, o, brought, vertices, held.Contains, whole: false));
        }
        done += PutSections(sections, paste);
        if (o.Cliffs && cliffs is not null) done += PutCliffs(edit, cliffs, o.Replace, Target, cells);
        return done;
    }

    /// <summary>
    /// Takes away what the sections hold on the cleared places, inside the open edit, each switched-on section by its clear order
    /// (<see cref="ObjectSection.ClearOrder"/>); returns how many things went.
    /// </summary>
    public static int Clear(IEnumerable<ObjectSection> sections, CopyClear clear)
    {
        int done = 0;
        foreach (var section in sections.Where(s => clear.Options.Uses(s.Id)).OrderBy(s => s.ClearOrder))
            done += section.Clear(clear);
        return done;
    }

    // the sections' objects by their passes; the sections of a pass place by place (the copy's cells or vertices), one alone in
    // the order it gives
    int PutSections(List<ObjectSection> sections, CopyPaste paste)
    {
        int done = 0;
        var on = sections.Where(s => paste.Options.Uses(s.Id) && ObjectsOf(s.Id).Count > 0).ToList();
        foreach (var pass in on.GroupBy(s => s.PasteOrder.Pass).OrderBy(g => g.Key))
        {
            var members = pass.OrderBy(s => s.PasteOrder.Within).ToList();
            if (members.Count == 1)
            {
                foreach (var o in members[0].PutOrder(paste, ObjectsOf(members[0].Id)))
                    if (members[0].Put(paste, o)) done++;
                continue;
            }
            bool byVertex = members[0].PasteOrder.ByVertex;
            var index = new Dictionary<(int, int), int>();
            if (byVertex)
                for (int i = 0; i < Vertices.Count; i++) index.TryAdd((Vertices[i].X, Vertices[i].Y), i);
            else
                for (int i = 0; i < Cells.Count; i++) index.TryAdd((Cells[i].X, Cells[i].Y), i);
            var all = new List<(int Place, int Member, int At, ObjectSection Section, CopyObject Object)>();
            for (int m = 0; m < members.Count; m++)
            {
                var objects = ObjectsOf(members[m].Id);
                for (int k = 0; k < objects.Count; k++)
                    all.Add((index.GetValueOrDefault((objects[k].X, objects[k].Y), int.MaxValue), m, k, members[m], objects[k]));
            }
            foreach (var x in all.OrderBy(x => x.Place).ThenBy(x => x.Member).ThenBy(x => x.At))
                if (x.Section.Put(paste, x.Object)) done++;
        }
        return done;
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
    /// The version of a kept copy's file that <see cref="ToXml"/> writes.
    /// </summary>
    public const int FileVersion = 2;

    /// <summary>
    /// The copy as a kept copy's file holds it (version 2): <c>&lt;Copy name radius version&gt;</c> with <c>&lt;V x y h/&gt;</c> for
    /// the vertices, <c>&lt;C x y/&gt;</c> for the cells, a <c>&lt;Part section&gt;</c> per section with an <c>&lt;O x y key
    /// direction? slot? amount?/&gt;</c> per object (and the section's own values as further attributes), and for the drawn cliffs
    /// <c>&lt;E ax ay bx by/&gt;</c>. Objects go by their registry key (<see cref="CopyKeys"/>), so a copy outlives a change of ids.
    /// </summary>
    public XElement ToXml()
    {
        var root = new XElement("Copy", new XAttribute("name", Name), new XAttribute("radius", Radius), new XAttribute("version", FileVersion));
        foreach (var v in Vertices) root.Add(new XElement("V", new XAttribute("x", v.X), new XAttribute("y", v.Y), new XAttribute("h", v.Height)));
        foreach (var c in Cells) root.Add(new XElement("C", new XAttribute("x", c.X), new XAttribute("y", c.Y)));
        foreach (var part in Parts)
        {
            var e = new XElement("Part", new XAttribute("section", part.Section));
            foreach (var o in part.Objects)
            {
                var x = new XElement("O", new XAttribute("x", o.X), new XAttribute("y", o.Y), new XAttribute("key", o.Key));
                x.SetAttributeValue("direction", o.Direction);
                if (o.Slot >= 0) x.Add(new XAttribute("slot", o.Slot));
                if (o.Amount != 0) x.Add(new XAttribute("amount", o.Amount));
                foreach (var (name, value) in o.Values ?? new Dictionary<string, string>())
                    if (x.Attribute(name) is null) x.Add(new XAttribute(name, value));
                e.Add(x);
            }
            root.Add(e);
        }
        root.Add(EdgesXml());
        return root;
    }

    static readonly HashSet<string> ObjectAttributes = new(StringComparer.Ordinal) { "x", "y", "key", "direction", "slot", "amount" };

    /// <summary>
    /// A kept copy read back from its file: one of <see cref="ToXml"/>, or one of version 1 (written before the sections copied:
    /// <c>&lt;V x y h doodad? direction?/&gt;</c>, <c>&lt;C x y pattern deposit? animal? resource? amount? ambient? cave?
    /// depositdirection? animaldirection? cavedirection?/&gt;</c>, <c>&lt;O layer x y type slot? amount?/&gt;</c>), whose values go to
    /// core.mapeditor's sections; with <paramref name="registry"/> its doodads are told blocking from not, else they go to the
    /// doodads that do not block, whose paste still puts each down by its own kind.
    /// </summary>
    public static MapCopy FromXml(XElement root, Registry? registry = null)
    {
        var copy = new MapCopy { Name = (string?)root.Attribute("name") ?? "", Radius = I(root, "radius") };
        if ((int?)root.Attribute("version") is >= 2)
        {
            foreach (var v in root.Elements("V")) copy.Vertices.Add(new CopyVertex(I(v, "x"), I(v, "y"), I(v, "h")));
            foreach (var c in root.Elements("C")) copy.Cells.Add(new CopyCell(I(c, "x"), I(c, "y")));
            foreach (var p in root.Elements("Part"))
            {
                var objects = new List<CopyObject>();
                foreach (var o in p.Elements("O"))
                {
                    var values = o.Attributes().Where(a => !ObjectAttributes.Contains(a.Name.LocalName))
                        .ToDictionary(a => a.Name.LocalName, a => a.Value, StringComparer.Ordinal);
                    objects.Add(new CopyObject(I(o, "x"), I(o, "y"), (string?)o.Attribute("key") ?? "")
                    {
                        Direction = (int?)o.Attribute("direction"), Slot = o.Attribute("slot") is null ? -1 : I(o, "slot"), Amount = I(o, "amount"),
                        Values = values.Count > 0 ? values : null,
                    });
                }
                if ((string?)p.Attribute("section") is { Length: > 0 } section && objects.Count > 0) copy.Parts.Add(new CopyPart(section, objects));
            }
        }
        else copy.ReadVersion1(root, registry);
        copy.ReadEdges(root);
        return copy;
    }

    static int I(XElement e, string name) => int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    // a file of version 1: each cell's and vertex's values, each to core.mapeditor's section that copies them, in the order version 2
    // keeps them (the cells' order, the vertices' order)
    void ReadVersion1(XElement root, Registry? registry)
    {
        var parts = new Dictionary<string, List<CopyObject>>(StringComparer.Ordinal);
        void Add(string section, CopyObject o)
        {
            if (!parts.TryGetValue(section, out var list)) parts[section] = list = new();
            list.Add(o);
        }
        foreach (var c in root.Elements("C"))
        {
            int x = I(c, "x"), y = I(c, "y");
            Cells.Add(new CopyCell(x, y));
            if (I(c, "pattern") is var pattern && pattern != -1)
                Add(TextureSection.SectionId, new CopyObject(x, y, CopyKeys.OfId(registry, BaseKinds.Pattern, pattern)));
            if ((string?)c.Attribute("deposit") is { } deposit)
                Add(DepositSection.SectionId, new CopyObject(x, y, deposit) { Direction = (int?)c.Attribute("depositdirection") });
            if ((string?)c.Attribute("animal") is { } animal)
                Add(AnimalSection.SectionId, new CopyObject(x, y, animal) { Direction = (int?)c.Attribute("animaldirection") });
            if (c.Attribute("resource") is not null)
                Add(ResourceSection.SectionId, new CopyObject(x, y, CopyKeys.OfId(registry, BaseKinds.Good, I(c, "resource"))) { Amount = I(c, "amount") });
            if ((string?)c.Attribute("ambient") is { } ambient) Add(AmbientSection.SectionId, new CopyObject(x, y, ambient));
            if ((string?)c.Attribute("cave") is { } cave)
                Add(SpawnSection.CavesId, new CopyObject(x, y, cave) { Direction = (int?)c.Attribute("cavedirection") });
        }
        foreach (var v in root.Elements("V"))
        {
            int x = I(v, "x"), y = I(v, "y");
            Vertices.Add(new CopyVertex(x, y, I(v, "h")));
            if ((string?)v.Attribute("doodad") is not { } doodad) continue;
            bool blocking = registry is not null && registry.TryGet(BaseKinds.Doodad, doodad, out var d) && d.Definition is DoodadDef { Blocking: true };
            Add(blocking ? DoodadSection.BlockingId : DoodadSection.SectionId, new CopyObject(x, y, doodad) { Direction = (int?)v.Attribute("direction") });
        }
        foreach (var e in root.Elements("O"))
        {
            string? section = (string?)e.Attribute("layer") switch
            {
                "Buildings" => BuildingSection.SectionId,
                "Ships" => ShipSection.SectionId,
                "Chests" => ChestSection.SectionId,
                _ => null,
            };
            if (section is null) continue;
            Add(section, new CopyObject(I(e, "x"), I(e, "y"), (string?)e.Attribute("type") ?? "")
            {
                Slot = e.Attribute("slot") is null ? -1 : I(e, "slot"), Amount = I(e, "amount"),
            });
        }
        foreach (var section in ObjectParts.Sections.All().Select(s => s.Id).Concat(parts.Keys.Order(StringComparer.Ordinal)).Distinct())
            if (parts.TryGetValue(section, out var list)) Parts.Add(new CopyPart(section, list));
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
        var parts = new Dictionary<string, List<CopyObject>>(StringComparer.Ordinal);
        void Add(string section, CopyObject o)
        {
            if (!parts.TryGetValue(section, out var list)) parts[section] = list = new();
            list.Add(o);
        }
        var doodads = new List<(string Section, CopyObject Object)>();
        var seen = new HashSet<MapPos>();
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 40 + 4;
            int F(int k) => BitConverter.ToInt32(data, at + 4 * k);
            int dx = F(0), dy = F(1);
            copy.Vertices.Add(new CopyVertex(dx, dy, F(2)));
            if (Key(BaseKinds.Doodad, F(7)) is { } doodad)
                doodads.Add((registry.TryGet(BaseKinds.Doodad, doodad, out var d) && d.Definition is DoodadDef { Blocking: true }
                    ? DoodadSection.BlockingId : DoodadSection.SectionId, new CopyObject(dx, dy, doodad)));
            copy.Radius = Math.Max(copy.Radius, HexGrid.Distance(new FinePos(0, 0), new FinePos(dx, dy)));
            var cell = HexGrid.CellOfVertex(new FinePos(dx, dy));
            if (!seen.Add(cell)) continue;
            var sv = cell.SampleVertex;
            copy.Cells.Add(new CopyCell(sv.X, sv.Y));
            if (F(3) != -1) Add(TextureSection.SectionId, new CopyObject(sv.X, sv.Y, CopyKeys.OfId(registry, BaseKinds.Pattern, F(3))));
            if (Key(BaseKinds.Deposit, F(4)) is { } deposit) Add(DepositSection.SectionId, new CopyObject(sv.X, sv.Y, deposit));
            if (Key(BaseKinds.Animal, F(5)) is { } animal) Add(AnimalSection.SectionId, new CopyObject(sv.X, sv.Y, animal));
            if (Key(BaseKinds.Sound, F(8)) is { } ambient) Add(AmbientSection.SectionId, new CopyObject(sv.X, sv.Y, ambient));
        }
        foreach (var (section, o) in doodads) Add(section, o);
        foreach (var section in ObjectParts.Sections.All().Select(s => s.Id).Concat(parts.Keys.Order(StringComparer.Ordinal)).Distinct())
            if (parts.TryGetValue(section, out var list)) copy.Parts.Add(new CopyPart(section, list));
        return copy;
    }
}

/// <summary>
/// A copied vertex (<see cref="MapCopy"/>): its offset from the copy's centre and its height.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyVertex(int X, int Y, int Height);

/// <summary>
/// A copied cell (<see cref="MapCopy"/>): its sample vertex's offset from the copy's centre.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyCell(int X, int Y);

/// <summary>
/// What a section holds in a copy (<see cref="MapCopy.Parts"/>): the section's id and its objects in the order they were captured.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record CopyPart(string Section, List<CopyObject> Objects);
