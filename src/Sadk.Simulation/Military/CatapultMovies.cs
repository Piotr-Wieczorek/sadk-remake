using Core.Game.Settlers.Kernels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMovie::RotateCatapult</c> (<c>Start</c> S 0077e980, <c>Update</c> S 0077e950; military.md §3.10 step 3): <c>Start</c>
/// turns the catapult towards its aim (<see cref="Catapults.StartCatapultRotation"/>: the pending direction set) and runs the
/// action timer kind 4 for <c>(turns + 1) × cfg_setCatapultRotationTimeFactor</c>; when it runs out the pending direction is
/// committed and the movie is finished.
/// </summary>
public sealed class RotateCatapult(Worker owner, MilitarySystem military, Func<Building?> workplace) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        if (workplace() is not { } b) return false;
        Owner.Timer.Start(ActionKinds.Work, military.Catapults.StartCatapultRotation(b));
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (!Owner.Timer.RanOut) return false;
        if (workplace() is { } b) military.Catapults.CommitCatapultDirection(b);
        return true;
    }
}

/// <summary>
/// <c>NMovie::ShootCatapult</c> (<c>Start</c> S 0077eb30, <c>Update</c> S 0077eb00): <c>Start</c> runs the action timer kind 5
/// for the type's <c>bp_setProductionTime</c> (<c>BuildingProperty+0xd8</c>) and fires at once
/// (<see cref="Catapults.FireCatapult"/>), so the stone flies while the shot is animated; when the timer runs out the fire
/// stamp is cleared and the movie is finished.
/// </summary>
public sealed class ShootCatapult(Worker owner, MilitarySystem military, Func<Building?> workplace) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        if (workplace() is not { } b) return false;
        Owner.Timer.Start(ActionKinds.AlternativeWork, b.Definition.Production.ProductionTime);
        military.Catapults.FireCatapult(b);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (!Owner.Timer.RanOut) return false;
        if (workplace() is { } b) Catapults.ClearCatapultFireStamp(b);
        return true;
    }
}

/// <summary>
/// <c>NMovie::CatapultAttack</c> (<c>Start</c> S 0077b940, <c>Update</c> S 0077b880, <c>Store</c> S 0077b7e0; settlers-jobs.md
/// §3.5.5), the work movie of working mode 5: <c>Start</c> aims at the target (<see cref="Catapults.AimCatapult"/>: the
/// target seed + 1) and rotates (step 0x1c); the rotation done, with ammunition the shot (0x1d), without it the rotation back
/// (0x1e) at once; the shot done, the aim cleared and the rotation back (with no aim, towards direction 1); the rotation back
/// done, finished.
/// </summary>
public sealed partial class CatapultAttack : MoviePackage
{
    /// <summary>
    /// The steps: rotate to the aim, shoot, rotate back.
    /// </summary>
    public const int RotateStep = 0x1c, ShootStep = 0x1d, RotateBackStep = 0x1e;

    readonly MilitarySystem military;
    readonly Func<Building?> workplace;

    /// <summary>
    /// The movie of a catapult's worker over the military (<paramref name="military"/>) and its workplace.
    /// </summary>
    public CatapultAttack(Worker owner, MilitarySystem military, Func<Building?> workplace) : base(owner)
    {
        this.military = military;
        this.workplace = workplace;
        Rotate = new RotateCatapult(owner, military, workplace);
        Shoot = new ShootCatapult(owner, military, workplace);
    }

    /// <summary>
    /// <c>+0x0c</c>.
    /// </summary>
    public RotateCatapult Rotate { get; }

    /// <summary>
    /// <c>+0x14</c>.
    /// </summary>
    public ShootCatapult Shoot { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (workplace() is not { } b) return false;
        military.Catapults.AimCatapult(b);
        return StartStep(Rotate, RotateStep);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case RotateStep:
                if (Rotate.Update())
                {
                    if (workplace() is { } b && Catapults.HasCatapultAmmo(b))
                    {
                        StartStep(Shoot, ShootStep);
                        return false;
                    }
                    StartStep(Rotate, RotateBackStep);
                }
                break;
            case ShootStep:
                if (Shoot.Update())
                {
                    if (workplace() is { } b) military.Catapults.ClearCatapultAim(b);
                    StartStep(Rotate, RotateBackStep);
                    return false;
                }
                break;
            case RotateBackStep:
                if (Rotate.Update()) return true;
                break;
        }
        return false;
    }

    /// <summary>
    /// <c>CatapultAttack::Store</c> S 0077b7e0: the tag <c>Movie CatapultAttack</c> v0, <c>RotateCatapult</c> and
    /// <c>ShootCatapult</c> (nothing; their progress is the settler's action timer), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie CatapultAttack");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie CatapultAttack");
}
