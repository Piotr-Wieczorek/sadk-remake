using Core.Game.AI;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

// What the military asks of the systems that are built beside it (military.md §3.9, §4: the spec's seams). Each side is an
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
/// The navy's side of the military (navy-and-military.md §2, §5): the harbour queries of the reach, the reachability, the
/// availability and the origin cell, the ship of a sea attack and the soldiers' ship links. The navy implements it
/// (Navy/NavySystem.Military.cs); without one every query finds no harbour and attacks go overland only.
/// </summary>
public interface IMilitaryNavy
{
    /// <summary>
    /// <c>HarborList::FindNearestWithPlayerShipRoute(pos, shipPlayer, harbourOwner, militaryActive, status)</c> S 005b6090: of the
    /// harbours of <paramref name="harbourOwner"/> on the landmass of <paramref name="pos"/> (list order), the nearest to it
    /// (strict) whose <c>Harbor::EvaluateRouteToPlayer</c> S 005b48c0 for <paramref name="shipPlayer"/> is 0 (ready); its cell or
    /// (−1, −1). <paramref name="status"/> is the last evaluation (unchanged when no harbour was evaluated).
    /// </summary>
    MapPos FindNearestWithPlayerShipRoute(MapPos pos, int shipPlayer, int harbourOwner, bool militaryActive, ref int status) => MapPos.None;

    /// <summary>
    /// <c>HarborList::FindOwnHarborConnectedToTargetHarbor</c> S 005b65d0: the landing harbour <c>H1</c>
    /// (<see cref="FindNearestWithPlayerShipRoute"/> at the target for the player), then the player's harbour on the landmass of
    /// <paramref name="from"/> with an exit route to <c>H1</c>, nearest to <paramref name="from"/> and closer than 25
    /// (<c>FindNearestConnectedTo</c> S 005b5f50); its cell or (−1, −1).
    /// </summary>
    MapPos FindOwnHarbourConnectedToTargetHarbour(MapPos from, MapPos target, int player, int targetOwner, bool militaryActive) => MapPos.None;

    /// <summary>
    /// <c>HarborList::FindNearestWithEnemyRoute(pos, player, filter)</c> S 005b5e00 with <c>Harbor::HasRouteToEnemyHarbor</c>
    /// S 005b47d0: the player's harbour on the cell's landmass with a route to a harbour of an enemy (with
    /// <paramref name="filterDiplomacy"/> not one the player ignores), nearest to the cell; its hex distance or −1.
    /// </summary>
    int NearestHarbourWithEnemyRoute(MapPos cell, int player, bool filterDiplomacy) => -1;

    /// <summary>
    /// The ship choice of <c>AttackConnector::SendSoldiersBySea</c> S 00575510 for one building: the ship that carries its soldiers
    /// (linked to the route and the fight when it was idle), or none when the building sends nobody by sea.
    /// </summary>
    EntityId PrepareSeaAttackShip(Fight fight, Building building, Building target) => EntityId.None;

    /// <summary>
    /// <c>NavyLink_LinkMilitarySoldier</c> S 0053c070: the soldier's ship link set and the soldier appended to the mission's soldiers.
    /// </summary>
    void LinkMilitarySoldier(Soldier soldier, EntityId ship) { }

    /// <summary>
    /// <c>NavyLink_UnlinkMilitarySoldier</c> S 0053c0a0: the soldier's ship link cleared and the soldier out of the mission's soldiers.
    /// </summary>
    void UnlinkMilitarySoldier(Soldier soldier) => soldier.Ship = EntityId.None;

    /// <summary>
    /// The cell of the harbour the ship is docked at or heading for (<c>Movement +0x60</c>), (−1, −1) without one.
    /// </summary>
    MapPos ShipTargetHarbourCell(EntityId ship) => MapPos.None;

    /// <summary>
    /// The ship part of <c>Fight::dtor</c> S 00571790: while the fight has ships, the last is unlinked
    /// (<c>NavyLink_UnlinkMilitaryFight</c> S 0053c160).
    /// </summary>
    void FightDeleted(Fight fight) { }
}

/// <summary>
/// The computer players' side of a fight (military.md §3.5; ai-player.md §3.13): the attack watch is created when the target is
/// bound and removed with the fight, the fight is recorded in the history at its start. <see cref="ComputerPlayerSystem"/>
/// implements it; without one nothing happens.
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

    /// <summary>
    /// The navy's seam (<see cref="IMilitaryNavy"/>); null = no harbours.
    /// </summary>
    internal IMilitaryNavy? Navy
    {
        get
        {
            ResolveSeams();
            return navy;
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
