using Sadk.Engine.Mods;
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
    partial void LoadLogic(Registrar to, List<IDisposable> registrations)
    {
        foreach (var c in LogicBase.Conditions()) to.Register(LogicParts.Conditions, c);
        foreach (var o in LogicBase.Operations()) to.Register(LogicParts.Operations, o);
        foreach (var k in LogicBase.Kinds()) to.Register(LogicParts.ObjectKinds, k);
        foreach (var k in LogicParamKinds.Own) to.Register(LogicParamKinds.Registry, k);
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(SwapDialog.DialogId, "!core.mapeditor.swap.title", 600,
            c => new SwapDialog(c)));
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(LogicDialog.DialogId, "!core.mapeditor.logic.title", 700,
            c => new LogicDialog(c)));
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(LogicPresetDialog.DialogId, "!core.mapeditor.logicpreset.title", 800,
            c => new LogicPresetDialog(c)));
    }
}
