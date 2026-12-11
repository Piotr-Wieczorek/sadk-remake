using Core.MapEditor.Logic;

namespace Core.MapEditor;

public sealed partial class MapEditorMod
{
    /// <summary>
    /// Swap objects and the logical editor (docs/remake/map-editor.md §3.6, §3.7): the base game's conditions, operations and object
    /// kinds in <see cref="LogicParts"/>, and the Edit menu's dialogs Swap objects (<c>core.mapeditor.swap</c>), Logical editor
    /// (<c>core.mapeditor.logic</c>) and Use pre-made logical editor preset (<c>core.mapeditor.logicpreset</c>). The shipped presets are
    /// data (<c>mapeditor/presets/logic/</c>, <c>mapeditor/presets/swap/</c>).
    /// </summary>
    partial void LoadLogic(List<IDisposable> registrations)
    {
        foreach (var c in LogicBase.Conditions()) registrations.Add(LogicParts.Conditions.Register(c));
        foreach (var o in LogicBase.Operations()) registrations.Add(LogicParts.Operations.Register(o));
        foreach (var k in LogicBase.Kinds()) registrations.Add(LogicParts.ObjectKinds.Register(k));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(SwapDialog.DialogId, "!core.mapeditor.swap.title", 600,
            c => new SwapDialog(c))));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(LogicDialog.DialogId, "!core.mapeditor.logic.title", 700,
            c => new LogicDialog(c))));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(LogicPresetDialog.DialogId, "!core.mapeditor.logicpreset.title", 800,
            c => new LogicPresetDialog(c))));
    }
}
