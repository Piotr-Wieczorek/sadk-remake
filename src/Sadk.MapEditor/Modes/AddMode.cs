using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Add (A; docs/remake/map-editor.md §4.3): places the entry chosen in the object list. Options: allow replacements (an object of
/// the entry's section already on a place is replaced; without it the place is skipped; textures always replace), radius,
/// probability (each place in the radius gets the entry with this chance; an entry of one object per click, a named point, goes
/// to the cursor's cell alone, <see cref="ObjectSection.OnePerClick"/>, and the cursor shows the cells it takes, red where it may not
/// stand, <see cref="ObjectSection.Outline"/>). Left click adds; Shift + press takes the object or
/// texture under the cursor as the chosen entry; Shift + scroll turns the object under the cursor (<see cref="ObjectTurner"/>);
/// right click removes every object in the radius that is the chosen entry. The
/// cursor is a blue hexagon: the cells of the disc, or the vertex hexagon for an entry on the detailed grid.
/// <para>
/// The original editor's Add tools, one per mode (<c>HandleToolClick</c> S 00604dd0 with the button 0 and 1 branches,
/// map-editor-devtools.md §3.4), become the sections' placements (<see cref="ObjectSection.Place"/>: each tool's guard and
/// placement rule, §3.10) over a disc; the original places on the cursor cell alone (the pattern brush on a disc of 0, 2 or 4
/// cells by Shift and Ctrl, <c>PaintPatternBrush</c> S 00601920), the remake on the tools' radius with the probability (the
/// remake's options, as Heights). The original's pick branch (button 2, unreachable there, §3.1) is Shift + press. A held button
/// works again whenever the cursor reaches another place (a vertex for an entry on the detailed grid, else a cell): the original
/// applies its tool on every frame while the button is down (<c>Update</c> S 00609130), which on one place only repeats a
/// refused placement or, for a ground resource, adds the original's step of 2 per frame; the remake puts a resource's chosen
/// amount down at once (<see cref="ResourceSection"/>).
/// </para>
/// </summary>
public sealed class AddMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.add";

    static readonly Color Blue = new(0.3f, 0.55f, 1f), Red = new(1f, 0.3f, 0.25f);

    int button;
    readonly ObjectTurner turner;
    // the place last applied at: the vertex for a section on the detailed grid, else the cell's sample vertex
    FinePos? last;

    public AddMode(EditorContext context) : base(context)
    {
        turner = new ObjectTurner(context);
        context.Objects.Changed += RedrawCursor;
    }

    public override bool HasRadius => true;

    public override bool TakesShiftScroll => true;

    public override string Help => "!core.mapeditor.add.help";

    protected override Color CursorColour => Blue;

    protected override MeshInstance3D? MakeCursor(EditorPoint at) => Context.Objects is { Section: { OnePerClick: true } section, Entry: { } entry }
        ? section.Outline(Context, entry, ObjectPlace.OfCell(at.Cell)) is { } outline
            ? GroundMarks.CellHexagons(Context, outline.Cells.Select(c => (c, (outline.Fits ? CursorColour : Red) with { A = GroundMarks.InsideAlpha + 0.12f })))
            : ObjectTools.Cursor(Context, at, 0, false, CursorColour)
        : ObjectTools.Cursor(Context, at, Context.Tools.Radius, Context.Objects.Section?.OnVertices == true, CursorColour);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        box.AddChild(ObjectTools.ChosenLabel(Context));
        box.AddChild(ObjectTools.SectionOptions(Context));
        box.AddChild(OptionRows.Check("!core.mapeditor.add.replace", Context.Objects.Replace, on => Context.Objects.Replace = on));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.probability", 1, 100,
            () => Context.Tools.Probability, v => Context.Tools.Probability = v, Context.Tools));
        return box;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is InputEventMouseButton { ShiftPressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            if (wheel.Pressed && button == 0 && at is { } under) turner.Turn(under, wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
            return true;
        }
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        turner.End();
        int which = b.ButtonIndex == MouseButton.Left ? 1 : -1;
        if (!b.Pressed)
        {
            if (which != button) return false;
            button = 0;
            EndStroke();
            return true;
        }
        if (at is not { } p) return false;
        if (which == 1 && b.ShiftPressed)
        {
            if (ObjectTools.Pick(Context, p) is { } picked)
            {
                Context.Objects.Choose(picked.Section, picked.Entry);
                Context.Say(string.Format(Locale.Fetch("!core.mapeditor.objects.picked"), Locale.Fetch(picked.Section.Text), picked.Entry.Name));
            }
            else Context.Say("!core.mapeditor.objects.nothinghere");
            return true;
        }
        if (Context.Objects.Section is not { } section || Context.Objects.Entry is null)
        {
            Context.Say("!core.mapeditor.objects.choose");
            return true;
        }
        // what the map's format has no place for may still be taken away
        if ((which > 0 ? ObjectTools.WhyNot(Context, section, Context.Objects.Entry) : section.Unavailable) is { } why)
        {
            Context.Say(why);
            return true;
        }
        button = which;
        BeginStroke("!core.mapeditor.mode.add");
        Apply(p);
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        turner.Process(delta);
        if (button != 0 && at is { } p && PlaceOf(p) != last) Apply(p);
    }

    FinePos PlaceOf(EditorPoint at) => Context.Objects.Section?.OnVertices == true ? at.Vertex : at.Cell.SampleVertex;

    // one application inside the held stroke: a failure takes the stroke back and lets go of the button
    void Apply(EditorPoint at)
    {
        if (!Guarded("!core.mapeditor.mode.add", () => ApplyAt(at))) button = 0;
    }

    void ApplyAt(EditorPoint at)
    {
        last = PlaceOf(at);
        if (Context.Objects.Section is not { } section || Context.Objects.Entry is not { } entry) return;
        int radius = Context.Tools.Radius;
        if (button > 0 && section.OnePerClick) section.Place(Context, entry, ObjectPlace.OfCell(at.Cell), Context.Objects.Replace);
        else if (button > 0)
        {
            foreach (var place in ObjectTools.Places(Context, section, at, radius))
                if (ObjectTools.Draw(Context)) section.Place(Context, entry, place, Context.Objects.Replace);
        }
        else section.Take(Context, ObjectTools.Area(Context, at, radius, section.OnVertices), id => id == entry.Id);
        Context.Edit.Show();
        // whether another fits there has changed
        if (section.OnePerClick) RedrawCursor();
    }

    public override void Dispose()
    {
        Context.Objects.Changed -= RedrawCursor;
        turner.End();
        base.Dispose();
    }
}
