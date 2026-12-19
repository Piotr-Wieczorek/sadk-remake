using Sadk.Engine.Mods;
using Core.Game.Editing;
using Core.MapEditor.Modes;
using Core.MapEditor.Shaping;
using Godot;

namespace Core.MapEditor;

public sealed partial class MapEditorMod
{
    /// <summary>
    /// The modes that shape the map, its players and its navy (docs/remake/map-editor.md §4.3): Cliff mode with the tools' reach,
    /// Start positions, Harbours, Routes, Copy and Rotate; the drawn cliffs' overlay and their part of the editor's file, the harbours' and routes' overlay and their kinds for the undo (<see cref="EditObjectKinds.Harbours"/>,
    /// <see cref="EditObjectKinds.ShipRoutes"/>).
    /// </summary>
    partial void LoadShaping(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Modes, new EditorModeType(CliffMode.Id, "!core.mapeditor.mode.cliffs", 1200, c => new CliffMode(c))
        {
            Key = Key.K, Icon = "mapeditor/icons/cliffs.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(StartsMode.Id, "!core.mapeditor.mode.starts", 800, c => new StartsMode(c))
        {
            Key = Key.S, Icon = "mapeditor/icons/starts.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(HarboursMode.Id, "!core.mapeditor.mode.harbours", 1000,
            c => new HarboursMode(c))
        {
            Key = Key.P, Icon = "mapeditor/icons/harbours.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(RoutesMode.Id, "!core.mapeditor.mode.routes", 1100, c => new RoutesMode(c))
        {
            Key = Key.T, Icon = "mapeditor/icons/routes.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(CopyMode.Id, "!core.mapeditor.mode.copy", 600, c => new CopyMode(c))
        {
            Key = Key.C, Icon = "mapeditor/icons/copy.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(RotateMode.Id, "!core.mapeditor.mode.rotate", 900, c => new RotateMode(c))
        {
            Key = Key.O, Icon = "mapeditor/icons/rotate.svg",
        });
        to.Register(MapEditorParts.Overlays, new EditorOverlay(CliffOverlay.Id, "!core.mapeditor.overlay.cliffs", 50, true,
            c => new CliffOverlay(c)));
        to.Register(MapEditorParts.Overlays, new EditorOverlay(NavyOverlay.Id, "!core.mapeditor.overlay.navy", 60, true,
            c => new NavyOverlay(c)));
        to.Register(MapEditorParts.Sidecar, new SidecarPart(CliffMarks.SidecarId, c => c.Cliffs.ToXml(),
            (c, part) => c.Cliffs.FromXml(part)));
        EditObjectKinds.Register(to, EditObjectKinds.Harbours);
        EditObjectKinds.Register(to, EditObjectKinds.ShipRoutes);
        to.Register(MapEditorParts.Hooks, "core.mapeditor.shaping", new EditorHook(c =>
        {
            c.Reach = new CliffReach(c.Cliffs, c.Map);
            c.Session.History.Changed += () => c.Shaping.ContinentsStale = true;
        }));
    }

    /// <summary>
    /// Routes, "Connect all harbours" (map-editor.md §4.3): <c>core.mapeditor.routes.connectall</c>.
    /// </summary>
    [Sadk.Engine.Intents.Handler("core.mapeditor.routes.connectall")]
    void ConnectAllHarbours()
    {
        if (View?.Context is { } c) RoutesMode.ConnectAll(c);
    }

    /// <summary>
    /// Routes, "Recompute all paths" (map-editor.md §4.3): <c>core.mapeditor.routes.recompute</c>.
    /// </summary>
    [Sadk.Engine.Intents.Handler("core.mapeditor.routes.recompute")]
    void RecomputeAllRoutes()
    {
        if (View?.Context is { } c) RoutesMode.RecomputeAll(c);
    }
}
