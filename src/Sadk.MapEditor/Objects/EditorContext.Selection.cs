using Core.MapEditor.Objects;
using Sadk.Engine;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    /// <summary>
    /// Takes every object in the selection away (Edit, Delete selected objects; the maintainer, 2026-12-10): the objects of every
    /// section as Remove takes them (<see cref="ObjectTools.TakeObjects"/>: not textures or ground resources), one undo step.
    /// Returns how many went; with nothing selected it says so and changes nothing.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DeleteSelection()
    {
        if (Session.Selection.IsEmpty)
        {
            Say("!core.mapeditor.message.nothingselected");
            return 0;
        }
        BeginEdit("!core.mapeditor.selection.delete");
        int n = ObjectTools.TakeObjects(this, new ObjectArea(Session.Selection.Cells()));
        EndEdit();
        return n;
    }
}
