using Core.Game.Military;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// What the figure's render logic reads of the settler's class (<see cref="ISettlerWorkView"/>, <see cref="SettlerRenderInputs"/>;
/// animation-models.md §3.10), as members every class answers: the base answers none, the worker its workplace's work target,
/// deposit, behaviour trait and animation speed, the constructor its site, the carrier its street, the soldier its opponent and
/// its presence in its building. A class of a mod (derived from <see cref="NamedSettler"/> or from one of the base classes)
/// overrides what its figure faces or follows; where a source of such an answer is written, it calls
/// <see cref="MarkRenderInputs"/>, and an answer that follows something moving on its own says so in
/// <see cref="RenderInputsFollowMovement"/>. Reads only: no state written, no random draw, no id taken.
/// </para>
/// </remarks>
public abstract partial class Settler
{
    /// <summary>
    /// What the settler faces while it works (<see cref="ISettlerWorkView.WorkTarget"/>, <see cref="SettlerRenderInputs.Work"/>):
    /// a worker's work target (<c>CharacterWorker::Update</c> S 006c8ab0), null for none; the base answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual FinePos? WorkTarget => null;

    /// <summary>
    /// The deposit whose map object the settler works at (<see cref="ISettlerWorkView.WorkDeposit"/>,
    /// <see cref="SettlerRenderInputs.WorkDeposit"/>, <c>FindWorkObject</c> S 006c8650), none for none; the base answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual EntityId WorkDeposit => EntityId.None;

    /// <summary>
    /// The settler's work behaviour works at the drawn object of its deposit (<see cref="SettlerRenderInputs.WorksAtDeposit"/>,
    /// <see cref="WorkBehaviourTraits.WorksAtDeposit"/>, working mode 1); the base answers false.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual bool WorksAtDeposit => false;

    /// <summary>
    /// The speed factor of the settler's work animation (<see cref="ISettlerWorkView.WorkAnimSpeed"/>,
    /// <see cref="SettlerRenderInputs.WorkAnimSpeed"/>), null for none; the base answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual float? WorkAnimSpeed => null;

    /// <summary>
    /// What the settler faces while it builds (<see cref="ISettlerWorkView.SiteTarget"/>, <see cref="SettlerRenderInputs.Site"/>,
    /// <c>CharacterConstructor::Update</c> S 006c8480), null for none; the base answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual FinePos? SiteTarget => null;

    /// <summary>
    /// The street the settler's movement refers to for its boat (<see cref="ISettlerWorkView.CarrierStreet"/>,
    /// <see cref="SettlerRenderInputs.CarrierStreet"/>, <c>CharacterCarrier::Update</c> S 006c9250), none for none; the base
    /// answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual EntityId CarrierStreet => EntityId.None;

    /// <summary>
    /// The fine position of the opponent the settler fights (<see cref="SettlerRenderInputs.Opponent"/>,
    /// <c>CharacterSoldier::Update</c> S 006c7f80, <c>FaceEntity</c> S 006c7b10), null for none; the base answers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual FinePos? OpponentPosition => null;

    /// <summary>
    /// The settler is present in its building (<see cref="SettlerRenderInputs.PresentInBuilding"/>,
    /// <see cref="ISoldierView.PresentInBuilding"/>, <c>CharacterSoldier::UpdateAttachedItem</c> S 006c7b50); the base answers
    /// false.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual bool PresentInBuilding => false;

    /// <summary>
    /// Whether one of the answers above follows something no write to the settler marks, so its render inputs are compared
    /// after every tick: the base, the ship the settler waits for or rides (the ship sails); the worker, its work animation's
    /// speed while it works at its workplace and a work target that moves (<see cref="Work.IWorkBehaviour.WorkTargetMoves"/>);
    /// the constructor, a ship it builds; the soldier, its opponent (it walks). A class that overrides it keeps the base's
    /// (<c>base.RenderInputsFollowMovement ||</c>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual bool RenderInputsFollowMovement => Movement.Ship >= 0;

    /// <summary>
    /// A source of one of the settler's answers above changed (a member of a mod's class that its <see cref="WorkTarget"/> reads):
    /// its render inputs are compared after the tick (<see cref="World.CheckRenderInputMarks"/> finds a change without the mark).
    /// Only bookkeeping.
    /// </summary>
    [ModApi(Since = "0.4")]
    protected void MarkRenderInputs() => DrawnStateChanged();
}

public partial class Worker
{
    /// <summary>
    /// The work behaviour's target at the workplace (<c>UpdateWorkplaceWork</c> S 006c88c0, <see cref="Work.IWorkBehaviour.WorkTarget"/>:
    /// the mining work object at the deposit's fine position, the others at their cell's centre), null without a workplace.
    /// </summary>
    public override FinePos? WorkTarget => System.WorkTargetOf(this);

    /// <summary>
    /// The workplace's linked deposit when its work behaviour works at the deposit, none else.
    /// </summary>
    public override EntityId WorkDeposit => System.WorkDepositOf(this);

    /// <summary>
    /// The workplace's work behaviour works at the drawn object of its deposit; false without a workplace.
    /// </summary>
    public override bool WorksAtDeposit => System.WorksAtDepositOf(this);

    /// <summary>
    /// The workplace's work animation speed factor while the worker is not away from it, null else.
    /// </summary>
    public override float? WorkAnimSpeed => System.WorkAnimSpeedOf(this);

    /// <summary>
    /// The base's, and while the worker works at its workplace (the production cycle's duration, which a mod's cycle may compute
    /// from anything) or its work target moves (a hunted animal).
    /// </summary>
    public override bool RenderInputsFollowMovement => base.RenderInputsFollowMovement || System.WorkFollowsMovement(this);
}

public partial class Constructor
{
    /// <summary>
    /// The ship it builds at the ship's cell, else the site's entrance cell; null without a site.
    /// </summary>
    public override FinePos? SiteTarget => System.SiteTargetOf(this);

    /// <summary>
    /// The base's, and while it builds a ship.
    /// </summary>
    public override bool RenderInputsFollowMovement => base.RenderInputsFollowMovement || ConstructionShip.IsValid;
}

public partial class Carrier
{
    /// <summary>
    /// <c>Carrier::GetStreetCached</c> S 0065a6c0: the street path's reference while its id is valid, in any path mode.
    /// </summary>
    public override EntityId CarrierStreet => SettlerSystem.CarrierStreetOf(this);
}

public partial class Soldier
{
    /// <summary>
    /// The opponent at its fine position while the reference is valid (<c>CharacterSoldier::Update</c> S 006c7f80).
    /// </summary>
    public override FinePos? OpponentPosition => System.OpponentPositionOf(this);

    /// <summary>
    /// <c>Soldier::IsPresentInBuilding(ignoreFight = true)</c> S 00658f90.
    /// </summary>
    public override bool PresentInBuilding => Military?.Garrisons.IsPresentInBuilding(this, true) ?? false;

    /// <summary>
    /// The base's, and while it has an opponent (it walks).
    /// </summary>
    public override bool RenderInputsFollowMovement => base.RenderInputsFollowMovement || FightState.Opponent.IsValid;
}
