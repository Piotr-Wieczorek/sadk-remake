using Core.MapEditor.Objects;

namespace Core.MapEditor;

/// <summary>
/// What a session keeps that a resize (docs/remake/map-editor.md §3.5) carries to the world of the new size: the named points,
/// and the history, which one session hands to the next.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>
    /// The map's named points (map-editor.md §4.2): the session's, so a view built again on it (after a test play, after a
    /// resize is undone) shows the same list its edits change.
    /// </summary>
    public NamedPoints NamedPoints { get; } = new();

    /// <summary>
    /// Takes over another session's place in the editor (a resize: the world of the new size after the old one): its name,
    /// package, identity, format and the editor's file read with it.
    /// </summary>
    internal void Follow(EditorSession before)
    {
        Name = before.Name;
        IsNew = before.IsNew;
        PackagePath = before.PackagePath;
        Identity = before.Identity;
        SidecarRead = before.SidecarRead;
        Format = before.Format;
    }

    /// <summary>
    /// Takes over another session's history, which keeps the edits made before on the other world
    /// (<see cref="EditHistory.Rebind"/> sends their Undo to the world they belong to).
    /// </summary>
    internal void TakeHistory(EditorSession before) => History = before.History;
}
