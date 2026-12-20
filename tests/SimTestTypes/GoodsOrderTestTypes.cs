using Core.Game.Net;
using Core.Game.Transport;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// transport.goodsOrders pieces for GoodsOrdersTests.

/// <summary>
/// <c>transport.goodsOrders</c> over the base game's: every step asks the one below and counts the asks (a test's view; one
/// object serves the set, so the counts are the set's).
/// </summary>
[SlotImplementation(TransportNames.GoodsOrders)]
public sealed class CountedGoodsOrders(IGoodsOrders below) : GoodsOrderService(below)
{
    public int Selects, Suppliers, FreeTests;

    public IGoodsOrders? Next => Below;

    public override NeedGood? SelectNeed(in GoodsOrderContext c, NeedBucket<NeedGood> bucket, Flag node)
    {
        Selects++;
        return base.SelectNeed(c, bucket, node);
    }

    public override bool HasFreePackage(in GoodsOrderContext c, Flag node)
    {
        FreeTests++;
        return base.HasFreePackage(c, node);
    }

    public override Building? FindSupplier(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags)
    {
        Suppliers++;
        return base.FindSupplier(c, from, ignoreGoodFlags);
    }
}

/// <summary>
/// <c>transport.goodsOrders</c>: no depot supplies a good and no free package serves a need, so no need is served.
/// </summary>
[SlotImplementation(TransportNames.GoodsOrders)]
public sealed class NoSupplies(IGoodsOrders below) : GoodsOrderService(below)
{
    public override Building? FindSupplier(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags) => null;

    public override Package? FindFreePackage(in GoodsOrderContext c, Flag target) => null;
}
