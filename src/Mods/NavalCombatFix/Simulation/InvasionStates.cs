using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace NavalCombatFix;

/// <summary>
/// The naval invasion's states: an expedition (<c>navy.expedition</c>) in states of the mod's own (<see cref="ModState"/>,
/// numbered by their names), saved as the ship's <see cref="Ship.ExpeditionState"/> like the game's (the original mod's
/// <c>invasion.cpp</c> enum from 100). The invasion half drives them (its <c>navy.expedition</c> layer); the
/// combat half reads <see cref="IsReady"/>: a sea attack on the invasion's target landmass takes the waiting ship
/// (<c>combat.cpp</c> <c>route_ship</c>).
/// </summary>
public static class InvasionStates
{
    /// <summary>To the route's own end.</summary>
    public static readonly ModState SailHome = new("navalcombatfix.invasion.sailHome");

    /// <summary>Unload whatever is aboard.</summary>
    public static readonly ModState Unload = new("navalcombatfix.invasion.unload");

    /// <summary>The game's cargo gathering: the soldier and the colony building's goods.</summary>
    public static readonly ModState Load = new("navalcombatfix.invasion.load");

    /// <summary>Loaded, waiting at home for an attack.</summary>
    public static readonly ModState Ready = new("navalcombatfix.invasion.ready");

    /// <summary>An attack chose this ship: its attackers board.</summary>
    public static readonly ModState Board = new("navalcombatfix.invasion.board");

    /// <summary>Sailing; on arrival the attackers land.</summary>
    public static readonly ModState Land = new("navalcombatfix.invasion.land");

    /// <summary>Waiting for the fight to end.</summary>
    public static readonly ModState Battle = new("navalcombatfix.invasion.battle");

    /// <summary>Won: the survivors board again, then the game's colony founding.</summary>
    public static readonly ModState Reboard = new("navalcombatfix.invasion.reboard");

    /// <summary>The states in the order of an invasion (the numbers' order before 0.4).</summary>
    internal static IReadOnlyList<int> InOrder => All;

    static readonly int[] All = [SailHome, Unload, Load, Ready, Board, Land, Battle, Reboard];

    /// <summary>
    /// Whether <paramref name="state"/> is one of the invasion's.
    /// </summary>
    public static bool IsInvasion(int state) => Array.IndexOf(All, state) >= 0;

    /// <summary>
    /// Whether <paramref name="ship"/> is an invasion ship loaded and waiting at home for an attack (<see cref="Ready"/>).
    /// </summary>
    public static bool IsReady(Ship ship) => ship.ExpeditionActive && ship.ExpeditionState == Ready;
}
