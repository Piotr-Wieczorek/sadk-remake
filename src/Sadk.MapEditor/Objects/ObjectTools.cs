using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// What the object modes share (docs/remake/map-editor.md §4.1, §4.3): the places of a tool's disc as the tools reach them
/// (<see cref="EditorContext.Reach"/>: cliffs stop them), the probability draw, picking the object under the cursor, and
/// taking objects away.
/// </summary>
[ModApi(Since = "0.3")]
public static class ObjectTools
{
    /// <summary>
    /// The cells of a tool's disc: the radius counts on the detailed grid (map-editor.md §4.1), and a cell belongs to the disc
    /// when its sample vertex lies within it (the sample vertices are four steps apart, so the cells within <c>radius / 4</c>
    /// steps of the centre cell); in the map, as <see cref="EditorContext.Reach"/> reaches them, in the hex walk's order.
    /// </summary>
    public static IEnumerable<MapPos> Cells(EditorContext c, MapPos centre, int radius) =>
        c.Reach.Cells(centre, radius / 4).Where(c.Map.InMap);

    /// <summary>
    /// The places of a section in a tool's disc around a point: the disc's cells for a section on cells, its vertices (in the
    /// grid, as reached) for a section on vertices.
    /// </summary>
    public static IEnumerable<ObjectPlace> Places(EditorContext c, ObjectSection section, EditorPoint at, int radius)
    {
        if (!section.OnVertices) return Cells(c, at.Cell, radius).Select(ObjectPlace.OfCell);
        var map = c.Map;
        return c.Reach.Vertices(at.Vertex, radius).Where(map.InVertexGrid)
            .Select(v => new ObjectPlace(HexGrid.NearestCell(v, map.Width, map.Height), v));
    }

    /// <summary>
    /// The area of a tool's disc, for taking objects away: on the detailed grid, the disc's vertices (in the grid, as reached;
    /// <see cref="ObjectArea.OfVertices"/>), or, with <paramref name="onVertices"/> false, the disc's cells (Add's right click for
    /// a section on cells, whose cursor shows the cells).
    /// </summary>
    public static ObjectArea Area(EditorContext c, EditorPoint at, int radius, bool onVertices = true) => onVertices
        ? ObjectArea.OfVertices(c.Reach.Vertices(at.Vertex, radius).Where(c.Map.InVertexGrid), c.Map.Width, c.Map.Height)
        : new(Cells(c, at.Cell, radius));

    /// <summary>
    /// Why an entry cannot be placed on this map (a text key), or null when it can: its section is not built yet
    /// (<see cref="ObjectSection.Unavailable"/>), or the map's format has no place for it: a format without every addition of the
    /// remake for the section's objects (<see cref="ObjectSection.RemakeOnly"/>, <see cref="MapFormat.Full"/>), one without mods'
    /// entries for an entry only a mod brings (<see cref="MapFormat.ModEntries"/>; map-editor.md §6.4).
    /// </summary>
    public static string? WhyNot(EditorContext c, ObjectSection section, ObjectEntry? entry) => section.Unavailable
        ?? (!c.Session.Format.Full && (section.RemakeOnly || entry?.RemakeOnly == true)
            || !c.Session.Format.ModEntries && entry?.Entry is { } e && !MapFormats.InOriginal(e, c.Mod?.Simulation)
            ? "!core.mapeditor.remakeonly"
            : null);

    /// <summary>
    /// Whether a place gets the entry: drawn with the tools' probability (map-editor.md §4.3, Add: "each place in the radius gets
    /// the entry with this chance"), from the editor's own random numbers.
    /// </summary>
    public static bool Draw(EditorContext c, float share = 1f) =>
        c.Tools.Probability >= 100 && share >= 1f || c.ToolRandom.NextSingle() * 100f < c.Tools.Probability * share;

    /// <summary>
    /// The entry of the object under the cursor (Add's Shift + press, the original's unreachable "pick" branch of
    /// <c>HandleToolClick</c> S 00604dd0, button 2): the objects' sections in the list's order, then the others (textures, which
    /// every cell has), never a section that is not <see cref="ObjectSection.Pickable"/> (ground resources). What is chosen does
    /// not count: a pick always takes what lies there, even when it is what is chosen already (the maintainer's tester,
    /// 2026-12-11: with a resource chosen, the pick found it under the cursor first and changed nothing). Null when nothing lies
    /// there.
    /// </summary>
    public static (ObjectSection Section, ObjectEntry Entry)? Pick(EditorContext c, EditorPoint at)
    {
        var place = new ObjectPlace(at.Cell, at.Vertex);
        foreach (var s in PickOrder(ObjectParts.Sections.All()))
            if (s.Unavailable is null && s.At(c, place) is { } e) return (s, e);
        return null;
    }

    /// <summary>
    /// The sections a pick asks in turn (<see cref="Pick"/>): the pickable objects' sections in the list's order, then the other
    /// pickable ones (textures).
    /// </summary>
    public static IEnumerable<ObjectSection> PickOrder(IEnumerable<ObjectSection> sections)
    {
        var pickable = sections.Where(s => s.Pickable).ToList();
        return pickable.Where(s => s.IsObject).Concat(pickable.Where(s => !s.IsObject));
    }

    /// <summary>
    /// Takes the objects of every section in the area away (Remove, map-editor.md §4.3: the objects, not textures or ground
    /// resources); returns how many went.
    /// </summary>
    public static int TakeObjects(EditorContext c, ObjectArea area)
    {
        int n = 0;
        foreach (var s in ObjectParts.Sections.All())
            if (s.IsObject && s.Unavailable is null) n += s.Take(c, area, null);
        return n;
    }

    /// <summary>
    /// The cursor of a section's places: the disc's cells as hexagons for a section on cells, the vertex hexagon for one on
    /// vertices.
    /// </summary>
    public static MeshInstance3D Cursor(EditorContext c, EditorPoint at, int radius, bool onVertices, Color colour) => onVertices
        ? GroundMarks.VertexHexagon(c, at.Vertex, radius, colour)
        : GroundMarks.CellHexagons(c, Cells(c, at.Cell, radius).Select(x => (x, colour with { A = GroundMarks.InsideAlpha + 0.12f })));

    /// <summary>
    /// The chosen section's own options in a mode's panel (<see cref="ObjectSection.Options"/>), following the choice; nothing
    /// for a section without any.
    /// </summary>
    public static Control SectionOptions(EditorContext c)
    {
        var box = new VBoxContainer();
        ObjectSection? shown = null;
        void Show()
        {
            if (c.Objects.Section == shown) return;
            shown = c.Objects.Section;
            foreach (var child in box.GetChildren())
            {
                box.RemoveChild(child);
                child.QueueFree();
            }
            if (shown?.Options(c) is { } options) box.AddChild(options);
            box.Visible = box.GetChildCount() > 0;
        }
        box.Visible = false;
        Show();
        c.Objects.Changed += Show;
        box.TreeExiting += () => c.Objects.Changed -= Show;
        return box;
    }

    /// <summary>
    /// The chosen entry's line in a mode's panel.
    /// </summary>
    public static Label ChosenLabel(EditorContext c)
    {
        var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        void Show() => label.Text = c.Objects.Entry is { } e && c.Objects.Section is { } s
            ? string.Format(Locale.Fetch("!core.mapeditor.objects.chosen"), Locale.Fetch(s.Text), e.Name)
            : Locale.Fetch("!core.mapeditor.objects.nothing");
        Show();
        c.Objects.Changed += Show;
        label.TreeExiting += () => c.Objects.Changed -= Show;
        return label;
    }
}
