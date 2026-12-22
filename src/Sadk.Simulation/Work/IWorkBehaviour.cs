using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// What a building's worker does (docs/remake/mods.md §14.1): a work behaviour, registered by name
/// (<see cref="WorkBehaviourAttribute"/>) and named by the building type (<see cref="ProductionSection.Behaviour"/>, else the
/// base behaviour of its working mode, <see cref="WorkBehaviourNames.Of"/>). It is core.game's contract, not the engine's:
/// its members drive core.game's <see cref="Worker"/> at its <see cref="Building"/>.
/// <para>
/// The members are the decision points the original's worker passes through (<c>Worker::Update</c> S 0065d7f0,
/// <c>Worker::ChooseNextWork</c> S 0065d660, the work animation <c>NMovie::Working</c> S 0077eda0 / S 0077ebf0, the progress
/// <c>Worker::GetWorkProgress</c> S 0065ce80) and the properties the rest of the simulation and the presentation ask of the
/// type's mode. The worker's own states (rest, idling outside, the way home, bringing a good out) stay the village's: a
/// behaviour is asked only where the original branches on the working mode. Implement it through <see cref="WorkBehaviour"/>,
/// whose members answer as a building without a job of its own does.
/// </para>
/// <para>
/// One object serves every match of the mod set (<see cref="SlotImplementationAttribute"/>): a behaviour keeps no state of a match; what a
/// job needs to remember lives on the worker and the building. In compatibility mode the base behaviours run the original's
/// code in its order, with its random draws; a mod that adds or replaces a behaviour makes the match remake-only (§9.4), and
/// the match records it (<see cref="NamedImplementations.Record"/>).
/// </para>
/// <para>
/// A behaviour that reads its use's parameters or children checks them when the mod set loads
/// (<see cref="ISlotUseCheck.CheckParameters"/>, run by <see cref="SlotUses.Check"/> for every type that names it),
/// so that a malformed definition is a load error and the tick reads the use without failing.
/// </para>
/// </summary>
[ModApi]
[Slot(WorkBehaviourNames.Registry, Pieces = true)]
public interface IWorkBehaviour : ISlotUseCheck
{
    /// <summary>
    /// Step 3 of <c>ChooseNextWork</c> S 0065d660, after a depot ware went out and with production on: start the next work.
    /// False when nothing started: the worker rests or idles outside (<see cref="Settlers.VillageWorkerJobs.RestOrIdleOutside"/>).
    /// </summary>
    bool Start(in WorkContext job);

    /// <summary>
    /// <c>Worker::Update</c> S 0065d7f0 before the worker's own states: the job's states (the gatherers' and the scholar's
    /// walks). True when the state was the job's and was handled.
    /// </summary>
    bool UpdateJob(in WorkContext job);

    /// <summary>
    /// <c>Worker::Update</c> in state 0x1d (<see cref="SettlerStates.Work"/>) when <see cref="UpdateJob"/> did not handle it.
    /// </summary>
    void UpdateWork(in WorkContext job);

    /// <summary>
    /// <c>Worker::Update</c> in state 0x1e (<see cref="SettlerStates.SecondWork"/>) when <see cref="UpdateJob"/> did not handle it.
    /// </summary>
    void UpdateSecondWork(in WorkContext job);

    /// <summary>
    /// <c>Worker::Update</c> in state 0x24 (<see cref="SettlerStates.ReleaseProduct"/>): release what the work made.
    /// </summary>
    void Release(in WorkContext job);

    /// <summary>
    /// <c>Worker::Update</c> in state <see cref="SettlerStates.BringGoodOut"/> when the movie finished: what comes next.
    /// </summary>
    void BringOutFinished(in WorkContext job);

    /// <summary>
    /// The action timer kind of the work animation (<c>NMovie::Working::Start</c> S 0077eda0); <paramref name="grown"/>: the
    /// workplace's linked deposit is grown and not being removed.
    /// </summary>
    int WorkActionKind(in WorkContext job, bool grown);

    /// <summary>
    /// The work animation ran out (<c>NMovie::Working::Update</c> S 0077ebf0): its result on the map.
    /// </summary>
    void FinishWorking(in WorkContext job);

    /// <summary>
    /// The good the worker picks up when the depot has no ware (<c>PickupProduct::Start</c> S 00777f80):
    /// <paramref name="product"/>, the id of product slot 0 (−1 for none), or another.
    /// </summary>
    int ProductGood(in WorkContext job, int product);

    /// <summary>
    /// The progress 0..1 of the work the production box's product fans show (<c>Worker::GetWorkProgress</c> S 0065ce80). A
    /// presentation read: it changes nothing (it does not create the worker's movies).
    /// </summary>
    float Progress(in WorkContext job);

    /// <summary>
    /// What the working worker faces (<see cref="ISettlerWorkView.WorkTarget"/>), null for nothing.
    /// </summary>
    FinePos? WorkTarget(in WorkContext job);

    /// <summary>
    /// Whether <see cref="WorkTarget"/> can change without a write to the worker or to its workplace's links (its deposit, field
    /// or animal): a hunted animal walks. The presentation's announcement then compares the worker's render inputs after every
    /// tick (docs/remake/sim-boundary.md §4.4); false lets it compare them only when the worker or its workplace changed. True
    /// unless the behaviour says otherwise, so a target that follows anything is announced where it changed.
    /// </summary>
    bool WorkTargetMoves(in WorkContext job) => true;

    /// <summary>
    /// The type's production time is multiplied by the owner's production-speed factor (<c>GetProductionDuration</c>
    /// S 00565ed0: working modes 6 and 10).
    /// </summary>
    bool ScalesWithProductionSpeed { get; }

    /// <summary>
    /// A building of <paramref name="type"/> is a mine (<c>size == 8 &amp;&amp; workingMode == 6</c>): it eats, links a
    /// resource cell and has the mine's info box.
    /// </summary>
    bool IsMine(BuildingDef type);

    /// <summary>
    /// The production cannot start with more than 19 animals in the anchor's block (<c>CanStartProduction</c> S 00565bd0, working
    /// mode 10), unless fewer than 5 of them are of the bred type (core.game's fallback,
    /// <see cref="Core.Game.Entities.ResourceSystem.BreedingAllowedAt"/>).
    /// </summary>
    bool LimitsAnimalsInBlock { get; }

    /// <summary>
    /// The building links the nearest free deposit of its product's mining good (<c>Building::UpdateDepositSearch</c>
    /// S 0055bfb0, working modes 1 and 2).
    /// </summary>
    bool LinksDeposit { get; }

    /// <summary>
    /// The building links the nearest huntable animal (<c>Building::UpdateHuntTargetSearch</c> S 0055c050, working mode 7).
    /// </summary>
    bool HuntsAnimal { get; }

    /// <summary>
    /// A worker putting the product down on the flag makes the extra units of product slot 0 there (<c>PutDownPackage</c>
    /// S 0077a8e0, working modes 1, 2, 3 and 7).
    /// </summary>
    bool PutsDownExtraUnits { get; }

    /// <summary>
    /// A sacrifice building (working mode 9): it has the sacrifice part (<c>VillageSacrifice</c>) in its update, its save and
    /// its checksum, and the sacrifice info box.
    /// </summary>
    bool IsSacrifice { get; }

    /// <summary>
    /// A worker spawned into the building starts in state 0x1d (<c>Worker::SetInitialStateInBuilding</c> S 0065c710, working
    /// mode 8), not resting.
    /// </summary>
    bool StartsInWork { get; }

    /// <summary>
    /// The worker works at the drawn object of the workplace's linked deposit (<see cref="ISettlerWorkView.WorkDeposit"/>,
    /// <c>CharacterWorker::Update</c> S 006c8ab0 job kind 1, working mode 1).
    /// </summary>
    bool WorksAtDeposit { get; }

    /// <summary>
    /// A scholar's building (working mode 11), with the scholar's info box.
    /// </summary>
    bool IsScholar { get; }
}

/// <summary>
/// The worker a behaviour decides for, at its workplace, in its village.
/// </summary>
[ModApi]
public readonly record struct WorkContext(VillageSystem Village, Worker Worker, Building Building);

/// <summary>
/// Registers a work behaviour (<see cref="IWorkBehaviour"/>) under its name; a later mod's class under the same name replaces
/// the earlier one (<see cref="NamedImplementations"/>).
/// <code><![CDATA[
/// [SlotImplementation("salzfeld.saltWork")]
/// public sealed class SaltWork : WorkBehaviour { ... }
/// ]]></code>
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class WorkBehaviourAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The layer base of a work behaviour (mod-surface.md E5): a class over the behaviour registered under the same name before
/// it (core.game's <c>work.mining</c>, a mod's), every member asking it (<see cref="Layer{TContract}.Below"/>), so a mod that
/// wraps a behaviour overrides only what it changes and calls <c>base</c> for the rest; one that replaces a behaviour derives
/// from the base game's class instead (<see cref="MiningWork"/> …, unsealed, their steps protected). A layer holds no state of
/// a match.
/// <code><![CDATA[
/// [SlotImplementation(WorkBehaviourNames.Mining)]              // every woodcutter and stone pit
/// public sealed class TiredMiners(IWorkBehaviour below) : WorkBehaviourLayer(below)
/// {
///     public override bool Start(in WorkContext job) => job.Village.World.Tick % 2 == 0 && base.Start(job);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public abstract class WorkBehaviourLayer(IWorkBehaviour below) : Layer<IWorkBehaviour>(below), IWorkBehaviour
{
    /// <inheritdoc/>
    public virtual IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Below.CheckParameters(use, registry);

    /// <inheritdoc/>
    public virtual bool Start(in WorkContext job) => Below.Start(job);

    /// <inheritdoc/>
    public virtual bool UpdateJob(in WorkContext job) => Below.UpdateJob(job);

    /// <inheritdoc/>
    public virtual void UpdateWork(in WorkContext job) => Below.UpdateWork(job);

    /// <inheritdoc/>
    public virtual void UpdateSecondWork(in WorkContext job) => Below.UpdateSecondWork(job);

    /// <inheritdoc/>
    public virtual void Release(in WorkContext job) => Below.Release(job);

    /// <inheritdoc/>
    public virtual void BringOutFinished(in WorkContext job) => Below.BringOutFinished(job);

    /// <inheritdoc/>
    public virtual int WorkActionKind(in WorkContext job, bool grown) => Below.WorkActionKind(job, grown);

    /// <inheritdoc/>
    public virtual void FinishWorking(in WorkContext job) => Below.FinishWorking(job);

    /// <inheritdoc/>
    public virtual int ProductGood(in WorkContext job, int product) => Below.ProductGood(job, product);

    /// <inheritdoc/>
    public virtual float Progress(in WorkContext job) => Below.Progress(job);

    /// <inheritdoc/>
    public virtual FinePos? WorkTarget(in WorkContext job) => Below.WorkTarget(job);

    /// <inheritdoc/>
    public virtual bool WorkTargetMoves(in WorkContext job) => Below.WorkTargetMoves(job);

    /// <inheritdoc/>
    public virtual bool ScalesWithProductionSpeed => Below.ScalesWithProductionSpeed;

    /// <inheritdoc/>
    public virtual bool IsMine(BuildingDef type) => Below.IsMine(type);

    /// <inheritdoc/>
    public virtual bool LimitsAnimalsInBlock => Below.LimitsAnimalsInBlock;

    /// <inheritdoc/>
    public virtual bool LinksDeposit => Below.LinksDeposit;

    /// <inheritdoc/>
    public virtual bool HuntsAnimal => Below.HuntsAnimal;

    /// <inheritdoc/>
    public virtual bool PutsDownExtraUnits => Below.PutsDownExtraUnits;

    /// <inheritdoc/>
    public virtual bool IsSacrifice => Below.IsSacrifice;

    /// <inheritdoc/>
    public virtual bool StartsInWork => Below.StartsInWork;

    /// <inheritdoc/>
    public virtual bool WorksAtDeposit => Below.WorksAtDeposit;

    /// <inheritdoc/>
    public virtual bool IsScholar => Below.IsScholar;
}

/// <summary>
/// The base class of work behaviours: every member answers as a building whose worker has no job of its own (the original's
/// <c>default</c> branches): nothing starts, no state is the job's, a release and a finished <c>BringGoodOut</c> rest
/// (<see cref="Settlers.VillageWorkerJobs.RestOrIdleOutside"/>), the work animation is kind 4 and changes nothing, the product is slot 0's,
/// the progress is 1, nothing is faced, every property is false, and every use's parameters are accepted.
/// </summary>
[ModApi]
public abstract class WorkBehaviour : IWorkBehaviour
{
    /// <inheritdoc/>
    public virtual IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    /// <inheritdoc/>
    public virtual bool Start(in WorkContext job) => false;

    /// <inheritdoc/>
    public virtual bool UpdateJob(in WorkContext job) => false;

    /// <inheritdoc/>
    public virtual void UpdateWork(in WorkContext job) { }

    /// <inheritdoc/>
    public virtual void UpdateSecondWork(in WorkContext job) { }

    /// <inheritdoc/>
    public virtual void Release(in WorkContext job) => job.Village.WorkerJobs.RestOrIdleOutside(job.Worker);

    /// <inheritdoc/>
    public virtual void BringOutFinished(in WorkContext job) => job.Village.WorkerJobs.RestOrIdleOutside(job.Worker);

    /// <inheritdoc/>
    public virtual int WorkActionKind(in WorkContext job, bool grown) => ActionKinds.Work;

    /// <inheritdoc/>
    public virtual void FinishWorking(in WorkContext job) { }

    /// <inheritdoc/>
    public virtual int ProductGood(in WorkContext job, int product) => product;

    /// <inheritdoc/>
    public virtual float Progress(in WorkContext job) => 1f;

    /// <inheritdoc/>
    public virtual FinePos? WorkTarget(in WorkContext job) => null;

    /// <inheritdoc/>
    public virtual bool WorkTargetMoves(in WorkContext job) => true;

    /// <inheritdoc/>
    public virtual bool ScalesWithProductionSpeed => false;

    /// <inheritdoc/>
    public virtual bool IsMine(BuildingDef type) => false;

    /// <inheritdoc/>
    public virtual bool LimitsAnimalsInBlock => false;

    /// <inheritdoc/>
    public virtual bool LinksDeposit => false;

    /// <inheritdoc/>
    public virtual bool HuntsAnimal => false;

    /// <inheritdoc/>
    public virtual bool PutsDownExtraUnits => false;

    /// <inheritdoc/>
    public virtual bool IsSacrifice => false;

    /// <inheritdoc/>
    public virtual bool StartsInWork => false;

    /// <inheritdoc/>
    public virtual bool WorksAtDeposit => false;

    /// <inheritdoc/>
    public virtual bool IsScholar => false;
}
