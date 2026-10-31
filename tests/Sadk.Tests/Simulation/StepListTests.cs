using System.Text;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// core.game's step list <c>work.steps</c> (docs/remake/mods.md §14.1, <see cref="StepListWork"/>) as the load checks it:
/// buildings defined in XML, checked against core.game's work behaviours (<see cref="WorkBehaviourNames.Check"/>). The
/// Salzfeld's list passes; every kind of mistake is an error naming the mod, the building, the file, the line and the step.
/// The lists' runs are the Salzfeld's (SalzfeldTests).
/// </summary>
public sealed class StepListTests
{
    static Registry Base()
    {
        var r = new Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "saltBav", new GoodDef { Name = "Salt" }, "core.game", 0x301);
        var ox = new BuildingDef { Name = "Oxen Breeding", Size = 6 };
        ox.Production.Product = new GoodAmount(Ref<GoodDef>.ByKey("saltBav"), 1);
        r.Define(BaseKinds.Building, "oxenBreeding", ox, "core.game", 0x201);
        return r;
    }

    /// <summary>
    /// The load's errors of one building whose behaviour is <c>work.steps</c> with <paramref name="steps"/>, written in
    /// <c>defs/steps.xml</c> from line 4 on.
    /// </summary>
    static List<string> Check(string steps)
    {
        var r = Base();
        var xml = $"""
            <Defs>
              <Building key="mod.works" parent="oxenBreeding">
                <Production><Behaviour use="work.steps">
            {steps}
                </Behaviour></Production>
              </Building>
            </Defs>
            """;
        Assert.Empty(XmlDefinitions.Apply(r, "mod", DataSubStage.Definitions, new[] { ("defs/steps.xml", Encoding.UTF8.GetBytes(xml)) }));
        var errors = new Sadk.Engine.Diagnostics();
        WorkBehaviourNames.Check(r, SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("mod", typeof(SimTestTypes.TallyStep))).Named, errors);
        return errors.Texts();
    }

    /// <summary>
    /// A step of a mod's kind (<see cref="IJobStepKind"/>, here <c>test.tally</c>) by its name as the element; the kind checks
    /// its parameters; a name no mod registers is no step.
    /// </summary>
    [Fact]
    public void AModsStepKindIsAStepByItsName()
    {
        Assert.Empty(Check("""
            <test.tally ticks="30"/>
            <Produce/>
            """));
        var errors = Check("""
            <test.tally/>
            <test.nope/>
            """);
        Assert.Contains(errors, e => e.Contains("defs/steps.xml:4: step 1 <test.tally/>: ticks must be 1 or more"));
        Assert.Contains(errors, e => e.Contains("defs/steps.xml:5: step 2 <test.nope/>: no such step") && e.Contains("a step kind a mod registers"));
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void TheSalzfeldsListPasses()
    {
        Assert.Empty(Check("""
            <Find shore="radius"/>
            <WalkTo target="found"/>
            <Act kind="handling" ticks="30"/>
            <WalkTo target="door"/>
            <Act kind="work" ticks="3500"/>
            <Produce/>
            <Otherwise/>
            <Rest ticks="rest"/>
            """));
        Assert.Empty(Check("""
            <Find shore="6"/>
            <WalkTo target="found"/>
            <Carry good="saltBav"/>
            <WalkTo target="door"/>
            <Deliver/>
            <Act kind="alternativeWork" ticks="0"/>
            <Produce good="saltBav" amount="2"/>
            <Rest ticks="40"/>
            """));
    }

    [Fact]
    public void EachMistakeIsAnErrorNamingTheBuildingTheFileTheLineAndTheStep()
    {
        var errors = Check("""
            <Fnd shore="8"/>
            <Find water="8"/>
            <Find shore="far"/>
            <WalkTo target="found"/>
            <WalkTo target="home"/>
            <Act kind="wrok" ticks="30"/>
            <Act kind="work" ticks="-1"/>
            <Act kind="work"/>
            <Carry good="nosuchgood"/>
            <Carry/>
            <Deliver good="saltBav"/>
            <Produce amount="x"/>
            <Rest ticks="soon"/>
            <Rest ticks="5"><Rest ticks="5"/></Rest>
            <Otherwise/>
            <Otherwise/>
            """);
        void Has(int line, int step, params string[] parts) =>
            Assert.Contains(errors, e => e.StartsWith($"[mod] building 'mod.works': work behaviour work.steps: defs/steps.xml:{line}: step {step} <")
                && parts.All(e.Contains));
        Has(4, 1, "<Fnd shore=\"8\"/>", "no such step");
        Has(5, 2, "no query water", "shore");
        Has(6, 3, "shore=\"far\" is not a whole number", "nor radius");
        Has(7, 4, "target=\"found\" needs a Find before it");   // the two finds before it are wrong
        Has(8, 5, "target=\"home\" is neither found nor door");
        Has(9, 6, "kind=\"wrok\" is no action kind", "handlingFirstHalf, handling, work, alternativeWork");
        Has(10, 7, "ticks=\"-1\" is not a whole number");
        Has(11, 8, "the parameter ticks is missing");
        Has(12, 9, "good=\"nosuchgood\" is no good");
        Has(13, 10, "the parameter good is missing");
        Has(14, 11, "takes no parameter good");
        Has(15, 12, "amount=\"x\" is not a whole number");
        Has(16, 13, "ticks=\"soon\" is not a whole number", "nor rest");
        Has(17, 14, "a step has no child elements");
        Has(19, 16, "no steps between it and the Otherwise of step 15");
        Assert.Equal(15, errors.Count);

        // a walk to a found target needs a find before it; an otherwise needs steps before and after it
        Assert.Contains(Check("""<WalkTo target="found"/>"""), e => e.Contains("defs/steps.xml:4: step 1 <WalkTo target=\"found\"/>: target=\"found\" needs a Find before it"));
        Assert.Contains(Check("""<Otherwise/><Rest ticks="1"/>"""), e => e.Contains("step 1 <Otherwise/>: no steps before it"));
        Assert.Contains(Check("""<Rest ticks="1"/><Otherwise/>"""), e => e.Contains("step 2 <Otherwise/>: no steps after it"));
        Assert.Contains(Check(""), e => e.EndsWith("work behaviour work.steps: defs/steps.xml:3: has no steps"));
    }
}
