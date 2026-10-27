using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMovie::ReturnToMilitaryBuilding</c> (ctor S 00779640, vftable 00834794): <c>Start</c> S 00779820 walks to the cell of the
/// home building's entrance flag (<c>MoveToPosition</c>, step 0x16) and fails without a home; <c>Update</c> S 007797c0 starts
/// <c>EnterBuilding</c> (step 0x0c) when the walk ends, or finishes when the home went meanwhile, and finishes with the enter.
/// </summary>
public sealed partial class ReturnToMilitaryBuilding : MoviePackage
{
    readonly Soldier soldier;
    readonly MoveToPosition walk;
    readonly EnterBuilding enter;

    internal ReturnToMilitaryBuilding(Soldier owner) : base(owner)
    {
        soldier = owner;
        walk = new MoveToPosition(owner);
        enter = new EnterBuilding(owner, owner.System.Buildings);
    }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (!soldier.Building.IsValid) return false;
        var flagCell = soldier.Military?.Garrisons.EntranceFlagCell(soldier.Building) ?? MapPos.None;
        return StartStep(walk, MovieSteps.MoveToPosition, MapGrid.Of(flagCell));
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.EnterHome) return enter.Update();
        if (CurrentStep == MovieSteps.MoveToPosition && walk.Update())
        {
            if (!soldier.Building.IsValid) return true;
            StartStep(enter, MovieSteps.EnterHome);
        }
        return false;
    }

    /// <summary>
    /// <c>ReturnToMilitaryBuilding::Store</c> S 00779720: the tag <c>Movie ReturnToMilitaryBuilding</c> v0,
    /// <c>EnterBuilding</c>, <c>MoveToPosition</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ReturnToMilitaryBuilding", 0);
        enter.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie ReturnToMilitaryBuilding", 0);
        enter.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// <c>NMovie::MoveToAttackBuilding</c> (ctor S 00779b10, vftable 008347f4): <c>Start</c> S 00779d10 aims at the cell of the
/// attacked building's entrance flag (<c>SoldierFightState+0x68</c>); centred on a cell it walks there (<c>MoveToPosition</c>,
/// step 0x16), else it first returns to the logic grid (step 0x0e); without a target it fails. <c>Update</c> S 00779cb0: after
/// the return the target is read again, none finishes, else the walk starts (a failed start finishes); the walk's end finishes.
/// </summary>
public sealed partial class MoveToAttackBuilding : MoviePackage
{
    readonly Soldier soldier;
    readonly MoveToPosition walk;
    readonly ReturnToLogicGrid back;

    internal MoveToAttackBuilding(Soldier owner) : base(owner)
    {
        soldier = owner;
        walk = new MoveToPosition(owner);
        back = new ReturnToLogicGrid(owner);
    }

    MapPos TargetFlagCell() =>
        soldier.FightState.AttackedBuilding.IsValid ? soldier.Military?.Garrisons.EntranceFlagCell(soldier.FightState.AttackedBuilding) ?? MapPos.None : MapPos.None;

    /// <inheritdoc/>
    public override bool Start()
    {
        var target = TargetFlagCell();
        if (target.X == -1) return false;
        if (soldier.Movement.StopAndIsCellCentered()) return StartStep(walk, MovieSteps.MoveToPosition, MapGrid.Of(target));
        return StartStep(back, MovieSteps.ReturnToLogicGrid);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.ReturnToLogicGrid)
        {
            if (!back.Update()) return false;
            var target = TargetFlagCell();
            if (target.X == -1) return true;
            return !StartStep(walk, MovieSteps.MoveToPosition, MapGrid.Of(target));
        }
        return CurrentStep == MovieSteps.MoveToPosition && walk.Update();
    }

    /// <summary>
    /// <c>MoveToAttackBuilding::Store</c> S 00779bf0: the tag <c>Movie MoveToAttackBuilding</c> v0, <c>MoveToPosition</c>
    /// (nothing), the step (the remake's <c>ReturnToLogicGrid</c> leaf keeps nothing).
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie MoveToAttackBuilding");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie MoveToAttackBuilding");
}

/// <summary>
/// <c>NMovie::Fight</c> (ctor S 00779870), the strike (military.md §3.7). <c>Start</c> S 007798d0: the duration (a bow's
/// <c>attackTime</c> times the archer speed factor, truncated), the threshold (<c>blockingChance</c>, +50 against a moving
/// opponent, the archer hit-chance factor for a bow), one draw <c>% 100</c>, the hit flag when the threshold is below the roll,
/// the action timer kind 4. <c>Update</c> S 00779a70: the hit times in <c>(t − 1, t]</c> (stretched by <c>attackTime /
/// duration</c> when the strike is shorter, slots +0x30 / +0x34 S 00658ea0 / S 00658ed0) fire (<c>TryApplyStrike</c>
/// S 00779980); when the timer has run out the hit flag is cleared and the movie finishes.
/// </summary>
public sealed class StrikeMovie(Soldier owner) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        owner.Military?.StrikeRules.StartStrike(owner);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var timer = owner.Timer;
        float elapsed = timer.Total - timer.Remaining;
        float from;
        int attackTime = owner.SoldierGood?.AttackTime ?? 0;
        if (timer.Total < attackTime)
        {
            float k = attackTime / timer.Total;
            elapsed = k * elapsed;
            from = elapsed - k;
        }
        else from = elapsed - 1.0f;
        owner.Military?.StrikeRules.TryApplyStrike(owner, from, elapsed);
        if (timer.Remaining <= 0f)
        {
            owner.FightState.StrikeHits = false;
            return true;
        }
        return false;
    }
}
