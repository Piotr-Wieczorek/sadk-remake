namespace Core.MapEditor;

/// <summary>
/// What a session keeps that a resize (docs/remake/map-editor.md §3.5) carries to the world of the new size: its place in the
/// editor and the history, which one session hands to the next.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>
    /// Takes over another session's place in the editor (a resize: the world of the new size after the old one): its name,
    /// package, identity, format, mods, script files, the code known as the author's and the editor's file read with it.
    /// </summary>
    internal void Follow(EditorSession before)
    {
        Name = before.Name;
        IsNew = before.IsNew;
        PackagePath = before.PackagePath;
        Identity = before.Identity;
        SidecarRead = before.SidecarRead;
        Format = before.Format;
        Mods = before.Mods;
        scripts = before.scripts;
        CodeTrust = before.CodeTrust;
        Edit.DepositsOnAnyLand = before.Edit.DepositsOnAnyLand;
        Edit.EndlessLifetimes = before.Edit.EndlessLifetimes;
        Edit.PaintKeepsResources = before.Edit.PaintKeepsResources;
    }

    /// <summary>
    /// Takes over another session's history, which keeps the edits made before on the other world
    /// (<see cref="EditHistory.Rebind"/> sends their Undo to the world they belong to).
    /// </summary>
    internal void TakeHistory(EditorSession before) => History = before.History;
}
