using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

/// <summary>
/// The forms a brush paints in (docs/remake/map-editor.md §4.3, Brushes; <see cref="BrushForm"/>): a brush file names its form by id
/// (<c>form="spread"</c>), the brush editor offers them in their order, and the Brushes mode paints with the form of the chosen
/// brush. core.mapeditor's are <see cref="SpreadForm"/> and <see cref="ScatterForm"/>; a mod adds one the same way:
/// <code><![CDATA[
/// ctx.Register(BrushForms.Registry, new MyRingForm());   // Id "mymod.ring", painting a ring of the radius
/// ]]></code>
/// A brush whose form nobody registered paints as <see cref="SpreadForm"/> and keeps its form's id when it is saved.
/// </summary>
[ModApi(Since = "0.4")]
public static class BrushForms
{
    /// <summary>
    /// The forms by id, in their order.
    /// </summary>
    public static readonly RegistryKey<BrushForm> Registry = EditorEntries.Key<BrushForm>("core.mapeditor.brushForms");

    /// <summary>
    /// The id of the form over the tools' circle (<see cref="SpreadForm"/>), a brush's at first.
    /// </summary>
    public const string SpreadId = "spread";

    /// <summary>
    /// The id of the original editor's scatter (<see cref="ScatterForm"/>).
    /// </summary>
    public const string ScatterId = "scatter";

    /// <summary>
    /// core.mapeditor's forms, as it registers them.
    /// </summary>
    public static IReadOnlyList<BrushForm> Own { get; } = [new SpreadForm(), new ScatterForm()];

    /// <summary>
    /// The form of an id (the letters' case ignored); without one registered, core.mapeditor's of that id, else
    /// <see cref="SpreadForm"/>.
    /// </summary>
    public static BrushForm Of(string? id)
    {
        if (id is { Length: > 0 })
        {
            if (Registry.Get(id) is { } exact) return exact;
            foreach (var f in Registry.All())
                if (string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) return f;
            foreach (var f in Own)
                if (string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) return f;
        }
        return Registry.Get(SpreadId) ?? Own[0];
    }

    /// <summary>
    /// The id a brush file's <c>form</c> means: a registered or core.mapeditor's form's id when the text names one (the letters'
    /// case ignored), else the text as it stands (a form of a mod that is not loaded); <see cref="SpreadId"/> for none.
    /// </summary>
    public static string IdOf(string? text)
    {
        if (text?.Trim() is not { Length: > 0 } t) return SpreadId;
        foreach (var f in Registry.All().Concat(Own))
            if (string.Equals(f.Id, t, StringComparison.OrdinalIgnoreCase)) return f.Id;
        return t;
    }
}

/// <summary>
/// A form a brush paints in (<see cref="BrushForms.Registry"/>): its id (what a brush file's <c>form</c> names), its name (a text
/// key), its order in the brush editor, what of a brush it uses (the tools' radius, the scatter distance, the categories'
/// strengths, the weight as the chance to be left out), and how it draws its cursor and paints at a point.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class BrushForm : IEditorEntry
{
    public abstract string Id { get; }

    /// <summary>
    /// The form's name, a text key.
    /// </summary>
    public abstract string Text { get; }

    public virtual int Order => 0;

    /// <summary>
    /// Whether it paints within the tools' radius (the Brushes mode then has a radius: Ctrl + scroll, the status bar).
    /// </summary>
    public virtual bool HasRadius => true;

    /// <summary>
    /// Whether it uses the brush's scatter distance (<see cref="Brush.Size"/>): the brush editor shows it then.
    /// </summary>
    public virtual bool UsesSize => false;

    /// <summary>
    /// Whether it uses the categories' strengths (<see cref="Brush.Strengths"/>): the brush editor and the brush list show them then.
    /// </summary>
    public virtual bool HasStrengths => true;

    /// <summary>
    /// Whether an object entry's weight is the chance that it is left out (the original's scatter) rather than its share of its
    /// category: the brush editor shows the chance an object is placed then.
    /// </summary>
    public virtual bool WeightLeavesOut => false;

    /// <summary>
    /// What the brush editor says of the form under a brush's origin (a text key), or null.
    /// </summary>
    public virtual string? Note => null;

    /// <summary>
    /// The weight an entry of a section gets when the brush editor adds it.
    /// </summary>
    public virtual float NewWeight(ObjectSection section) => 1f;

    /// <summary>
    /// The cursor at the point the paint stands for (null: none).
    /// </summary>
    public abstract MeshInstance3D? Cursor(BrushPaint paint);

    /// <summary>
    /// Paints the brush at the point, inside the stroke that is open: every placement through its section
    /// (<see cref="ObjectSection.Place"/>, the game's rules).
    /// </summary>
    public abstract void Paint(BrushPaint paint);
}

/// <summary>
/// One painting of the Brushes mode at a point (<see cref="BrushForm.Paint"/>, <see cref="BrushForm.Cursor"/>): the open editor,
/// the brush, the point, the brush's entries by category (the switched-off categories and, while painting, what the map's format
/// has no place for left out), and the shared helpers of the forms: the places in the tools' circle with the share of each that
/// the circle covers, the original's draw of 0..1 and its weighted draw.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class BrushPaint(EditorContext context, Brush brush, EditorPoint at,
    IReadOnlyList<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> groups)
{
    public EditorContext Context { get; } = context;
    public Brush Brush { get; } = brush;
    public EditorPoint At { get; } = at;

    /// <summary>
    /// The brush's entries grouped by the object list's section that lists them, in the brush's order.
    /// </summary>
    public IReadOnlyList<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> Groups { get; } = groups;

    /// <summary>
    /// The tools' circle's radius in world units: the tools' radius (at least half a step) in steps of the detailed grid.
    /// </summary>
    public float CircleRadius => MathF.Max(Context.Tools.Radius, 0.5f) * Context.Geometry.StepX;

    /// <summary>
    /// The cells the circle reaches (<see cref="EditorContext.Reach"/>), each with the share of it the circle covers: the overlap
    /// across the cell's inner radius as a linear ramp [inferred: an approximation of the covered area].
    /// </summary>
    public IEnumerable<(MapPos Cell, float Share)> Cells()
    {
        var g = Context.Geometry;
        var centre = g.Vertex(At.Vertex.X, At.Vertex.Y);
        float r = CircleRadius, h = 2 * g.StepX;
        foreach (var cell in Context.Reach.Cells(At.Cell, Context.Tools.Radius / 4 + 1))
        {
            if (!Context.Map.InMap(cell)) continue;
            var p = g.CellCenter(cell);
            float share = Share(new Vector2(p.X - centre.X, p.Z - centre.Z).Length(), r, h);
            if (share > 0) yield return (cell, share);
        }
    }

    /// <summary>
    /// The vertices the circle reaches, each with its share (across half a vertex step).
    /// </summary>
    public IEnumerable<(FinePos Vertex, float Share)> Vertices()
    {
        var g = Context.Geometry;
        var centre = g.Vertex(At.Vertex.X, At.Vertex.Y);
        float r = CircleRadius, h = 0.5f * g.StepX;
        foreach (var v in Context.Reach.Vertices(At.Vertex, Context.Tools.Radius + 1))
        {
            if (!Context.Map.InVertexGrid(v)) continue;
            var p = g.Vertex(v.X, v.Y);
            float share = Share(new Vector2(p.X - centre.X, p.Z - centre.Z).Length(), r, h);
            if (share > 0) yield return (v, share);
        }
    }

    // the share of a place of half-width h at distance d that a circle of radius r covers (a linear ramp across its width)
    static float Share(float d, float r, float h) => Math.Clamp((r + h - d) / (2 * h), 0f, 1f);

    /// <summary>
    /// <c>(rand() &amp; 0x7fff) / 32767.0</c>, the original's draw of 0..1 (S 00602f20), from the tools' own random stream
    /// (<see cref="EditorContext.ToolRandom"/>).
    /// </summary>
    public float Rand01() => Context.ToolRandom.Next(32768) / 32767f;

    /// <summary>
    /// An entry drawn by the weights: <c>t = r · W</c>, the first entry with <c>acc ≤ t ≤ acc + w</c> (S 00602f20 step 4); the first
    /// when every weight is 0, null for none.
    /// </summary>
    public ObjectEntry? Weighted(List<(ObjectEntry Entry, float Weight)> entries)
    {
        if (entries.Count == 0) return null;
        float total = entries.Sum(e => Math.Max(0, e.Weight));
        if (total <= 0) return entries[0].Entry;
        float t = Rand01() * total, acc = 0;
        foreach (var (entry, weight) in entries)
        {
            float w = Math.Max(0, weight);
            if (acc <= t && t <= acc + w) return entry;
            acc += w;
        }
        return entries[^1].Entry;
    }

    /// <summary>
    /// The brush's entries in its order with their sections and weights.
    /// </summary>
    public IEnumerable<(ObjectSection Section, ObjectEntry Entry, float Weight)> Ordered()
    {
        foreach (var be in Brush.Entries)
            foreach (var (section, entries) in Groups)
                foreach (var (entry, weight) in entries)
                    if (entry.Id == be.Key && entry.Entry?.Kind.Name == be.Kind)
                    {
                        yield return (section, entry, weight);
                        goto next;
                    }
            next: ;
    }
}

/// <summary>
/// Over the tools' circle (the draft's brush; <see cref="BrushForms.SpreadId"/>): every place (a cell, or a vertex for a section on
/// the detailed grid) the tools reach (<see cref="EditorContext.Reach"/>) gets, per category, one entry drawn by the entries' weights
/// (the original's weighted draw, <c>ScatterAtCursor</c> S 00602f20 step 4), with the tools' probability times the category's
/// strength (<see cref="Brush.StrengthOf"/>, DnG-AdK-Mapedit's brush editor's strength of its elements and of its patterns) times
/// the share of the place the circle covers, so the edge thins out (<see cref="BrushPaint.Cells"/>). Ground categories (textures)
/// are painted first, so objects test the new ground. Every placement is the section's (<see cref="ObjectSection.Place"/>: the
/// game's rules; an object already there stays).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SpreadForm : BrushForm
{
    static readonly Color Orange = new(1f, 0.6f, 0.15f);

    public override string Id => BrushForms.SpreadId;
    public override string Text => "!core.mapeditor.brushes.form.spread";
    public override int Order => 100;

    public override MeshInstance3D? Cursor(BrushPaint p)
    {
        var cursor = GroundMarks.CellHexagons(p.Context, p.Cells().Select(x => (x.Cell, Orange with { A = 0.08f + 0.3f * x.Share })));
        var g = p.Context.Geometry;
        var centre = g.Vertex(p.At.Vertex.X, p.At.Vertex.Y);
        float r = p.CircleRadius;
        var mesh = (ImmediateMesh)cursor.Mesh;
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip, GroundMarks.Material(false));
        for (int k = 0; k <= 64; k++)
        {
            float a = k * MathF.Tau / 64;
            float x = centre.X + MathF.Cos(a) * r, z = centre.Z + MathF.Sin(a) * r;
            mesh.SurfaceSetColor(Orange);
            mesh.SurfaceAddVertex(new Vector3(x, MathF.Max(g.HeightAt(x, z), g.WaterY) + GroundMarks.Lift, z));
        }
        mesh.SurfaceEnd();
        return cursor;
    }

    public override void Paint(BrushPaint p)
    {
        var c = p.Context;
        List<(MapPos Cell, float Share)>? cells = null;
        List<(FinePos Vertex, float Share)>? vertices = null;
        foreach (var (section, entries) in p.Groups.OrderBy(g => g.Section.IsObject))
        {
            var places = section.OnVertices
                ? (vertices ??= p.Vertices().ToList()).Select(x => (Place: new ObjectPlace(HexGrid.NearestCell(x.Vertex, c.Map.Width, c.Map.Height), x.Vertex), x.Share))
                : (cells ??= p.Cells().ToList()).Select(x => (Place: ObjectPlace.OfCell(x.Cell), x.Share));
            float strength = Math.Clamp(p.Brush.StrengthOf(section.Id) / Brush.FullStrength, 0f, 1f);
            if (strength <= 0) continue;
            foreach (var (place, share) in places)
                if (ObjectTools.Draw(c, share * strength) && p.Weighted(entries) is { } entry) section.Place(c, entry, place, c.Objects.Replace);
        }
    }
}

/// <summary>
/// The original editor's scatter (<see cref="BrushForms.ScatterId"/>), <c>ScatterAtCursor</c> S 00602f20 (read 2026-12-10), ported
/// whole: from the cursor cell's sample vertex, for every object entry of the brush in order, a draw
/// <c>r = (rand() &amp; 0x7fff) / 32767</c> leaves it out when its weight is above <c>r</c>; else <c>a = (rand() % 6) · 60°</c> and the
/// target vertex is the centre plus <c>(trunc(sin a · size), trunc(cos a · size))</c>, where the object is placed through
/// <c>MapEditor_PlaceObjectByPropertyId</c> S 00602ac0 (the vertex in the grid; the entry's section's rule: a building where none
/// is found, a deposit where the cell has none and <c>CanPlaceDepositAt</c> allows it, a doodad where none stands on the vertex, an
/// animal on a walkable cell without one, an ambient where the cell has none); when it was placed and the brush has ground
/// entries, one of them is drawn by weight (<c>t = r · W</c>, the first entry with <c>acc ≤ t ≤ acc + w</c>) and painted on the
/// target's cell. [original-bug] S 00602ac0: the original's scatter places a blocking doodad without the cell test of its doodad
/// tool (S 00604dd0 mode 8), so a blocking doodad could land beside another on one cell; the remake's sections use the doodad
/// tool's rule everywhere. Buildings are not placed yet (the Buildings section, [TODO] S 0055a090). The original's map-update
/// batch and flush are the stroke's edit (<see cref="Core.Game.Editing.MapEditing.Show"/>). A point the tools do not reach from the
/// cursor cell (a cliff between, <see cref="EditorContext.Reach"/>) is skipped, as an object the rules refuse is (a remake
/// tool option; the original's tools are not stopped by cliffs).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ScatterForm : BrushForm
{
    static readonly Color Orange = new(1f, 0.6f, 0.15f);

    public override string Id => BrushForms.ScatterId;
    public override string Text => "!core.mapeditor.brushes.form.scatter";
    public override int Order => 200;
    public override bool HasRadius => false;
    public override bool UsesSize => true;
    public override bool HasStrengths => false;
    public override bool WeightLeavesOut => true;
    public override string? Note => "!core.mapeditor.brusheditor.scatter.note";

    /// <summary>
    /// An object entry added to a scatter brush is placed four times in five (a weight of 0.2); a ground entry gets 1.
    /// </summary>
    public override float NewWeight(ObjectSection section) => section.IsObject ? 0.2f : 1f;

    public override MeshInstance3D? Cursor(BrushPaint p)
    {
        var c = p.Context;
        var centre = p.At.Cell.SampleVertex;
        var cells = Enumerable.Range(0, 6).Select(k => Target(centre, k, p.Brush.Size)).Where(c.Map.InVertexGrid)
            .Select(HexGrid.CellOfVertex).Where(c.Map.InMap).Prepend(p.At.Cell).Distinct();
        return GroundMarks.CellHexagons(c, cells.Select(x => (x, Orange with { A = 0.45f })));
    }

    public override void Paint(BrushPaint p)
    {
        var c = p.Context;
        var centre = p.At.Cell.SampleVertex;
        // the cells the tools reach from the cursor cell (cliffs stop them), as far as the six points lie
        var reached = c.Reach.Cells(p.At.Cell, p.Brush.Size / 4 + 2).ToHashSet();
        var ground = p.Groups.Where(g => !g.Section.IsObject).SelectMany(g => g.Entries.Select(e => (g.Section, e.Entry, e.Weight))).ToList();
        foreach (var (section, entry, weight) in p.Ordered())
        {
            if (!section.IsObject) continue;
            float r = p.Rand01();
            if (weight > r) continue;
            var target = Target(centre, c.ToolRandom.Next(6), p.Brush.Size);
            if (!c.Map.InVertexGrid(target)) continue;
            var cell = HexGrid.CellOfVertex(target);
            if (!reached.Contains(cell)) continue;
            if (!section.Place(c, entry, new ObjectPlace(cell, target), c.Objects.Replace) || ground.Count == 0) continue;
            float total = ground.Sum(g => g.Weight);
            float t = p.Rand01() * total, acc = 0;
            foreach (var g in ground)
            {
                if (acc <= t && t <= acc + g.Weight)
                {
                    g.Section.Place(c, g.Entry, ObjectPlace.OfCell(cell), false);
                    break;
                }
                acc += g.Weight;
            }
        }
    }

    /// <summary>
    /// The scatter's target of direction <paramref name="k"/>: the centre plus <c>(trunc(sin a · size), trunc(cos a · size))</c>,
    /// <c>a = k · 2π/6</c> (S 00602f20).
    /// </summary>
    public static FinePos Target(FinePos centre, int k, int size)
    {
        double a = k * (2 * Math.PI / 6);
        return new FinePos(centre.X + (int)(Math.Sin(a) * size), centre.Y + (int)(Math.Cos(a) * size));
    }
}
