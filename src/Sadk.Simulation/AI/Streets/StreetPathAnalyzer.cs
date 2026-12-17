using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>NAI::StreetPathAnalyzer</c> (<c>NAI::System+0x58</c>, vftable S 007e9f08; ai-player.md §3.7): the computer players' street
/// search over <c>NMap::AStar</c>, one per AI system. The original keeps a plan's parameters in the analyzer's fields (the
/// bound flag +0x5c, the latch +0x58, the latched street +0x48, the excluded cells +0x60, the water mode +0x70) and shares
/// them between all plans. Here each <see cref="AiStreetPlan"/> carries its own and is the step cost of its searches; the
/// analyzer holds what the plans share: the search (<see cref="Search"/>) and the stamp grid of the excluded cells.
/// <para>
/// As a step cost of its own (<see cref="IAStarStepCost"/>) the analyzer answers with the parameters of one plan it keeps
/// (<see cref="Flag"/>, <see cref="LatchEnabled"/>, <see cref="TargetStreet"/>, <see cref="SpecialCellMode"/>), the rules of
/// <see cref="AiStreetPlan.GetStepCost"/>.
/// </para>
/// </summary>
public sealed class StreetPathAnalyzer : IAStarStepCost
{
    readonly ComputerPlayerSystem system;
    AStar? search;
    AiStreetPlan? own;
    // the excluded cells of one plan as stamps: a cell is excluded when its stamp equals the generation; the plan that
    // stamped them and the version of its list
    int[] excludedStamp = Array.Empty<int>();
    int stampGeneration;
    AiStreetPlan? stampOwner;
    int stampOwnerVersion;

    internal StreetPathAnalyzer(ComputerPlayerSystem system) => this.system = system;

    /// <summary>
    /// The analyzer's own <c>NMap::AStar</c> base, sized to the map: the search every plan runs.
    /// </summary>
    public AStar Search => search ??= new AStar(system.Map.Grid);

    AiStreetPlan Own => own ??= new AiStreetPlan(system);

    /// <summary>
    /// +0x5c of the analyzer's own plan: the flag the search belongs to (<c>SetFlag</c> S 00589430), null when unbound
    /// (<c>ClearFlag</c>).
    /// </summary>
    public Flag? Flag
    {
        get => Own.Flag;
        set => Own.Flag = value;
    }

    /// <summary>
    /// +0x58 of the analyzer's own plan (<c>SetLatchEnabled</c> S 00589450).
    /// </summary>
    public bool LatchEnabled => Own.LatchEnabled;

    /// <summary>
    /// +0x48 of the analyzer's own plan: the latched street (<c>SetTargetUnique</c> S 00589470), <see cref="EntityId.None"/>
    /// for none.
    /// </summary>
    public EntityId TargetStreet
    {
        get => Own.TargetStreet;
        set => Own.TargetStreet = value;
    }

    /// <summary>
    /// +0x70 of the analyzer's own plan: water mode (the plan's argument of <c>PlanPath</c>).
    /// </summary>
    public bool SpecialCellMode
    {
        get => Own.Water;
        set => Own.Water = value;
    }

    /// <summary>
    /// +0x60 of the analyzer's own plan: the cells the search must not enter (<c>SetExcludedCells</c> S 00589a60).
    /// </summary>
    [Obsolete("Each AiStreetPlan carries its own excluded cells (AiStreetPlan.ExcludedCells); this is the analyzer's own plan's.")]
    public IReadOnlyList<MapPos> ExcludedCells => Own.ExcludedCells;

    /// <summary>
    /// S 00589450 on the analyzer's own plan: disabling the latch also forgets the latched street; enabling it keeps whatever
    /// is latched.
    /// </summary>
    public void SetLatchEnabled(bool enabled) => Own.SetLatchEnabled(enabled);

    /// <summary>
    /// <c>SetExcludedCells</c> S 00589a60 on the analyzer's own plan.
    /// </summary>
    [Obsolete("Each AiStreetPlan carries its own excluded cells (AiStreetPlan.SetExcludedCells).")]
    public void SetExcludedCells(IEnumerable<MapPos> cells) => Own.SetExcludedCells(cells);

    /// <summary>
    /// The analyzer's own plan's excluded cells cleared.
    /// </summary>
    public void ClearExcludedCells() => Own.ClearExcludedCells();

    /// <summary>
    /// S 005895f0 with the analyzer's own plan (<see cref="AiStreetPlan.CanSearch"/>).
    /// </summary>
    public bool CanSearch(AStarQuery query, int arg) => Own.CanSearch(query, arg);

    /// <summary>
    /// The per-search values of the analyzer's own plan (<see cref="AiStreetPlan.PrepareSearch"/>).
    /// </summary>
    public void PrepareSearch(AStarQuery query) => Own.PrepareSearch(query);

    /// <summary>
    /// S 005898a0 with the analyzer's own plan (<see cref="AiStreetPlan.GetStepCost"/>).
    /// </summary>
    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg) => Own.GetStepCost(query, a, b, arg);

    /// <summary>
    /// <c>NMap::AStar::GetPathStepCount</c> S 00676a90 after a found search of <see cref="Search"/>
    /// (<see cref="AiStreetPlan.PathStepCount"/>).
    /// </summary>
    /// <returns>the step count; −1 when the walk does not reach <c>To</c></returns>
    public int PathStepCount() => AiStreetPlan.StepCount(Search, system.Map.Grid);

    /// <summary>
    /// <c>NMap::AStar::GetPathTravelCost</c> S 00676b50 after a found search of <see cref="Search"/>
    /// (<see cref="AiStreetPlan.PathTravelCost"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">the walk does not reach <c>To</c>: asked after a plan that is not valid</exception>
    public int PathTravelCost() => AiStreetPlan.TravelCost(Search, system.Map.Grid);

    /// <summary>
    /// The stamp grid holding <paramref name="plan"/>'s excluded cells (version <paramref name="version"/>): stamped again
    /// when another plan or another version of its list stamped last. Returns the grid and the generation that marks an
    /// excluded cell.
    /// </summary>
    internal int[] StampExcluded(AiStreetPlan plan, int version, List<MapPos> cells, MapGrid grid, out int generation)
    {
        if (stampOwner != plan || stampOwnerVersion != version || excludedStamp.Length != grid.Width * grid.Height)
        {
            if (excludedStamp.Length != grid.Width * grid.Height)
            {
                excludedStamp = new int[grid.Width * grid.Height];
                stampGeneration = 0;
            }
            if (++stampGeneration == int.MaxValue)
            {
                Array.Clear(excludedStamp);
                stampGeneration = 1;
            }
            var map = system.Map;
            foreach (var c in cells)
                if (map.InMap(c)) excludedStamp[c.Y * grid.Width + c.X] = stampGeneration;
            stampOwner = plan;
            stampOwnerVersion = version;
        }
        generation = stampGeneration;
        return excludedStamp;
    }
}
