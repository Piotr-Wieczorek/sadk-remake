using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class WaitForPackage
{
    /// <summary>
    /// <c>WaitForPackage::Store</c> S 0077ab60: the tag <c>Movie WaitForPackage</c> v0, <c>MoveToWorkingPlace</c> (nothing),
    /// the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie WaitForPackage");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie WaitForPackage");
}

public sealed partial class GoToPackageTarget
{
    /// <summary>
    /// <c>GoToPackageTarget::Store</c> S 0077a040: the tag <c>Movie GoToPackageTarget</c> v0, <c>MoveToStreetPosition</c>
    /// (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie GoToPackageTarget");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie GoToPackageTarget");
}

public sealed partial class CarrierMovies
{
    /// <summary>
    /// The carrier's movies in the order of <c>Carrier::Store</c> S 0065a840 after its own <c>LeaveBuilding</c>:
    /// <c>EnterBuilding</c>, <c>Drop</c>, <c>WaitForPackage</c>, <c>MoveToStreetPosition</c> (nothing),
    /// <c>PutDownPackage</c>, <c>GoToPackageTarget</c>, <c>Pickup</c>.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        EnterBuilding.Save(w);
        Drop.Save(w);
        WaitForPackage.Save(w);
        PutDownPackage.Save(w);
        GoToPackageTarget.Save(w);
        Pickup.Save(w);
    }

    internal void Load(SaveReader r)
    {
        EnterBuilding.Load(r);
        Drop.Load(r);
        WaitForPackage.Load(r);
        PutDownPackage.Load(r);
        GoToPackageTarget.Load(r);
        Pickup.Load(r);
    }
}
