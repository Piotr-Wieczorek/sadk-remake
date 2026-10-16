namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>NMovie::Pickup</c> (<c>Start</c> S 007781e0, <c>Update</c> S 00777e00; settlers-jobs.md §3.7), two phases on the
/// action timer: phase 0 kind 2 for the drop time; when it runs out, a settler holding nothing gets a new package of
/// <see cref="GoodId"/> (when set) and one holding a linked package takes it from the flag on its cell; phase 1 kind 3 for
/// the pick-up time; finished when that runs out. With 3.3 and 3.3: 4 + 4 ticks.
/// </summary>
public sealed partial class Pickup(SettlerCore owner, ICarryWorld carry, HandlingTimes times) : Movie(owner)
{
    /// <summary>
    /// <c>+0x0c</c>: the good to create, −1 = take the linked package from the flag.
    /// </summary>
    public int GoodId { get; private set; } = -1;

    /// <summary>
    /// <c>+0x08</c>: 0 first half, 1 second half.
    /// </summary>
    public int Phase { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        StartWithGood(-1);
        return true;
    }

    /// <summary>
    /// The start of <c>PickupProduct</c> (S 00777f80): the good, timer kind 2 for the drop time, phase 0.
    /// </summary>
    public void StartWithGood(int good)
    {
        GoodId = good;
        Owner.Timer.Start(ActionKinds.HandlingFirstHalf, times.DropTime);
        Phase = 0;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (Phase == 0)
        {
            if (Owner.Timer.RanOut)
            {
                if (!carry.HoldsPackage(Owner))
                {
                    if (GoodId != -1) carry.CreateCarriedPackage(Owner, GoodId);
                }
                else carry.PickupPackageFromFlag(Owner);
                Owner.Timer.Start(ActionKinds.HandlingSecondHalf, times.PickupTime);
                Phase = 1;
            }
        }
        else if (Owner.Timer.RanOut) return true;
        return false;
    }
}

/// <summary>
/// <c>NMovie::PickupProduct</c> (vftable S 0083461c, <c>Start</c> S 00777f80): a worker picks up the good its workplace
/// gives (<see cref="IWorkplaceWorld.ChooseProductGood"/>); the <see cref="Pickup"/> phases, the first begun in
/// <c>Start</c>. The package appears when the first phase runs out.
/// </summary>
public sealed partial class PickupProduct(SettlerCore owner, ICarryWorld carry, IWorkplaceWorld workplace, HandlingTimes times) : Movie(owner)
{
    readonly Pickup pickup = new(owner, carry, times);

    /// <summary>
    /// The embedded pick-up (<c>+0x0c</c>).
    /// </summary>
    public Pickup Pickup => pickup;

    /// <inheritdoc/>
    public override bool Start()
    {
        pickup.StartWithGood(workplace.ChooseProductGood(Owner));
        return true;
    }

    /// <inheritdoc/>
    public override bool Update() => pickup.Update();
}

/// <summary>
/// <c>NMovie::Drop</c> (<c>Start</c> S 00777d10, <c>Update</c> S 00777d50; settlers-jobs.md §3.7): <c>Start</c> calls
/// <c>CarrierBeginDropAtFlag</c> and starts kind 2 for the drop time; when it runs out the package is put down on the flag
/// and kind 3 runs for the pick-up time; finished when that runs out. 4 + 4 ticks with the shipped times.
/// </summary>
public sealed partial class Drop(SettlerCore owner, ICarryWorld carry, HandlingTimes times) : Movie(owner)
{
    /// <summary>
    /// <c>+0x08</c>: 0 first half, 1 second half.
    /// </summary>
    public int Phase { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        carry.BeginDropAtFlag(Owner);
        Owner.Timer.Start(ActionKinds.HandlingFirstHalf, times.DropTime);
        Phase = 0;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (Phase == 0)
        {
            if (Owner.Timer.RanOut)
            {
                carry.PutDownCarriedPackage(Owner);
                Owner.Timer.Start(ActionKinds.HandlingSecondHalf, times.PickupTime);
                Phase = 1;
            }
        }
        else if (Phase == 1 && Owner.Timer.RanOut) return true;
        return false;
    }
}

/// <summary>
/// <c>NMovie::PutDownPackage</c> (<c>Start</c> S 0077a850 = step 0x14 only, <c>Update</c> S 0077a8e0;
/// settlers-jobs.md §3.5.5): step 0x14 — no flag of the owner on the cell, or the flag refuses the package
/// (<see cref="ICarryWorld.TryPlacePackageOnFlag"/>) → finished, still holding; else <see cref="Drop"/> (step 0x13). Step
/// 0x13, <c>Drop</c> finished → <see cref="ICarryWorld.OnPutDownFinished"/> (a worker's extra harvest goods); finished.
/// </summary>
public sealed partial class PutDownPackage(SettlerCore owner, ICarryWorld carry, HandlingTimes times) : MoviePackage(owner)
{
    readonly Drop drop = new(owner, carry, times);

    /// <summary>
    /// The embedded drop (<c>+0x0c</c>).
    /// </summary>
    public Drop Drop => drop;

    /// <inheritdoc/>
    public override bool Start()
    {
        CurrentStep = MovieSteps.WaitingAtTarget;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.Drop)
        {
            if (!drop.Update()) return false;
            carry.OnPutDownFinished(Owner);
            return true;
        }
        if (CurrentStep == MovieSteps.WaitingAtTarget)
        {
            long flag = carry.OwnFlagAt(Owner, Owner.Movement.Cell);
            if (flag < 0) return true;
            if (!carry.TryPlacePackageOnFlag(Owner, flag)) return true;
            StartStep(drop, MovieSteps.Drop);
        }
        return false;
    }
}

/// <summary>
/// <c>NMovie::WaitForFreeFlag</c> (vftable S 0083459c): <c>Start</c> is the constant true (S 005e4e90); <c>Update</c>
/// (S 00777be0) is the flag test of the workplace's flag, made on every tick of the wait; finished when it passes.
/// </summary>
public sealed class WaitForFreeFlag(SettlerCore owner, ICarryWorld carry, IWorkplaceWorld workplace) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start() => true;

    /// <inheritdoc/>
    public override bool Update() => carry.TryPlacePackageOnFlag(Owner, workplace.WorkplaceFlag(Owner));
}
