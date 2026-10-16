using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The AI's construction path analyzer (<c>System+0x5c</c>, step cost S 005893a0; ai-player.md §3.6): the site search's walking
/// path when the player has <c>waterStreets</c>. A cell with map state bit 2 (water) costs 1 when it is shallow water
/// (<see cref="StreetRules.IsShallowWaterCell"/> with the street net's maximum depth) and is blocked otherwise; a cell with
/// bit 7 (deposit) is blocked; every other step costs what the free walkers' base cost answers [inferred: the analyzer
/// derives from <c>NMap::AStar</c> and only the water and deposit branches were read].
/// </summary>
public sealed class ConstructionStepCost : IAStarStepCost
{
    readonly MapSystem map;
    readonly FreeWalkStepCost walk;
    readonly int maxDepth;

    ConstructionStepCost(MapSystem map, int maxDepth)
    {
        this.map = map;
        this.maxDepth = maxDepth;
        walk = new FreeWalkStepCost(map.Grid, map.Grid);
    }

    public static ConstructionStepCost For(AiPlayer player) =>
        new(player.Map, player.World.TryGetSystem<StreetNetSystem>(out var net) ? net.MaxWaterStreetDepth : 0);

    public bool CanSearch(AStarQuery query, int arg) => true;

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var c = MapGrid.Of(b);
        if (!map.InMap(c)) return -1;
        if (map.HasBits(c, GridBits.Deposit)) return -1;
        if (map.HasBits(c, GridBits.Water)) return StreetRules.IsShallowWaterCell(map, c, maxDepth) ? 1 : -1;
        return walk.GetStepCost(query, a, b, arg);
    }
}
