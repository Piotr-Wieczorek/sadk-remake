using Core.MapEditor;
using Core.MapEditor.Generate;
using Core.MapEditor.Import;
using Core.MapEditor.Logic;
using Core.MapEditor.Mirror;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Mods;

namespace EditorKinds;

/// <summary>
/// One entry of each of the map editor's kinds a mod can add (docs/remake/mods.md §14.5), registered through the mod's context and
/// keeping no handle: they go with the mod. A plain map format without any of the remake's additions whose writer leaves a note
/// beside the package, an importer that makes a flat map of the size a text file names (<c>width height</c>), a brush form that paints
/// the cursor's cell only, a shortcut of "Make the map fair" for three players turned, a row of what Mirror applies to that counts the
/// copies, a tab of Edit, Environment, a kind of generator parameters (a percentage) with the on/off kind's row replaced by name,
/// a kind of logic parameters (a range), and by attribute an editing mode and a dialog.
/// </summary>
public sealed class EditorKindsMod : IClientMod
{
    public const string FormatId = "editorkinds.plain", ImporterId = "editorkinds.flat", FormId = "editorkinds.dot",
        ShortcutId = "editorkinds.threeway", RowId = "editorkinds.count", TabId = "editorkinds.notes";

    /// <summary>A percentage, a slider from 0 to 100.</summary>
    public static readonly GeneratorParameterKind Percent = new("editorkinds.percent", 900,
        r => new HSlider { MinValue = 0, MaxValue = 100, Value = r.Values.Number(r.Parameter.Id) });

    /// <summary>The on/off kind's row as a switch, registered under core.mapeditor's id.</summary>
    public static readonly GeneratorParameterKind Switch = new(GeneratorParameterKind.Toggle.Id, GeneratorParameterKind.Toggle.Order,
        r => new CheckButton { ButtonPressed = r.Values.Toggle(r.Parameter.Id) });

    /// <summary>A range of two numbers, typed as text.</summary>
    public static readonly LogicParamKind Range = new("editorkinds.range", 900, r => new LineEdit { Text = r.Step.Get(r.Param.Name, r.Param.Default) });

    /// <summary>How often the tab was filled.</summary>
    public static int TabFills;

    public void OnLoad(ModContext ctx)
    {
        ctx.Register(MapFormats.Registry, new MapFormat(FormatId, "!editorkinds.format", 300)
        {
            About = "!editorkinds.format.about",
            Write = save => () => save.Say($"editorkinds: {save.Name} written, {save.Package.Length} bytes"),
        });
        ctx.Register(MapImporters.Registry, new MapImporter(ImporterId, "!editorkinds.import", 200, Flat) { Filters = ["*.txt"] });
        ctx.Register(BrushForms.Registry, new DotForm());
        ctx.Register(MirrorShortcuts.Registry, new MirrorShortcut(ShortcutId, "!editorkinds.threeway", "!editorkinds.threeway.short", 900,
            new MirrorSymmetry(3, true, 0)));
        ctx.Register(MirrorRowKinds.Registry, new MirrorRow(RowId, "!editorkinds.count", 900, a => a.Report.Done += 1 + a.Copies.Count) { OnAtFirst = false });
        ctx.Register(EnvironmentTabs.Registry, new EnvironmentTab(TabId, "!editorkinds.tab", 900, t => new Label { Text = t.Original ? "original" : "remake" })
            { Fill = _ => TabFills++ });
        ctx.Register(GeneratorParameterKinds.Registry, Percent);
        ctx.Register(GeneratorParameterKinds.Registry, Switch);
        ctx.Register(LogicParamKinds.Registry, Range);
    }

    // a flat map of the size the file names, the first ground a new map offers
    static MapImported Flat(MapImportRequest r)
    {
        var size = File.ReadAllText(r.File).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (size.Length != 2 || !int.TryParse(size[0], out int w) || !int.TryParse(size[1], out int h) || w < 1 || h < 1)
            throw new InvalidDataException($"{r.File}: not a width and a height");
        var map = NewMaps.Create(r.Registry, r.Name, w, h, NewMaps.Grounds(r.Registry)[0].Id, setup: r.TribeSetup);
        return new MapImported(NewMaps.Session(r.Catalog, r.Registry, map), r.Name, [$"a flat map of {w} × {h} cells"]);
    }
}

/// <summary>
/// A brush form that paints one entry of each category on the cursor's cell, without a radius.
/// </summary>
public sealed class DotForm : BrushForm
{
    public override string Id => EditorKindsMod.FormId;
    public override string Text => "!editorkinds.dot";
    public override int Order => 300;
    public override bool HasRadius => false;
    public override bool HasStrengths => false;

    public override MeshInstance3D? Cursor(BrushPaint paint) => GroundMarks.CellHexagons(paint.Context, [(paint.At.Cell, new Color(1, 1, 1, 0.5f))]);

    public override void Paint(BrushPaint paint)
    {
        foreach (var (section, entries) in paint.Groups)
            if (paint.Weighted(entries) is { } entry) section.Place(paint.Context, entry, ObjectPlace.OfCell(paint.At.Cell), false);
    }
}

/// <summary>
/// An editing mode declared by its attribute: registered for the mod when the mod set loads.
/// </summary>
[EditorMode("editorkinds.paint", "!editorkinds.paint", Order = 990, Key = Key.F12)]
public sealed class PaintMode(EditorContext c) : EditorMode(c);

/// <summary>
/// A dialog declared by its attribute, offered in a format with every remake addition only.
/// </summary>
[EditorDialog("editorkinds.notes", "!editorkinds.notes", Order = 990, RemakeOnly = true)]
public sealed class NotesDialog(EditorContext c) : Core.MapEditor.Dialogs.EditDialog(c, "!editorkinds.notes")
{
    protected override Control BuildContent() => new Label { Text = "notes" };
    protected override string? Apply(Core.MapEditor.Dialogs.EditScope where) => null;
}
