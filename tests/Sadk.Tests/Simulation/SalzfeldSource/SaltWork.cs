using System.Globalization;
using Core.Game.Settlers.Kernels;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Salzfeld;

/// <summary>
/// The Salt Works' worker as code (docs/remake/mods.md §14, the Salzfeld), the same job the shipped mod writes as core.game's
/// step list (<c>work.steps</c> in its <c>defs/salzfeld.xml</c>): the nearest shore cell within the building's working
/// radius, a walk there, a bucket of water picked up as the original's pick-up is played (the put-down clip, the good in
/// hand, the pick-up clip), the walk home with it, the water used up at the door, a long work inside, then one unit of the
/// building's product. Without a shore in reach the worker rests for the building's rest time. The ticks are the
/// definition's parameters (<c>&lt;Behaviour use="salzfeld.saltWork" handlingTicks="4" workTicks="3500"/&gt;</c>); a
/// sacrifice that speeds up the production speeds up the acts. The tests' source-mod Salzfeld (<c>SalzfeldTests</c>) compiles it in place of the step list:
/// not part of the test assembly.
/// </summary>
[SlotImplementation(Name)]
public sealed class SaltWork : StepBehaviour
{
    public const string Name = "salzfeld.saltWork";

    protected override Job Plan(in WorkContext job)
    {
        var p = job.Building.Definition.Production;
        int handling = p.Behaviour.Int("handlingTicks", 4);
        return new Job()
            .Find(TargetQueries.NearestShore(p.WorkingRadius), out var shore)
            .WalkTo(shore).Act(ActionKinds.HandlingFirstHalf, handling)
            .Carry(job.Village.World.Registry!.Get("good", "water")).Act(ActionKinds.HandlingSecondHalf, handling)
            .WalkTo(JobTarget.Door).Consume().Act(ActionKinds.Work, p.Behaviour.Int("workTicks", 3500))
            .Produce(p.Product)
            .Otherwise().Rest(p.RestTime);
    }

    /// <summary>
    /// The ticks, when given, are whole numbers: a malformed one stops the load instead of failing in a match.
    /// </summary>
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        foreach (var name in new[] { "handlingTicks", "workTicks" })
            if (use.Get(name) is { } v && !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                yield return $"{name}=\"{v}\" is not a number";
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;
}
