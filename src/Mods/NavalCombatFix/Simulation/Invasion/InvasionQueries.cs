using Sadk.Engine.Simulation;

namespace NavalCombatFix.Invasion;

/// <summary>
/// Why a player cannot prepare a naval invasion on a sea route (<c>invasion.cpp</c> <c>Reason</c>, <c>invasion_reason</c>),
/// the first that holds; the client shows the reason as the button's failure text.
/// </summary>
public enum InvasionBlock
{
    /// <summary>The invasion can be prepared (<c>kReady</c>).</summary>
    Ready = 0,

    /// <summary>The route does not run from one of the player's harbours to a free one (<c>kNoNeutralHarbour</c>).</summary>
    NoNeutralHarbour = 1,

    /// <summary>The player has not explored the free harbour (radius 3) yet: send an expedition first (<c>kNotScouted</c>).</summary>
    NotScouted = 2,

    /// <summary>A colony fits at the free harbour: found it with an expedition (<c>kColonyFits</c>).</summary>
    ColonyFits = 3,

    /// <summary>
    /// No idle ship for the route, or one of the player's ships is on it already (<c>kNoShip</c>,
    /// <c>NavyShipRouteBackRef::CanAssignShip</c> S 005baa90).
    /// </summary>
    NoShip = 4,
}

/// <summary>
/// The naval invasion's answers for the client (the sea route's "Prepare naval invasion" button): pure reads of the world,
/// valid between two advances, as <see cref="INavyQueries"/>. <see cref="InvasionSystem"/> implements it; the client asks
/// it through <c>World.View&lt;IInvasionQueries&gt;()</c>.
/// </summary>
public interface IInvasionQueries
{
    /// <summary>
    /// Why <paramref name="player"/> cannot prepare a naval invasion on the route, as an <see cref="InvasionBlock"/> code
    /// (0: it can); −1 when the route is unknown.
    /// </summary>
    int InvasionBlockReason(EntityId route, int player);
}

/// <summary>
/// The invasion button's question (docs/remake/sim-boundary.md §4.4): <see cref="IInvasionQueries.InvasionBlockReason"/> of a sea
/// route for a player, asked as a standing query of the selection by the thread that holds the world, as core.game asks its own;
/// −1 without the mod's queries.
/// </summary>
public sealed record InvasionBlockReason(EntityId Route, int Player) : Sadk.Engine.Simulation.ReadModel.IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IInvasionQueries>()?.InvasionBlockReason(Route, Player) ?? -1;
}

/// <summary>
/// The invasion's player messages (the event log; the texts are in <c>navalcombatfix-invasion.txt</c>): the expedition's
/// kind with the ship's name (<c>invasion.cpp</c> <c>tell</c>, as <c>Expeditions.ExpeditionMessage</c>), and the territory
/// kind for the razed headquarters (<c>takeover.cpp</c> <c>destroy</c>).
/// </summary>
public static class InvasionMessages
{
    /// <summary>Loaded, the ship waits at home for an attack (state <see cref="InvasionStates.Ready"/>).</summary>
    public const string Ready = "!navalcombatfix_invasion_ready";

    /// <summary>Won: the colony is founded.</summary>
    public const string Won = "!navalcombatfix_invasion_won";

    /// <summary>Lost: the ship returns home and unloads.</summary>
    public const string Lost = "!navalcombatfix_invasion_lost";

    /// <summary>Lost with <c>shipLostOnDefeat</c>: the ship sank.</summary>
    public const string LostSunk = "!navalcombatfix_invasion_lost_sunk";

    /// <summary>The attack was called off: the ship returns home and unloads.</summary>
    public const string Cancelled = "!navalcombatfix_invasion_cancelled";

    /// <summary>A headquarters was razed to make room for an enemy colony (to its owner).</summary>
    public const string HeadquartersLost = "!navalcombatfix_hq_lost";
}
