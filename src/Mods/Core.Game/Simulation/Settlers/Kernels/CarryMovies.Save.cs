using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

public sealed partial class Pickup
{
    /// <summary>
    /// <c>Pickup::Store</c> S 00778a90: the tag <c>Movie Pickup</c> v0, int state (the phase), int good id.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie Pickup", 0);
        w.Int32(Phase);
        w.Int32(GoodId);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie Pickup", 0);
        Phase = r.Int32();
        GoodId = r.Int32();
    }
}

public sealed partial class PickupProduct
{
    /// <summary>
    /// <c>PickupProduct::Store</c> S 00778050: the tag <c>Movie PickupProduct</c> v0, its <c>Pickup</c>.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie PickupProduct", 0);
        pickup.Save(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie PickupProduct", 0);
        pickup.Load(r);
    }
}

public sealed partial class Drop
{
    /// <summary>
    /// <c>Drop::Store</c> S 007789f0: the tag <c>Movie Drop</c> v0, int state; the load (S 00778a20) clamps a state above 1
    /// to 1.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie Drop", 0);
        w.Int32(Phase);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie Drop", 0);
        Phase = Math.Min(r.Int32(), 1);
    }

    internal void RestorePhase(int phase) => Phase = phase;
}

public sealed partial class PutDownPackage
{
    /// <summary>
    /// <c>PutDownPackage::Store</c> S 0077a860: the tag <c>Movie PutDownPackage</c> v0, its <c>Drop</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie PutDownPackage", 0);
        drop.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie PutDownPackage", 0);
        drop.Load(r);
        LoadStep(r);
    }
}
