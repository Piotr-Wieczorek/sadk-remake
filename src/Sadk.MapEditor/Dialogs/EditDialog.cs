using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Dialogs;

/// <summary>
/// The base of the editor's Edit and Generate dialogs (docs/remake/map-editor.md §3, Edit, Generate; §3.2–§3.7): a window over the
/// map that stays open while the map is looked at and edited, with what the dialogs share, so each one only says what it asks and
/// what it does:
/// <list type="bullet">
/// <item><b>Where</b> (<see cref="HasWhere"/>): the whole map or the selection (<see cref="EditScope"/>), the selection chosen at
/// first when there is one;</item>
/// <item><b>Collect</b> (<see cref="Collect"/>): the places Apply would change, counted and drawn on the map in their colours
/// (<see cref="EditPreview"/>) until Apply, Close or an edit of the map;</item>
/// <item><b>Apply</b> (<see cref="Apply"/>): the change as <b>one undo step</b> (map-editor.md §5), between
/// <see cref="EditorContext.BeginEdit"/> and <see cref="EditorContext.EndEdit"/>; an Apply that fails takes back what it changed
/// and keeps nothing;</item>
/// <item><b>Presets</b> (<see cref="PresetKind"/>): the dialog's settings saved under a name, loaded, deleted
/// (<see cref="EditorPresets"/>: the mods' and the user's).</item>
/// </list>
/// A dialog is registered under its id (<see cref="MapEditorParts.Dialogs"/>) and opened by the intent
/// <c>core.mapeditor.dialog {id}</c>, from a menu entry or an icon; one window per id. Godot's own controls until the game's look
/// comes (§2, the look). It is a plain class that owns its window, so a mod subclasses it without a Godot node type of its own.
/// <code><![CDATA[
/// sealed class RaiseDialog(EditorContext c) : EditDialog(c, "!mymod.raise")
/// {
///     int by = 100;
///     protected override Control BuildContent() => DialogRows.Grid(("!mymod.raise.by", DialogRows.Number(-5000, 5000, 10, by, v => by = (int)v)));
///     protected override EditPreview Collect(EditScope where)
///     {
///         var p = new EditPreview();
///         foreach (var v in where.Vertices()) p.Add(v, Colors.Orange with { A = 0.5f });
///         return p;
///     }
///     protected override string? Apply(EditScope where)
///     {
///         foreach (var v in where.Vertices()) Context.Edit.SetHeight(v, Context.Map.HeightAt(v) + by);
///         return null;
///     }
/// }
/// ctx.Own(to.Register(MapEditorParts.Dialogs, new EditorDialogType("mymod.raise", "!mymod.raise", 900, c => new RaiseDialog(c))));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public abstract class EditDialog : IDisposable
{
    Window? window;
    Label? result;
    OptionButton? whereChoice, presetChoice;
    Button? deletePreset;
    PreviewMarks? marks;
    bool closed;

    /// <param name="context">the open editor</param>
    /// <param name="title">the window's title and the name of Apply's undo step (a text key or plain text)</param>
    protected EditDialog(EditorContext context, string title)
    {
        Context = context;
        Title = title;
    }

    public EditorContext Context { get; }

    /// <summary>
    /// The window's title and the name of Apply's undo step (a text key or plain text).
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// The id the dialog was opened under (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public string Id { get; internal set; } = "";

    /// <summary>
    /// The window, once the dialog is open.
    /// </summary>
    public Window? Window => window;

    /// <summary>
    /// The dialog was closed (its window is gone).
    /// </summary>
    public event Action? Closed;

    // ── What a dialog says ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The dialog's own controls, above the shared rows. Called once, when the dialog opens.
    /// </summary>
    protected abstract Control BuildContent();

    /// <summary>
    /// The change, inside the open edit (one undo step): every change of the map through <see cref="EditorContext.Edit"/>.
    /// Returns what to say after it (a text key or plain text; null: how many places changed). An exception takes back what it
    /// changed.
    /// </summary>
    protected abstract string? Apply(EditScope where);

    /// <summary>
    /// The places Apply would change, without changing anything; null when the dialog has nothing to show (no Collect button then
    /// either: <see cref="CanCollect"/>).
    /// </summary>
    protected virtual EditPreview? Collect(EditScope where) => null;

    /// <summary>
    /// Whether the dialog has a Collect button.
    /// </summary>
    protected virtual bool CanCollect => true;

    /// <summary>
    /// Whether the dialog asks where it works (the whole map or the selection).
    /// </summary>
    protected virtual bool HasWhere => true;

    /// <summary>
    /// Whether Apply changes the map (an edit, one undo step); false for a dialog whose Apply makes a new map or writes a file and
    /// runs its own way (<see cref="Apply"/> is then called without an open edit).
    /// </summary>
    protected virtual bool AppliesAsEdit => true;

    /// <summary>
    /// Whether the dialog has an Apply button; false for a dialog whose every change is made, and kept as an undo step, at once
    /// (Edit, Environment and Water shader, map-editor.md §3.3).
    /// </summary>
    protected virtual bool HasApply => true;

    /// <summary>
    /// Apply's button text (a text key).
    /// </summary>
    protected virtual string ApplyText => "!core.mapeditor.dialog.apply";

    /// <summary>
    /// The kind of the dialog's presets (<see cref="EditorPresets"/>), or null for none: the presets row is shown with a kind.
    /// </summary>
    protected virtual string? PresetKind => null;

    /// <summary>
    /// The dialog's settings as a preset's content (its attributes and elements; the element's name does not matter).
    /// </summary>
    protected virtual XElement? SavePreset() => null;

    /// <summary>
    /// Takes over a preset's settings (<see cref="EditorPreset.Body"/>) and shows them.
    /// </summary>
    protected virtual void LoadPreset(XElement body) { }

    /// <summary>
    /// Whether the dialog opens with the preset last loaded or saved in it (of its <see cref="PresetKind"/>) loaded again, kept
    /// between runs in the user's choices (<see cref="ToolMemory"/>, under <see cref="PresetMemoryKey"/>); false at first. The
    /// logical editor remembers its preset (the maintainer's tester, issue #8).
    /// </summary>
    protected virtual bool RemembersPreset => false;

    /// <summary>
    /// The key of the user's choices (<see cref="ToolMemory"/>) under which the last preset of a kind is kept
    /// (<see cref="RemembersPreset"/>).
    /// </summary>
    public static string PresetMemoryKey(string kind) => "dialog.preset." + kind;

    /// <summary>
    /// The window's size when it opens.
    /// </summary>
    protected virtual Vector2I Size => new(540, 600);

    /// <summary>
    /// Whether the window opens at the right edge of the editor instead of over its centre: a dialog that shows something around the
    /// view's centre (a texture or a look tried on the ground) keeps that place in sight.
    /// </summary>
    protected virtual bool BesideTheView => false;

    /// <summary>
    /// Called when the dialog closes, before its window goes.
    /// </summary>
    protected virtual void OnClosing() { }

    // ── What a dialog uses ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Where the dialog works now: the selection when Where says so and there is one, else the whole map.
    /// </summary>
    public EditScope Where => HasWhere && whereChoice?.Selected == 1 && !Context.Session.Selection.IsEmpty
        ? EditScope.Of(Context.Session.Selection)
        : EditScope.WholeMap(Context.Map.Width, Context.Map.Height);

    /// <summary>
    /// Shows a line in the dialog (and in the status bar): a text key or plain text.
    /// </summary>
    public void Say(string text)
    {
        var shown = text.StartsWith('!') ? Locale.Fetch(text) : text;
        if (result is not null) result.Text = shown;
        Context.Say(shown);
    }

    /// <summary>
    /// Draws a preview on the map in place of the one shown (<see cref="PreviewMarks"/>).
    /// </summary>
    public void ShowPreview(EditPreview preview)
    {
        ClearPreview();
        marks = new PreviewMarks(Context, preview);
    }

    /// <summary>
    /// Takes the preview off the map.
    /// </summary>
    public void ClearPreview()
    {
        marks?.Dispose();
        marks = null;
    }

    /// <summary>
    /// The presets of the dialog's kind (null without one).
    /// </summary>
    protected EditorPresets? Presets => PresetKind is { } kind ? Context.Presets(kind) : null;

    // ── Opening and the shared rows ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the window (once) under <paramref name="parent"/> and shows it, centred.
    /// </summary>
    public void Open(Node parent)
    {
        if (window is not null)
        {
            window.GrabFocus();
            return;
        }
        window = new Window
        {
            Title = Locale.Fetch(Title), Transient = true, Exclusive = false, Unresizable = false, WrapControls = false,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        window.CloseRequested += Close;
        // the window is a viewport of its own: the editor's keys with Ctrl (Undo, Redo, Save, the menus') reach the editor from
        // it when no field of the dialog took them (a text field keeps its own Ctrl + Z)
        window.AddChild(new EditorKeys(Context));
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        window.AddChild(panel);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 8);
        panel.AddChild(margin);
        var box = new VBoxContainer();
        margin.AddChild(box);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var content = BuildContent();
        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(content);
        box.AddChild(scroll);
        box.AddChild(new HSeparator());
        if (PresetKind is not null) box.AddChild(PresetRow());
        if (HasWhere) box.AddChild(WhereRow());
        result = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(result);
        box.AddChild(Buttons());
        Context.MapEdited += MapEdited;
        Context.Session.Selection.Changed += SelectionChanged;
        parent.AddChild(window);
        window.PopupCentered(Size);
        if (BesideTheView && parent.GetViewport() is { } view)
        {
            var area = view.GetVisibleRect().Size;
            window.Position = new Vector2I(Math.Max(0, (int)area.X - window.Size.X - 16), Math.Max(0, ((int)area.Y - window.Size.Y) / 2));
        }
    }

    HBoxContainer WhereRow()
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.dialog.where"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        whereChoice = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        whereChoice.AddItem(Locale.Fetch("!core.mapeditor.dialog.where.map"), 0);
        whereChoice.AddItem("", 1);
        row.AddChild(whereChoice);
        ShowSelection();
        whereChoice.Select(Context.Session.Selection.IsEmpty ? 0 : 1);
        whereChoice.ItemSelected += _ => ClearPreview();
        return row;
    }

    void ShowSelection()
    {
        if (whereChoice is null) return;
        var s = Context.Session.Selection;
        whereChoice.SetItemText(1, string.Format(Locale.Fetch("!core.mapeditor.dialog.where.selection"), s.Count));
        whereChoice.SetItemDisabled(1, s.IsEmpty);
        if (s.IsEmpty && whereChoice.Selected == 1) whereChoice.Select(0);
    }

    void SelectionChanged()
    {
        ShowSelection();
        if (whereChoice?.Selected == 1) ClearPreview();
    }

    HBoxContainer PresetRow()
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.dialog.preset"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        presetChoice = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        presetChoice.ItemSelected += i =>
        {
            if (Presets?.Get(presetChoice.GetItemMetadata((int)i).AsString()) is { } p) TakePreset(p);
        };
        row.AddChild(presetChoice);
        var save = new Button { Text = Locale.Fetch("!core.mapeditor.dialog.preset.save"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        save.Pressed += AskPresetName;
        row.AddChild(save);
        deletePreset = new Button { Text = Locale.Fetch("!core.mapeditor.dialog.preset.delete"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        deletePreset.Pressed += () =>
        {
            if (ChosenPreset() is { Source: PresetSource.User } p && Presets!.Delete(p))
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.preset.deleted"), p.DisplayName));
        };
        row.AddChild(deletePreset);
        WatchPresets();
        FillPresets(null);
        if (RemembersPreset && Context.Memory[PresetMemoryKey(PresetKind!)] is { } last && Presets?.Get(last) is { } kept)
        {
            TakePreset(kept);
            FillPresets(kept.Id);
        }
        return row;
    }

    // the store whose changes the presets row follows (the kind's, which a dialog may change: PresetKindChanged)
    EditorPresets? watched;

    void WatchPresets()
    {
        if (watched is not null) watched.Changed -= PresetsChanged;
        watched = Presets;
        if (watched is not null) watched.Changed += PresetsChanged;
    }

    /// <summary>
    /// The dialog's <see cref="PresetKind"/> changed (a dialog whose presets follow a choice, as Generate, Settings follows the
    /// generator): the presets row lists the new kind's, none chosen.
    /// </summary>
    protected void PresetKindChanged()
    {
        if (presetChoice is null) return;
        WatchPresets();
        presetChoice.Select(-1);
        FillPresets(null);
    }

    EditorPreset? ChosenPreset() =>
        presetChoice is { Selected: >= 0 } c ? Presets?.Get(c.GetItemMetadata(c.Selected).AsString()) : null;

    void FillPresets(string? select)
    {
        if (presetChoice is null || Presets is not { } store) return;
        select ??= ChosenPreset()?.Id;
        presetChoice.Clear();
        foreach (var p in store.All)
        {
            int i = presetChoice.ItemCount;
            presetChoice.AddItem(p.Source == PresetSource.User ? $"{p.DisplayName} *" : p.DisplayName);
            presetChoice.SetItemMetadata(i, p.Id);
            if (p.Id == select) presetChoice.Select(i);
        }
        if (select is null) presetChoice.Select(-1);
        if (deletePreset is not null) deletePreset.Disabled = ChosenPreset()?.Source != PresetSource.User;
    }

    void PresetsChanged() => FillPresets(null);

    void TakePreset(EditorPreset p)
    {
        ClearPreview();
        LoadPreset(p.Body);
        Remember(p);
        if (deletePreset is not null) deletePreset.Disabled = p.Source != PresetSource.User;
        Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.preset.loaded"), p.DisplayName));
    }

    void Remember(EditorPreset p)
    {
        if (RemembersPreset && PresetKind is { } kind) Context.Memory.Put(PresetMemoryKey(kind), p.Id);
    }

    void AskPresetName()
    {
        if (window is null || Presets is not { } store || SavePreset() is not { } body) return;
        var chosen = ChosenPreset();
        EditorDialogs.AskText(window, "!core.mapeditor.dialog.preset.savetitle", "!core.mapeditor.dialog.preset.name",
            chosen?.DisplayName ?? "", name =>
            {
                name = name.Trim();
                if (name.Length == 0) return;
                // the chosen preset under its own name is kept as the user's (copy); another name is a new preset
                var id = chosen is not null && name == chosen.DisplayName ? chosen.Id : null;
                var p = store.Save(name, body, id);
                Remember(p);
                FillPresets(p.Id);
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.preset.saved"), p.DisplayName));
            });
    }

    /// <summary>
    /// Loads a preset of the dialog's kind by its id, as choosing it in the row does; false when there is none.
    /// </summary>
    public virtual bool ChoosePreset(string id)
    {
        if (Presets?.Get(id) is not { } p) return false;
        TakePreset(p);
        FillPresets(p.Id);
        return true;
    }

    HBoxContainer Buttons()
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        if (CanCollect)
        {
            var collect = new Button { Text = Locale.Fetch("!core.mapeditor.dialog.collect"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            collect.Pressed += () => CollectNow();
            row.AddChild(collect);
        }
        if (HasApply)
        {
            var apply = new Button { Text = Locale.Fetch(ApplyText), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            apply.Pressed += () => ApplyNow();
            row.AddChild(apply);
        }
        var close = new Button { Text = Locale.Fetch("!core.mapeditor.dialog.close"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        close.Pressed += Close;
        row.AddChild(close);
        return row;
    }

    // ── Collect and Apply ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Collect: the places Apply would change, drawn on the map and counted; returns them (null when the dialog shows none).
    /// </summary>
    public EditPreview? CollectNow()
    {
        if (!CanCollect) return null;
        EditPreview? p;
        try { p = Collect(Where); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or IOException)
        {
            Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
            return null;
        }
        if (p is null)
        {
            ClearPreview();
            return null;
        }
        ShowPreview(p);
        Say(p.Text.Length > 0 ? p.Text : string.Format(Locale.Fetch("!core.mapeditor.dialog.collected"), p.Count));
        return p;
    }

    /// <summary>
    /// Apply: the change as one undo step (<see cref="AppliesAsEdit"/>), the preview taken off; returns the edit's record, or null
    /// when nothing was kept (it failed, or the dialog applies without an edit).
    /// </summary>
    public Core.Game.Editing.EditRecord? ApplyNow()
    {
        var where = Where;
        ClearPreview();
        if (!AppliesAsEdit)
        {
            try
            {
                if (Apply(where) is { } said) Say(said);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or IOException
                                          or UnauthorizedAccessException)
            {
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
            }
            return null;
        }
        if (Context.Edit.Open is not null)
        {
            Say("!core.mapeditor.file.editopen");
            return null;
        }
        Context.BeginEdit(Title);
        string? text;
        try { text = Apply(where); }
        catch (Exception e)
        {
            // what it changed so far goes back, and nothing is kept: the editor's edit must never stay open
            var partial = Context.Edit.End();
            Context.Edit.Undo(partial);
            GD.PushError($"core.mapeditor: {Id}: Apply failed: {e}");
            Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
            return null;
        }
        var record = Context.EndEdit();
        if (text is not null) Say(text);
        else Say(record.IsEmpty ? Locale.Fetch("!core.mapeditor.dialog.nothing")
            : string.Format(Locale.Fetch("!core.mapeditor.message.changed"), record.Changed));
        return record;
    }

    // the collected places are stale once the map changed
    void MapEdited(Sadk.Engine.Simulation.GridRect cells) => ClearPreview();

    /// <summary>
    /// Closes the dialog: the preview goes, the window goes.
    /// </summary>
    public void Close()
    {
        if (closed) return;
        closed = true;
        OnClosing();
        ClearPreview();
        Context.MapEdited -= MapEdited;
        Context.Session.Selection.Changed -= SelectionChanged;
        if (watched is not null) watched.Changed -= PresetsChanged;
        if (window is not null && GodotObject.IsInstanceValid(window)) window.QueueFree();
        window = null;
        Closed?.Invoke();
    }

    public void Dispose() => Close();
}

/// <summary>
/// Hands the keys with Ctrl that nothing in an editor window took to the editor (<see cref="EditorScreen.HandleCtrlKey"/>): an
/// open dialog is a viewport of its own, and the editor's unhandled input sees only the main one's keys.
/// </summary>
sealed partial class EditorKeys(EditorContext context) : Node
{
    public EditorKeys() : this(null!) { }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (context is not null && e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true } k
            && context.Screen?.HandleCtrlKey(k) == true)
            GetViewport().SetInputAsHandled();
    }
}
