using Core.MapEditor.Dialogs;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The open editor's Edit and Generate dialogs (docs/remake/map-editor.md §3): one window per dialog id, closed with the editor.
/// </summary>
public sealed partial class EditorView
{
    readonly Dictionary<string, EditDialog> dialogs = new(StringComparer.Ordinal);

    /// <summary>
    /// Opens the dialog of an id (<see cref="MapEditorParts.Dialogs"/>), or brings the open one to the front; null when none is
    /// registered or the map's format does not offer it (the status bar says why).
    /// </summary>
    public EditDialog? OpenDialog(string id)
    {
        if (Context is not { } c || Ui is null) return null;
        if (dialogs.TryGetValue(id, out var open))
        {
            open.Open(Ui);
            return open;
        }
        if (MapEditorParts.Dialogs.Get(id) is not { } type)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.unknown"), id));
            return null;
        }
        if (type.RemakeOnly && c.Session.Format != MapFormat.Remake)
        {
            c.Say("!core.mapeditor.remakeonly");
            return null;
        }
        var d = type.Create(c);
        d.Id = id;
        dialogs[id] = d;
        d.Closed += () =>
        {
            if (dialogs.TryGetValue(id, out var shown) && shown == d) dialogs.Remove(id);
        };
        d.Open(Ui);
        return d;
    }

    /// <summary>
    /// The open dialog of an id, or null.
    /// </summary>
    public EditDialog? Dialog(string id) => dialogs.GetValueOrDefault(id);

    // the editor closes: its dialogs with it
    void CloseDialogs()
    {
        foreach (var d in dialogs.Values.ToList()) d.Close();
        dialogs.Clear();
    }
}
