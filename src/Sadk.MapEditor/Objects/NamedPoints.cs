using System.Xml.Linq;
using Core.Game.Editing;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// A place with a name that a map script uses instead of coordinates, so it moves with the map (docs/remake/map-editor.md §4.2,
/// §3.5). The editor's own data: kept in its file beside the map (<see cref="MapEditorParts.Sidecar"/>), never part of the map the
/// game reads. A remake addition; the original has none.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record NamedPoint(string Name, MapPos Cell);

/// <summary>
/// The open map's named points (<see cref="NamedPoint"/>), in the order they were made; names are unique. They change through the
/// open edit (<see cref="Add"/>, <see cref="Move"/>, <see cref="Remove"/>, <see cref="Rename"/>), so every change is undone with the
/// edit it belongs to.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class NamedPoints
{
    /// <summary>
    /// The sidecar part's id (the element <c>&lt;Part id="core.mapeditor.namedpoints"&gt;</c> of the editor's file).
    /// </summary>
    public const string PartId = "core.mapeditor.namedpoints";

    readonly List<NamedPoint> points = new();

    public IReadOnlyList<NamedPoint> All => points;

    /// <summary>
    /// The points changed (made, moved, renamed, removed, undone, read).
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The index of the first point on the cell, or −1.
    /// </summary>
    public int IndexAt(MapPos cell) => points.FindIndex(p => p.Cell == cell);

    /// <summary>
    /// The index of the point with the name, or −1.
    /// </summary>
    public int IndexOf(string name) => points.FindIndex(p => p.Name == name);

    /// <summary>
    /// A name no point has: the prefix and the first free number.
    /// </summary>
    public string FreeName(string prefix)
    {
        for (int n = points.Count + 1; ; n++)
            if (IndexOf($"{prefix} {n}") < 0) return $"{prefix} {n}";
    }

    /// <summary>
    /// A new point, inside the open edit; false when the name is taken.
    /// </summary>
    public bool Add(MapEditing edit, NamedPoint p)
    {
        if (IndexOf(p.Name) >= 0) return false;
        Apply(new Change(this, points.Count, null, p), edit);
        return true;
    }

    /// <summary>
    /// The point of the name moved to a cell, inside the open edit.
    /// </summary>
    public bool Move(MapEditing edit, string name, MapPos cell)
    {
        int i = IndexOf(name);
        if (i < 0 || points[i].Cell == cell) return false;
        Apply(new Change(this, i, points[i], points[i] with { Cell = cell }), edit);
        return true;
    }

    /// <summary>
    /// The point of the name renamed, inside the open edit; false when the new name is empty or taken.
    /// </summary>
    public bool Rename(MapEditing edit, string name, string to)
    {
        int i = IndexOf(name);
        to = to.Trim();
        if (i < 0 || to.Length == 0 || IndexOf(to) >= 0) return false;
        Apply(new Change(this, i, points[i], points[i] with { Name = to }), edit);
        return true;
    }

    /// <summary>
    /// The point of the name taken away, inside the open edit.
    /// </summary>
    public bool Remove(MapEditing edit, string name)
    {
        int i = IndexOf(name);
        if (i < 0) return false;
        Apply(new Change(this, i, points[i], null), edit);
        return true;
    }

    void Apply(Change change, MapEditing edit)
    {
        Set(change.Index, change.From, change.To);
        edit.Note(change);
    }

    void Set(int index, NamedPoint? from, NamedPoint? to)
    {
        if (from is null && to is not null) points.Insert(Math.Clamp(index, 0, points.Count), to);
        else if (from is not null && to is null) points.RemoveAt(index);
        else if (to is not null) points[index] = to;
        Changed?.Invoke();
    }

    /// <summary>
    /// The points as the sidecar part's element (null when there are none).
    /// </summary>
    public XElement? Save() => points.Count == 0 ? null
        : new XElement("Part", new XAttribute("id", PartId),
            points.Select(p => new XElement("Point", new XAttribute("name", p.Name), new XAttribute("x", p.Cell.X), new XAttribute("y", p.Cell.Y))));

    /// <summary>
    /// The points of a sidecar part's element (those before are dropped; a repeated name is left out).
    /// </summary>
    public void Load(XElement part)
    {
        points.Clear();
        foreach (var p in part.Elements("Point"))
            if ((string?)p.Attribute("name") is { Length: > 0 } name && IndexOf(name) < 0)
                points.Add(new NamedPoint(name, new MapPos((int?)p.Attribute("x") ?? 0, (int?)p.Attribute("y") ?? 0)));
        Changed?.Invoke();
    }

    // a point made, changed or removed at an index: from → to; undone to → from
    sealed record Change(NamedPoints Owner, int Index, NamedPoint? From, NamedPoint? To) : IEditChange
    {
        public void Undo(World world) => Owner.Set(Index, To, From);
        public void Redo(World world) => Owner.Set(Index, From, To);
    }
}

/// <summary>
/// Named points (map-editor.md §4.2) as a section of the object list: "New named point" places a point with a free name; an
/// existing point's entry moves that point to the click; Remove takes them away. The points are drawn on the map with their names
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
        c.NamedPoints.All.Select(p => new ObjectEntry(Id, p.Name, p.Name)).Prepend(new ObjectEntry(Id, NewId, Locale.Fetch("!core.mapeditor.objects.namedpoint.new")) { Counted = false });

    public override ObjectEntry? Find(EditorContext c, string id) => Entries(c).FirstOrDefault(e => e.Id == id);

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (!c.Map.InMap(at.Cell)) return false;
        var points = c.NamedPoints;
        if (entry.Id.Length > 0) return points.Move(c.Edit, entry.Id, at.Cell);
        if (points.IndexAt(at.Cell) >= 0) return false;
        return points.Add(c.Edit, new NamedPoint(points.FreeName(Locale.Fetch("!core.mapeditor.objects.namedpoint.prefix")), at.Cell));
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var p in c.NamedPoints.All.Where(p => area.Contains(p.Cell) && only?.Invoke(p.Name) != false).ToList())
            if (c.NamedPoints.Remove(c.Edit, p.Name)) n++;
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) =>
        c.NamedPoints.IndexAt(at.Cell) is var i and >= 0 ? new ObjectEntry(Id, c.NamedPoints.All[i].Name, c.NamedPoints.All[i].Name) : null;

    /// <summary>
    /// The sidecar part that keeps the points beside the map.
    /// </summary>
    internal static SidecarPart Sidecar() => new(NamedPoints.PartId, c => c.NamedPoints.Save(), (c, x) => c.NamedPoints.Load(x));
}

/// <summary>
/// The named points drawn on the map (map-editor.md §4.2): a small mark on each point's cell and its name above it, the name drawn
/// through the hills; rebuilt when the points change. Set up for every open editor.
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
        c.NamedPoints.Changed += Build;
        c.MapEdited += Rebuild;
        Build();
    }

    void Rebuild(GridRect _) => Build();

    void Build()
    {
        foreach (var child in node.GetChildren()) child.QueueFree();
        var all = c.NamedPoints.All;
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
        c.NamedPoints.Changed -= Build;
        c.MapEdited -= Rebuild;
        node.QueueFree();
    }
}
