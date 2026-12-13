using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Content;

/// <summary>
/// The map's own textures and sounds in the object list (docs/remake/map-editor.md §4.4, §4.2): "New texture…" and "New sound…" at the
/// top of their sections (greyed out for a map in the Original format), which open their dialogs; Change and Remove in the Add panel
/// for an entry of the map's own. Once made, an own texture or sound is an entry of its section as the base game's are.
/// </summary>
[ModApi(Since = "0.3")]
public static class OwnEntries
{
    /// <summary>
    /// The id of the entry that makes a new texture or sound.
    /// </summary>
    public const string NewId = "";

    /// <summary>
    /// The "New …" entry of the textures or the ambient sounds.
    /// </summary>
    public static ObjectEntry New(ObjectSection section) =>
        new(section.Id, NewId, Locale.Fetch(IsSound(section) ? "!core.mapeditor.content.newsound" : "!core.mapeditor.content.newtexture"))
        {
            Counted = false, RemakeOnly = true,
        };

    static bool IsSound(ObjectSection section) => section is AmbientSection;

    static string DialogOf(ObjectSection section) => IsSound(section) ? SoundDialog.DialogId : TextureDialog.DialogId;

    /// <summary>
    /// A click on "New …" opens its dialog; the entry is chosen no longer once the dialog closes, so a second click opens it again.
    /// </summary>
    public static void Preview(EditorContext c, ObjectSection section, ObjectEntry entry)
    {
        if (entry.Id.Length > 0) return;
        if (c.OpenDialog(DialogOf(section)) is ContentDialog dialog)
        {
            dialog.Start(null);
            dialog.Closed += () =>
            {
                if (c.Objects.Section == section && c.Objects.Entry is { Id.Length: 0 }) c.Objects.Choose(section, null);
            };
        }
    }

    /// <summary>
    /// The key in the content of an entry of the map's own, or null for another entry.
    /// </summary>
    public static string? OwnKey(EditorContext c, RegistryEntry? entry) =>
        entry is not null && c.Session.OwnContent is { } own && entry.Key.StartsWith(own.ModId + ".", StringComparison.Ordinal)
            ? entry.Key[(own.ModId.Length + 1)..] : null;

    /// <summary>
    /// The Add panel's row of a section: Change… and Remove… for a chosen entry of the map's own.
    /// </summary>
    public static Control Options(EditorContext c, ObjectSection section)
    {
        var row = new HBoxContainer { Visible = false };
        var change = new Button { Text = Locale.Fetch("!core.mapeditor.content.change"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None };
        var remove = new Button { Text = Locale.Fetch("!core.mapeditor.content.remove"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None };
        row.AddChild(change);
        row.AddChild(remove);
        void Show() => row.Visible = c.Objects.Section == section && OwnKey(c, c.Objects.Entry?.Entry) is not null;
        change.Pressed += () =>
        {
            if (OwnKey(c, c.Objects.Entry?.Entry) is { } key && c.OpenDialog(DialogOf(section)) is ContentDialog d) d.Start(key);
        };
        remove.Pressed += () =>
        {
            if (OwnKey(c, c.Objects.Entry?.Entry) is { } key && c.OpenDialog(RemoveContentDialog.DialogId) is RemoveContentDialog d) d.Start(key);
        };
        Show();
        c.Objects.Changed += Show;
        row.TreeExiting += () => c.Objects.Changed -= Show;
        return row;
    }
}

/// <summary>
/// A dialog of the map's own content: started for a new entry (null) or for the entry of a key, which it shows to be changed.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class ContentDialog(EditorContext context, string title) : Dialogs.EditDialog(context, title)
{
    /// <summary>
    /// Shows a new entry's values (<paramref name="key"/> null) or those of the map's own entry of the key.
    /// </summary>
    public abstract void Start(string? key);
}
