using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The map's object layers as the free walkers' path search reads them (map-resources.md §2.3), implemented by the
/// integration. Ids are the objects' unique ids; a negative id is "none" (the original's validity test on the id's high
/// dword).
/// </summary>
public interface IBuildingFlagLookup
{
    /// <summary>
    /// The building of object layer 1 on the cell (a building stands there on its anchor only), or −1.
    /// </summary>
    long BuildingAt(GridCell c);

    /// <summary>
    /// The flag of object layer 0 on the cell, of any player (<c>NNet::System::FindFlagByIdAnyPlayer</c>), or −1.
    /// </summary>
    long FlagAt(GridCell c);

    /// <summary>
    /// The flag a building names as its own (<c>building +0xb0/+0xb4</c>), or −1.
    /// </summary>
    long FlagOfBuilding(long building);
}

/// <summary>
/// <c>NMovement::FreePath::FindPath(from, to)</c> S 00775170 (settlers-jobs.md §3.8.3, map-resources.md §3.12) over the
/// world's one shared <c>NMap::AStar</c>, drawing from the simulation generator.
/// <list type="number">
/// <item><c>to</c> outside the map → no path.</item>
/// <item>The building is looked up on <c>from</c>, else on <c>to</c> (layer 1), the flag likewise (layer 0); when both exist
/// and the building's flag reference names that flag, the path is the single step <c>[to, from]</c>: no search and no
/// random draw (appended to the path's vector, as the original's <c>push_back</c>).</item>
/// <item>Otherwise <c>AStar.FindPath(from, to, astarMode)</c> with the base step cost; on success
/// <c>BuildPathReversed(randomize = true)</c>: one draw when the ends are not neighbours, plus one each time the current
/// direction stops descending.</item>
/// </list>
/// </summary>
public sealed class FreePathFinder
{
    readonly IHexGrid grid;
    readonly IBuildingFlagLookup objects;
    readonly IAStarStepCost stepCost;

    /// <summary>
    /// The finder of a world: its grid, the base step cost on its terrain, its object layers and its generator.
    /// </summary>
    public FreePathFinder(IHexGrid grid, IWalkTerrain terrain, IBuildingFlagLookup objects, SimRandom random)
        : this(grid, new FreeWalkStepCost(grid, terrain), objects, random, new AStarNodes(grid)) { }

    /// <summary>
    /// The finder of a world whose search runs on the per-cell grid the map's other searches share
    /// (<see cref="AStarNodes"/>, <c>MapSystem.SearchNodes</c>): it reads its path right after each search.
    /// </summary>
    public FreePathFinder(IHexGrid grid, IWalkTerrain terrain, IBuildingFlagLookup objects, SimRandom random, AStarNodes nodes)
        : this(grid, new FreeWalkStepCost(grid, terrain), objects, random, nodes) { }

    /// <summary>
    /// A finder with another step cost (tests, or a mod that changes the walking costs).
    /// </summary>
    public FreePathFinder(IHexGrid grid, IAStarStepCost stepCost, IBuildingFlagLookup objects, SimRandom random)
        : this(grid, stepCost, objects, random, new AStarNodes(grid)) { }

    FreePathFinder(IHexGrid grid, IAStarStepCost stepCost, IBuildingFlagLookup objects, SimRandom random, AStarNodes nodes)
    {
        this.grid = grid;
        this.stepCost = stepCost;
        this.objects = objects;
        Random = random;
        Search = new AStar(grid, nodes);
    }

    /// <summary>
    /// The shared search (<c>NMap::System</c>'s <c>pAStar</c>).
    /// </summary>
    public AStar Search { get; }

    /// <summary>
    /// The simulation generator the path build draws from.
    /// </summary>
    public SimRandom Random { get; }

    /// <summary>
    /// The building-to-own-flag test of step 2: true when the building found on <paramref name="from"/> (else on
    /// <paramref name="to"/>) names the flag found on <paramref name="from"/> (else on <paramref name="to"/>) as its own.
    /// </summary>
    public bool IsBuildingToOwnFlagStep(GridCell from, GridCell to)
    {
        long building = objects.BuildingAt(from);
        if (building < 0) building = objects.BuildingAt(to);
        long flag = objects.FlagAt(from);
        if (flag < 0) flag = objects.FlagAt(to);
        return building >= 0 && flag >= 0 && objects.FlagOfBuilding(building) == flag;
    }

    /// <summary>
    /// Finds the path and writes it into <paramref name="path"/> target first; false when there is none.
    /// </summary>
    public bool FindPath(GridCell from, GridCell to, bool astarMode, List<GridCell> path)
    {
        if (!grid.InMap(to)) return false;
        if (IsBuildingToOwnFlagStep(from, to))
        {
            path.Add(to);
            path.Add(from);
            return true;
        }
        if (Search.FindPath(from, to, stepCost, astarMode ? 1 : 0) != AStarState.Found) return false;
        Search.BuildPathReversed(path, true, Random);
        return true;
    }
}
