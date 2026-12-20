using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// How two players stand towards each other in the relations table of the remake (<see cref="PlayerTable.RelationOf"/>,
/// mod-surface.md A1): the original has none, only the team formula (<c>Player::IsEnemyOf</c> S 005be280), which
/// <see cref="ByTeam"/> keeps. The table is symmetric and every pair starts as <see cref="ByTeam"/>; the base game never sets
/// another, so its matches are the original's. What a relation means is the rule <c>players.hostility</c>'s
/// (<see cref="IHostilityRule"/>): the base game's knows the four below and treats any other value as <see cref="ByTeam"/>; a mod
/// names a relation of its own (<see cref="Named"/>: a vassal, a ceasefire with terms) and gives it its meaning in a layer of the
/// rule.
/// </summary>
/// <param name="Value">the relation's number: 0 to 3 the base game's, a mod's from <see cref="ModStates.First"/></param>
[ModApi(Since = "0.4")]
public readonly record struct PlayerRelation(int Value)
{
    /// <summary>
    /// The original's: the teams decide (another team or no team is an enemy).
    /// </summary>
    public static PlayerRelation ByTeam => default;

    /// <summary>
    /// Enemies whatever their teams; no shared sight.
    /// </summary>
    public static PlayerRelation Hostile => new(1);

    /// <summary>
    /// Not enemies whatever their teams; their sight is shared.
    /// </summary>
    public static PlayerRelation Allied => new(2);

    /// <summary>
    /// Not enemies whatever their teams; each keeps its own sight.
    /// </summary>
    public static PlayerRelation Truce => new(3);

    /// <summary>
    /// A mod's relation by its name (<c>"mymod.vassal"</c>): its number is the name's (<see cref="ModStates.IdOf"/>), the same in
    /// every mod set and load order.
    /// </summary>
    public static PlayerRelation Named(string name) => new(ModStates.IdOf(name));

    public override string ToString() => Value switch
    {
        0 => "byTeam",
        1 => "hostile",
        2 => "allied",
        3 => "truce",
        _ => $"0x{Value:x8}",
    };
}

/// <summary>
/// What <see cref="IHostilityRule"/> is asked about two distinct players (a player is never its own enemy and always shares its
/// own sight, which the table answers without asking): their indexes (−1 the neutral player), their teams (−1 none) and their
/// relation (<see cref="PlayerRelation.ByTeam"/> for a pair with the neutral player).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct HostilityQuery(int Player, int Other, int Team, int OtherTeam, PlayerRelation Relation);

/// <summary>
/// <c>players.hostility</c> (mod-surface.md A1): whether one player is the other's enemy, and whether the other sees what the
/// player explores. The original has one formula for both (<c>Player::IsEnemyOf</c> S 005be280, players-victory.md §3.1: another
/// index and another team, or no team; "allied" everywhere in its code means not an enemy), which the base game's
/// (<see cref="CoreGameHostility"/>) keeps for every pair whose relation is <see cref="PlayerRelation.ByTeam"/>.
/// <para>
/// <see cref="Player.IsEnemyOf"/> asks <see cref="IsEnemy"/> (the victory rules, the attacks' and catapults' targets, the sea
/// attacks, the sacrifice targets, the computer players); <see cref="Player.SharesSightWith"/> asks <see cref="SharesSight"/>
/// (the shared exploration of <see cref="Map.MapSystem.ExploreArea"/>, the spotting of <see cref="PlayerTable.RevealAllies"/> and
/// of <see cref="PlayerTable.ChangeTeam"/>). The table holds the rule only while a mod layers it or a pair has a relation other
/// than <see cref="PlayerRelation.ByTeam"/>; else both compute the formula without asking.
/// </para>
/// <para>
/// The base game's <see cref="SharesSight"/> answers by its own <see cref="IsEnemy"/>; a layer that changes who is an enemy and
/// wants the sight to follow overrides both.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("players.hostility")]
public interface IHostilityRule
{
    /// <summary>
    /// Whether <see cref="HostilityQuery.Player"/> is <see cref="HostilityQuery.Other"/>'s enemy.
    /// </summary>
    bool IsEnemy(in HostilityQuery query);

    /// <summary>
    /// Whether <see cref="HostilityQuery.Other"/> explores what <see cref="HostilityQuery.Player"/> explores, and is spotted by it.
    /// </summary>
    bool SharesSight(in HostilityQuery query);
}

/// <summary>
/// core.game's <c>players.hostility</c> (<see cref="IHostilityRule"/>): the original's formula (S 005be280) for
/// <see cref="PlayerRelation.ByTeam"/> and any relation it does not know, the remake's meaning of the other three.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameHostility : IHostilityRule
{
    /// <summary>
    /// <see cref="PlayerRelation.ByTeam"/>: S 005be280, another team or no team (<c>a.team != b.team || a.team == −1</c>);
    /// <see cref="PlayerRelation.Hostile"/> true; <see cref="PlayerRelation.Allied"/> and <see cref="PlayerRelation.Truce"/> false.
    /// </summary>
    public virtual bool IsEnemy(in HostilityQuery q)
    {
        // the base game's four relations; a mod's own is read by the mod's layer, the base game treats it as by team
        if (q.Relation == PlayerRelation.Hostile) return true;
        if (q.Relation == PlayerRelation.Allied || q.Relation == PlayerRelation.Truce) return false;
        return ByTeam(q.Team, q.OtherTeam);
    }

    /// <summary>
    /// <see cref="PlayerRelation.Allied"/> true, <see cref="PlayerRelation.Hostile"/> and <see cref="PlayerRelation.Truce"/> false;
    /// otherwise the original's: not an enemy (<see cref="IsEnemy"/>; S 00674800's and S 005bdf70's <c>!IsEnemyOf</c>).
    /// </summary>
    public virtual bool SharesSight(in HostilityQuery q)
    {
        if (q.Relation == PlayerRelation.Allied) return true;
        if (q.Relation == PlayerRelation.Hostile || q.Relation == PlayerRelation.Truce) return false;
        return !IsEnemy(q);
    }

    /// <summary>
    /// The original's formula for two distinct players (S 005be280): another team, or no team.
    /// </summary>
    public static bool ByTeam(int team, int otherTeam) => team != otherTeam || team == -1;
}

/// <summary>
/// Two players' relation changed (<see cref="PlayerTable.SetRelation"/>): the table is symmetric, so one event names the pair,
/// <c>Player</c> the lower index.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PlayerRelationChanged(int Player, int Other, PlayerRelation Before, PlayerRelation After) : SimEvent;

/// <summary>
/// A player's team changed (<see cref="PlayerTable.ChangeTeam"/>, <c>NLogic::System::SetPlayerTeam</c> S 00527b30; the map
/// script's <c>logic.pl_changeTeam</c>): −1 is no team.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PlayerTeamChanged(int Player, int Before, int After) : SimEvent;
