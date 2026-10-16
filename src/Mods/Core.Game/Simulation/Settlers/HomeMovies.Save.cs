using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class LeaveMap
{
    /// <summary>
    /// <c>LeaveMap::Store</c> S 00776af0: the tag <c>Movie LeaveMap</c> v0, <c>MoveToHome</c> (nothing),
    /// <c>EnterBuilding</c>, <c>ReturnToLogicGrid</c> (nothing), <c>Stray</c>, int stray retries, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LeaveMap", 0);
        enterBuilding.Save(w);
        stray.Save(w);
        w.Int32(StrayRetries);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LeaveMap", 0);
        enterBuilding.Load(r);
        stray.Load(r);
        StrayRetries = r.Int32();
        LoadStep(r);
    }
}

public sealed partial class Stray
{
    /// <summary>
    /// <c>Stray::Store</c> S 0077e040: the tag <c>Movie Stray</c> v0, <c>MoveToPosition</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie Stray");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie Stray");
}
