using Core.Game.Map;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Fill (F; docs/remake/map-editor.md §4.3): fills like a paint program's bucket, with the entry chosen in the object list, from
/// the clicked cell over the cells connected to it. Option check texture: the fill spreads only over cells with the clicked
/// cell's texture; the probability of the tools thins it (each cell gets the entry with that chance). The fill stops at the
/// coast (it stays on land from a land cell and on water from a water cell), at the cliffs (the tools' reach,
/// <see cref="EditorContext.Reach"/>: a step to a neighbour counts when the cell's disc of radius 1 reaches it) and at the
/// selection's edge when there is a selection (a click outside the selection fills nothing). One click is one undoable step.
/// Each cell gets the entry through its section (<see cref="ObjectSection.Place"/>: the game's placement rules, a refused cell
/// is skipped; "allow replacements" as Add's). A section on the detailed grid (doodads) fills as Add places it: every vertex of
/// the filled cells (each vertex its nearest cell's, <see cref="Places"/>) is a place, thinned by the probability, so the fill
/// shows no grid of one doodad per cell. A remake tool; the original has none.
/// </summary>
public sealed class FillMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.fill";

    static readonly Color Yellow = new(1f, 0.8f, 0.2f);

    /// <summary>
    /// Whether the fill spreads only over the clicked cell's texture (kept while the editor is open).
    /// </summary>
    public static bool CheckTexture { get; set; }

    public FillMode(EditorContext context) : base(context) { }

    public override string Help => "!core.mapeditor.fill.help";

    protected override Color CursorColour => Yellow;

    protected override MeshInstance3D? MakeCursor(EditorPoint at) => ObjectTools.Cursor(Context, at, 0, false, Yellow);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        box.AddChild(ObjectTools.ChosenLabel(Context));
        box.AddChild(ObjectTools.SectionOptions(Context));
        box.AddChild(OptionRows.Check("!core.mapeditor.fill.checktexture", CheckTexture, on => CheckTexture = on));
        box.AddChild(OptionRows.Check("!core.mapeditor.add.replace", Context.Objects.Replace, on => Context.Objects.Replace = on));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.probability", 1, 100,
            () => Context.Tools.Probability, v => Context.Tools.Probability = v, Context.Tools));
        return box;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return false;
        if (at is not { } p) return false;
        if (Context.Objects.Section is not { } section || Context.Objects.Entry is not { } entry)
        {
            Context.Say("!core.mapeditor.objects.choose");
            return true;
        }
        if (ObjectTools.WhyNot(Context, section, entry) is { } why)
        {
            Context.Say(why);
            return true;
        }
        if (section.OnePerClick)
        {
            Context.Say("!core.mapeditor.fill.onlyone");
            return true;
        }
        var cells = Region(Context, p.Cell, CheckTexture);
        if (cells.Count == 0)
        {
            Context.Say("!core.mapeditor.fill.outside");
            return true;
        }
        int placed = 0;
        if (!Stroke("!core.mapeditor.mode.fill", () =>
            {
                foreach (var place in Places(Context.Map, cells, section.OnVertices))
                    if (ObjectTools.Draw(Context) && section.Place(Context, entry, place, Context.Objects.Replace)) placed++;
            }))
            return true;
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.fill.done"), cells.Count, placed));
        return true;
    }

    /// <summary>
    /// The places a fill of these cells puts an entry: each cell (at its sample vertex), or for a section on the detailed grid
    /// (<paramref name="onVertices"/>) every vertex whose nearest cell is one of them, cell by cell in the hex walk's order.
    /// </summary>
    public static IEnumerable<ObjectPlace> Places(MapSystem map, IReadOnlyList<MapPos> cells, bool onVertices)
    {
        foreach (var cell in cells)
        {
            if (!onVertices)
            {
                yield return ObjectPlace.OfCell(cell);
                continue;
            }
            // a cell's hexagon spans two steps of the detailed grid from its sample vertex; a border cell also owns the vertices
            // between it and the grid's edge, up to six steps away in a corner
            bool border = cell.X == 0 || cell.Y == 0 || cell.X == map.Width - 1 || cell.Y == map.Height - 1;
            foreach (var v in HexGrid.Spiral(cell.SampleVertex, border ? 6 : 3))
                if (map.InVertexGrid(v) && HexGrid.NearestCell(v, map.Width, map.Height) == cell) yield return new ObjectPlace(cell, v);
        }
    }

    /// <summary>
    /// The cells a fill from a cell spreads over in an open editor (<see cref="Region(MapSystem, IEditorReach, CellSelection, MapPos, bool)"/>
    /// with its map, reach and selection).
    /// </summary>
    public static List<MapPos> Region(EditorContext c, MapPos start, bool byTexture) =>
        Region(c.Map, c.Reach, c.Session.Selection, start, byTexture);

    /// <summary>
    /// The cells a fill from a cell spreads over, in the order it reaches them (breadth first): connected to it, on its side of
    /// the coast (water cells from a water cell, land cells from a land cell), reached across no cliff (a step to a
    /// neighbour counts when <paramref name="reach"/> reaches it from the cell), inside the selection when there is one, and with
    /// the start's texture when <paramref name="byTexture"/>. Empty when the cell lies outside the map or the selection.
    /// </summary>
    public static List<MapPos> Region(MapSystem map, IEditorReach reach, CellSelection selection, MapPos start, bool byTexture)
    {
        var result = new List<MapPos>();
        if (!map.InMap(start) || (!selection.IsEmpty && !selection.Contains(start))) return result;
        bool water = map.HasBits(start, GridBits.Water);
        int pattern = map.PatternAt(start);
        var seen = new bool[map.Width * map.Height];
        var queue = new Queue<MapPos>();
        seen[start.Y * map.Width + start.X] = true;
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            result.Add(cell);
            foreach (var n in reach.Cells(cell, 1))
            {
                if (n == cell || !map.InMap(n) || seen[n.Y * map.Width + n.X]) continue;
                if (map.HasBits(n, GridBits.Water) != water) continue;
                if (!selection.IsEmpty && !selection.Contains(n)) continue;
                if (byTexture && map.PatternAt(n) != pattern) continue;
                seen[n.Y * map.Width + n.X] = true;
                queue.Enqueue(n);
            }
        }
        return result;
    }
}
