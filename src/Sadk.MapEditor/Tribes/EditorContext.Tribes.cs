namespace Core.MapEditor;

public sealed partial class EditorContext
{
    TribeSetup? tribeSetup;

    /// <summary>
    /// What a tribe can be given on a map and what a new map gives it (docs/remake/map-editor.md §3.8, <c>mapeditor/newmap.xml</c>).
    /// </summary>
    public TribeSetup TribeSetup => tribeSetup ??= TribeSetup.Read(Render.Vfs, m => Godot.GD.PushWarning(m));
}
