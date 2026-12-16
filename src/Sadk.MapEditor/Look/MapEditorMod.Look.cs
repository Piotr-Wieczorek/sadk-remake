using Sadk.Engine.Intents;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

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

public sealed partial class MapEditorMod
{
    /// <summary>
    /// <c>core.mapeditor.interfacesize {size}</c>: View, Interface size: the game's setting Interface size
    /// (<see cref="InterfaceSettings.Size"/>: 0 = Auto, else percent), the one the options screen
    /// sets; the whole window's interface follows at once (<see cref="UiScale"/>) and the game keeps it
    /// in its settings file. A size outside the setting's range is ignored.
    /// </summary>
    [Handler("core.mapeditor.interfacesize")]
    void ChooseInterfaceSize(InterfaceSizeParams p)
    {
        var interfaceSettings = InterfaceSettings.Current;
        var info = SettingsSchema.Of<InterfaceSettings>().Find(nameof(InterfaceSettings.Size))!;
        if (p.Size < info.Min || p.Size > info.Max || interfaceSettings.Size == p.Size) return;
        interfaceSettings.Size = p.Size;
        interfaceSettings.NotifyChanged();
        View?.Screen?.Refresh();
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.interfacesize</c>: the interface's size in percent, 0 = Auto.
/// </summary>
public sealed record InterfaceSizeParams(int Size);
