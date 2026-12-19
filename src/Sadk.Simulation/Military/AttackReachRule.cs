using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// What <see cref="IAttackReachRule"/> is asked for one building's soldiers against one target: the building's owner, the
/// building and the target, the distance the reach falls off over and whether that distance is a sea link's.
/// </summary>
/// <param name="Player">The building's owner, who sends the soldiers.</param>
/// <param name="Building">The building whose soldiers are counted.</param>
/// <param name="Target">The building attacked (or defended).</param>
/// <param name="Distance">The distance in cells: overland the hex distance from the building to the target; by sea the sea
/// link's (<see cref="SeaLinkPair.Distance"/>, the original's: from the building to its own harbour).</param>
/// <param name="BySea">Whether the distance is a sea link's (<see cref="ISeaLink.Reach"/>) and not the overland one.</param>
[ModApi]
public readonly record struct AttackReachQuery(int Player, EntityId Building, EntityId Target, int Distance, bool BySea)
{
    /// <summary>
    /// By sea, the own harbour the soldiers board at (<see cref="SeaLinkPair.Home"/>); none overland.
    /// </summary>
    public EntityId HomeHarbour { get; init; }

    /// <summary>
    /// By sea, the harbour at the target they land at (<see cref="SeaLinkPair.Landing"/>); none overland.
    /// </summary>
    public EntityId LandingHarbour { get; init; }
}

/// <summary>
/// <c>military.attackReach</c>: the share of a building's available soldiers that it can send against a target at a distance
/// (<c>falloff(a, b)</c> S 00574fe0 inside <c>Military_GetAttackReachFactor</c> S 00575320, navy-and-military.md §3). Every
/// count of attackers and defenders multiplies a building's available soldiers by it (<c>GetAvailableAttackers</c>
/// S 00575dc0: <c>trunc(n × reach)</c>), and the choice between land and sea compares the sea link's answer with the overland
/// one (<c>ShouldAttackBySea</c> S 00576250, <see cref="ISeaLink.GoesBySea"/>). core.game's (<see cref="OriginalAttackReach"/>) is
/// the original's, overland and by sea alike: 1 up to 12 cells, falling by 1/24 per cell, 0 from 24.
/// <para>
/// The sea link is asked only when the overland answer is 0 or the target lies on another landmass (S 00575320); an answer of 0
/// leaves the building out. The answer is a float, as the original's f32 division.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class LongBows(IAttackReachRule below) : AttackReachLayer(below)
/// {
///     public override float Falloff(in AttackReachQuery q) => q.BySea ? base.Falloff(q) : base.Falloff(q with { Distance = q.Distance - 4 });
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("military.attackReach")]
public interface IAttackReachRule
{
    /// <summary>
    /// The share (0 = none) of the building's available soldiers it can send at the query's distance.
    /// </summary>
    float Falloff(in AttackReachQuery query);
}

/// <summary>
/// core.game's <c>military.attackReach</c> (<see cref="IAttackReachRule"/>), the original's <c>falloff</c> S 00574fe0 for both
/// distances (<see cref="AttackDispatch.Falloff"/>).
/// </summary>
[ModApi]
[SlotImplementation]
public class OriginalAttackReach : IAttackReachRule
{
    /// <summary>
    /// The one object the military falls back on without a rule set that holds the rule (tests).
    /// </summary>
    public static OriginalAttackReach Instance { get; } = new();

    /// <inheritdoc/>
    public float Falloff(in AttackReachQuery query) => AttackDispatch.Falloff(query.Distance);
}
