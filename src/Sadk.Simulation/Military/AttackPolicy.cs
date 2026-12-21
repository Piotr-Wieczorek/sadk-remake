using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The military, the fight being dispatched and the path cache of the question, as <see cref="IAttackPolicy"/> is asked about
/// an attack.
/// </summary>
/// <param name="Military">The military system.</param>
/// <param name="Fight">The fight whose attackers or defenders are being sent; <c>null</c> for a question (the menu's, the
/// computer player's).</param>
/// <param name="Persistent">The path cache of the question (<see cref="AttackDispatch.PersistentCache"/> when set, else the menu's
/// <see cref="AttackDispatch.TransientCache"/>).</param>
[ModApi(Since = "0.4")]
public readonly record struct AttackContext(MilitarySystem Military, Fight? Fight, bool Persistent)
{
    /// <summary>
    /// The attack's dispatch: the reach, the counts, the sea link's context.
    /// </summary>
    public AttackDispatch Dispatch => Military.AttackDispatch;

    /// <summary>
    /// The garrisons: a building's soldiers, their levels and whether they are in.
    /// </summary>
    public Garrisons Garrisons => Military.Garrisons;
}

/// <summary>
/// <c>military.attack</c>: who goes to an attack and whether a player can attack (military.md §3.3, §3.4): whether a target can be
/// attacked at all, the menu's availability code, whether a building provides attackers, and which of its soldiers goes next.
/// The dispatch (<see cref="AttackDispatch"/>) asks it for the attack's and the defence's soldiers and for the menu's and the
/// computer players' questions; the reach (<c>military.attackReach</c>), the sea's questions (<c>military.seaLink</c>) and the
/// counts stay where they are. Registered by name; extend it through <see cref="AttackPolicy"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match. Every step is asked on the simulation
/// thread (a menu's question as a query answered there).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(MilitaryNames.AttackRegistry, Pieces = true)]
public interface IAttackPolicy
{
    /// <summary>
    /// Whether the building can be attacked (<c>NVillage::Military::GetAttackTargetState</c> S 0055fd90): one of
    /// <see cref="AttackDispatch.AttackTargetStates"/>, <see cref="AttackDispatch.AttackTargetStates.Attackable"/> when it can.
    /// </summary>
    int TargetState(in AttackContext c, Building target);

    /// <summary>
    /// The attack menu's code for <paramref name="player"/> attacking <paramref name="target"/> (<c>Attack::GetAttackAvailability</c>
    /// S 005759f0): 0 when the attack can start; the simulation reads only whether it is 0.
    /// </summary>
    int Availability(in AttackContext c, int player, Building target);

    /// <summary>
    /// Whether the building sends soldiers to an attack at all (<c>Military::CanProvideAttackers</c> S 0055fc60).
    /// </summary>
    bool ProvidesAttackers(in AttackContext c, Building b);

    /// <summary>
    /// The next soldier of <paramref name="level"/> the building sends to <see cref="AttackContext.Fight"/>, an attacker or a
    /// defender (the inner loop of <c>AttackConnector::AssignBestSoldiers</c> S 005751e0), or <c>null</c> when it sends no more of
    /// that level. The dispatch asks the building's levels of its kind from the highest down, each until it answers <c>null</c>
    /// or the count is reached; a soldier it answers must be one of the building's, available in it
    /// (<see cref="Garrisons.IsAvailableInBuilding"/>): it is bound to the fight before the next question.
    /// </summary>
    Soldier? PickAttacker(in AttackContext c, Building b, int level);
}

/// <summary>
/// The base game's attack, <see cref="MilitaryNames.Attack"/> (<see cref="IAttackPolicy"/>): the original's decisions at the
/// addresses each step names.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the attack before it
/// (a constructor taking <see cref="IAttackPolicy"/>) keeps every step of the mods below it that it does not override, and
/// <c>base.Step</c> goes one mod down. The base game's availability asks the top's <see cref="TargetState"/>.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(MilitaryNames.Attack)]
/// public sealed class FreshFirst(IAttackPolicy below) : AttackPolicy(below)
/// {
///     // the healthiest soldiers of every level go first, the wounded stay home
///     public override Soldier? PickAttacker(in AttackContext c, Building b, int level) =>
///         base.PickAttacker(c, b, level) is { } s && s.HitPoints * 2 >= s.MaxHealth ? s : null;
/// }
/// ]]></code>
/// <para>
/// Completeness: S 0055fd90, S 005759f0, S 0055fc60 and the inner loop of S 005751e0 complete.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(MilitaryNames.Attack)]
public class AttackPolicy : StackedPiece<AttackPolicy, IAttackPolicy>, IAttackPolicy
{
    /// <summary>
    /// The base game's attack (or a mod's that replaces it).
    /// </summary>
    public AttackPolicy() { }

    /// <summary>
    /// An attack over the one registered before it.
    /// </summary>
    protected AttackPolicy(IAttackPolicy below) : base(below) { }

    /// <summary>
    /// The one object a military falls back on when no mod of the set registers <see cref="MilitaryNames.Attack"/>.
    /// </summary>
    internal static AttackPolicy Base { get; } = new();

    /// <summary>
    /// <c>NVillage::Military::GetAttackTargetState</c> S 0055fd90: 1 under construction, 5 owner in peace time, 4 already a
    /// target, 3 unoccupied (not a headquarters, with a soldier limit, its territory not active), 2 its own zone B is not near,
    /// else 0.
    /// </summary>
    public virtual int TargetState(in AttackContext c, Building target)
    {
        if (Below is { } below) return below.TargetState(c, target);
        if (!target.Finished) return AttackDispatch.AttackTargetStates.UnderConstruction;
        if (c.Military.IsPeaceTime(target.Owner)) return AttackDispatch.AttackTargetStates.PeaceTime;
        if (target.Fight.IsValid) return AttackDispatch.AttackTargetStates.AlreadyTarget;
        if (!VillageSystem.IsHeadquartersType(target.Definition) && target.Definition.Military.SoldierLimit != 0 && !target.TerritoryActive)
            return AttackDispatch.AttackTargetStates.Unoccupied;
        if (Garrisons.ProximityZoneB(target) != 2) return AttackDispatch.AttackTargetStates.NotNearEnemy;
        return AttackDispatch.AttackTargetStates.Attackable;
    }

    /// <summary>
    /// <c>Attack::GetAttackAvailability</c> S 005759f0: 7 the attacker is in peace time; the target state (<see cref="TargetState"/>
    /// of the top) 1 → 5, 2 → 1, 3 → 6, 4 → 3, 5 → 7; with enemy territory (or a landing harbour) in range
    /// (<see cref="ISeaLink.IsInReach"/>) 0 when <c>Military_CountAttackersByKind</c> (S 00575fd0, scale 1.0, no availability
    /// test) counts a soldier of any kind, else 8; otherwise a landing in range (<see cref="ISeaLink.FindLanding"/>) 1, else the
    /// reason the sea link gives (<see cref="ISeaLink.LandingFailure"/>) 1 → 2, 3 → 4, 2 and 4 → 1. The original's reason is the
    /// status of the last harbour S 005b6090 evaluated, 3 or 4 after S 00574f70 (its table's "any other → 0" is not reached); the
    /// remake's is the most telling one of the harbours in range (decision 15). [known] S 005759f0 (the count branch returns
    /// <c>(-(n != 0) &amp; ~7) + 8</c>); the menu calls it with persistent = false (S 00623f50), and
    /// <c>Military_IsAttackAvailable</c> S 00575b50 is this == 0.
    /// </summary>
    public virtual int Availability(in AttackContext c, int player, Building target)
    {
        if (Below is { } below) return below.Availability(c, player, target);
        var military = c.Military;
        if (military.IsPeaceTime(player)) return 7;
        switch (Top.TargetState(c, target))
        {
            case AttackDispatch.AttackTargetStates.UnderConstruction: return 5;
            case AttackDispatch.AttackTargetStates.NotNearEnemy: return 1;
            case AttackDispatch.AttackTargetStates.Unoccupied: return 6;
            case AttackDispatch.AttackTargetStates.AlreadyTarget: return 3;
            case AttackDispatch.AttackTargetStates.PeaceTime: return 7;
        }
        var sea = military.SeaLink;
        var s = c.Dispatch.SeaContext(c.Persistent);
        if (sea.IsInReach(s, target, player))
        {
            int kinds = military.KindCount;
            Span<int> counts = kinds <= AttackDispatch.StackKinds ? stackalloc int[kinds] : new int[kinds];
            return c.Dispatch.CountAttackersByKind(player, target, 1f, false, c.Persistent, counts) != 0 ? 0 : 8;
        }
        if (sea.FindLanding(s, target, player) is not null) return 1;
        // S 005759f0's table; the reason is the sea link's (decision 15: the original's is the last harbour evaluated), and a code
        // outside the table (none of the original's: its reason is 3 or 4 here) gives 1, never 0 [the remake's own]
        return sea.LandingFailure(s, target, player) switch { 1 => 2, 3 => 4, _ => 1 };
    }

    /// <summary>
    /// <c>Military::CanProvideAttackers</c> S 0055fc60: not a depot, finished, every soldier of the building's kind.
    /// </summary>
    public virtual bool ProvidesAttackers(in AttackContext c, Building b) =>
        Below?.ProvidesAttackers(c, b) ?? (!b.Definition.Depot && b.Finished && c.Garrisons.AllSoldiersOfKind(b, b.SoldierKind));

    /// <summary>
    /// The inner loop of <c>AttackConnector::AssignBestSoldiers</c> S 005751e0: the building's available soldier of the level
    /// with the most life points (strictly more: the first of the most in the garrison's order; 0 is never taken).
    /// </summary>
    public virtual Soldier? PickAttacker(in AttackContext c, Building b, int level)
    {
        if (Below is { } below) return below.PickAttacker(c, b, level);
        var garrisons = c.Garrisons;
        Soldier? best = null;
        int bestValue = 0;
        for (int i = 0; i < b.Military.Garrison.Count; i++)
            if (garrisons.GarrisonAt(b, i) is { } s && garrisons.IsAvailableInBuilding(s) && garrisons.LevelOf(s) == level && bestValue < s.HitPoints)
            {
                bestValue = s.HitPoints;
                best = s;
            }
        return best;
    }
}
