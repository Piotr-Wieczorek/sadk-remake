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
    partial void LoadShaping(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(CliffMode.Id, "!core.mapeditor.mode.cliffs", 1200, c => new CliffMode(c))
        {
            Key = Key.K, Icon = "mapeditor/icons/cliffs.svg",
        }));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(StartsMode.Id, "!core.mapeditor.mode.starts", 800, c => new StartsMode(c))
        {
            Key = Key.S, Icon = "mapeditor/icons/starts.svg",
        }));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(HarboursMode.Id, "!core.mapeditor.mode.harbours", 1000,
            c => new HarboursMode(c))
        {
            Key = Key.P, Icon = "mapeditor/icons/harbours.svg",
        }));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(RoutesMode.Id, "!core.mapeditor.mode.routes", 1100, c => new RoutesMode(c))
        {
            Key = Key.T, Icon = "mapeditor/icons/routes.svg",
        }));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(CopyMode.Id, "!core.mapeditor.mode.copy", 600, c => new CopyMode(c))
        {
            Key = Key.C, Icon = "mapeditor/icons/copy.svg",
        }));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(RotateMode.Id, "!core.mapeditor.mode.rotate", 900, c => new RotateMode(c))
        {
            Key = Key.O, Icon = "mapeditor/icons/rotate.svg",
        }));
        registrations.Add(MapEditorParts.Overlays.Register(new EditorOverlay(CliffOverlay.Id, "!core.mapeditor.overlay.cliffs", 50, true,
            c => new CliffOverlay(c))));
        registrations.Add(MapEditorParts.Overlays.Register(new EditorOverlay(NavyOverlay.Id, "!core.mapeditor.overlay.navy", 60, true,
            c => new NavyOverlay(c))));
        registrations.Add(MapEditorParts.Sidecar.Register(new SidecarPart(CliffMarks.SidecarId, c => c.Cliffs.ToXml(),
            (c, part) => c.Cliffs.FromXml(part))));
        registrations.Add(EditObjectKinds.Register(EditObjectKinds.Harbours));
        registrations.Add(EditObjectKinds.Register(EditObjectKinds.ShipRoutes));
        registrations.Add(new OpenedHandler(c =>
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

    /// <summary>
    /// A handler of <see cref="MapEditorParts.Opened"/> for as long as it is not disposed.
    /// </summary>
    sealed class OpenedHandler : IDisposable
    {
        readonly Action<EditorContext> handler;

        public OpenedHandler(Action<EditorContext> handler)
        {
            this.handler = handler;
            MapEditorParts.Opened += handler;
        }

        public void Dispose() => MapEditorParts.Opened -= handler;
    }
}
