using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Logic;

/// <summary>
/// Edit, Use pre-made logical editor preset (<c>core.mapeditor.logicpreset</c>; docs/remake/map-editor.md §3.7, "Edit, Use
/// pre-made logical editor preset runs one without opening the dialog"): a saved rule list (kind <c>logic</c>: the mods', the
/// original's whole-map tools among them, and the user's) chosen from a list and run at once on the map or the selection, with
/// Collect to see it first. The rules are not edited here; the logical editor edits them. It opens on the logic preset last
/// chosen here or in the logical editor (<see cref="EditDialog.PresetMemoryKey"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicPresetDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.logicpreset.title")
{
    /// <summary>
    /// The dialog's id (Edit, Use pre-made logical editor preset).
    /// </summary>
    public const string DialogId = "core.mapeditor.logicpreset";

    readonly LogicCatalog catalog = LogicEditor.Catalog(c);
    OptionButton? choice;
    Label? about;
    EditorPreset? preset;
    // the copy Collect runs on, built after every edit while the dialog is open
    IDisposable? copy;

    protected override Vector2I Size => new(480, 300);

    /// <summary>
    /// The chosen preset's rule list, or null.
    /// </summary>
    public LogicRuleList? Rules => preset is null ? null : LogicRuleList.FromXml(preset.Body);

    protected override void OnClosing() => copy?.Dispose();

    protected override Control BuildContent()
    {
        copy = LogicEditor.Follow(Context);
        var store = Context.Presets(LogicDialog.Kind);
        var all = store.All.ToList();
        choice = DialogRows.Choice(all.Select(p => p.Source == PresetSource.User ? p.DisplayName + " *" : p.DisplayName), -1, i => Take(all[i]));
        about = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        var box = new VBoxContainer();
        box.AddChild(DialogRows.Grid(("!core.mapeditor.logicpreset.preset", choice)));
        box.AddChild(about);
        if (all.Count > 0)
        {
            // the preset last run or loaded here or in the logical editor, else the first
            int at = Context.Memory[PresetMemoryKey(LogicDialog.Kind)] is { } last ? Math.Max(0, all.FindIndex(p => p.Id == last)) : 0;
            choice.Select(at);
            Take(all[at]);
        }
        return box;
    }

    void Take(EditorPreset p)
    {
        preset = p;
        Context.Memory.Put(PresetMemoryKey(LogicDialog.Kind), p.Id);
        ClearPreview();
        var list = LogicRuleList.FromXml(p.Body);
        if (about is not null)
            about.Text = string.Format(Locale.Fetch(list.Grid == LogicGrid.Cells ? "!core.mapeditor.logicpreset.aboutcells" : "!core.mapeditor.logicpreset.aboutvertices"),
                string.Join(", ", list.Rules.Select(r => r.Name)));
    }

    /// <summary>
    /// Chooses the rule list of an id from the logic presets (<c>core.mapeditor.dialog.preset</c> in a script flow).
    /// </summary>
    public override bool ChoosePreset(string id) => Choose(id);

    /// <summary>
    /// Chooses the preset of an id; false when there is none.
    /// </summary>
    public bool Choose(string id)
    {
        var all = Context.Presets(LogicDialog.Kind).All.ToList();
        int at = all.FindIndex(p => p.Id == id);
        if (at < 0) return false;
        choice?.Select(at);
        Take(all[at]);
        return true;
    }

    LogicRun RunOn(Core.Game.Editing.MapEditing edit, EditScope where, LogicRuleList list, bool selects) =>
        new(edit, catalog, list.Grid, where, list.Seed) { Selection = Context.Session.Selection.IsEmpty ? null : Context.Session.Selection.Contains, Selects = selects };

    protected override EditPreview? Collect(EditScope where)
    {
        if (Rules is not { } list) return null;
        var result = LogicEditor.OnCopy(Context, edit => LogicEngine.Run(RunOn(edit, where, list, false), list));
        return LogicDialog.Preview(list, result);
    }

    protected override string? Apply(EditScope where)
    {
        if (Rules is not { } list) return "!core.mapeditor.logicpreset.none";
        var run = RunOn(Context.Edit, where, list, true);
        var result = LogicEngine.Run(run, list);
        if (run.Selected.Count > 0) Context.Session.Selection.Set(run.Selected, true);
        return result.Problems.Count > 0 ? string.Join("; ", result.Problems.Distinct()) : null;
    }
}
