using System.Globalization;
using Core.Game.Settlers.Kernels;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Salzfeld;

/// <summary>
/// The Salt Works' worker as code (docs/remake/mods.md §14, the Salzfeld), the same job the shipped mod writes as core.game's
/// step list (<c>work.steps</c> in its <c>defs/salzfeld.xml</c>): the nearest shore cell within the building's working
/// radius, a walk there, a moment at the water (the handling clip stands in for fetching water, which has no clip of its
/// own), the walk home, a long work inside, then one unit of the building's product. Without a shore in reach the worker
/// rests for the building's rest time. The ticks are the definition's parameters
/// (<c>&lt;Behaviour use="salzfeld.saltWork" fetchTicks="30" workTicks="3500"/&gt;</c>); a sacrifice that speeds up the
/// production speeds up both. The tests' source-mod Salzfeld (<c>SalzfeldTests</c>) compiles it in place of the step list:
/// not part of the test assembly.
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

    /// <summary>
    /// The ticks, when given, are whole numbers: a malformed one stops the load instead of failing in a match.
    /// </summary>
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        foreach (var name in new[] { "fetchTicks", "workTicks" })
            if (use.Get(name) is { } v && !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                yield return $"{name}=\"{v}\" is not a number";
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;
}
