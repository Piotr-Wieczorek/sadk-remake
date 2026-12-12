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
    partial void LoadFormat(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(FormatDialog.DialogId, "!core.mapeditor.format.title", 100,
            c => new FormatDialog(c))));
        registrations.Add(OriginalChecks.Register());
        registrations.AddRange(MapSectionParts.Own.Select(MapSectionParts.Registry.Register));
        registrations.Add(SectionChecks.Register());
        MapEditorParts.Opened += ReadOriginalRules;
        registrations.Add(new Unsubscribe(() => MapEditorParts.Opened -= ReadOriginalRules));
    }

    static void ReadOriginalRules(EditorContext c) => OriginalChecks.Rules = OriginalRules.Read(c.Render.Vfs);

    /// <summary>
    /// <c>core.mapeditor.format.set {format}</c>: the open map set to <c>original</c> or <c>remake</c> as File, Set map format does,
    /// a texture or object only a mod brings replaced by its default (<see cref="FormatDialog.DefaultReplacement"/>); for script
    /// flows and mods.
    /// </summary>
    [Handler("core.mapeditor.format.set")]
    void SetFormat(FormatParams p)
    {
        if (View?.Context is not { } c) return;
        var format = string.Equals(p.Format, "original", StringComparison.OrdinalIgnoreCase) ? MapFormat.Original : MapFormat.Remake;
        c.Say(FormatDialog.Set(c, format));
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.format.set</c>: the format, <c>original</c> or <c>remake</c>.
/// </summary>
public sealed record FormatParams(string Format);
