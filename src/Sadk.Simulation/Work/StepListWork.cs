using System.Globalization;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// <c>work.steps</c> (docs/remake/mods.md §14.1): a <see cref="StepBehaviour"/> whose job is the step list a definition writes
/// as the children of its behaviour, so a linear job without decisions needs no code. The remake's own: no type of the
/// original uses it.
/// <code><![CDATA[
/// <Behaviour use="work.steps">
///   <Find shore="radius"/>
///   <WalkTo target="found"/>
///   <Act kind="handling" ticks="30"/>
///   <WalkTo target="door"/>
///   <Act kind="work" ticks="3500"/>
///   <Produce/>
///   <Otherwise/>
///   <Rest ticks="rest"/>
/// </Behaviour>
/// ]]></code>
/// The steps, in their written order (names and parameters compared without case), each one <see cref="Job"/> builder call:
/// <list type="bullet">
/// <item><description><c>&lt;Find shore="n|radius"/&gt;</c>: a target by a registered query (<see cref="ITargetQueryKind"/>,
/// registry <c>work.targetQuery</c>), named by the step's one parameter (<see cref="TargetQueryNames.NameOf"/>: the library's
/// word, or a mod's query by its name, <c>&lt;Find salzfeld.well="radius"/&gt;</c>), its value the query's argument
/// (<see cref="Job.Find"/>, <see cref="TargetQueries.Named"/>). <c>shore</c>: the nearest shore cell within that many cells
/// (<c>work.query.shore</c>, <see cref="TargetQueries.NearestShore"/>); <c>radius</c> is the building's
/// <see cref="ProductionSection.WorkingRadius"/>. Nothing found: the step cannot be done.</description></item>
/// <item><description><c>&lt;WalkTo target="found|door"/&gt;</c>: a walk to the target of the last <c>Find</c> before it, or
/// home (<see cref="Job.WalkTo"/>).</description></item>
/// <item><description><c>&lt;Act kind="…" ticks="n"/&gt;</c>: the worker's action timer for that many ticks
/// (<see cref="Job.Act"/>); the kind names an <see cref="ActionKinds"/> value, the clip the presentation plays:
/// <c>handlingFirstHalf</c> (2), <c>handling</c> (3, a pick-up's or put-down's second half), <c>work</c> (4),
/// <c>alternativeWork</c> (5).</description></item>
/// <item><description><c>&lt;Carry good="key"/&gt;</c>: a unit of the good in the worker's hands (<see cref="Job.Carry"/>).</description></item>
/// <item><description><c>&lt;Deliver/&gt;</c>: the carried unit into the input stock (<see cref="Job.Deliver"/>).</description></item>
/// <item><description><c>&lt;Consume/&gt;</c>: the carried unit used up, into no stock (<see cref="Job.Consume"/>).</description></item>
/// <item><description><c>&lt;Take good="key"/&gt;</c>: a unit from the building's input stock, requested again at once; none
/// there: the step cannot be done (<see cref="Job.Take"/>). The building's recipe makes the carriers bring it.</description></item>
/// <item><description><c>&lt;Produce good="key" amount="n"/&gt;</c>: units into the output stock (<see cref="Job.Produce(RegistryEntry, int)"/>);
/// without <c>good</c> the building's product (<see cref="ProductionSection.Product"/>, its amount unless <c>amount</c> says
/// otherwise), with it 1 unit unless <c>amount</c> says otherwise.</description></item>
/// <item><description><c>&lt;Rest ticks="n|rest"/&gt;</c>: a wait (<see cref="Job.Rest"/>); <c>rest</c> is the building's
/// <see cref="ProductionSection.RestTime"/>.</description></item>
/// <item><description><c>&lt;Otherwise/&gt;</c>: starts a branch (<see cref="Job.Otherwise"/>): when a step cannot be done,
/// the steps of the next branch run from its first in place of the rest; several, tried in order, the last branch's failure
/// ending the job; each with steps before and after it.</description></item>
/// <item><description>any other element: a step of the kind a mod registers under that name (<see cref="IJobStepKind"/>,
/// <c>&lt;guild.pray ticks="40"/&gt;</c>, the name as written), its attributes the step's parameters, which the kind checks
/// (<see cref="Job.Do"/>). The library's own steps are pieces too (<see cref="JobStepKinds"/>): a mod that registers one under
/// its name changes what the step does, not how it is written here.</description></item>
/// </list>
/// A job that needs another query, a decision or a loop is a coded <see cref="StepBehaviour"/>, whose <see cref="Job.Find"/>
/// takes any <see cref="ITargetQuery"/>.
/// <para>
/// The list is checked when the mod set loads and when a world starts (<see cref="CheckParameters(SlotUse, Registry, NamedImplementations)"/>, run by
/// <see cref="SlotUses.Check"/>): an unknown step, kind, query or good, a
/// missing or malformed parameter, a parameter the step does not take, a <c>WalkTo target="found"</c> without a <c>Find</c>
/// before it, a misplaced <c>Otherwise</c>, each a load error naming the file, the line, the step's number and the step. The
/// plan (<see cref="Plan"/>) is the checked list read once per production section, a function of the definition only.
/// </para>
/// <para>
/// The acts scale with the production speed (<see cref="ScalesWithProductionSpeed"/>, as the coded behaviours of the step
/// library may choose): a sacrifice that speeds up the owner's production shortens every <c>Act</c>, not the walks and rests,
/// as it shortens a producing building's production time (<c>GetProductionDuration</c> S 00565ed0).
/// </para>
/// </summary>
[SlotImplementation(Name)]
public sealed class StepListWork : StepBehaviour, INamedSlotUseCheck
{
    public const string Name = "work.steps";

    /// <summary>
    /// The <c>kind</c> names of <c>&lt;Act&gt;</c>.
    /// </summary>
    static readonly (string Name, int Kind)[] ActKinds =
    {
        ("handlingFirstHalf", ActionKinds.HandlingFirstHalf),
        ("handling", ActionKinds.HandlingSecondHalf),
        ("work", ActionKinds.Work),
        ("alternativeWork", ActionKinds.AlternativeWork),
    };

    /// <summary>
    /// The building's step list as a job. The list was checked when the mod set loaded and when the world started
    /// (<see cref="CheckParameters(SlotUse, Registry, NamedImplementations)"/>), so the plan meets no problem; one would throw.
    /// <para>
    /// The plan is a function of the production section, the registry and the mod set's names, and definitions do not change
    /// after the data stage: it is read once per section and kept (beside the section, for as long as the section lives)
    /// with the registry and names it was read with, and read again when a world asks with others. Every worker of the type
    /// runs the same <see cref="Job"/> (his <see cref="JobState"/> holds his progress); it is not to be changed.
    /// </para>
    /// </summary>
    protected override Job Plan(in WorkContext job) =>
        PlanOf(job.Building.Definition.Production, job.Village.World.Registry!, job.Village.World.Named);

    /// <summary>
    /// The kept plan of a production section (see <see cref="Plan"/>): read when there is none, or when the one kept was read
    /// with another registry or other names, or from a section whose step list, working radius, rest time or product has
    /// been replaced since.
    /// </summary>
    public static Job PlanOf(ProductionSection production, Registry registry, NamedImplementations? named)
    {
        if (Planned.TryGetValue(production, out var kept) && kept.Matches(production, registry, named)) return kept.Job;
        var plan = ReadFresh(production, registry, named);
        Planned.AddOrUpdate(production, new KeptPlan(registry, named, production.Behaviour, production.WorkingRadius, production.RestTime,
            production.Product, plan));
        return plan;
    }

    /// <summary>
    /// The plan read from the step list, not kept (the check of <see cref="PlanOf"/>'s plans).
    /// </summary>
    public static Job ReadFresh(ProductionSection production, Registry registry, NamedImplementations? named) =>
        Read(production.Behaviour, production, registry, named, problems: null);

    // the plans read, by production section (definitions are immutable after the data stage; a new mod set has new sections)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProductionSection, KeptPlan> Planned = new();

    // a plan with what it was read from
    sealed record KeptPlan(Registry Registry, NamedImplementations? Named, SlotUse Steps, int WorkingRadius, int RestTime,
        GoodAmount Product, Job Job)
    {
        public bool Matches(ProductionSection p, Registry registry, NamedImplementations? named) =>
            ReferenceEquals(Registry, registry) && ReferenceEquals(Named, named) && ReferenceEquals(Steps, p.Behaviour)
            && WorkingRadius == p.WorkingRadius && RestTime == p.RestTime && Product == p.Product;
    }

    /// <summary>
    /// The problems of the step list (see the class), each <c>file:line: step n &lt;Step …/&gt;: what is wrong</c>; without the
    /// mod set's names a step of a mod's kind is unknown (<see cref="CheckParameters(SlotUse, Registry, NamedImplementations)"/>).
    /// </summary>
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => CheckParameters(use, registry, null);

    /// <summary>
    /// The problems of the step list with the step kinds the mod set registers.
    /// </summary>
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry, NamedImplementations? named)
    {
        var problems = new List<string>();
        Read(use, production: null, registry, named, problems);
        return problems;
    }

    /// <inheritdoc/>
    public override bool ScalesWithProductionSpeed => true;

    /// <summary>
    /// The one reading of a step list: with <paramref name="problems"/> the load's check, which collects every problem (the
    /// building's values, <paramref name="production"/>, are not known then); without it the plan, which throws on the first.
    /// </summary>
    static Job Read(SlotUse use, ProductionSection? production, Registry registry, NamedImplementations? named, List<string>? problems)
    {
        var job = new Job();
        JobTarget? found = null;
        int lastOtherwise = -1;
        void Problem(string message)
        {
            if (problems is null) throw new InvalidOperationException($"{use.Use}: {message}");
            problems.Add(message);
        }
        if (use.Parameters.Count > 0) Problem($"{use.Source}{(use.Source is null ? "" : ": ")}takes no parameters, only steps as child elements");
        if (use.Children.Count == 0) Problem($"{use.Source}{(use.Source is null ? "" : ": ")}has no steps");
        for (int i = 0; i < use.Children.Count; i++)
        {
            var step = use.Children[i];
            string where = $"{(step.Source is null ? "" : step.Source + ": ")}step {i + 1} {step.ToElement()}";
            bool ok = true;
            void Fail(string message)
            {
                ok = false;
                Problem($"{where}: {message}");
            }
            if (step.Children.Count > 0) Fail("a step has no child elements");
            switch (step.Use.ToLowerInvariant())
            {
                case "find":
                    if (step.Parameters.Count != 1)
                    {
                        Fail($"names one query as its parameter ({QueryNames})");
                        break;
                    }
                    var q = step.Parameters[0];
                    var queryName = TargetQueryNames.NameOf(q.Name.Contains('.') ? q.Name : q.Name.ToLowerInvariant());
                    if (TargetQueries.KindOf(named, queryName) is null) Fail($"no query {q.Name} ({QueryNames})");
                    int radius = Count(step, q.Name, "radius", production?.WorkingRadius, Fail);
                    if (!ok) break;
                    job.Find(TargetQueries.Named(queryName, radius), out var target);
                    found = target;
                    break;
                case "walkto":
                    Only(step, Fail, "target");
                    var to = step.Get("target");
                    if (string.Equals(to, "door", StringComparison.OrdinalIgnoreCase))
                    {
                        if (ok) job.WalkTo(JobTarget.Door);
                    }
                    else if (string.Equals(to, "found", StringComparison.OrdinalIgnoreCase))
                    {
                        if (found is null) Fail("target=\"found\" needs a Find before it");
                        else if (ok) job.WalkTo(found.Value);
                    }
                    else Fail(to is null ? "the parameter target is missing (found or door)" : $"target=\"{to}\" is neither found nor door");
                    break;
                case "act":
                    Only(step, Fail, "kind", "ticks");
                    var kindName = step.Get("kind");
                    var kind = ActKinds.FirstOrDefault(k => string.Equals(k.Name, kindName, StringComparison.OrdinalIgnoreCase));
                    if (kind.Name is null)
                        Fail($"{(kindName is null ? "the parameter kind is missing" : $"kind=\"{kindName}\" is no action kind")} ({string.Join(", ", ActKinds.Select(k => k.Name))})");
                    int ticks = Count(step, "ticks", null, null, Fail);
                    if (ok) job.Act(kind.Kind, ticks);
                    break;
                case "carry":
                    Only(step, Fail, "good");
                    var carried = Good(step, registry, required: true, Fail);
                    if (ok) job.Carry(carried!);
                    break;
                case "deliver":
                    Only(step, Fail);
                    if (ok) job.Deliver();
                    break;
                case "consume":
                    Only(step, Fail);
                    if (ok) job.Consume();
                    break;
                case "take":
                    Only(step, Fail, "good");
                    var taken = Good(step, registry, required: true, Fail);
                    if (ok) job.Take(taken!);
                    break;
                case "produce":
                    Only(step, Fail, "good", "amount");
                    var good = Good(step, registry, required: false, Fail);
                    int? amount = step.Get("amount") is null ? null : Count(step, "amount", null, null, Fail);
                    if (!ok || production is null) break;
                    if (good is not null) job.Produce(good, amount ?? 1);
                    else job.Produce(amount is { } n ? production.Product with { Amount = n } : production.Product);
                    break;
                case "rest":
                    Only(step, Fail, "ticks");
                    int rest = Count(step, "ticks", "rest", production?.RestTime, Fail);
                    if (ok) job.Rest(rest);
                    break;
                case "otherwise":
                    Only(step, Fail);
                    if (i == 0) Fail("no steps before it");
                    else if (lastOtherwise == i - 1) Fail($"no steps between it and the Otherwise of step {lastOtherwise + 1}");
                    else if (i == use.Children.Count - 1) Fail("no steps after it");
                    if (ok) job.Otherwise();
                    lastOtherwise = i;
                    break;
                default:
                    if (JobStepKinds.IsLibraryStep(step.Use))
                    {
                        Fail($"a step of the library: write it as its element (Find, WalkTo, Act, Carry, Deliver, Consume, Take, Produce or Rest)");
                        break;
                    }
                    if (named is null || !named.TryGet<IJobStepKind>(JobStepKinds.Registry, step.Use, out var custom))
                    {
                        Fail("no such step (Find, WalkTo, Act, Carry, Deliver, Consume, Take, Produce, Rest, Otherwise, or a step kind a mod registers)");
                        break;
                    }
                    IEnumerable<string> customProblems;
                    try { customProblems = custom.CheckParameters(step, registry).ToList(); }
                    catch (Exception x) when (x is FormatException or ArgumentException) { customProblems = new[] { x.Message }; }
                    foreach (var p in customProblems) Fail(p);
                    if (ok) job.Do(custom, step);
                    break;
            }
        }
        return job;
    }

    // the queries a Find may name
    const string QueryNames = "shore, or a query a mod registers by its name (work.targetQuery)";

    /// <summary>
    /// Every parameter of <paramref name="step"/> is one of <paramref name="names"/>.
    /// </summary>
    static void Only(SlotUse step, Action<string> fail, params string[] names)
    {
        foreach (var p in step.Parameters)
            if (!names.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
                fail(names.Length == 0 ? $"takes no parameter {p.Name}" : $"takes no parameter {p.Name} ({string.Join(", ", names)})");
    }

    /// <summary>
    /// A whole number, 0 or more, of the parameter <paramref name="name"/> (required), or <paramref name="word"/> for the
    /// building's <paramref name="value"/> (0 while the building is not known: the load's check).
    /// </summary>
    static int Count(SlotUse step, string name, string? word, int? value, Action<string> fail)
    {
        var v = step.Get(name);
        if (v is null)
        {
            fail($"the parameter {name} is missing");
            return 0;
        }
        if (word is not null && string.Equals(v, word, StringComparison.OrdinalIgnoreCase)) return value ?? 0;
        if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n;
        fail($"{name}=\"{v}\" is not a whole number, 0 or more{(word is null ? "" : $", nor {word}")}");
        return 0;
    }

    /// <summary>
    /// The good the parameter <c>good</c> names, by its key; null when the step leaves it out (<paramref name="required"/>:
    /// a problem) or names none of the registry's goods.
    /// </summary>
    static RegistryEntry? Good(SlotUse step, Registry registry, bool required, Action<string> fail)
    {
        var key = step.Get("good");
        if (key is null)
        {
            if (required) fail("the parameter good is missing");
            return null;
        }
        if (registry.TryGet(BaseKinds.Good, key, out var good)) return good;
        fail($"good=\"{key}\" is no good");
        return null;
    }

    /// <summary>
    /// The work target follows the workplace's links only (<see cref="IWorkBehaviour.WorkTargetMoves"/>).
    /// </summary>
    public override bool WorkTargetMoves(in WorkContext job) => false;
}
