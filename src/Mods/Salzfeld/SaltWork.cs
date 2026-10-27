using Core.Game.Settlers.Kernels;
using Core.Game.Work;

namespace Salzfeld;

/// <summary>
/// The Salt Works' worker (docs/remake/mods.md §14, the Salzfeld): the nearest shore cell within the building's working
/// radius, a walk there, a moment at the water (the handling clip stands in for fetching water, which has no clip of its
/// own), the walk home, a long work inside, then one unit of the building's product. Without a shore in reach the worker
/// rests for the building's rest time. The ticks are the definition's parameters
/// (<c>&lt;Behaviour use="salzfeld.saltWork" fetchTicks="30" workTicks="3500"/&gt;</c>); a sacrifice that speeds up the
/// production speeds up both.
/// </summary>
[WorkBehaviour(Name)]
public sealed class SaltWork : StepBehaviour
{
    public const string Name = "salzfeld.saltWork";

    protected override Job Plan(in WorkContext job)
    {
        var p = job.Building.Definition.Production;
        return new Job()
            .Find(TargetQueries.NearestShore(p.WorkingRadius), out var water)
            .WalkTo(water).Act(ActionKinds.HandlingSecondHalf, p.Behaviour.Int("fetchTicks", 30))
            .WalkTo(JobTarget.Door).Act(ActionKinds.Work, p.Behaviour.Int("workTicks", 3500))
            .Produce(p.Product)
            .Otherwise().Rest(p.RestTime);
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;
}
