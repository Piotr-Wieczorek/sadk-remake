using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>net.routing</c> layer that forwards every question (RoutingTests): a match with it must tick as one without.
/// </summary>
[SlotImplementation]
public sealed class ForwardingRouting(IRoutingRule below) : RoutingLayer(below);

/// <summary>
/// A mod's <c>net.routing</c> layer: on the walking net every street costs 1, so a settler's street walk takes the route
/// with the fewest streets (RoutingTests).
/// </summary>
[SlotImplementation]
public sealed class HopCountRouting(IRoutingRule below) : RoutingLayer(below)
{
    public override int LinkCost(in LinkCostQuery q) => q.NetKind == 1 && !q.Preferred ? 1 : base.LinkCost(q);
}
