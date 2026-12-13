using Core.Game.Editing;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// What the View menu's parts keep of an open editor (docs/remake/map-editor.md §3, View).
/// </summary>
public sealed partial class EditorContext
{
    S2mMap? snapshot;

    /// <summary>
    /// The tests of the kinds of map object the View menu shows and hides (<see cref="EditorOverlays.RegisterKind"/>), by the entry's
    /// id, made when the editor opened.
    /// </summary>
    internal Dictionary<string, Func<Core.Game.Rendering.Objects.MapObjectRecord, bool>> KindTests { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The hides of the kinds switched off, by the entry's id (<see cref="Core.Game.Rendering.Objects.ObjectLayer.Hide"/>).
    /// </summary>
    internal Dictionary<string, IDisposable> KindHides { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the overlay of an id is switched on (the View menu's check boxes, <see cref="MapEditorParts.Overlays"/>): a mode
    /// that draws something only while an overlay is on asks here (Add's ghost object, <see cref="EditorOverlays.GhostId"/>).
    /// </summary>
    public bool OverlayShown(string id) => OverlayQuery?.Invoke(id) == true;

    internal Func<string, bool>? OverlayQuery { get; set; }

    /// <summary>
    /// The map as Save would write its map part now (<see cref="EditorWorlds.ExportMap"/>), made when it is first asked for after
    /// an edit and kept until the next: what the overlays of the map's lists (deposits, doodads, animals, ambients, harbours,
    /// routes, spawn points; Map data) and Check map read. Read only.
    /// </summary>
    public S2mMap Snapshot => snapshot ??= EditorWorlds.ExportMap(Session.World, Session.Opened);

    /// <summary>
    /// Counts the edits that changed <see cref="Snapshot"/> (an overlay drawn from it compares it with the one it drew).
    /// </summary>
    public int SnapshotVersion { get; private set; }

    internal void Edited()
    {
        snapshot = null;
        SnapshotVersion++;
    }
}
