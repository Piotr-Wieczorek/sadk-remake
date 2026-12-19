using Sadk.Engine.Mods;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// File, Import DnG map (docs/remake/map-editor.md §6.5; <see cref="Import.DngImport"/>): the intent its menu entry emits, and
/// the import's report kept for the view of the new map.
/// </summary>
public sealed partial class MapEditorMod
{
    /// <summary>
    /// <c>core.mapeditor.import.dng {file?, format?}</c>: imports the DnG map <c>file</c> (a <c>.s2m</c>) as a new map, in the format
    /// <c>remake</c> (the default) or <c>original</c>; without a file a file dialog asks for one. The open map's unsaved changes are
    /// asked about first.
    /// </summary>
    [Handler("core.mapeditor.import.dng")]
    void ImportDng(ImportDngParams p) => View?.ImportDng(p.File, p.Format);

    /// <summary>
    /// The report of an import whose map is being opened, shown by the new map's view (null when none waits).
    /// </summary>
    internal ImportShown? PendingImport { get; set; }
}

/// <summary>
/// The parameters of <c>core.mapeditor.import.dng</c>.
/// </summary>
public sealed record ImportDngParams(string? File = null, string? Format = null);
