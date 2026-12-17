using Core.Game.Editing;
using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// Routes, "Connect all harbours" (docs/remake/map-editor.md §4.3, Routes): a route between every two harbours of the map that no
/// route joins yet, as many as their buoy spots allow, in the open edit (one undo step). The pairs go nearest first (by the distance
/// between the harbours' cells, then in the harbours' list order), so each harbour's free exits go to its nearest neighbours; each
/// pair gets the cheapest route between its free exits (<see cref="MapEditing.FindRouteBetween"/>, the route search with the DnG
/// map converter's costs), which then lies on the map, so a later route keeps clear of it. A pair whose exits lie on different
/// water is skipped; a pair without a free buoy spot or without a way is counted. The remake's own order: DnG's converter routes
/// all of a map's connections together at the least total cost, which "Recompute all paths" does afterwards
/// (<see cref="MapEditing.RecomputeRoutes"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static class HarbourRoutes
{
    /// <summary>
    /// Connects the map's harbours inside the open edit; the continents are read as they stand (computed again before when an edit
    /// may have changed them, <see cref="ShapingState.EnsureContinents"/>).
    /// </summary>
    public static HarbourRouteReport ConnectAll(MapEditing edit)
    {
        var map = edit.Map;
        var harbours = edit.Harbours.ToList();
        var report = new HarbourRouteReport();
        var joined = new HashSet<(EntityId, EntityId)>();
        static (EntityId, EntityId) Key(EntityId a, EntityId b) => a.Value < b.Value ? (a, b) : (b, a);
        foreach (var r in edit.Routes) joined.Add(Key(r.HarbourA, r.HarbourB));
        var pairs = new List<(int I, int J, int Distance)>();
        for (int i = 0; i < harbours.Count; i++)
            for (int j = i + 1; j < harbours.Count; j++)
                pairs.Add((i, j, HexGrid.Distance(harbours[i].Cell, harbours[j].Cell)));
        foreach (var (i, j, _) in pairs.OrderBy(p => p.Distance).ThenBy(p => p.I).ThenBy(p => p.J))
        {
            var (a, b) = (harbours[i], harbours[j]);
            if (joined.Contains(Key(a.Id, b.Id))) continue;
            var freeA = a.Exits.Where(e => e.Route == EntityId.None).ToList();
            var freeB = b.Exits.Where(e => e.Route == EntityId.None).ToList();
            // exits on different water never meet (the continents number the water bodies too)
            var waterA = a.Exits.Select(e => map.ContinentAt(e.Cell)).ToHashSet();
            if (!b.Exits.Any(e => waterA.Contains(map.ContinentAt(e.Cell)))) continue;
            if (freeA.Count == 0 || freeB.Count == 0)
            {
                report.NoSpot++;
                continue;
            }
            if (edit.FindRouteBetween(a, b) is { } path && edit.AddRoute(path) is { IsValid: true })
            {
                report.Made++;
                joined.Add(Key(a.Id, b.Id));
            }
            else
            {
                report.NoWay++;
                report.Unjoined.Add(a.Cell);
            }
        }
        return report;
    }
}

/// <summary>
/// What "Connect all harbours" did (<see cref="HarbourRoutes.ConnectAll"/>): the routes made, the pairs left without a free buoy spot,
/// the pairs without a way, and a harbour of each of those.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class HarbourRouteReport
{
    /// <summary>The routes made.</summary>
    public int Made { get; set; }

    /// <summary>The pairs on one water whose harbours had no free buoy spot left.</summary>
    public int NoSpot { get; set; }

    /// <summary>The pairs on one water the route search found no way between.</summary>
    public int NoWay { get; set; }

    /// <summary>A harbour of each pair without a way (to show it).</summary>
    public List<MapPos> Unjoined { get; } = new();
}
