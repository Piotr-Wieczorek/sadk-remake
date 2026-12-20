using Sadk.Engine.Mods;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// The Original format (docs/remake/map-editor.md §6.4): File, Set map format (<see cref="FormatDialog"/>), the Original format's
/// rules in Check map (<see cref="OriginalChecks"/>, their data <see cref="OriginalRules"/> read when an editor opens), what the
/// editor says of the map's sections (<see cref="MapSectionParts"/>, <see cref="SectionChecks"/>), and the intent that sets the
/// format without the dialog. Saving in the Original format is Save's (<see cref="OriginalFiles"/>).
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadFormat(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(FormatDialog.DialogId, "!core.mapeditor.format.title", 100,
            c => new FormatDialog(c)));
        OriginalChecks.Register(to);
        foreach (var part in MapSectionParts.Own) to.Register(MapSectionParts.Registry, part);
        SectionChecks.Register(to);
        to.Register(MapEditorParts.Hooks, "core.mapeditor.format", new EditorHook(ReadOriginalRules));
    }

    static void ReadOriginalRules(EditorContext c) => OriginalChecks.Rules = OriginalRules.Read(c.Render.Vfs);

    /// <summary>
    /// <c>core.mapeditor.format.set {format}</c>: the open map set to a format of its id (<c>original</c>, <c>remake</c>, a mod's)
    /// as File, Set map format does,
    /// a texture or object only a mod brings replaced by its default (<see cref="FormatDialog.DefaultReplacement"/>); for script
    /// flows and mods.
    /// </summary>
    [Handler("core.mapeditor.format.set")]
    void SetFormat(FormatParams p)
    {
        if (View?.Context is not { } c) return;
        if (MapFormats.Find(p.Format) is not { } format)
        {
            Godot.GD.PushWarning($"core.mapeditor: no map format {p.Format} is registered");
            return;
        }
        c.Say(FormatDialog.Set(c, format));
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.format.set</c>: the format's id (<see cref="MapFormats.Registry"/>).
/// </summary>
public sealed record FormatParams(string Format);
