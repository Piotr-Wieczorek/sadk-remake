using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// What the editor says when a map opens with sections nobody reads (docs/remake/map-editor.md §6).
/// </summary>
public sealed partial class EditorView
{
    // what the editor leaves off the map without the mod; everything else of a missing mod stays in the map as it is (the grids hold
    // the ids, the sections their rows)
    static readonly HashSet<string> Lost = new(StringComparer.Ordinal) { BaseKinds.Doodad, BaseKinds.Deposit, BaseKinds.Animal, BaseKinds.SpawnPointType };

    // once, when the map is read from its package: which mods are missing (or too old), that their parts stay in the map, and which of
    // their objects do not
    void SayKeptSections(EditorContext c)
    {
        if (p.Resume || Ui is not { } ui) return;
        var world = c.Session.World;
        var kept = world.KeptSections.Select(s => "· " + string.Format(
            Locale.Fetch(world.SectionOwner(s.Id) is null ? "!core.mapeditor.sections.opened.missing" : "!core.mapeditor.sections.opened.newer"),
            s.Id, SectionChecks.OwnerOf(s))).ToList();
        var left = c.Session.Loaded.Content.LeftOut(world).Where(r => r.Kind != MapContent.SectionKind).ToLookup(r => Lost.Contains(r.Kind));
        kept.AddRange(left[false].Select(r => "· " + r.Text));
        var lost = left[true].Select(r => "· " + r.Text).ToList();
        if (kept.Count + lost.Count == 0) return;
        foreach (var line in kept.Concat(lost)) GD.Print($"core.mapeditor: {line}");
        var text = new List<string>();
        if (kept.Count > 0) text.AddRange([Locale.Fetch("!core.mapeditor.sections.opened.about"), string.Join('\n', kept), Locale.Fetch("!core.mapeditor.sections.opened.stays")]);
        if (lost.Count > 0) text.AddRange([Locale.Fetch("!core.mapeditor.mods.opened.lost"), string.Join('\n', lost), Locale.Fetch("!core.mapeditor.mods.opened.lostadvice")]);
        EditorDialogs.Show(ui, new AcceptDialog
        {
            Title = Locale.Fetch("!core.mapeditor.sections.opened.title"), AutoTranslateMode = AutoTranslateModeEnum.Disabled, DialogAutowrap = true,
            DialogText = string.Join("\n\n", text),
        }, new Vector2I(560, 0));
    }
}
