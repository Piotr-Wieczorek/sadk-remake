using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// What the editor says when a map opens with sections nobody reads (docs/remake/map-editor.md §6).
/// </summary>
public sealed partial class EditorView
{
    // once, when the map is read from its package: which mods are missing (or too old), and that their parts stay in the map
    void SayKeptSections(EditorContext c)
    {
        if (p.Resume || Ui is not { } ui || c.Session.World.KeptSections is not { Count: > 0 } kept) return;
        var world = c.Session.World;
        var lines = kept.Select(s => "· " + string.Format(
            Locale.Fetch(world.SectionOwner(s.Id) is null ? "!core.mapeditor.sections.opened.missing" : "!core.mapeditor.sections.opened.newer"),
            s.Id, SectionChecks.OwnerOf(s))).ToList();
        foreach (var line in lines) GD.Print($"core.mapeditor: {line}");
        EditorDialogs.Show(ui, new AcceptDialog
        {
            Title = Locale.Fetch("!core.mapeditor.sections.opened.title"), AutoTranslateMode = AutoTranslateModeEnum.Disabled, DialogAutowrap = true,
            DialogText = $"{Locale.Fetch("!core.mapeditor.sections.opened.about")}\n\n{string.Join('\n', lines)}\n\n{Locale.Fetch("!core.mapeditor.sections.opened.stays")}",
        }, new Vector2I(560, 0));
    }
}
