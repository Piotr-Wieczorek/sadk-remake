namespace Sadk.Engine.Simulation;

/// <summary>
/// What a settler figure's render logic reads of its logic settler besides the motion (docs/remake/sim-boundary.md §6.2;
/// animation-models.md §3.10): the original's render logic reads these every logic tick (<c>CCharacter::UpdateLogic</c>
/// S 006909f0 → the figure class's <c>Update</c>); the simulation hands them over as a value that changes rarely
/// (<see cref="SettlerRenderInputsChanged"/>), so the presentation keeps them with its figure and reads nothing of the world.
/// Each field is what the view named in it answers at the end of the tick; a field that does not apply to the settler's class
/// holds its none.
/// </summary>
/// <param name="LookAt">the look-at cell (<see cref="ISettlerView.LookAt"/>, <c>Settler +0x70</c>), <see cref="MapPos.None"/>
/// for none: a standing figure faces it (<c>CharacterSettler::Update</c> S 006c7640)</param>
/// <param name="ShipRide">the ship a standing settler waits for and faces (<see cref="ISettlerWorkView.ShipRideTarget"/>,
/// <c>UpdateShipRideFacing</c> S 006c7140), null for none</param>
/// <param name="Opponent">a soldier's opponent at its fine position (<see cref="ISoldierView.Opponent"/> and its
/// <see cref="IEntityView.FinePos"/>; <c>CharacterSoldier::Update</c> S 006c7f80, <c>FaceEntity</c> S 006c7b10), null for none
/// or another class</param>
/// <param name="Site">what a builder faces while it hammers (<see cref="ISettlerWorkView.SiteTarget"/>,
/// <c>CharacterConstructor::Update</c> S 006c8480), null for none or another class</param>
/// <param name="Work">what a working worker faces (<see cref="ISettlerWorkView.WorkTarget"/>, <c>CharacterWorker::Update</c>
/// S 006c8ab0), null for none or another class</param>
/// <param name="WorkDeposit">the deposit whose map object a worker of a mining workplace works at
/// (<see cref="ISettlerWorkView.WorkDeposit"/>, <c>FindWorkObject</c> S 006c8650), none for none</param>
/// <param name="WorksAtDeposit">the worker's workplace's work behaviour works at the drawn object of its deposit
/// (<see cref="WorkBehaviourTraits.WorksAtDeposit"/>, working mode 1), false for none</param>
/// <param name="WorkAnimSpeed">the speed factor of the workplace's work animation while the worker is not away from it
/// (<see cref="ISettlerWorkView.WorkAnimSpeed"/>), null for none</param>
/// <param name="CarrierStreet">the street a carrier's movement refers to (<see cref="ISettlerWorkView.CarrierStreet"/>,
/// <c>CharacterCarrier::Update</c> S 006c9250 looks its boat up by it), none for none</param>
/// <param name="SpeedRaised">the settler walks faster than the base speed (<see cref="ISettlerWorkView.SpeedRaised"/>, the
/// <c>SettlerSpeed</c> effect of <c>CharacterMovement::UpdateLogic</c> S 006c4f40)</param>
/// <param name="PresentInBuilding">a soldier is present in its building (<see cref="ISoldierView.PresentInBuilding"/>;
/// <c>CharacterSoldier::UpdateAttachedItem</c> S 006c7b50), false for another class</param>
[ModApi]
public readonly record struct SettlerRenderInputs(
    MapPos LookAt,
    FinePos? ShipRide,
    FinePos? Opponent,
    FinePos? Site,
    FinePos? Work,
    EntityId WorkDeposit,
    bool WorksAtDeposit,
    float? WorkAnimSpeed,
    EntityId CarrierStreet,
    bool SpeedRaised,
    bool PresentInBuilding)
{
    /// <summary>
    /// Nothing to read: what a settler has before its first <see cref="SettlerRenderInputsChanged"/>, and what the presentation
    /// assumes for a new figure.
    /// </summary>
    public static SettlerRenderInputs None { get; } =
        new(MapPos.None, null, null, null, null, EntityId.None, false, null, EntityId.None, false, false);
}

/// <summary>
/// A settler's render inputs changed (docs/remake/sim-boundary.md §5.1, §6.2): emitted after the tick's systems, with the
/// motion samples, for every settler whose <see cref="SettlerRenderInputs"/> differ from those it last announced (a new
/// settler's from <see cref="SettlerRenderInputs.None"/>), and in a loaded settler's announcement. It reaches the tick record's
/// consumers (the presentation, <c>MatchContext.Events</c>), not the in-tick handlers (<see cref="World.On{T}"/>): it states what
/// the tick left, it is no moment of the game.
/// </summary>
/// <param name="Settler">the settler</param>
/// <param name="Inputs">its inputs at the end of the tick</param>
[ModApi]
public sealed record SettlerRenderInputsChanged(EntityId Settler, SettlerRenderInputs Inputs) : SimEvent;
