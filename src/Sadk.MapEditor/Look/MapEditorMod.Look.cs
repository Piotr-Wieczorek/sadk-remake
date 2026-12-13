using Sadk.Engine.Intents;

namespace Core.MapEditor;

// View, Look (docs/remake/map-editor.md §2, the look)
public sealed partial class MapEditorMod
{
    /// <summary>
    /// <c>core.mapeditor.look {look}</c>: View, Look: the game's look (<c>game</c>) or Godot's plain controls (<c>plain</c>)
    /// (<see cref="EditorSettings.Look"/>, <see cref="EditorLook"/>); kept for the next session.
    /// </summary>
    [Handler("core.mapeditor.look")]
    void ChooseLook(LookParams p)
    {
        if (p.Look is not (EditorSettings.LookGame or EditorSettings.LookPlain) || View?.Context?.Mod.Settings is not { } settings) return;
        EditorSettings.Put(settings, EditorSettings.Look, p.Look);
        View.Screen?.ShowLook();
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.look</c>: <c>game</c> or <c>plain</c>.
/// </summary>
public sealed record LookParams(string Look);
