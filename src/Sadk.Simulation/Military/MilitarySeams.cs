using Core.Game.AI;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The sacrifices' side of the military (<c>SacrificeModifiers</c> S 006634f0, military.md §3.9) and the cinematic flag
/// (<c>GameSystem+0xec</c>). The sacrifice system implements it (branch <c>game/sacrifices</c>).
/// </summary>
/// <remarks>
/// <para>
/// What the military asks of the systems that are built beside it (military.md §3.9, §4: the spec's seams). Each side is an
/// interface, a named service the military asks the world for once at the start (<see cref="World.Service{T}"/>), as the
/// village does with its seams.
/// Without one the military behaves as the original in a world without that subsystem: every factor 1.0, no peace time, no
/// cinematic, no harbour.
/// </para>
/// </remarks>
[ModApi]
[Service("military.sacrifices")]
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
/// The navy's side of the military's links (navy-and-military.md §5): the soldiers' ship links, the harbour a soldier's ship
/// heads for, and the fight's ships released when it is deleted. The navy implements it (Navy/NavySystem.Military.cs); without
/// one nothing is linked. The questions of a sea attack (which harbour, which ship, how many soldiers) are the sea link's,
/// <see cref="ISeaLink"/>.
/// </summary>
[ModApi(Since = "0.4")]
[Service("military.navy")]
public interface IMilitaryNavy
{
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
[ModApi(Since = "0.4")]
[Service("military.ai")]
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
    /// <summary>
    /// The seams, each a named service (<see cref="World.Service{T}"/>, null: none), and core.game's navy, taken once at the
    /// set-up (<see cref="Start"/>, when every system of the world exists).
    /// </summary>
    void ResolveSeams()
    {
        Sacrifices = World.Service<IMilitarySacrifices>();
        Navy = World.Service<IMilitaryNavy>();
        NavySystem = World.TryGetSystem<NavySystem>(out var navy) ? navy : null;
        Ai = World.Service<IMilitaryAi>();
    }

    /// <summary>
    /// The world's navy, which the sea link asks (<see cref="SeaLinkContext.Navy"/>); null in a match without one.
    /// </summary>
    internal NavySystem? NavySystem { get; private set; }

    /// <summary>
    /// The match's sea link, <see cref="MilitaryNames.SeaLink"/> (the original's, <see cref="global::Core.Game.Navy.SeaLink"/>, when no mod of the set
    /// registers one): how soldiers reach a target across the water.
    /// </summary>
    [ModApi]
    public ISeaLink SeaLink => seaLink ??= World.Named.TryGet<ISeaLink>(MilitaryNames.SeaLinkRegistry, MilitaryNames.SeaLink, out var s)
        ? s : global::Core.Game.Navy.SeaLink.Base;
    ISeaLink? seaLink;

    /// <summary>
    /// The match's soldier state machine, <see cref="MilitaryNames.SoldierJobs"/> (the original's, <see cref="SoldierStateMachine"/>,
    /// when no mod of the set registers one): what a soldier does each tick in its state. Resolved once per world; the soldiers'
    /// update looks their states up in the table it declares (<see cref="SoldierStateTable"/>) when a mod stacks it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ISoldierStateMachine SoldierStates => soldierStates ??=
        World.Named.TryGet<ISoldierStateMachine>(MilitaryNames.SoldierJobsRegistry, MilitaryNames.SoldierJobs, out var m) ? m : SoldierStateMachine.Base;
    ISoldierStateMachine? soldierStates;

    /// <summary>
    /// The match's catapult, <see cref="MilitaryNames.Catapult"/> (the original's, <see cref="CatapultPolicy"/>, when no mod of the
    /// set registers one): what a catapult shoots at and what its stone does. Resolved once per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ICatapultPolicy Catapult => catapult ??= World.Named.TryGet<ICatapultPolicy>(MilitaryNames.CatapultRegistry, MilitaryNames.Catapult, out var c)
        ? c : CatapultPolicy.Base;
    ICatapultPolicy? catapult;

    /// <summary>
    /// The match's attack, <see cref="MilitaryNames.Attack"/> (the original's, <see cref="AttackPolicy"/>, when no mod of the set
    /// registers one): who goes to an attack and whether one can start. Resolved once per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IAttackPolicy Attack => attack ??= World.Named.TryGet<IAttackPolicy>(MilitaryNames.AttackRegistry, MilitaryNames.Attack, out var a)
        ? a : AttackPolicy.Base;
    IAttackPolicy? attack;

    /// <summary>
    /// The match's fight, <see cref="MilitaryNames.Fight"/> (the original's, <see cref="FightTactics"/>, when no mod of the set
    /// registers one): the decisions of a fight once its soldiers are bound. Resolved once per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IFightTactics Tactics => tactics ??= World.Named.TryGet<IFightTactics>(MilitaryNames.FightRegistry, MilitaryNames.Fight, out var f)
        ? f : FightTactics.Base;
    IFightTactics? tactics;

    /// <summary>
    /// The match's <c>military.regeneration</c> (<see cref="IRegenerationRule"/>; the original's without a rule set that holds it).
    /// </summary>
    [ModApi(Since = "0.4")]
    public IRegenerationRule Regeneration => regenerationRule ??= World.Rules.TryGet<IRegenerationRule>(out var r) ? r : CoreGameRegeneration.Instance;
    IRegenerationRule? regenerationRule;

    /// <summary>
    /// The match's <c>military.attackReach</c> (<see cref="IAttackReachRule"/>; the original's without a rule set that holds it).
    /// </summary>
    [ModApi]
    public IAttackReachRule AttackReach => attackReach ??= World.Rules.TryGet<IAttackReachRule>(out var r) ? r : OriginalAttackReach.Instance;
    IAttackReachRule? attackReach;

    /// <summary>
    /// The sacrifices' seam (<see cref="IMilitarySacrifices"/>); null = neutral.
    /// </summary>
    [ModApi]
    public IMilitarySacrifices? Sacrifices { get; private set; }

    /// <summary>
    /// The navy's seam (<see cref="IMilitaryNavy"/>); null = no ship links.
    /// </summary>
    internal IMilitaryNavy? Navy { get; private set; }

    internal IMilitaryAi? Ai { get; private set; }

    /// <summary>
    /// Whether the player is in peace time (the sacrifices' peace, <c>military.md</c> §3.4): no attack starts from it or on it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsPeaceTime(int player) => PlayerTable.IsSlot(player) && (Sacrifices?.IsPeaceTime(player) ?? false);
}
