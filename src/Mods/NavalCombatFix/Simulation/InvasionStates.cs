using Core.Game.Navy;

namespace NavalCombatFix;

/// <summary>
/// The naval invasion's states: an expedition (<c>navy.expedition</c>) in states of the mod's own, from
/// <see cref="ShipExpedition.FirstModState"/>, saved as the ship's <see cref="Ship.ExpeditionState"/> like the game's (the
/// original mod's <c>invasion.cpp</c> enum from 100). The invasion half drives them (its <c>navy.expedition</c> layer); the
/// combat half reads <see cref="IsReady"/>: a sea attack on the invasion's target landmass takes the waiting ship
/// (<c>combat.cpp</c> <c>route_ship</c>).
/// </summary>
public static class InvasionStates
{
    /// <summary>To the route's own end.</summary>
    public const int SailHome = ShipExpedition.FirstModState;

    /// <summary>Unload whatever is aboard.</summary>
    public const int Unload = SailHome + 1;

    /// <summary>The game's cargo gathering: the soldier and the colony building's goods.</summary>
    public const int Load = SailHome + 2;

    /// <summary>Loaded, waiting at home for an attack.</summary>
    public const int Ready = SailHome + 3;

    /// <summary>An attack chose this ship: its attackers board.</summary>
    public const int Board = SailHome + 4;

    /// <summary>Sailing; on arrival the attackers land.</summary>
    public const int Land = SailHome + 5;

    /// <summary>Waiting for the fight to end.</summary>
    public const int Battle = SailHome + 6;

    /// <summary>Won: the survivors board again, then the game's colony founding.</summary>
    public const int Reboard = SailHome + 7;

    /// <summary>
    /// Whether <paramref name="state"/> is one of the invasion's.
    /// </summary>
    public static bool IsInvasion(int state) => state >= SailHome && state <= Reboard;

    /// <summary>
    /// Whether <paramref name="ship"/> is an invasion ship loaded and waiting at home for an attack (<see cref="Ready"/>).
    /// </summary>
    public static bool IsReady(Ship ship) => ship.ExpeditionActive && ship.ExpeditionState == Ready;
}
