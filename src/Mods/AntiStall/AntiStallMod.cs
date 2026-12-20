using Core.Game.Map;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace AntiStallMod;

/// <summary>
/// <c>transport.flagOverflow</c>: every flag has one overflow place more than the rule below gives it (the original none), so a
/// carrier before a full flag can put his package down and take the next one.
/// </summary>
[SlotImplementation]
public sealed class OneOverflowPlace(IFlagOverflowRule below) : FlagOverflowLayer(below)
{
    public override int Capacity(in FlagOverflowQuery query) => base.Capacity(query) + 1;
}

/// <summary>
/// The street carrier below (core.game's, or a mod's) with a sooner way out of a jam: refused by a full flag, he tries the
/// street swap at every refusal instead of every 200 ticks.
/// </summary>
[SlotImplementation(TransportNames.StreetCarrier)]
public sealed class SwapAtOnce(ICarrierBehaviour below) : StreetCarrier(below)
{
    public override void OnRefusedAtFlag(in RefusedAtFlagContext refused)
    {
        var c = refused.Carrier;
        if (refused.Flag is not null && c.Street is not null) c.Transport.TryStreetSwap(c.Carrier, refused.Package, c.Street, refused.Flag, refused.Target);
    }
}

/// <summary>
/// The next hop below (core.game's, or a mod's router), with the account a congestion router keeps: the hops handed out as
/// routes (a probe is not charged). A plain wrapper of the contract: it keeps the one below and asks it.
/// </summary>
[SlotImplementation(TransportNames.NextHop)]
public sealed class CountingRouter(INextHop below) : INextHop
{
    public MapPos NextHop(in NextHopContext hop)
    {
        // only a route is charged: a probe changes no state
        if (hop.Purpose == NextHopPurpose.Route) hop.Transport.World.System<Routes>().Routed++;
        return below.NextHop(hop);
    }
}

/// <summary>
/// The router's account, checksummed and saved.
/// </summary>
[SimSystem("antistall.routes", After = "core.game.transport")]
public sealed class Routes : SimSystem, ISaveSection
{
    public int Routed { get; set; }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Routed);
    }

    public void Save(SaveWriter w)
    {
        w.Int32(Routed);
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        Routed = r.Int32();
    }
}
