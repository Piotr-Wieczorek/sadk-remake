namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>NMovie::ProduceGood</c> (<c>Start</c> S 00777460, <c>Update</c> S 00777430; settlers-jobs.md §3.5.5): <c>Start</c>
/// starts the production cycle and the action timer kind 4 for the production duration; when it runs out the production
/// is finished and so is the movie. A duration <c>P</c> started in tick <c>t0</c> runs out in <c>t0 + ceil(P)</c>.
/// </summary>
public sealed class ProduceGood(SettlerCore owner, IWorkplaceWorld workplace) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        workplace.StartProductionCycle(Owner);
        Owner.Timer.Start(ActionKinds.Work, workplace.ProductionDuration(Owner));
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (!Owner.Timer.RanOut) return false;
        workplace.OnProductionFinished(Owner);
        return true;
    }
}

/// <summary>
/// <c>NMovie::Rest</c> (<c>Start</c> S 0077b6d0, <c>Update</c> S 0077b630; settlers-jobs.md §3.5.4): <c>Start</c> sets
/// the counter to <c>trunc(restTime · effective[13])</c>; <c>Update</c> decrements first and finishes when the counter is
/// below 1, so a rest of <c>R</c> started in tick <c>t</c> ends in <c>t + R</c> (and a counter of 0, as the constructor
/// leaves it, ends at the first update).
/// </summary>
public sealed partial class Rest(SettlerCore owner, IWorkplaceWorld workplace) : Movie(owner)
{
    /// <summary>
    /// <c>+0x08</c>: ticks left; 0 after construction (S 0077b600).
    /// </summary>
    public int TicksLeft { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        TicksLeft = workplace.RestTicks(Owner);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        TicksLeft--;
        return TicksLeft < 1;
    }
}

/// <summary>
/// <c>NMovie::BringGoodOut</c> (<c>Start</c> S 0077c3b0, <c>Update</c> S 0077c510; settlers-jobs.md §3.5.5), the
/// workshop's delivery: <c>PickupProduct</c> (0x12) → <c>WaitForFreeFlag</c> (0x10) → <c>LeaveBuilding</c> (8) →
/// <c>PutDownPackage</c> (0x11, restarted while a package is still held) → <c>EnterBuilding</c> (3). Back inside: when the
/// depot still holds a ware the movie starts itself again in that update; else finished.
/// <para>
/// One workshop cycle (working mode 6, entrance on the anchor, flat ground, a free flag, handling times 3.3): the
/// production runs out at <c>t0 + P</c> and this movie starts; the package exists at +4, the pick-up ends at +8, the flag
/// admits it at +9 and the one-cell walk to the flag starts (building-to-flag step, no random draw); the walk ends at +27,
/// <c>Drop</c> starts at +28, hands over at +32, ends at +36; the walk back ends at +54, when the movie finishes and
/// <c>Rest</c> starts: <c>P + 54 + R</c> per cycle.
/// </para>
/// </summary>
public sealed partial class BringGoodOut : MoviePackage
{
    readonly ICarryWorld carry;
    readonly IWorkplaceWorld workplace;

    /// <summary>
    /// The package with its sub-movies (<c>BringGoodOut::ctor</c> S 0077c270); <paramref name="leaveBuilding"/> is the package's
    /// own <c>LeaveBuilding</c> (+0x0c, constructed for the worker with its idle-position branch, as the settler's own and each
    /// gatherer movie's), not the settler's.
    /// </summary>
    public BringGoodOut(SettlerCore owner, ICarryWorld carry, IBuildingWorld buildings, IWorkplaceWorld workplace,
        HandlingTimes times, LeaveBuilding leaveBuilding) : base(owner)
    {
        this.carry = carry;
        this.workplace = workplace;
        PickupProduct = new PickupProduct(owner, carry, workplace, times);
        WaitForFreeFlag = new WaitForFreeFlag(owner, carry, workplace);
        LeaveBuilding = leaveBuilding;
        PutDownPackage = new PutDownPackage(owner, carry, times);
        EnterBuilding = new EnterBuilding(owner, buildings);
    }

    /// <summary>
    /// <c>+0x4c</c>.
    /// </summary>
    public PickupProduct PickupProduct { get; }

    /// <summary>
    /// <c>+0x2c</c>.
    /// </summary>
    public WaitForFreeFlag WaitForFreeFlag { get; }

    /// <summary>
    /// <c>+0x0c</c>: the package's own leave, apart from the settler's (<see cref="Settler.LeaveBuilding"/>): it stays at step 0
    /// until the first delivery and keeps the step of the last one.
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// <c>+0x34</c>.
    /// </summary>
    public PutDownPackage PutDownPackage { get; }

    /// <summary>
    /// <c>+0x64</c>.
    /// </summary>
    public EnterBuilding EnterBuilding { get; }

    /// <inheritdoc/>
    public override bool Start() => StartStep(PickupProduct, MovieSteps.PickUpProduct);

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.EnterBuilding:
                if (EnterBuilding.Update())
                {
                    if (!workplace.DepotHasAnyWare(Owner)) return true;
                    Start();
                    return false;
                }
                break;
            case 6: // exists in the code, never entered
                return true;
            case MovieSteps.LeaveBuilding:
                if (LeaveBuilding.Update())
                {
                    StartStep(PutDownPackage, MovieSteps.PutDown);
                    return false;
                }
                break;
            case MovieSteps.WaitForFreeFlag:
                if (WaitForFreeFlag.Update())
                {
                    StartStep(LeaveBuilding, MovieSteps.LeaveBuilding);
                    return false;
                }
                break;
            case MovieSteps.PutDown:
                if (PutDownPackage.Update())
                {
                    if (!carry.HoldsPackage(Owner))
                    {
                        StartStep(EnterBuilding, MovieSteps.EnterBuilding);
                        return false;
                    }
                    StartStep(PutDownPackage, MovieSteps.PutDown);
                }
                break;
            case MovieSteps.PickUpProduct:
                if (PickupProduct.Update())
                {
                    StartStep(WaitForFreeFlag, MovieSteps.WaitForFreeFlag);
                    return false;
                }
                break;
        }
        return false;
    }
}
