using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Brushes (B; docs/remake/map-editor.md §4.3): paints the brush chosen in the brush list (<see cref="EditorPick.Brush"/>).
/// Options: radius, probability, and the categories the brush paints (the object list's sections of its entries), each one
/// switchable for the strokes. Left click and drag paint; right click and drag remove, inside the circle, what the brush paints
/// (as Add's right click). A held button paints again whenever the cursor reaches another vertex.
/// <para>
/// A brush of the form <see cref="BrushForm.Spread"/> (the draft's brush) paints over a circle of the radius: every place (a cell,
/// or a vertex for a section on the detailed grid) the tools reach (<see cref="EditorContext.Reach"/>) gets, per category, one
/// entry drawn by the entries' weights (the original's weighted draw, <c>ScatterAtCursor</c> S 00602f20 step 4), with the tools'
/// probability times the category's strength (<see cref="Brush.StrengthOf"/>, DnG-AdK-Mapedit's brush editor's strength of its
/// elements and of its patterns) times the share of the place the circle covers, so the edge thins out. The share is the overlap of the circle
/// with the place across its width (half a vertex step for a vertex, the cell's inner radius for a cell) as a linear ramp
/// [inferred: an approximation of the covered area]. Ground categories (textures) are painted first, so objects test the new
/// ground. Every placement is the section's (<see cref="ObjectSection.Place"/>: the game's rules; an object already there stays).
/// </para>
/// <para>
/// A brush of the form <see cref="BrushForm.Scatter"/> is the original's scatter, <c>ScatterAtCursor</c> S 00602f20 (read
/// 2026-12-10), ported whole: from the cursor cell's sample vertex, for every object entry of the brush in order, a draw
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
/// </para>
/// </summary>
public sealed class BrushesMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.brushes";

    static readonly Color Orange = new(1f, 0.6f, 0.15f);

    /// <summary>
    /// The categories (section ids) switched off for the strokes, kept while the editor runs.
    /// </summary>
    public static HashSet<string> SwitchedOff { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The Brushes mode's choices kept between sessions and runs (<see cref="ToolMemory"/>): the brush chosen and the categories
    /// switched off. The radius, the probability and "allow replacements" are kept with the options the modes share
    /// (<see cref="EditorSettings.KeepTools"/>).
    /// </summary>
    internal static void Keep(EditorContext c)
    {
        c.Memory.Keep("brushes.chosen", () => c.Pick.Brush, v => c.Pick.Brush = v.Length > 0 ? c.Brushes.Follow(v) : null);
        c.Memory.Keep("brushes.off", () => string.Join("|", SwitchedOff.Order(StringComparer.Ordinal)), v =>
        {
            SwitchedOff.Clear();
            foreach (var id in v.Split('|', StringSplitOptions.RemoveEmptyEntries)) SwitchedOff.Add(id);
        });
    }

    int button;
    FinePos? last;
    VBoxContainer? categories;

    public BrushesMode(EditorContext context) : base(context)
    {
        context.Pick.Changed += BrushChanged;
        context.Brushes.Changed += BrushChanged;
    }

    Brush? Brush => Context.Brushes.Get(Context.Pick.Brush);

    public override bool HasRadius => Brush?.Form != BrushForm.Scatter;

    public override string Help => "!core.mapeditor.brushes.help";

    protected override Color CursorColour => Orange;

    void BrushChanged()
    {
        RedrawCursor();
        FillCategories();
    }

    public override Control? Options()
    {
        var box = new VBoxContainer();
        var name = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(name);
        var editor = new Button { Text = "!core.mapeditor.brusheditor.open", TooltipText = "!core.mapeditor.brusheditor.open.tip" };
        editor.Pressed += () => Context.OpenDialog(Brushes.BrushEditor.DialogId);
        box.AddChild(editor);
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.probability", 1, 100,
            () => Context.Tools.Probability, v => Context.Tools.Probability = v, Context.Tools));
        box.AddChild(OptionRows.Check("!core.mapeditor.add.replace", Context.Objects.Replace, on => Context.Objects.Replace = on));
        categories = new VBoxContainer();
        box.AddChild(categories);
        void ShowName() => name.Text = Brush is { } b
            ? string.Format(Locale.Fetch("!core.mapeditor.brushes.chosen"), b.Name, Locale.Fetch($"!core.mapeditor.brushes.form.{b.Form.ToString().ToLowerInvariant()}"))
            : Locale.Fetch("!core.mapeditor.brushes.none");
        ShowName();
        Context.Pick.Changed += ShowName;
        Context.Brushes.Changed += ShowName;
        name.TreeExiting += () =>
        {
            Context.Pick.Changed -= ShowName;
            Context.Brushes.Changed -= ShowName;
        };
        FillCategories();
        return box;
    }

    // a check box per category the brush paints
    void FillCategories()
    {
        if (categories is null || !GodotObject.IsInstanceValid(categories)) return;
        foreach (var child in categories.GetChildren()) child.QueueFree();
        if (Brush is not { } b) return;
        foreach (var section in Groups(b, all: true).Select(g => g.Section).Distinct())
        {
            var id = section.Id;
            categories.AddChild(OptionRows.Check(section.Text, !SwitchedOff.Contains(id), on =>
            {
                if (on) SwitchedOff.Remove(id);
                else SwitchedOff.Add(id);
            }));
        }
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        if (Brush is { Form: BrushForm.Scatter } b)
        {
            var centre = at.Cell.SampleVertex;
            var cells = Enumerable.Range(0, 6).Select(k => ScatterTarget(centre, k, b.Size)).Where(Context.Map.InVertexGrid)
                .Select(HexGrid.CellOfVertex).Where(Context.Map.InMap).Prepend(at.Cell).Distinct();
            return GroundMarks.CellHexagons(Context, cells.Select(c => (c, Orange with { A = 0.45f })));
        }
        var cursor = GroundMarks.CellHexagons(Context, Cells(at).Select(x => (x.Cell, Orange with { A = 0.08f + 0.3f * x.Share })));
        AddCircle(cursor, at);
        return cursor;
    }

    // the circle of the radius on the ground
    void AddCircle(MeshInstance3D cursor, EditorPoint at)
    {
        var g = Context.Geometry;
        var centre = g.Vertex(at.Vertex.X, at.Vertex.Y);
        float r = CircleRadius();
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
    }

    float CircleRadius() => MathF.Max(Context.Tools.Radius, 0.5f) * Context.Geometry.StepX;

    // the cells the circle reaches, each with the share of it the circle covers
    IEnumerable<(MapPos Cell, float Share)> Cells(EditorPoint at)
    {
        var g = Context.Geometry;
        var centre = g.Vertex(at.Vertex.X, at.Vertex.Y);
        float r = CircleRadius(), h = 2 * g.StepX;
        foreach (var cell in Context.Reach.Cells(at.Cell, Context.Tools.Radius / 4 + 1))
        {
            if (!Context.Map.InMap(cell)) continue;
            var p = g.CellCenter(cell);
            float share = Share(new Vector2(p.X - centre.X, p.Z - centre.Z).Length(), r, h);
            if (share > 0) yield return (cell, share);
        }
    }

    // the vertices the circle reaches, each with its share
    IEnumerable<(FinePos Vertex, float Share)> Vertices(EditorPoint at)
    {
        var g = Context.Geometry;
        var centre = g.Vertex(at.Vertex.X, at.Vertex.Y);
        float r = CircleRadius(), h = 0.5f * g.StepX;
        foreach (var v in Context.Reach.Vertices(at.Vertex, Context.Tools.Radius + 1))
        {
            if (!Context.Map.InVertexGrid(v)) continue;
            var p = g.Vertex(v.X, v.Y);
            float share = Share(new Vector2(p.X - centre.X, p.Z - centre.Z).Length(), r, h);
            if (share > 0) yield return (v, share);
        }
    }

    // the share of a place of half-width h at distance d that a circle of radius r covers (a linear ramp across its width)
    static float Share(float d, float r, float h) => Math.Clamp((r + h - d) / (2 * h), 0f, 1f);

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        int which = b.ButtonIndex == MouseButton.Left ? 1 : -1;
        if (!b.Pressed)
        {
            if (which != button) return false;
            button = 0;
            EndStroke();
            return true;
        }
        if (at is not { } p) return false;
        if (Brush is null)
        {
            Context.Say("!core.mapeditor.brushes.choose");
            return true;
        }
        button = which;
        BeginStroke("!core.mapeditor.mode.brushes");
        Apply(p);
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (button != 0 && at is { } p && p.Vertex != last) Apply(p);
    }

    // one application inside the held stroke: a failure takes the stroke back and lets go of the button
    void Apply(EditorPoint at)
    {
        if (!Guarded("!core.mapeditor.mode.brushes", () => ApplyAt(at))) button = 0;
    }

    void ApplyAt(EditorPoint at)
    {
        last = at.Vertex;
        if (Brush is not { } brush) return;
        var groups = Groups(brush, all: false);
        // nothing is painted that the map's format has no place for; it may still be taken away
        if (button > 0)
        {
            foreach (var (section, entries) in groups) entries.RemoveAll(x => ObjectTools.WhyNot(Context, section, x.Entry) is not null);
            groups.RemoveAll(g => g.Entries.Count == 0);
        }
        if (button < 0)
        {
            // on the detailed grid: a doodad goes when its vertex is in the circle, an object on cells when its cell is nearest
            var area = ObjectArea.OfVertices(Vertices(at).Select(x => x.Vertex), Context.Map.Width, Context.Map.Height);
            foreach (var (section, entries) in groups)
            {
                var ids = entries.Select(x => x.Entry.Id).ToHashSet();
                section.Take(Context, area, ids.Contains);
            }
        }
        else if (brush.Form == BrushForm.Scatter) Scatter(at, brush, groups);
        else Spread(at, brush, groups);
        Context.Edit.Show();
    }

    void Spread(EditorPoint at, Brush brush, List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> groups)
    {
        List<(MapPos Cell, float Share)>? cells = null;
        List<(FinePos Vertex, float Share)>? vertices = null;
        foreach (var (section, entries) in groups.OrderBy(g => g.Section.IsObject))
        {
            var places = section.OnVertices
                ? (vertices ??= Vertices(at).ToList()).Select(x => (Place: new ObjectPlace(HexGrid.NearestCell(x.Vertex, Context.Map.Width, Context.Map.Height), x.Vertex), x.Share))
                : (cells ??= Cells(at).ToList()).Select(x => (Place: ObjectPlace.OfCell(x.Cell), x.Share));
            float strength = Math.Clamp(brush.StrengthOf(section.Id) / Brush.FullStrength, 0f, 1f);
            if (strength <= 0) continue;
            foreach (var (place, share) in places)
                if (ObjectTools.Draw(Context, share * strength) && Weighted(entries) is { } entry) section.Place(Context, entry, place, Context.Objects.Replace);
        }
    }

    /// <summary>
    /// <c>ScatterAtCursor</c> S 00602f20 (see the class remarks).
    /// </summary>
    void Scatter(EditorPoint at, Brush brush, List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> groups)
    {
        var centre = at.Cell.SampleVertex;
        // the cells the tools reach from the cursor cell (cliffs stop them), as far as the six points lie
        var reached = Context.Reach.Cells(at.Cell, brush.Size / 4 + 2).ToHashSet();
        var ground = groups.Where(g => !g.Section.IsObject).SelectMany(g => g.Entries.Select(e => (g.Section, e.Entry, e.Weight))).ToList();
        foreach (var (section, entry, weight) in Ordered(brush, groups))
        {
            if (!section.IsObject) continue;
            float r = Rand01();
            if (weight > r) continue;
            var target = ScatterTarget(centre, Context.ToolRandom.Next(6), brush.Size);
            if (!Context.Map.InVertexGrid(target)) continue;
            var cell = HexGrid.CellOfVertex(target);
            if (!reached.Contains(cell)) continue;
            if (!section.Place(Context, entry, new ObjectPlace(cell, target), Context.Objects.Replace) || ground.Count == 0) continue;
            float total = ground.Sum(g => g.Weight);
            float t = Rand01() * total, acc = 0;
            foreach (var g in ground)
            {
                if (acc <= t && t <= acc + g.Weight)
                {
                    g.Section.Place(Context, g.Entry, ObjectPlace.OfCell(cell), false);
                    break;
                }
                acc += g.Weight;
            }
        }
    }

    // (rand() & 0x7fff) / 32767.0, the original's draw of 0..1 (S 00602f20)
    float Rand01() => Context.ToolRandom.Next(32768) / 32767f;

    // the scatter's target of direction k: the centre plus (trunc(sin a · size), trunc(cos a · size)), a = k · 2π/6
    static FinePos ScatterTarget(FinePos centre, int k, int size)
    {
        double a = k * (2 * Math.PI / 6);
        return new FinePos(centre.X + (int)(Math.Sin(a) * size), centre.Y + (int)(Math.Cos(a) * size));
    }

    // an entry drawn by the weights: t = r · W, the first entry with acc ≤ t ≤ acc + w (S 00602f20 step 4)
    ObjectEntry? Weighted(List<(ObjectEntry Entry, float Weight)> entries)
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

    // the brush's entries in its order with their sections
    IEnumerable<(ObjectSection Section, ObjectEntry Entry, float Weight)> Ordered(Brush brush,
        List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> groups)
    {
        foreach (var be in brush.Entries)
            foreach (var (section, entries) in groups)
                foreach (var (entry, weight) in entries)
                    if (entry.Id == be.Key && entry.Entry?.Kind.Name == be.Kind)
                    {
                        yield return (section, entry, weight);
                        goto next;
                    }
            next: ;
    }

    /// <summary>
    /// The brush's entries by category: each resolved to the object list's section that lists it (the first that does, in the
    /// list's order), the switched-off categories left out unless <paramref name="all"/>. An entry the registry or no section
    /// has is left out.
    /// </summary>
    List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> Groups(Brush brush, bool all) =>
        BrushGroups.Of(Context, brush).Where(g => all || !SwitchedOff.Contains(g.Section.Id)).ToList();

    public override void Dispose()
    {
        Context.Pick.Changed -= BrushChanged;
        Context.Brushes.Changed -= BrushChanged;
        base.Dispose();
    }
}
