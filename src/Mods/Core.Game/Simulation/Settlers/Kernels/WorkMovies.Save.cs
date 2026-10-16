using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

public sealed partial class Rest
{
    /// <summary>
    /// <c>Rest::Store</c> S 0077b640: the tag <c>Movie Construct</c> v0 (the same string as <c>Construct</c>'s,
    /// settlers-jobs.md §7), int ticks left.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie Construct", 0);
        w.Int32(TicksLeft);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie Construct", 0);
        TicksLeft = r.Int32();
    }
}

public sealed partial class BringGoodOut
{
    /// <summary>
    /// <c>BringGoodOut::Store</c> S 0077c3c0: the tag <c>Movie BringGoodOut</c> v1, <c>EnterBuilding</c>,
    /// <c>LeaveBuilding</c> (the remake shares the settler's own, so it is written twice with the same state),
    /// <c>WaitForFreeFlag</c> (nothing), <c>PutDownPackage</c>, <c>PickupProduct</c>, the step. Version 0 (S 0077c420) had
    /// one <c>Rest</c> after <c>PickupProduct</c>, read and discarded.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BringGoodOut", 1);
        EnterBuilding.Save(w);
        LeaveBuilding.Save(w);
        PutDownPackage.Save(w);
        PickupProduct.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        int v = r.Section("Movie BringGoodOut", 0, 1);
        EnterBuilding.Load(r);
        LeaveBuilding.Load(r);
        PutDownPackage.Load(r);
        PickupProduct.Load(r);
        if (v < 1)
        {
            r.Section("Movie Construct", 0);
            r.Int32();
        }
        LoadStep(r);
    }
}
