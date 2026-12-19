using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// A work behaviour built from steps (docs/remake/mods.md §14.1, the step library): the subclass plans a
/// <see cref="Job"/> (<see cref="Plan"/>), and the library runs it for the worker, one step after the other, with the original's
/// walks and the worker's action timer. The remake's own: no type of the original uses it. A job without decisions needs no
/// subclass: core.game's <see cref="StepListWork"/> (<c>work.steps</c>) plans the steps a definition writes in XML.
/// <para>
/// <see cref="Start"/> (step 3 of <c>ChooseNextWork</c> S 0065d660) plans the job, puts its state on the worker
/// (<see cref="Worker.StepJob"/>) and runs it up to the first step that takes time; <see cref="UpdateJob"/> runs it on while the
/// worker has the job; at its end the job is dropped and the worker rests or idles outside
/// (<see cref="Settlers.VillageWorkerJobs.RestOrIdleOutside"/>), after walking home when it is outside. A step that cannot be done (a
/// <see cref="Job.Find"/> without a result, a walk that cannot start, a walk to a target no find gave, a
/// <see cref="Job.Take"/> from an empty stock) switches to the job's next branch (<see cref="Job.Otherwise"/>, the branches in
/// the order they were written), or ends the job after the last.
/// </para>
/// <para>
/// The steps' states: a walk out (<see cref="Job.WalkTo"/> a found target) leaves the building with the worker's
/// <c>LeaveBuilding</c> (S 00776f40) and walks with <c>MoveToCell</c> (S 00658000, as <c>MoveOnMapToWorkingPlace</c> does:
/// the plain search, then the free-path search), in state 0x1d (<see cref="SettlerStates.Work"/>); the walk home
/// (<see cref="JobTarget.Door"/>) is the gatherers' <c>ReturnHome</c> (S 0065c370's way back: <c>ReturnToWorkingPlace</c>,
/// <c>EnterBuilding</c>) in state 0x21; <see cref="Job.Act"/> runs the worker's action timer in state 0x1d, whose kind the
/// presentation turns into the clip (the simulation never names one); <see cref="Job.Rest"/> waits in state 0x23. A worker
/// without the gatherers' movies (a world without a transport) starts no job.
/// </para>
/// <para>
/// The plan is a function of the building's definition (its parameters, <see cref="ProductionSection.Behaviour"/>): a load
/// rebuilds it by the behaviour's name and puts the saved step, timer and targets back (<see cref="JobState"/>). The steps
/// count in integers and draw only the simulation's random generator (a query may). A job's cycle time is the sum of its
/// steps, the <see cref="Job.Act"/> ticks and the walks by their length in cells once their targets are known; its
/// <see cref="Progress"/> is the share of that sum done. A behaviour that scales with the production speed
/// (<see cref="WorkBehaviour.ScalesWithProductionSpeed"/>) has the owner's production-speed factor of
/// <c>GetProductionDuration</c> S 00565ed0 applied to its <see cref="Job.Act"/> ticks.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation("salzfeld.saltWork")]
/// public sealed class SaltWork : StepBehaviour
/// {
///     protected override Job Plan(in WorkContext job)
///     {
///         var p = job.Building.Definition.Production;
///         int handling = p.Behaviour.Int("handlingTicks", 4);
///         return new Job()
///             .Find(TargetQueries.NearestShore(p.WorkingRadius), out var shore)
///             .WalkTo(shore).Act(ActionKinds.HandlingFirstHalf, handling)
///             .Carry(job.Village.World.Registry!.Get("good", "water")).Act(ActionKinds.HandlingSecondHalf, handling)
///             .WalkTo(JobTarget.Door).Consume().Act(ActionKinds.Work, p.Behaviour.Int("workTicks", 3500))
///             .Produce(p.Product)
///             .Otherwise().Rest(p.RestTime);
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi]
public abstract class StepBehaviour : WorkBehaviour
{
    /// <summary>
    /// The job of a worker at <paramref name="job"/>'s building, planned anew for every cycle and on a load: a function of the
    /// building's definition only.
    /// </summary>
    protected abstract Job Plan(in WorkContext job);

    public Job PlanFor(in WorkContext job) => Plan(job);

    /// <summary>
    /// Plans the job and runs it up to its first step that takes time; false (the worker rests) without the gatherers' movies.
    /// </summary>
    public sealed override bool Start(in WorkContext job)
    {
        if (job.Village.GathererJobs.GatherersOf(job.Worker) is null) return false;
        var plan = Plan(job);
        var state = new JobState(WorkBehaviourNames.Of(job.Building.Definition), plan);
        job.Worker.StepJob = state;
        Run(job, state);
        return true;
    }

    /// <summary>
    /// Runs the worker's job one tick on; false when the worker has none (its own states are the village's).
    /// </summary>
    public sealed override bool UpdateJob(in WorkContext job)
    {
        if (job.Worker.StepJob is not { } state) return false;
        Run(job, state);
        return true;
    }

    /// <summary>
    /// The share of the job's cycle time done (see the class); 1 without a job, 0 in a branch after the first
    /// (<see cref="Job.Otherwise"/>). A presentation read: it changes nothing.
    /// </summary>
    public sealed override float Progress(in WorkContext job)
    {
        if (job.Worker.StepJob is not { } s) return 1f;
        if (s.InOtherwise) return 0f;
        var steps = s.Job.Steps;
        long done = s.Done, total = s.Done;
        var at = job.Worker.Cell;
        for (int i = s.Step; i < steps.Count; i++)
        {
            var step = steps[i];
            var dest = step.Kind == JobStepKind.WalkTo ? Destination(job, s, step.Target) : MapPos.None;
            if (i == s.Step && s.Phase != 0)
            {
                total += s.Cost;
                done += step.Kind == JobStepKind.WalkTo
                    ? s.Cost - Math.Min(s.Cost, HexGrid.Distance(job.Worker.Cell, dest))
                    : s.Cost - s.Timer;
            }
            else
                total += step.Kind switch
                {
                    JobStepKind.Act => ActTicks(job, step.Ticks),
                    JobStepKind.Rest => step.Ticks,
                    JobStepKind.WalkTo when dest != MapPos.None => HexGrid.Distance(at, dest),
                    JobStepKind.Custom => step.Custom!.Cost(job, step),
                    _ => 0,
                };
            if (dest != MapPos.None) at = dest;
        }
        return total <= 0 ? 1f : Math.Clamp((float)done / total, 0f, 1f);
    }

    /// <summary>
    /// The ticks an <see cref="Job.Act"/> of <paramref name="ticks"/> takes: times the owner's production-speed factor
    /// (<c>GetProductionDuration</c> S 00565ed0, float32, truncated) when the behaviour scales with it.
    /// </summary>
    int ActTicks(in WorkContext job, int ticks) =>
        ScalesWithProductionSpeed ? (int)(ticks * (job.Village.Sacrifices?.ProductionSpeedFactor(job.Building.Owner) ?? 1f)) : ticks;

    /// <summary>
    /// The production events a <see cref="Job.Produce(RegistryEntry, int)"/> registers: one per decay period
    /// (<see cref="ProductivityTable.DecayPeriod"/>, 600 ticks) of the <see cref="Job.Act"/> ticks in its branch, at least one.
    /// The original's productivity gains 0.25 per product and loses 0.05 every 600 ticks (S 00538460, S 00537ba0), so it
    /// counts products, not working time: every original building produces well within 3000 ticks and reads 100% while it
    /// works, and a cycle longer than that would sink towards 0 however busy the building is. A step-list job counts its long
    /// work as the short cycles it stands for. No original building runs a step list, so the base game's buildings are unchanged.
    /// </summary>
    int ProductivityEvents(in WorkContext job, JobState s)
    {
        long ticks = 0;
        foreach (var step in s.Job.Branches[s.Branch])
            if (step.Kind == JobStepKind.Act) ticks += ActTicks(job, step.Ticks);
        return (int)Math.Max(1, ticks / ProductivityTable.DecayPeriod);
    }

    /// <summary>
    /// The step machine: the current step begun or continued; a step done gives way to the next in the same tick, a failed
    /// one to the first step of the next branch (the last branch's failure ends the job); past the last step of its branch the
    /// job ends.
    /// </summary>
    void Run(in WorkContext job, JobState s)
    {
        while (true)
        {
            var steps = s.Job.Branches[s.Branch];
            if (s.Step >= steps.Count)
            {
                End(job);
                return;
            }
            var step = steps[s.Step];
            var outcome = s.Phase == 0 ? Begin(job, s, step) : Continue(job, s, step);
            if (outcome == StepOutcome.Running) return;
            if (outcome == StepOutcome.Failed)
            {
                if (s.Branch + 1 >= s.Job.Branches.Count)
                {
                    End(job);
                    return;
                }
                s.Branch++;
                s.Step = s.Phase = s.Timer = s.Cost = 0;
                continue;
            }
            s.Done += s.Cost;
            s.Step++;
            s.Phase = s.Timer = s.Cost = 0;
        }
    }

    const int Leaving = 1, Walking = 2, GoingHome = 3, Timing = 1;

    StepOutcome Begin(in WorkContext job, JobState s, JobStep step)
    {
        var (village, worker, b) = job;
        switch (step.Kind)
        {
            case JobStepKind.Find:
                var found = step.Query!.Find(job);
                if (found == MapPos.None) return StepOutcome.Failed;
                s.SetTarget(step.Target.Index, found);
                return StepOutcome.Done;
            case JobStepKind.WalkTo:
                if (step.Target.IsDoor)
                {
                    if (AtHome(job)) return StepOutcome.Done;
                    s.Cost = HexGrid.Distance(worker.Cell, b.Entrance);
                    s.Phase = GoingHome;
                    worker.SetStateAndStartMovie(village.GathererJobs.GatherersOf(worker)!.ReturnHome, SettlerStates.ReturnHome);
                    return StepOutcome.Running;
                }
                var dest = s.Targets[step.Target.Index];
                if (dest == MapPos.None) return StepOutcome.Failed;
                s.Cost = HexGrid.Distance(worker.Cell, dest);
                if (AtHome(job))
                {
                    s.Phase = Leaving;
                    return worker.SetStateAndStartMovie(worker.LeaveBuilding, SettlerStates.Work) ? StepOutcome.Running : StepOutcome.Failed;
                }
                worker.State = SettlerStates.Work;
                s.Phase = Walking;
                return StartWalk(worker, dest) ? StepOutcome.Running : StepOutcome.Failed;
            case JobStepKind.Act:
                int ticks = ActTicks(job, step.Ticks);
                if (ticks <= 0) return StepOutcome.Done;
                worker.State = SettlerStates.Work;
                worker.Timer.Start(step.ActionKind, ticks);
                s.Cost = s.Timer = ticks;
                s.Phase = Timing;
                return StepOutcome.Running;
            case JobStepKind.Rest:
                if (step.Ticks <= 0) return StepOutcome.Done;
                worker.State = SettlerStates.Rest;
                s.Cost = s.Timer = step.Ticks;
                s.Phase = Timing;
                return StepOutcome.Running;
            case JobStepKind.Carry:
                if (village.World.TryGetSystem<TransportSystem>(out var transport))
                {
                    DropCarried(transport, worker);
                    transport.CreateCarriedPackage(worker, step.Good!);
                }
                return StepOutcome.Done;
            case JobStepKind.Deliver:
                if (worker.CarriedGood is { } carried && village.World.TryGetSystem<TransportSystem>(out var t))
                {
                    DropCarried(t, worker);
                    b.InputStock.AddEntry(carried, 1);
                    village.World.Emit(new BuildingStockChanged(b.Id));
                }
                return StepOutcome.Done;
            case JobStepKind.Consume:
                if (village.World.TryGetSystem<TransportSystem>(out var used)) DropCarried(used, worker);
                return StepOutcome.Done;
            case JobStepKind.Take:
                if (b.InputStock.GetCount(step.Good!) <= 0) return StepOutcome.Failed;
                b.InputStock.RemoveOne(step.Good!);
                b.Requests.AddRequest(step.Good!);
                village.World.Emit(new BuildingStockChanged(b.Id));
                return StepOutcome.Done;
            case JobStepKind.Produce:
                Produce(job, step.Good!, step.Amount, ProductivityEvents(job, s));
                return StepOutcome.Done;
            case JobStepKind.Custom:
                return step.Custom!.Begin(job, s, step);
            default:
                throw new InvalidOperationException($"unknown job step {step.Kind}");
        }
    }

    StepOutcome Continue(in WorkContext job, JobState s, JobStep step)
    {
        var (village, worker, _) = job;
        switch (step.Kind)
        {
            case JobStepKind.WalkTo when s.Phase == Leaving:
                if (!worker.LeaveBuilding.Update()) return StepOutcome.Running;
                s.Phase = Walking;
                return StartWalk(worker, s.Targets[step.Target.Index]) ? StepOutcome.Running : StepOutcome.Failed;
            case JobStepKind.WalkTo when s.Phase == Walking:
                return worker.Movement.IsBusy ? StepOutcome.Running : StepOutcome.Done;
            case JobStepKind.WalkTo when s.Phase == GoingHome:
                if (!village.GathererJobs.GatherersOf(worker)!.ReturnHome.Update()) return StepOutcome.Running;
                worker.State = SettlerStates.Work;
                return StepOutcome.Done;
            case JobStepKind.Act:
                if (--s.Timer > 0) return StepOutcome.Running;
                village.GathererJobs.Stamp(worker);
                return StepOutcome.Done;
            case JobStepKind.Rest:
                return --s.Timer > 0 ? StepOutcome.Running : StepOutcome.Done;
            case JobStepKind.Custom:
                return step.Custom!.Continue(job, s, step);
            default:
                throw new InvalidOperationException($"the job step {step.Kind} has no phase {s.Phase}");
        }
    }

    /// <summary>
    /// The job's end: dropped from the worker; at home the worker rests or idles outside, outside it walks home first (the
    /// gatherers' <c>ReturnHome</c>, which the village's way home finishes with the same rest, <c>UpdateWayHome</c>).
    /// </summary>
    static void End(in WorkContext job)
    {
        job.Worker.StepJob = null;
        if (AtHome(job)) job.Village.WorkerJobs.RestOrIdleOutside(job.Worker);
        else job.Worker.SetStateAndStartMovie(job.Village.GathererJobs.GatherersOf(job.Worker)!.ReturnHome, SettlerStates.ReturnHome);
    }

    /// <summary>
    /// The worker stands still on its workplace's work cell (the entrance, <c>building +0xf8</c>): it is inside.
    /// </summary>
    static bool AtHome(in WorkContext job) => job.Worker.Cell == job.Building.Entrance && !job.Worker.Movement.IsBusy;

    /// <summary>
    /// <c>MoveToCell</c> with the plain search, then with the free-path search (<c>MoveOnMapToWorkingPlace</c>, S 0077c130);
    /// false when neither starts.
    /// </summary>
    static bool StartWalk(Worker worker, MapPos dest)
    {
        var cell = MapGrid.Of(dest);
        return worker.Movement.MoveToCell(cell, false) || worker.Movement.MoveToCell(cell, true);
    }

    /// <summary>
    /// Where a walk to <paramref name="target"/> ends: the work cell for the door, the found cell, none before its find.
    /// </summary>
    static MapPos Destination(in WorkContext job, JobState s, JobTarget target) =>
        target.IsDoor ? job.Building.Entrance : s.Targets[target.Index];

    /// <summary>
    /// The package in the worker's hands, gone (it held a good of the job, never a transport's).
    /// </summary>
    static void DropCarried(TransportSystem transport, Worker worker)
    {
        if (transport.PackageById(worker.Package) is not { } p) return;
        transport.UnlinkCarried(p, worker);
        transport.RemovePackage(p);
    }

    /// <summary>
    /// <paramref name="amount"/> units of <paramref name="good"/> into the building's output stock, where carriers and the
    /// worker's <c>BringGoodOut</c> take it from, as <c>OnProductionFinished</c> delivers: the production event, the amount
    /// through the product-amount rule (<c>production.productAmount</c>) when the good is one of the type's product slots
    /// (<c>DeliverProducts</c> S 00565990), the goods statistic, the stock's change; a stamp (<c>lastWorkTick</c>). The
    /// production event counts <paramref name="events"/> times (<see cref="ProductivityEvents"/>).
    /// </summary>
    static void Produce(in WorkContext job, RegistryEntry good, int amount, int events)
    {
        var (village, worker, b) = job;
        var type = b.Definition;
        int slot = ReferenceEquals(type.Production.Product.Good?.Entry, good) ? 0
            : ReferenceEquals(type.Production.SecondProduct.Good?.Entry, good) ? 1 : -1;
        if (slot >= 0)
            amount = village.ProductAmount.Amount(new ProductAmountQuery(type, slot, good, amount, b.Owner,
                village.Sacrifices?.CornDoublingFlag(b.Owner) ?? 0));
        village.GathererJobs.RegisterProductionEvent(b, events);
        village.GathererJobs.Stamp(worker);
        if (amount <= 0) return;
        b.OutputStock.AddEntry(good, amount);
        if (village.World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(b.Owner, good, amount);
        village.World.Emit(new BuildingStockChanged(b.Id));
    }
}

/// <summary>
/// What a step of a <see cref="Job"/> does.
/// </summary>
[ModApi]
public enum JobStepKind
{
    /// <summary>A target by a query (<see cref="Job.Find"/>).</summary>
    Find,

    /// <summary>A walk to a found target or home (<see cref="Job.WalkTo"/>).</summary>
    WalkTo,

    /// <summary>The worker's action timer (<see cref="Job.Act"/>).</summary>
    Act,

    /// <summary>A good in the worker's hands (<see cref="Job.Carry"/>).</summary>
    Carry,

    /// <summary>The carried good into the building's input stock (<see cref="Job.Deliver"/>).</summary>
    Deliver,

    /// <summary>Goods into the building's output stock (<see cref="Job.Produce(GoodAmount)"/>).</summary>
    Produce,

    /// <summary>A wait (<see cref="Job.Rest"/>).</summary>
    Rest,

    /// <summary>The carried good used up (<see cref="Job.Consume"/>).</summary>
    Consume,

    /// <summary>A unit from the building's input stock (<see cref="Job.Take"/>).</summary>
    Take,

    /// <summary>A step of a kind a mod registers (<see cref="Job.Do"/>, <see cref="IJobStepKind"/>).</summary>
    Custom,
}

/// <summary>
/// One step of a <see cref="Job"/>; the fields its kind uses.
/// </summary>
/// <param name="Kind">what the step does</param>
/// <param name="Query">a find's query</param>
/// <param name="Target">a find's slot, a walk's destination</param>
/// <param name="ActionKind">an act's action timer kind (<see cref="ActionKinds"/>)</param>
/// <param name="Ticks">an act's or a rest's ticks</param>
/// <param name="Good">a carry's or a produce's good</param>
/// <param name="Amount">a produce's units</param>
/// <param name="Custom">a mod's step kind (<see cref="JobStepKind.Custom"/>)</param>
/// <param name="Parameters">a mod's step's parameters (a step list's element)</param>
[ModApi]
public sealed record JobStep(JobStepKind Kind, ITargetQuery? Query = null, JobTarget Target = default, int ActionKind = 0, int Ticks = 0,
    RegistryEntry? Good = null, int Amount = 0, IJobStepKind? Custom = null, SlotUse? Parameters = null);

/// <summary>
/// A target of a job: a slot a <see cref="Job.Find"/> fills (its index), or the building's door (<see cref="Door"/>).
/// </summary>
[ModApi]
public readonly record struct JobTarget(int Index)
{
    /// <summary>
    /// Home: the walk ends on the workplace's work cell, inside.
    /// </summary>
    public static JobTarget Door => new(-1);

    public bool IsDoor => Index < 0;
}

/// <summary>
/// How a <see cref="Job.Find"/> finds its target. A query reads the world and may draw the simulation's random generator
/// (<c>World.Random</c>), nothing else; one object serves every match.
/// </summary>
[ModApi]
public interface ITargetQuery
{
    /// <summary>
    /// The target cell for the worker at its building, <see cref="MapPos.None"/> for none.
    /// </summary>
    MapPos Find(in WorkContext job);
}

/// <summary>
/// The library's queries.
/// </summary>
[ModApi]
public static class TargetQueries
{
    /// <summary>
    /// The nearest shore cell (<see cref="GridBits.Shore"/>) within <paramref name="radius"/> cells over walkable ground from
    /// the building's entrance flag cell (anchor + direction 1), the fisher's search without its fish test
    /// (<see cref="GroundResources.NearestShoreCell"/>, <c>NMovie::LookForFishing::Start</c> S 0077f670): the cell
    /// <c>placement.nearWater</c> tests for.
    /// </summary>
    public static ITargetQuery NearestShore(int radius) => new NearestShoreQuery(radius);

    sealed class NearestShoreQuery(int radius) : ITargetQuery
    {
        public MapPos Find(in WorkContext job) =>
            job.Village.World.System<MapSystem>().NearestShoreCell(HexGrid.Step(job.Building.Cell, 1), radius);
    }
}

/// <summary>
/// The steps of a worker's job (<see cref="StepBehaviour"/>), built in order: <c>new Job().Find(…, out var t).WalkTo(t)…</c>.
/// Each <see cref="Otherwise"/> starts a branch: when a step cannot be done, the next branch runs from its first step in place
/// of the rest; the last branch's failure ends the job.
/// </summary>
[ModApi]
public sealed class Job
{
    readonly List<List<JobStep>> branches = new() { new() };

    /// <summary>
    /// The job's branches in order: the steps before the first <see cref="Otherwise"/>, then each branch an
    /// <see cref="Otherwise"/> starts.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<JobStep>> Branches => branches;

    /// <summary>
    /// The job's steps (its first branch).
    /// </summary>
    public IReadOnlyList<JobStep> Steps => branches[0];

    /// <summary>
    /// The steps that run when one of <see cref="Steps"/> cannot be done (the second branch); none: the job ends there.
    /// </summary>
    public IReadOnlyList<JobStep> OtherwiseSteps => branches.Count > 1 ? branches[1] : Array.Empty<JobStep>();

    /// <summary>
    /// The number of target slots the finds fill.
    /// </summary>
    public int TargetCount { get; private set; }

    Job Add(JobStep step)
    {
        branches[^1].Add(step);
        return this;
    }

    /// <summary>
    /// A target by <paramref name="query"/> into a new slot, <paramref name="target"/>; nothing found: the step cannot be done.
    /// </summary>
    public Job Find(ITargetQuery query, out JobTarget target)
    {
        ArgumentNullException.ThrowIfNull(query);
        target = new JobTarget(TargetCount++);
        return Add(new JobStep(JobStepKind.Find, Query: query, Target: target));
    }

    /// <summary>
    /// A walk to a found target (leaving the building first when inside), or home with <see cref="JobTarget.Door"/>.
    /// </summary>
    public Job WalkTo(JobTarget target)
    {
        if (target.Index >= TargetCount) throw new ArgumentOutOfRangeException(nameof(target), "a walk to a target no find of the job fills");
        return Add(new JobStep(JobStepKind.WalkTo, Target: target));
    }

    /// <summary>
    /// The worker's action timer of <paramref name="kind"/> (<see cref="ActionKinds"/>; the presentation picks the clip) for
    /// <paramref name="ticks"/> ticks where it stands; then a stamp (<c>lastWorkTick</c>).
    /// </summary>
    public Job Act(int kind, int ticks) => Add(new JobStep(JobStepKind.Act, ActionKind: kind, Ticks: ticks));

    /// <summary>
    /// A unit of <paramref name="good"/> in the worker's hands (a package of the transport, <c>CreateCarriedPackage</c>
    /// S 0064cce0), in place of what it held.
    /// </summary>
    public Job Carry(RegistryEntry good)
    {
        ArgumentNullException.ThrowIfNull(good);
        return Add(new JobStep(JobStepKind.Carry, Good: good));
    }

    /// <summary>
    /// The carried unit into the building's input stock; nothing carried: nothing.
    /// </summary>
    public Job Deliver() => Add(new JobStep(JobStepKind.Deliver));

    /// <summary>
    /// The carried unit used up: gone from the worker's hands and from the game, into no stock (a bucket of water emptied
    /// into the work); nothing carried: nothing.
    /// </summary>
    public Job Consume() => Add(new JobStep(JobStepKind.Consume));

    /// <summary>
    /// A unit of <paramref name="good"/> taken from the building's input stock and requested again at once, as a production
    /// cycle takes its recipe (<c>StartProductionCycle</c> S 005657c0) and a catapult its stone; the stock holding none: the
    /// step cannot be done. The carriers bring the good because the building's recipe names it
    /// (<see cref="ProductionSection.Inputs"/>), not because of the step.
    /// </summary>
    public Job Take(RegistryEntry good)
    {
        ArgumentNullException.ThrowIfNull(good);
        return Add(new JobStep(JobStepKind.Take, Good: good));
    }

    /// <summary>
    /// The units of <paramref name="product"/> into the building's output stock; a product without a good: no step.
    /// </summary>
    public Job Produce(GoodAmount product) =>
        product.Good?.Entry is { } good ? Produce(good, product.Amount) : this;

    /// <summary>
    /// <paramref name="amount"/> units of <paramref name="good"/> into the building's output stock.
    /// </summary>
    public Job Produce(RegistryEntry good, int amount)
    {
        ArgumentNullException.ThrowIfNull(good);
        return Add(new JobStep(JobStepKind.Produce, Good: good, Amount: amount));
    }

    /// <summary>
    /// A wait of <paramref name="ticks"/> ticks where the worker stands, in state 0x23.
    /// </summary>
    public Job Rest(int ticks) => Add(new JobStep(JobStepKind.Rest, Ticks: ticks));

    /// <summary>
    /// A step of a mod's kind (<see cref="IJobStepKind"/>) with <paramref name="parameters"/> (what a step list's element
    /// gives it); a behaviour gets the kind of a name from the match's named implementations (<c>World.Named</c>, registry
    /// <see cref="JobStepKinds.Registry"/>).
    /// </summary>
    public Job Do(IJobStepKind kind, SlotUse? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return Add(new JobStep(JobStepKind.Custom, Custom: kind, Parameters: parameters));
    }

    /// <summary>
    /// The steps added from here on are a new branch, which runs when a step of the branch before it cannot be done.
    /// </summary>
    public Job Otherwise()
    {
        branches.Add(new());
        return this;
    }
}

/// <summary>
/// A worker's running job (<see cref="Worker.StepJob"/>): the behaviour's name, the planned <see cref="Job"/>, where it is (the
/// branch, the step, the step's phase and timer), the cycle's done and current cost, and the found targets. Saved and
/// checksummed by <see cref="VillageRemakeStateSystem"/> while a worker has one.
/// </summary>
[ModApi]
public sealed class JobState
{
    readonly MapPos[] targets;

    public JobState(string behaviour, Job job)
    {
        Behaviour = behaviour;
        Job = job;
        targets = Enumerable.Repeat(MapPos.None, job.TargetCount).ToArray();
    }

    /// <summary>
    /// The registered name of the behaviour that planned the job.
    /// </summary>
    public string Behaviour { get; }

    public Job Job { get; }

    /// <summary>
    /// The branch the job runs (<see cref="Job.Branches"/>): 0 for its steps, then one per <see cref="Job.Otherwise"/>.
    /// </summary>
    public int Branch { get; internal set; }

    /// <summary>
    /// The job runs a branch after its first (<see cref="Job.Otherwise"/>).
    /// </summary>
    public bool InOtherwise => Branch > 0;

    /// <summary>
    /// The index of the current step in its branch.
    /// </summary>
    public int Step { get; internal set; }

    /// <summary>
    /// 0 before the step begins; then the step's phase (a walk's leave, walk or way home; an act's or rest's timer; what a mod's
    /// step kind sets, <see cref="IJobStepKind"/>). Saved with the job.
    /// </summary>
    public int Phase { get; set; }

    /// <summary>
    /// The ticks an act or a rest has left (a mod's step kind's counter). Saved with the job.
    /// </summary>
    public int Timer { get; set; }

    /// <summary>
    /// The cost of the finished steps (ticks of acts, cells of walks).
    /// </summary>
    public int Done { get; internal set; }

    /// <summary>
    /// The cost of the current step as it began (the building's progress counts it done less <see cref="Timer"/>). Saved with
    /// the job.
    /// </summary>
    public int Cost { get; set; }

    /// <summary>
    /// The found targets by slot, <see cref="MapPos.None"/> before their find.
    /// </summary>
    public IReadOnlyList<MapPos> Targets => targets;

    public void SetTarget(int slot, MapPos cell) => targets[slot] = cell;
}
