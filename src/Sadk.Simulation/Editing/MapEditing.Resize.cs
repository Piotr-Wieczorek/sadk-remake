using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    /// <summary>
    /// A route put back as it lay (the map editor's Resize map placing the map freely, docs/remake/map-editor.md §3.5: the map's
    /// routes moved whole): <see cref="AddRoute"/> without the path's tests of free water and other routes (R4, R5), which a
    /// shipped map's routes do not all pass (on MP_6P_ship_ahoi one crosses another), but with its ends' (R1, R2, R7:
    /// <see cref="CheckHarbourExitPair"/>), every cell in the map and each the next one's neighbour (R3). Returns the route's id, or
    /// none when it may not lie there. The remake's own; the original's editor has no resize.
    /// </summary>
    [ModApi(Since = "0.3")]
    public EntityId PutRouteBack(IReadOnlyList<MapPos> path)
    {
        var r = Require();
        if (path.Count < 2 || !CheckHarbourExitPair(path[0], path[^1])) return EntityId.None;
        var seen = new HashSet<MapPos>();
        for (int i = 0; i < path.Count; i++)
            if (!Map.InMap(path[i]) || !seen.Add(path[i]) || (i > 0 && HexGrid.Distance(path[i - 1], path[i]) != 1)) return EntityId.None;
        foreach (var c in path) CaptureCell(c);
        var route = Navy.CreateRoute(path, Navy.HarbourByExit(path[0])!, Navy.HarbourByExit(path[^1])!);
        r.Steps.Add(new EditRecord.ObjectStep(EditObjectKinds.ShipRoutes, route.Id, added: true, null));
        return route.Id;
    }
}
