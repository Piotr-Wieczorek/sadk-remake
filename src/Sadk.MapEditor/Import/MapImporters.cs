using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Import;

/// <summary>
/// The importers of File, Import (docs/remake/map-editor.md §6.5): each makes a new map from a file of another program, which the
/// editor opens unsaved with its undo history starting there and a report of what was converted. core.mapeditor's is the DnG
/// import (<see cref="DngImport"/>, <see cref="DngId"/>); a mod adds one the same way and a menu entry that emits
/// <c>core.mapeditor.import {id, file?, format?}</c> with its id:
/// <code><![CDATA[
/// ctx.Register(MapImporters.Registry, new MapImporter("mymod.heightfield", "!mymod.import", 200, r => MyImport.Run(r))
///     { Filters = ["*.raw"], Pick = "!mymod.import.pick" });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MapImporters
{
    /// <summary>
    /// The importers by id, in their order.
    /// </summary>
    public static readonly RegistryKey<MapImporter> Registry = EditorEntries.Key<MapImporter>("core.mapeditor.importers");

    /// <summary>
    /// The id of core.mapeditor's DnG import.
    /// </summary>
    public const string DngId = "core.mapeditor.dng";

    /// <summary>
    /// core.mapeditor's importers, as it registers them: the DnG import.
    /// </summary>
    public static IReadOnlyList<MapImporter> Own { get; } =
    [
        new(DngId, "!core.mapeditor.item.file.importdng", 100, DngImport.Run)
        {
            Filters = ["*.s2m"], Pick = "!core.mapeditor.import.pick", Done = "!core.mapeditor.import.done",
            Title = "!core.mapeditor.import.title",
        },
    ];
}

/// <summary>
/// An importer of File, Import (<see cref="MapImporters.Registry"/>): its id (what <c>core.mapeditor.import</c> names), its name
/// (a text key), its order, and what it makes of a file. <see cref="Import"/> may throw for a file it cannot read
/// (<see cref="IOException"/>, <see cref="InvalidDataException"/>, <see cref="UnauthorizedAccessException"/>,
/// <see cref="InvalidOperationException"/>, <see cref="ArgumentException"/>): the editor then says so and keeps the open map.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MapImporter(string Id, string Text, int Order, Func<MapImportRequest, MapImported> Import) : IEditorEntry
{
    /// <summary>
    /// The file dialog's filters (<c>*.s2m</c>); empty: every file.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// The file dialog's title (a text key); null: <see cref="Text"/>.
    /// </summary>
    public string? Pick { get; init; }

    /// <summary>
    /// What the status bar says once the map is open (a text key taking the name, the width and the height); null: nothing.
    /// </summary>
    public string? Done { get; init; }

    /// <summary>
    /// The title of the report's window (a text key); null: <see cref="Text"/>.
    /// </summary>
    public string? Title { get; init; }
}

/// <summary>
/// What an importer is given: the loaded set's catalog and registry, the file system (an import's data files), the file chosen and
/// the name the new map gets (the file's base name, made a valid map name); the editor's starting goods for a new map and the
/// object list's entries an import leaves off the map (<see cref="Objects.ObjectData.Obsolete"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MapImportRequest(SimulationCatalog Catalog, Sadk.Engine.Registry.Registry Registry, Sadk.Engine.Assets.VirtualFileSystem Vfs,
    string File, string Name)
{
    /// <summary>
    /// The editor's defaults for a new map's starting goods (<c>mapeditor/newmap.xml</c>), or null for the tribes' own.
    /// </summary>
    public TribeSetup? TribeSetup { get; init; }

    /// <summary>
    /// The entries the object list does not offer, which an import leaves off the map.
    /// </summary>
    public IReadOnlySet<(string Kind, string Key)> Obsolete { get; init; } = new HashSet<(string Kind, string Key)>();
}

/// <summary>
/// What an importer made: the new map's session (its world built, its format set by the editor afterwards), the name its report
/// gives it, the report's lines (also logged), and the swap presets it offers as links in the report (<see cref="Logic.SwapDialog"/>,
/// by preset id).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MapImported(EditorSession Session, string Name, IReadOnlyList<string> Report)
{
    /// <summary>
    /// The swap presets the report offers (their ids), in order.
    /// </summary>
    public IReadOnlyList<string> Offers { get; init; } = [];
}
