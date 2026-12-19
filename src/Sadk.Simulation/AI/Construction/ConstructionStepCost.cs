using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// The AI's construction path analyzer (<c>System+0x5c</c>, step cost <c>NAI::ConstructionPathAnalyzer::GetStepCost</c>
/// S 005893a0; ai-player.md §3.6): the site search's walking path when the player has <c>waterStreets</c>.
/// <para>[known] S 005893a0, in this order: a cell with map state bit 2 (water) costs 1 when it is shallow water
/// (<c>Map_IsShallowWaterCell</c> S 0052e550, <see cref="StreetRules.IsShallowWaterCell"/>) and is blocked otherwise, even when
/// it also carries the deposit bit; else a cell with bit 7 (deposit) is blocked; else the call tails into
/// <c>NMap::AStar::GetStepCost</c> S 00676840 with the same arguments (= <see cref="FreeWalkStepCost"/>). The depth is
/// <c>cfg_setMaxWaterStreetWaterDepth</c> (GameConfig+0x40), which S 0052e550 caches in a static on its first use in the
/// process (guard S 00889a18); the remake reads the current configuration.</para>
/// <para>[deviation: crash] S 00676840: the <c>InMap</c> guard is the remake's; the original indexes the state grid
/// unguarded (an out-of-range index faults in <c>_invalid_parameter_noinfo</c> S 006f2702); the A* hands in in-map
/// neighbours only, so it never fires.</para>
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

    /// <summary>
    /// The deepest water a water street may cross (<see cref="StreetNetSystem.MaxWaterStreetDepth"/>, read when made).
    /// </summary>
    public int MaxDepth => maxDepth;

    /// <summary>
    /// The cheapest step: 1, into shallow water.
    /// </summary>
    public const int MinStepCost = 1;

    /// <summary>
    /// The dearest step: at most the free walk's (<see cref="FreeWalkStepCost.MaxStepCost"/>; its deposit cells are blocked
    /// here, so 7 is reached at most).
    /// </summary>
    public const int MaxStepCost = FreeWalkStepCost.MaxStepCost;

    public static ConstructionStepCost For(AiPlayer player) =>
        new(player.Map, player.World.TryGetSystem<StreetNetSystem>(out var net) ? net.MaxWaterStreetDepth : 0);

    public bool CanSearch(AStarQuery query, int arg) => true;

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var c = MapGrid.Of(b);
        if (!map.InMap(c)) return -1;
        if (map.HasBits(c, GridBits.Water)) return StreetRules.IsShallowWaterCell(map, c, maxDepth) ? 1 : -1;
        if (map.HasBits(c, GridBits.Deposit)) return -1;
        return walk.GetStepCost(query, a, b, arg);
    }
}
