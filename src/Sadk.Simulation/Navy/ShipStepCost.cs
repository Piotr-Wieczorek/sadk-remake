using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The ships' search (<c>NNavy::AStar</c>, vftable S 007eb5a8, navy.md §3.4) on the shared A* core (<see cref="AStar"/>):
/// <list type="bullet">
/// <item>slot 0, <c>CanTraverse</c> S 005bbc80: the two ends have the same continent id and the destination is free water (water
/// 0x4, no logic object 0x400); asked once per search;</item>
/// <item>slot 1, <c>GetStepCost</c> S 005bba90: −1 unless <c>b</c> is free water; 12 when <c>b</c> has the dock bit 0x800 or both the
/// exit bit 0x4000 and the route bit 0x8000; 2 when one of its in-map neighbours (the ring from the direction-4 neighbour, each
/// tested after its step) is not water, has 0x800 or 0x400, or lies on the map edge; else 1.</item>
/// </list>
/// The path is read back randomised, so every searched ship path of more than one step draws from the simulation generator.
/// </summary>
public sealed class ShipStepCost(MapSystem map) : IAStarStepCost
{
    bool IsFreeWater(MapPos c) => map.InMap(c) && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water;

    public bool CanSearch(AStarQuery query, int arg)
    {
        var from = MapGrid.Of(query.From);
        var to = MapGrid.Of(query.To);
        return map.InMap(from) && map.InMap(to) && map.ContinentAt(from) == map.ContinentAt(to) && IsFreeWater(to);
    }

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var to = MapGrid.Of(b);
        if (!IsFreeWater(to)) return -1;
        uint s = map.GridStateAt(to);
        if ((s & GridBits.Dock) != 0 || ((s & GridBits.HarbourExit) != 0 && (s & GridBits.ShipRoute) != 0)) return 12;
        var n = HexGrid.Step(to, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            n = HexGrid.Step(n, dir);
            if (!map.InMap(n)) continue;
            uint ns = map.GridStateAt(n);
            if ((ns & GridBits.Water) == 0 || (ns & (GridBits.Dock | GridBits.LogicObject)) != 0) return 2;
            // MapPos_IsOnMapEdge S 005bba60: x or y is 0 or the last index
            if (n.X == 0 || n.Y == 0 || n.X == map.Width - 1 || n.Y == map.Height - 1) return 2;
        }
        return 1;
    }
}
