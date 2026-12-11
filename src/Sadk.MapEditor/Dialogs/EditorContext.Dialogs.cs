using Core.MapEditor.Dialogs;

namespace Core.MapEditor;

/// <summary>
/// What the Edit and Generate dialogs keep of an open editor (docs/remake/map-editor.md §3).
/// </summary>
public sealed partial class EditorContext
{
    readonly Dictionary<string, EditorPresets> presets = new(StringComparer.Ordinal);

    /// <summary>
    /// The presets of a kind (<see cref="EditorPresets"/>: the mods' <c>mapeditor/presets/&lt;kind&gt;/</c> and the user's
    /// <c>&lt;user data&gt;/mapeditor/presets/&lt;kind&gt;/</c>), read when first asked for and kept while the editor is open.
    /// </summary>
    public EditorPresets Presets(string kind)
    {
        if (!presets.TryGetValue(kind, out var store))
            presets[kind] = store = EditorPresets.Load(Render.Vfs, kind, EditorPresets.UserFolder(kind), m => Godot.GD.PushWarning(m));
        return store;
    }

    /// <summary>
    /// Opens the dialog of an id (<see cref="MapEditorParts.Dialogs"/>), or brings the open one to the front; null when none is
    /// registered or the map's format does not offer it.
    /// </summary>
    public EditDialog? OpenDialog(string id) => DialogOpener?.Invoke(id);

    internal Func<string, EditDialog?>? DialogOpener { get; set; }
}
