using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Copy (C; docs/remake/map-editor.md §4.3): copies what lies under the hexagon and puts it down elsewhere, the original editor's
/// CopyPaste tool (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 16; map-editor-devtools.md §3.7).
/// <list type="bullet">
/// <item>The first left click copies what lies under the hexagon of the radius around the clicked cell, as far as the tools reach
/// (<see cref="MapCopy.Capture(World, IEditorReach, FinePos, int, CliffMarks)"/>; the original sets an anchor with the click and copies on the release, its radius the distance
/// dragged, S 00609130).</item>
/// <item>Every further left click puts the copy down at the clicked cell (<see cref="MapCopy.Paste"/>,
/// <c>PasteCopyBuffer</c> S 00602780), one undo step each; the cursor shows where it lands.</item>
/// <item>Right click drops the copy (S 00604dd0, mode 16, right button: <c>Stl_VectorCopyPasteCell_Clear</c> S 00603220).</item>
/// </list>
/// The tool panel chooses what is put down (<see cref="PasteOptions"/>: the categories, flip x and y, the height), offers the
/// original's paste presets of <c>copypaste.lua</c> (<see cref="PastePresets"/>) and keeps the copy in hand under a name or takes a
/// kept one up again (<see cref="KeptCopies"/>).
/// </summary>
public sealed class CopyMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.copy";

    static Color Preview => new(0.55f, 0.85f, 1f);

    Label? holding;
    OptionButton? kept;
    readonly PasteOptionsPanel panel;

    public CopyMode(EditorContext context) : base(context)
    {
        panel = new PasteOptionsPanel(() => Context.Shaping.Paste, RedrawCursor) { Context = context };
        var s = Context.Shaping;
        s.Presets ??= PastePresets.Read(Context.Render.Vfs, m => Context.Mod.Log.Warning(m));
        s.Kept ??= KeptCopies.Read(Context.Render.Vfs, Context.Registry, m => Context.Mod.Log.Warning(m));
    }

    PasteOptions Paste => Context.Shaping.Paste;

    public override bool HasRadius => Context.Shaping.Copy is null;

    // Copy the selection: the first click copies the selected cells, put down later as they lay around the clicked cell
    static bool fromSelection;

    /// <summary>
    /// Copy's own choice kept between sessions and runs (<see cref="ToolMemory"/>): "Copy the selection". What is copied is kept with
    /// the options Copy, Rotate and Mirror share (<see cref="EditorSettings.KeepPaste"/>).
    /// </summary>
    internal static void Keep(EditorContext c) =>
        c.Memory.Keep("copy.fromselection", () => fromSelection, v => fromSelection = v);

    public override string Help => "!core.mapeditor.copy.help";

    protected override Color CursorColour => new(1, 1, 1);

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        if (Context.Shaping.Copy is not { } copy)
            return GroundMarks.VertexHexagon(Context, at.Cell.SampleVertex, Context.Tools.Radius, CursorColour, reach: Context.Reach);
        var cells = copy.CellsAt(at.Cell, Paste, Context.Map.Width, Context.Map.Height).Distinct()
            .Select(c => (c, Preview with { A = 0.45f }));
        return GroundMarks.CellHexagons(Context, cells, 0.95f, onTop: true);
    }

    public override Control? Options()
    {
        var box = new VBoxContainer();
        holding = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(holding);

        var presets = new OptionButton { TooltipText = "!core.mapeditor.copy.preset" };
        presets.AddItem(Locale.Fetch("!core.mapeditor.copy.preset.own"), 0);
        var list = Context.Shaping.Presets ?? [];
        for (int i = 0; i < list.Count; i++) presets.AddItem(list[i].Name, i + 1);
        presets.ItemSelected += i =>
        {
            if (i > 0) Apply(list[(int)i - 1]);
        };
        box.AddChild(presets);

        box.AddChild(panel.Build(flips: true));

        // the selection as what is copied instead of the hexagon (the maintainer, 2026-12-10), when there is one
        box.AddChild(OptionRows.Check("!core.mapeditor.copy.fromselection", fromSelection, on => fromSelection = on));

        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));

        var keepRow = new HBoxContainer();
        var name = new LineEdit { PlaceholderText = "!core.mapeditor.copy.name", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var keep = new Button { Text = "!core.mapeditor.copy.keep" };
        keep.Pressed += () => Keep(name.Text);
        keepRow.AddChild(name);
        keepRow.AddChild(keep);
        box.AddChild(keepRow);

        var takeRow = new HBoxContainer();
        kept = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var take = new Button { Text = "!core.mapeditor.copy.take" };
        take.Pressed += Take;
        takeRow.AddChild(kept);
        takeRow.AddChild(take);
        box.AddChild(takeRow);

        Fill();
        return box;
    }

    // a preset's options taken over
    void Apply(PasteOptions preset)
    {
        var o = Paste;
        o.Patterns = preset.Patterns;
        o.Deposits = preset.Deposits;
        o.Animals = preset.Animals;
        o.Doodads = preset.Doodads;
        o.BlockingDoodads = preset.BlockingDoodads;
        o.Resources = preset.Resources;
        o.Ambients = preset.Ambients;
        o.Caves = preset.Caves;
        o.FlipX = preset.FlipX;
        o.FlipY = preset.FlipY;
        o.Height = preset.Height;
        Fill();
        RedrawCursor();
    }

    void Keep(string name)
    {
        if (Context.Shaping.Copy is not { } copy)
        {
            Context.Say("!core.mapeditor.copy.nothing");
            return;
        }
        copy.Name = name.Trim().Length > 0 ? name.Trim() : string.Format(Locale.Fetch("!core.mapeditor.copy.unnamed"), copy.Cells.Count);
        try
        {
            KeptCopies.Keep(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Context.Say(ex.Message);
            return;
        }
        var list = Context.Shaping.Kept!;
        list.RemoveAll(c => string.Equals(c.Name, copy.Name, StringComparison.OrdinalIgnoreCase));
        list.Add(copy);
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.copy.kept"), copy.Name));
        Fill();
    }

    void Take()
    {
        var list = Context.Shaping.Kept!;
        if (kept is null || kept.Selected < 0 || kept.Selected >= list.Count) return;
        Context.Shaping.Copy = list[kept.Selected];
        Fill();
        RedrawCursor();
    }

    // the panel shows the options and what is in hand
    void Fill()
    {
        panel.Show(Context.Shaping.Copy);
        if (kept is not null)
        {
            kept.Clear();
            foreach (var c in Context.Shaping.Kept ?? []) kept.AddItem(c.Name);
        }
        if (holding is not null)
            holding.Text = Context.Shaping.Copy is { } copy
                ? string.Format(Locale.Fetch("!core.mapeditor.copy.holding"), copy.Cells.Count, copy.Radius)
                : Locale.Fetch("!core.mapeditor.copy.empty");
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (b.ButtonIndex == MouseButton.Right)
        {
            Context.Shaping.Copy = null;
            Fill();
            RedrawCursor();
            return true;
        }
        if (at is not { } p) return false;
        if (Context.Shaping.Copy is not { } copy)
        {
            copy = fromSelection && !Context.Session.Selection.IsEmpty
                ? MapCopy.CaptureCells(Context.Session.World, p.Cell.SampleVertex, Context.Session.Selection.Cells(), Context.Cliffs)
                : MapCopy.Capture(Context.Session.World, Context.Reach, p.Cell.SampleVertex, Context.Tools.Radius, Context.Cliffs);
            Context.Shaping.Copy = copy;
            Context.Say(string.Format(Locale.Fetch("!core.mapeditor.copy.copied"), copy.Cells.Count));
            Fill();
            RedrawCursor();
            return true;
        }
        BeginStroke("!core.mapeditor.copy.paste");
        var placed = PlacedPastes.For(Context);
        copy.Paste(Context.Edit, Context.Reach, p.Cell, Paste, placed, Context.Cliffs);
        EndStroke();
        PlacedPastes.Say(Context, placed);
        return true;
    }
}
