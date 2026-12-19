using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Work;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The street walk's and the work cycle's shortcuts change nothing: a match whose <c>movement.stepSpeed</c> is core.game's
/// rule under a forwarding layer (every step asks the full query) runs as the unlayered match (whose steps skip it), state for
/// state; <see cref="Street.ContainsCell"/> answers as <c>Path.Contains</c> for every street of a played match and every cell
/// around it; a step list's kept plan is the plan read afresh, for every definition with one.
/// </summary>
public class StreetWalkEquivalenceTests
{
    /// <summary>
    /// A layer over <c>movement.stepSpeed</c> that answers what the rule below answers, counting the steps it is asked for.
    /// </summary>
    [SlotImplementation]
    public sealed class ForwardingStepSpeed(IStepSpeedRule below) : StepSpeedLayer(below)
    {
        /// <summary>
        /// The steps asked so far.
        /// </summary>
        public int Asked { get; private set; }

        /// <inheritdoc/>
        public override StepSpeed Step(in StepSpeedQuery query)
        {
            Asked++;
            return base.Step(query);
        }
    }

    [Heavy]
    [Fact]
    public void AForwardingStepSpeedLayerWalksAsTheUnlayeredRuleAndContainsCellIsPathContains()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var plain = MatchKit.Build(map);
        var layered = MatchKit.Build(map, catalog: MatchKit.Catalog(SimulationSource.Of("forward", typeof(ForwardingStepSpeed))));
        Assert.IsType<OriginalStepSpeed>(plain.System<SettlerSystem>().StepSpeedRule);
        Assert.IsType<ForwardingStepSpeed>(layered.System<SettlerSystem>().StepSpeedRule);
        var (a, b) = (MatchKit.Host(plain), MatchKit.Host(layered));
        int streets = 0;
        for (int t = 0; t < 3000; t += 25)
        {
            a.Step(25);
            b.Step(25);
            var x = plain.ComputeStateHashes();
            var y = layered.ComputeStateHashes();
            Assert.Equal(x.Count, y.Count);
            for (int i = 0; i < x.Count; i++)
                Assert.True(x[i] == y[i], $"tick {plain.Tick}: {x[i].Id} {x[i].Hash:x8} / {y[i].Id} {y[i].Hash:x8}");
        }
        var net = plain.System<StreetNetSystem>();
        for (int p = 0; p < 8; p++)
            foreach (var s in net.Streets(p))
            {
                if (s.Path.Count == 0) continue;
                streets++;
                int x0 = s.Path.Min(c => c.X) - 2, x1 = s.Path.Max(c => c.X) + 2, y0 = s.Path.Min(c => c.Y) - 2, y1 = s.Path.Max(c => c.Y) + 2;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var c = new MapPos(x, y);
                        Assert.Equal(s.Path.Contains(c), s.ContainsCell(c));
                    }
            }
        Assert.True(streets > 10, $"{streets} streets");
        // the layered match asked the full query for every step its walkers took
        int asked = ((ForwardingStepSpeed)layered.System<SettlerSystem>().StepSpeedRule).Asked;
        Assert.True(asked > 2000, $"{asked} steps asked");
    }

    static SlotUse Steps(params SlotUse[] steps)
    {
        var list = new SlotUse(StepListWork.Name);
        foreach (var s in steps) list.Children.Add(s);
        return list;
    }

    static string Dump(Job job) =>
        $"{job.TargetCount}|" + string.Join("||", job.Branches.Select(b => string.Join("|", b.Select(s => s.ToString()))));

    [Fact]
    public void AKeptPlanIsTheFreshPlanForEveryStepListDefinition()
    {
        var lists = new[]
        {
            Steps(new SlotUse("Find", ("shore", "radius")), new SlotUse("WalkTo", ("target", "found")), new SlotUse("Act", ("kind", "work"), ("ticks", "20")),
                new SlotUse("WalkTo", ("target", "door")), new SlotUse("Produce"), new SlotUse("Rest", ("ticks", "rest"))),
            Steps(new SlotUse("Act", ("kind", "handling"), ("ticks", "10")), new SlotUse("Produce", ("amount", "2")), new SlotUse("Otherwise"),
                new SlotUse("Rest", ("ticks", "5"))),
            Steps(new SlotUse("Rest", ("ticks", "3")), new SlotUse("Act", ("kind", "alternativeWork"), ("ticks", "7")), new SlotUse("Produce")),
        };
        var registry = MatchKit.RegistryWith(r =>
        {
            int i = 0;
            foreach (var d in r.Entries(BaseKinds.Building).Select(e => e.As<BuildingDef>()).Where(d => d.Production.Product.Good is not null).Take(9))
                d.Production.Behaviour = lists[i++ % lists.Length];
        });
        if (registry is null) return;
        int planned = 0;
        foreach (var d in registry.Entries(BaseKinds.Building).Select(e => e.As<BuildingDef>()))
        {
            if (d.Production.Behaviour.Use != StepListWork.Name) continue;
            var kept = StepListWork.PlanOf(d.Production, registry, null);
            Assert.Same(kept, StepListWork.PlanOf(d.Production, registry, null));
            Assert.Equal(Dump(StepListWork.ReadFresh(d.Production, registry, null)), Dump(kept));
            Assert.NotEmpty(kept.Steps);
            planned++;
        }
        Assert.Equal(9, planned);
        // another registry's sections are their own: planned anew
        var other = MatchKit.RegistryWith(r => r.Entries(BaseKinds.Building).Select(e => e.As<BuildingDef>())
            .First(d => d.Production.Product.Good is not null).Production.Behaviour = lists[0])!;
        var first = other.Entries(BaseKinds.Building).Select(e => e.As<BuildingDef>()).First(d => d.Production.Behaviour.Use == StepListWork.Name);
        Assert.Equal(Dump(StepListWork.ReadFresh(first.Production, other, null)), Dump(StepListWork.PlanOf(first.Production, other, null)));
    }
}
