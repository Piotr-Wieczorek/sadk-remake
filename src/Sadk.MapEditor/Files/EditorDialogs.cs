using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The editor's dialogs (docs/remake/map-editor.md §2, the look: Godot's own controls until the game's look comes): each a window
/// over the editor's screen that frees itself when it closes. Texts starting with <c>!</c> are text keys.
/// </summary>
internal static class EditorDialogs
{
    /// <summary>
    /// Shows a dialog over the screen, centred, and frees it when it is closed.
    /// </summary>
    public static T Show<T>(Node parent, T dialog, Vector2I? size = null) where T : Window
    {
        dialog.Exclusive = false;
        dialog.Transient = true;
        parent.AddChild(dialog);
        dialog.CloseRequested += dialog.QueueFree;
        // Godot's own button texts are English; the dialog's own texts stay
        if (dialog is AcceptDialog { OkButtonText: "OK" } ok) ok.OkButtonText = Locale.Fetch("!core.mapeditor.file.ok");
        if (dialog is ConfirmationDialog { CancelButtonText: "Cancel" } cancel) cancel.CancelButtonText = Locale.Fetch("!core.mapeditor.file.cancel");
        if (dialog is AcceptDialog a)
        {
            a.Canceled += a.QueueFree;
            a.Confirmed += a.QueueFree;
        }
        dialog.PopupCentered(size ?? new Vector2I(420, 0));
        return dialog;
    }

    /// <summary>
    /// The unsaved changes' question (map-editor.md §3, File: Open, New and Exit ask about them): Save, Don't save or Cancel.
    /// </summary>
    public static void Unsaved(Node parent, string mapName, Action save, Action discard)
    {
        var d = new ConfirmationDialog
        {
            Title = Locale.Fetch("!core.mapeditor.file.unsavedtitle"),
            DialogText = string.Format(Locale.Fetch("!core.mapeditor.file.unsaved"), mapName),
            OkButtonText = Locale.Fetch("!core.mapeditor.file.save"),
            CancelButtonText = Locale.Fetch("!core.mapeditor.file.cancel"),
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        d.AddButton(Locale.Fetch("!core.mapeditor.file.discard"), false, "discard");
        d.Confirmed += save;
        d.CustomAction += action =>
        {
            if (action != "discard") return;
            d.Hide();
            d.QueueFree();
            discard();
        };
        Show(parent, d);
    }

    /// <summary>
    /// A question with Yes and No; <paramref name="yes"/> runs on Yes.
    /// </summary>
    public static void Confirm(Node parent, string text, Action yes)
    {
        var d = new ConfirmationDialog { DialogText = text, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        d.Confirmed += yes;
        Show(parent, d);
    }

    /// <summary>
    /// A line of text to enter (a name); <paramref name="ok"/> gets it.
    /// </summary>
    public static void AskText(Node parent, string title, string label, string initial, Action<string> ok)
    {
        var d = new ConfirmationDialog { Title = Locale.Fetch(title), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        var box = new VBoxContainer();
        box.AddChild(new Label { Text = Locale.Fetch(label) });
        var edit = new LineEdit { Text = initial, SelectAllOnFocus = true };
        box.AddChild(edit);
        d.AddChild(box);
        d.RegisterTextEnter(edit);
        d.Confirmed += () => ok(edit.Text);
        Show(parent, d);
        edit.GrabFocus();
    }

    /// <summary>
    /// A window of text (a report, a list of keys); <paramref name="clicked"/>, when given, gets the meta of a clicked link.
    /// </summary>
    public static AcceptDialog Text(Node parent, string title, string bbcode, Action<string>? clicked = null, Vector2I? size = null)
    {
        var d = new AcceptDialog { Title = Locale.Fetch(title), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        var text = new RichTextLabel
        {
            BbcodeEnabled = true, Text = bbcode, ScrollActive = true, SelectionEnabled = true, FitContent = false,
            CustomMinimumSize = new Vector2(0, 360), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        if (clicked is not null) text.MetaClicked += meta => clicked(meta.AsString());
        d.AddChild(text);
        Show(parent, d, size ?? new Vector2I(640, 460));
        return d;
    }
}
