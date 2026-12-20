using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The base game's next-hop rule, <see cref="TransportNames.NextHop"/>: <c>NNet::System::GetNextHopFlagCell(from, target, 0,
/// penalty)</c> S 006666d0 (<see cref="Net.StreetNetSystem.GetNextHopFlagCell"/>) over the goods net (kind 0) with the
/// carrier penalty, as <c>TransportMovement::ComputeNextHop</c> S 0064f3a0 and the free packages' return search
/// (<c>PackageNeedSystem::Update</c> S 006506a0) call it. A mod extends it by deriving from it and registering its class under
/// the same name.
/// <para>
/// Completeness: the call of S 0064f3a0 and S 006506a0 complete; the search itself is the street net's.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(TransportNames.NextHop)]
public class NetNextHop : StackedPiece<NetNextHop, INextHop>, INextHop
{
    /// <summary>
    /// The base game's next hop (or a mod's that replaces it).
    /// </summary>
    public NetNextHop() { }

    /// <summary>
    /// A next hop over the one registered before it.
    /// </summary>
    protected NetNextHop(INextHop below) : base(below) { }

    /// <inheritdoc/>
    public virtual MapPos NextHop(in NextHopContext hop) => Below is { } below ? below.NextHop(hop) : hop.Transport.Net.GetNextHopFlagCell(hop.From, hop.Target, 0, true);
}
