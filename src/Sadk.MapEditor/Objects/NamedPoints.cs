using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// The named points (<see cref="MapPoints"/>) of a map in the Original format, whose files have no place for them
/// (docs/remake/map-editor.md §6.4): kept in the editor's file beside the map (<see cref="MapEditorParts.Sidecar"/>) so the map
/// maker does not lose them; the game does not read them there. In the Remake format they are a section of the map.
/// </summary>
public static class NamedPointSidecar
{
    /// <summary>
    /// The sidecar part's id (the element <c>&lt;Part id="core.mapeditor.namedpoints"&gt;</c> of the editor's file).
    /// </summary>
    public const string PartId = "core.mapeditor.namedpoints";

    /// <summary>
    /// The part: written in the Original format only. An opened map's points are put into its world before the view is built
    /// (<see cref="Import"/>), so nothing is read here.
    /// </summary>
    public static SidecarPart Part() => new(PartId, c => ToXml(c.Session), (_, _) => { });

    /// <summary>
    /// The points as the part's element; null in the Remake format and without any.
    /// </summary>
    public static XElement? ToXml(EditorSession s) => s.Format != MapFormat.Original || s.Edit.Points.All.Count == 0 ? null
        : new XElement("Part", new XAttribute("id", PartId), s.Edit.Points.All.Select(p =>
            new XElement("Point", new XAttribute("name", p.Name), new XAttribute("x", p.Cell.X), new XAttribute("y", p.Cell.Y))));

    /// <summary>
    /// Puts the points of the editor's file read with a map (<see cref="EditorSession.SidecarRead"/>) into its world, outside the
    /// history: a map in the Original format, or a Remake one saved before points were a section of the map. Those the map
    /// itself has win.
    /// </summary>
    public static void Import(EditorSession s)
    {
        var part = s.SidecarRead?.Elements("Part").FirstOrDefault(e => (string?)e.Attribute("id") == PartId);
        if (part is null || s.Edit.Points.All.Count > 0) return;
        s.Edit.Begin("!core.mapeditor.objects.namedpoints");
        foreach (var p in part.Descendants("Point"))
            s.Edit.AddPoint(((string?)p.Attribute("name") ?? "").Trim(), new MapPos((int?)p.Attribute("x") ?? -1, (int?)p.Attribute("y") ?? -1));
        s.Edit.End();
    }
}

/// <summary>
/// Named points (map-editor.md §4.2, <see cref="MapPoints"/>) as a section of the object list: "New named point" places a point with
/// a free name; an existing point's entry moves that point to the click; Remove takes them away. The points are drawn on the map with their names
/// (<see cref="NamedPointMarks"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class NamedPointSection() : ObjectSection(SectionId, "!core.mapeditor.objects.namedpoints", 1300)
{
    public const string SectionId = "core.mapeditor.objects.namedpoints";

    /// <summary>
    /// The id of the entry that makes a new point.
    /// </summary>
    public const string NewId = "";

    public override bool OnePerClick => true;

    public override IEnumerable<ObjectEntry> Entries(EditorContext c) =>
        c.Edit.Points.All.Select(Entry).Prepend(new ObjectEntry(Id, NewId, Locale.Fetch("!core.mapeditor.objects.namedpoint.new")) { Counted = false });

    ObjectEntry Entry(MapPoint p) => new(Id, p.Name, p.Name);

    public override ObjectEntry? Find(EditorContext c, string id) => Entries(c).FirstOrDefault(e => e.Id == id);

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Id.Length > 0) return c.Edit.MovePoint(entry.Id, at.Cell);
        return c.Edit.Points.At(at.Cell) is null && c.Edit.AddPoint(FreeName(c.Edit.Points), at.Cell);
    }

    // a name no point has: "Point" and the first free number
    static string FreeName(MapPoints points)
    {
        string prefix = Locale.Fetch("!core.mapeditor.objects.namedpoint.prefix");
        for (int n = points.All.Count + 1; ; n++)
            if (points.Find($"{prefix} {n}") is null) return $"{prefix} {n}";
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var p in c.Edit.Points.All.Where(p => area.Contains(p.Cell) && only?.Invoke(p.Name) != false).ToList())
            if (c.Edit.RemovePoint(p.Name)) n++;
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => c.Edit.Points.At(at.Cell) is { } p ? Entry(p) : null;
}

/// <summary>
/// The named points drawn on the map (map-editor.md §4.2): a small mark on each point's cell and its name above it, the name drawn
/// through the hills; rebuilt when the map is edited (a point changed, the ground under one). Set up for every open editor.
/// </summary>
internal sealed class NamedPointMarks : IDisposable
{
    static readonly Color Colour = new(1f, 0.85f, 0.2f);
    readonly EditorContext c;
    readonly Node3D node = new() { Name = "NamedPoints" };

    public NamedPointMarks(EditorContext c)
    {
        this.c = c;
        c.Marks.AddChild(node);
        c.MapEdited += Rebuild;
        Build();
    }

    void Rebuild(GridRect _) => Build();

    void Build()
    {
        foreach (var child in node.GetChildren()) child.QueueFree();
        var all = c.Edit.Points.All;
        if (all.Count == 0) return;
        node.AddChild(GroundMarks.CellHexagons(c, all.Select(p => (p.Cell, Colour with { A = 0.55f })), scale: 0.5f));
        foreach (var p in all)
        {
            var at = c.Geometry.CellCenter(p.Cell);
            node.AddChild(new Label3D
            {
                Text = p.Name, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 48, PixelSize = 0.02f,
                Modulate = Colour, OutlineSize = 12, Position = at with { Y = MathF.Max(c.Geometry.HeightAt(at.X, at.Z), c.Geometry.WaterY) + 2.5f },
                AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            });
        }
    }

    public void Dispose()
    {
        c.MapEdited -= Rebuild;
        node.QueueFree();
    }
}
