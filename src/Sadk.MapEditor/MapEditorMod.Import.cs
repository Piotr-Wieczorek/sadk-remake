using Sadk.Engine.Mods;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// File, Import (docs/remake/map-editor.md §6.5; <see cref="Import.MapImporters"/>): core.mapeditor's importers registered, the
/// intent the menu entries emit, and the import's report kept for the view of the new map.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadImport(Registrar to, List<IDisposable> registrations)
    {
        foreach (var importer in Import.MapImporters.Own) to.Register(Import.MapImporters.Registry, importer);
    }

    /// <summary>
    /// <c>core.mapeditor.import {id, file?, format?}</c>: the importer of the id (<see cref="Import.MapImporters.Registry"/>;
    /// <c>core.mapeditor.dng</c> the DnG import) makes a new map of <c>file</c>, in the format of the id <c>format</c> (the default
    /// without one); without a file a file dialog asks for one. The open map's unsaved changes are asked about first.
    /// </summary>
    [Handler("core.mapeditor.import")]
    void ImportMap(ImportParams p) => View?.ImportMap(p.Id, p.File, p.Format);

    /// <summary>
    /// The report of an import whose map is being opened, shown by the new map's view (null when none waits).
    /// </summary>
    internal ImportShown? PendingImport { get; set; }
}

/// <summary>
/// The parameters of <c>core.mapeditor.import</c>: the importer's id, the file, the new map's format.
/// </summary>
public sealed record ImportParams(string Id, string? File = null, string? Format = null);
