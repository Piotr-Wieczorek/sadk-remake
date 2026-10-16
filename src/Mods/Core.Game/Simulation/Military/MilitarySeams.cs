using Sadk.Engine.Simulation;

namespace Core.Game;

// What the military asks of the systems that are built beside it (military.md §3.9, §4; the spec's "stub seams"). Each side is an
// interface; the military uses the first system in tick order that implements it, as the village does with its seams. Without
// one the military behaves as the original in a world without that subsystem: every factor 1.0, no peace time, no cinematic,
// no harbour.

/// <summary>
/// The sacrifices' side of the military (<c>SacrificeModifiers</c> S 006634f0, military.md §3.9) and the cinematic flag
/// (<c>GameSystem+0xec</c>). The sacrifice system implements it (branch <c>game/sacrifices</c>).
/// </summary>
public interface IMilitarySacrifices
{
    /// <summary>
    /// <c>SacrificeModifierQuery::IsPeaceTimeActive</c> S 00661c30: the player's flag of effect index 10 is above 0.
    /// </summary>
    bool IsPeaceTime(int player);

    /// <summary>
    /// The cinematic flag (<c>GameSystem+0xec</c>): no damage, no healing, frozen countdowns, free catapult ammunition.
    /// </summary>
    bool CinematicActive { get; }

    /// <summary>
    /// <c>Effect_SoldierDamage</c> (index 3): the player's <b>own bonus</b> (not the effective factor), S 00658f20.
    /// </summary>
    float SoldierDamageFactor(int player) => 1f;

    /// <summary>
    /// <c>Effect_SoldierArmor</c> (index 2), the effective factor (S 00663370).
    /// </summary>
    float SoldierArmorFactor(int player) => 1f;

    /// <summary>
    /// <c>Effect_ArcherAttackSpeed</c> (index 5), the effective factor.
    /// </summary>
    float ArcherAttackSpeedFactor(int player) => 1f;

    /// <summary>
    /// <c>Effect_ArcherHitChance</c> (index 6), the effective factor (S 006633d0).
    /// </summary>
    float ArcherHitChanceFactor(int player) => 1f;

    /// <summary>
    /// <c>Effect_BuildingArmor</c> (index 11), the effective factor (catapult damage divisor).
    /// </summary>
    float BuildingArmorFactor(int player) => 1f;
}

/// <summary>
/// The navy's side of the military (navy-and-military.md §2, §5): the harbour queries of the reach, the reachability and the
/// origin cell. Ships are not built: every query finds none, so reach and reachability take the overland branches only.
/// </summary>
public interface IMilitaryNavy
{
    /// <summary>
    /// <c>HarborList::FindNearestWithPlayerShipRoute</c>: a landing harbour's cell for the attacker, (−1, −1) for none.
    /// </summary>
    MapPos FindNearestWithPlayerShipRoute(MapPos from, int player, int targetOwner) => MapPos.None;

    /// <summary>
    /// <c>HarborList::FindNearestWithEnemyRoute</c> S 005b5e00: an own harbour on the cell's landmass with a route to an enemy
    /// harbour, its hex distance or −1.
    /// </summary>
    int NearestHarbourWithEnemyRoute(MapPos cell, int player) => -1;
}

/// <summary>
/// The computer players' side of a fight (military.md §3.5): the attack watch is created when the target is bound and removed
/// with the fight, the fight is recorded in the history at its start. Computer players are not built: nothing happens.
/// </summary>
public interface IMilitaryAi
{
    /// <summary>
    /// <c>Fight::SetTargetBuilding</c> → S 0053be90: a defending computer player's attack watch.
    /// </summary>
    void FightCreated(Fight fight) { }

    /// <summary>
    /// <c>Fight::dtor</c> → S 0053bed0.
    /// </summary>
    void FightRemoved(Fight fight) { }

    /// <summary>
    /// <c>AIPlayers_RecordFightInHistory</c> at the start countdown's end.
    /// </summary>
    void RecordFight(Fight fight) { }
}

public sealed partial class MilitarySystem
{
    IMilitarySacrifices? sacrifices;
    IMilitaryNavy? navy;
    IMilitaryAi? ai;
    bool seamsResolved;

    void ResolveSeams()
    {
        if (seamsResolved) return;
        seamsResolved = true;
        sacrifices = World.Systems.OfType<IMilitarySacrifices>().FirstOrDefault();
        navy = World.Systems.OfType<IMilitaryNavy>().FirstOrDefault();
        ai = World.Systems.OfType<IMilitaryAi>().FirstOrDefault();
    }

    /// <summary>
    /// The sacrifices' seam (<see cref="IMilitarySacrifices"/>); null = neutral.
    /// </summary>
    public IMilitarySacrifices? Sacrifices
    {
        get
        {
            ResolveSeams();
            return sacrifices;
        }
    }

    IMilitaryAi? Ai
    {
        get
        {
            ResolveSeams();
            return ai;
        }
    }

    bool IsPeaceTime(int player) => PlayerTable.IsSlot(player) && (Sacrifices?.IsPeaceTime(player) ?? false);
}
