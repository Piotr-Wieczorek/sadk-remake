using Core.Game.Military.Barracks;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The base game's production cycle of a building that trains soldiers, <see cref="VillageNames.Training"/>: the casern
/// branches of the original's <c>NVillage::Production</c> calls, which hand the cycle to the building's soldier-training
/// component (<see cref="SoldierTraining"/>, military.md §3.4). Every type that is a
/// <see cref="Sadk.Engine.Content.MilitarySection.Casern"/> and names no cycle of its own runs it (the barracks, the castle).
/// <para>
/// A mod that changes how a barracks trains derives from it and wraps the cycle before it, as for
/// <see cref="ProductionCycle"/>; a building type of the mod's that trains soldiers and works otherwise names its own cycle
/// (<see cref="Sadk.Engine.Content.ProductionSection.Cycle"/>). The duration and the input rebalance are the production's, as
/// the original asks the one <c>GetProductionDuration</c> and <c>RebalanceInputRequests</c> of every type: the base cycle asks
/// the match's <see cref="VillageNames.Production"/> for them, so a mod's production cycle that changes them changes them for the
/// barracks too, as before the types named their cycles.
/// </para>
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>CanStartProduction, casern branch</term><description>S 00565bd0, complete (<see cref="CanStart"/>,
/// <see cref="VillageSystem.CanStartTraining"/>)</description></item>
/// <item><term>StartProductionCycle, casern branch</term><description>S 005657c0, complete (<see cref="Start"/>,
/// <see cref="VillageSystem.StartTraining"/>)</description></item>
/// <item><term>OnProductionFinished, casern branch</term><description>S 00565f80, complete (<see cref="Finish"/>,
/// <see cref="VillageSystem.FinishTraining"/>)</description></item>
/// <item><term>RequestAllInputs, casern branch</term><description>S 00565a70, complete (<see cref="RequestInputs"/>,
/// <see cref="VillageSystem.RequestTrainingInputs"/>)</description></item>
/// <item><term>GetProductionDuration, RebalanceInputRequests</term><description>S 00565ed0, S 00565f00: the production's
/// (<see cref="Duration"/>, <see cref="RebalanceInputs"/>)</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(VillageNames.Training)]
public class TrainingCycle : ProductionCycle
{
    /// <summary>
    /// The base game's training cycle (or a mod's that replaces it).
    /// </summary>
    public TrainingCycle() { }

    /// <summary>
    /// A training cycle over the one registered before it.
    /// </summary>
    protected TrainingCycle(IProductionCycle below) : base(below) { }

    /// <summary>
    /// The casern branch of <c>CanStartProduction</c> S 00565bd0 (<see cref="VillageSystem.CanStartTraining"/>): a part of the
    /// training switched on, a worker, and the training can start its next slot.
    /// </summary>
    public override bool CanStart(in ProductionContext c) => Below is { } below ? below.CanStart(c) : c.Village.CanStartTraining(c.Building);

    /// <summary>
    /// The casern branch of <c>StartProductionCycle</c> S 005657c0 (<see cref="VillageSystem.StartTraining"/>): the cycle runs
    /// and the training starts its next slot.
    /// </summary>
    public override void Start(in ProductionContext c)
    {
        if (Below is { } below) below.Start(c);
        else c.Village.StartTraining(c.Building);
    }

    /// <summary>
    /// <c>GetProductionDuration</c> S 00565ed0: the production's (<see cref="VillageNames.Production"/>), which the original asks
    /// for every type.
    /// </summary>
    public override float Duration(in ProductionContext c) => Below is { } below ? below.Duration(c) : c.Village.Production.Duration(c);

    /// <summary>
    /// The casern branch of <c>OnProductionFinished</c> S 00565f80 (<see cref="VillageSystem.FinishTraining"/>): the production
    /// event of the productivity statistic, the training's soldiers made and counted, the cycle ends. Delivers nothing into the
    /// output stock through the cycle's answer: the soldiers are the training's.
    /// </summary>
    public override IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(in ProductionContext c)
    {
        if (Below is { } below) return below.Finish(c);
        c.Village.FinishTraining(c.Building);
        return Array.Empty<(RegistryEntry, int)>();
    }

    /// <summary>
    /// The casern branch of <c>RequestAllInputs</c> S 00565a70 (<see cref="VillageSystem.RequestTrainingInputs"/>): the training
    /// resynchronises its requests instead of the recipe.
    /// </summary>
    public override void RequestInputs(in ProductionContext c)
    {
        if (Below is { } below) below.RequestInputs(c);
        else c.Village.RequestTrainingInputs(c.Building);
    }

    /// <summary>
    /// <c>RebalanceInputRequests</c> S 00565f00: the production's (<see cref="VillageNames.Production"/>), which the original asks
    /// for every type with a good in product slot 0 (a barracks' <c>bp_setGoods</c>).
    /// </summary>
    public override void RebalanceInputs(in ProductionContext c)
    {
        if (Below is { } below) below.RebalanceInputs(c);
        else c.Village.Production.RebalanceInputs(c);
    }
}
