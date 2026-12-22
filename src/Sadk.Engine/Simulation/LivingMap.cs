using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A deposit became visible (sim-boundary.md §5.1, state group; the original's "deposit shown", callback slot +0x48): raised
/// when its growth is set from its type's start size (sowing, <c>Deposit::ResetAmountFromProperty</c> S 00542da0), when it is
/// made full (<c>SetAmountFull</c> S 00542dc0: a full deposit, the next harvest stage) and at load for a growth ≥ 0
/// (<c>Deposit::PostLoad</c> S 00542f00). It is the deposit's <see cref="EntityAdded"/>: a deposit planted but not yet sown
/// (growth −1) is not announced. The same id may be shown again (a field sown anew): the growth restarts at
/// <see cref="Growth"/>.
/// </summary>
/// <param name="Id">the deposit</param>
/// <param name="Type">its type</param>
/// <param name="Cell">its cell</param>
/// <param name="FinePos">the vertex it is drawn at</param>
/// <param name="Reason">why it appeared</param>
/// <param name="Growth">its growth at the event, 1 for a full deposit (<see cref="IGrowthView.Growth"/>)</param>
[ModApi]
public sealed record DepositShown(EntityId Id, RegistryEntry? Type, MapPos Cell, FinePos FinePos, AddReason Reason, float Growth)
    : EntityAdded(Id, EntityKind.Deposit, Type, -1, Cell, FinePos, Reason);

/// <summary>
/// A deposit began to disappear (sim-boundary.md §5.1; the original's "deposit disappearing", callback slot +0x50, raised by
/// <c>Deposit::MarkDepleted</c> S 00542de0 for a growth ≥ 0): its removal counter starts; the deposit goes 19 resource updates
/// later with an <see cref="EntityRemoved"/>. The presentation fades it by <see cref="IGrowthView.DepletedTicks"/>.
/// </summary>
/// <param name="Id">the deposit</param>
/// <param name="DepletedTicks">the removal counter at the event: 1</param>
[ModApi]
public sealed record DepositDepleted(EntityId Id, int DepletedTicks) : SimEvent;

/// <summary>
/// A spawn point fired (sim-boundary.md §5.1, one-shot group; the original's callback slot +0xdc,
/// <c>NotifySpawnTriggered</c>): an animal spawn point made an animal, or a resource spawn point added its ground resource.
/// The presentation plays the point's particle effect.
/// </summary>
/// <param name="Id">the spawn point</param>
[ModApi]
public sealed record SpawnTriggered(EntityId Id) : SimEvent;

/// <summary>
/// The growth of a deposit (sim-boundary.md §6.2: state the scene samples per tick without movement): what a tree's or a
/// field's model scale and a disappearing deposit's fade follow.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(DepositShown), typeof(DepositGrowthChanged))]
public interface IGrowthView
{
    /// <summary>
    /// The growth, float32: −1 planted but not sown, the type's start size after sowing, 1 or more grown and harvestable.
    /// </summary>
    float Growth { get; }

    /// <summary>
    /// The removal counter: 0 while alive, 1..20 while the deposit disappears.
    /// </summary>
    int DepletedTicks { get; }
}

/// <summary>
/// A deposit's growth or removal counter left the course last announced (docs/remake/sim-boundary.md §4.4, §5.1): the values
/// the scene scales a growing tree or field by and sinks a disappearing deposit by, which change with every tick while they
/// change at all. So the event states the values at the end of the tick and what each tick adds from then on; a consumer
/// that follows a deposit adds <paramref name="GrowthPerTick"/> to the growth (float32, <c>step + growth</c>) and
/// <paramref name="DepletedPerTick"/> to the counter once for every tick record after this one, until the next event for the
/// deposit. A deposit shown (<see cref="DepositShown"/>) starts at its event's growth, the counter 0 and nothing added per
/// tick. Emitted after the tick's systems (and at the end of the world's build, and after the commands of a gap between two
/// ticks) for every shown deposit whose values differ from that course: when it starts or stops growing, when its removal
/// starts, and whenever a rule moves it otherwise. It reaches the tick record's consumers, not the in-tick handlers
/// (<see cref="World.On{T}"/>).
/// </summary>
/// <param name="Deposit">the deposit</param>
/// <param name="Growth"><see cref="IGrowthView.Growth"/> at the end of the tick</param>
/// <param name="GrowthPerTick">what every later tick adds to the growth, 0 while it stands</param>
/// <param name="DepletedTicks"><see cref="IGrowthView.DepletedTicks"/> at the end of the tick</param>
/// <param name="DepletedPerTick">what every later tick adds to the removal counter, 0 while it stands</param>
[ModApi(Since = "0.3")]
public sealed record DepositGrowthChanged(EntityId Deposit, float Growth, float GrowthPerTick, int DepletedTicks, int DepletedPerTick) : SimEvent;

/// <summary>
/// An entity that moves on the map: its motion sample of the last tick (sim-boundary.md §6.2).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(MotionSample))]
public interface IMotionView
{
    MotionSample Motion { get; }
}

/// <summary>
/// A deposit was harvested (docs/remake/mod-api.md M5, api-27; <c>NResources::System::HarvestDepositAt</c> S 00540c40): a type
/// with a next stage was removed and the stage added full in its place (<see cref="Next"/>), a type without one began to
/// disappear (its <see cref="DepositDepleted"/> came first). Emitted after the harvest's changes. Made while wanted
/// (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Deposit">the harvested deposit</param>
/// <param name="Type">its type</param>
/// <param name="Cell">its cell</param>
/// <param name="Next">the next stage added at the cell; none for a type without one</param>
/// <param name="By">the building whose worker harvested it (the gatherers' work); none where the caller named none</param>
[ModApi(Since = "0.4")]
public sealed record DepositHarvested(EntityId Deposit, RegistryEntry? Type, MapPos Cell, EntityId Next, EntityId By) : SimEvent;

/// <summary>
/// A deposit was sown (docs/remake/mod-api.md M5, api-27; the sowing of <c>NMovie::Working::Update</c> S 0077ebf0, working modes 0
/// and 2): the cell's underground pattern drawn from the type's, the growth started at the type's start size (its
/// <see cref="DepositShown"/> came first). Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Deposit">the deposit</param>
/// <param name="Type">its type</param>
/// <param name="Cell">its cell</param>
/// <param name="By">the building whose worker sowed it (the forester, the farmer); none where the caller named none</param>
[ModApi(Since = "0.4")]
public sealed record DepositSown(EntityId Deposit, RegistryEntry? Type, MapPos Cell, EntityId By) : SimEvent;
