using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class ReturnToMilitaryBuilding
{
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

public sealed partial class MoveToAttackBuilding
{
    /// <summary>
    /// <c>MoveToAttackBuilding::Store</c> S 00779bf0: the tag <c>Movie MoveToAttackBuilding</c> v0, <c>MoveToPosition</c>
    /// (nothing), the step (the remake's <c>ReturnToLogicGrid</c> leaf keeps nothing).
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie MoveToAttackBuilding");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie MoveToAttackBuilding");
}

public sealed partial class CatapultAttack
{
    /// <summary>
    /// <c>CatapultAttack::Store</c> S 0077b7e0: the tag <c>Movie CatapultAttack</c> v0, <c>RotateCatapult</c> and
    /// <c>ShootCatapult</c> (nothing; their progress is the settler's action timer), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie CatapultAttack");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie CatapultAttack");
}
