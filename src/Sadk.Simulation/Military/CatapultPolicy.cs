using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The military, a catapult and the player it shoots for, as <see cref="ICatapultPolicy"/> is asked about it.
/// </summary>
/// <param name="Military">The military system.</param>
/// <param name="Catapult">The catapult; <c>null</c> at a hit whose catapult is gone (its stone was in the air).</param>
/// <param name="Player">The catapult's owner (at a hit: the stone's source player).</param>
[ModApi(Since = "0.4")]
public readonly record struct CatapultContext(MilitarySystem Military, Building? Catapult, int Player)
{
    /// <summary>
    /// The catapults' mechanics: the aim, the rotation, the shot, the ammunition.
    /// </summary>
    public Catapults Catapults => Military.Catapults;
}

/// <summary>
/// <c>military.catapult</c>: what a catapult shoots at and what its stone does (military.md §3.10, village-buildings.md §3.15):
/// whether a building is a target, the candidates around a catapult, the one it takes, and the hit. The catapult's worker
/// (<c>ChooseNextWork</c> mode 5) asks for a target (<see cref="Catapults.SelectCatapultTarget"/>), the building end of a
/// projectile for the hit (<see cref="Catapults.OnCatapultHit"/>); the aim, the rotation and the shot stay the catapults'
/// (<see cref="Catapults"/>). Registered by name; extend it through <see cref="CatapultPolicy"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match. Every step is asked on the simulation
/// thread.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(MilitaryNames.CatapultRegistry, Pieces = true)]
public interface ICatapultPolicy
{
    /// <summary>
    /// Whether <paramref name="target"/> is a target for the context's player (<c>Military::IsValidCatapultTarget</c> S 0055fff0).
    /// </summary>
    bool IsValidTarget(in CatapultContext c, Building target);

    /// <summary>
    /// The targets within <paramref name="range"/> cells of <paramref name="centre"/>, added to <paramref name="into"/> in their
    /// order (<c>CatapultTargetSearch::CollectAll</c> S 00567be0); a building may be listed more than once.
    /// </summary>
    void Candidates(in CatapultContext c, MapPos centre, int range, List<Building> into);

    /// <summary>
    /// The candidate the catapult takes (<c>Catapult::SelectTarget</c> S 00567d20), <c>null</c> for none; asked only with at
    /// least one. The list is the military's, filled for this question: read it, do not keep it.
    /// </summary>
    Building? Select(in CatapultContext c, List<Building> candidates);

    /// <summary>
    /// A stone of <paramref name="p"/> lands on <paramref name="target"/> (<c>Building::OnCatapultHit</c> S 0055e080). The base
    /// game's posts the messages, emits <see cref="BuildingHit"/> and applies the damage; a piece that does not ask the one below
    /// emits <see cref="BuildingHit"/> itself.
    /// </summary>
    void OnHit(in CatapultContext c, Building target, Projectile p);
}

/// <summary>
/// The base game's catapult, <see cref="MilitaryNames.Catapult"/> (<see cref="ICatapultPolicy"/>): the original's decisions at
/// the addresses each step names.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the catapult before it
/// (a constructor taking <see cref="ICatapultPolicy"/>) keeps every step of the mods below it that it does not override, and
/// <c>base.Step</c> goes one mod down. The base game's candidates ask the top's <see cref="IsValidTarget"/>.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(MilitaryNames.Catapult)]
/// public sealed class NearestFirst(ICatapultPolicy below) : CatapultPolicy(below)
/// {
///     public override Building? Select(in CatapultContext c, List<Building> candidates) =>
///         c.Catapult is { } catapult ? candidates.MinBy(b => HexGrid.Distance(b.Cell, catapult.Cell)) : base.Select(c, candidates);
/// }
/// ]]></code>
/// <para>
/// Completeness: S 0055fff0, S 00567be0 (with S 00567ac0, as <c>SelectTarget</c> runs it: no landmass filter, military pass on),
/// S 00567d20 and S 0055e080 complete.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(MilitaryNames.Catapult)]
public class CatapultPolicy : StackedPiece<CatapultPolicy, ICatapultPolicy>, ICatapultPolicy
{
    /// <summary>
    /// The base game's catapult (or a mod's that replaces it).
    /// </summary>
    public CatapultPolicy() { }

    /// <summary>
    /// A catapult over the one registered before it.
    /// </summary>
    protected CatapultPolicy(ICatapultPolicy below) : base(below) { }

    /// <summary>
    /// The one object a military falls back on when no mod of the set registers <see cref="MilitaryNames.Catapult"/>.
    /// </summary>
    internal static CatapultPolicy Base { get; } = new();

    /// <summary>
    /// <c>Military::IsValidCatapultTarget(player)</c> S 0055fff0: the building's cell is explored by the player, its owner is the
    /// player's enemy, it is finished (both remaining amounts at most 0), a fight on it is led by an enemy of the player, and it
    /// is an active military building (<see cref="Catapults.IsActiveMilitaryBuilding"/>).
    /// </summary>
    public virtual bool IsValidTarget(in CatapultContext c, Building target)
    {
        if (Below is { } below) return below.IsValidTarget(c, target);
        int player = c.Player;
        var military = c.Military;
        if (!PlayerTable.IsSlot(player) || !PlayerTable.IsSlot(target.Owner) || !military.Map.InMap(target.Cell)
            || !military.Map.IsExplored(target.Cell, player)) return false;
        var players = military.Players;
        var me = players[player];
        if (!players[target.Owner].IsEnemyOf(me) || !target.Finished) return false;
        if (target.Fight.IsValid && military.FightController.FightOf(target) is { } f && PlayerTable.IsSlot(f.AttackerPlayer)
            && !players[f.AttackerPlayer].IsEnemyOf(me)) return false;
        return Catapults.IsActiveMilitaryBuilding(target);
    }

    /// <summary>
    /// <c>CatapultTargetSearch::CollectAll</c> S 00567be0 as <c>SelectTarget</c> runs it (no landmass filter, military pass on):
    /// the village's catapult list, its territory-building list, the catapult list <b>again</b>, each filtered to types that are
    /// not headquarters, then the territory-building list filtered to headquarters types; each building a target
    /// (<see cref="IsValidTarget"/> of the top) within the range (<c>&lt;=</c>, <c>CollectFromList</c> S 00567ac0). An enemy
    /// catapult is listed twice.
    /// </summary>
    public virtual void Candidates(in CatapultContext c, MapPos centre, int range, List<Building> into)
    {
        if (Below is { } below)
        {
            below.Candidates(c, centre, range, into);
            return;
        }
        var village = c.Military.Village;
        Collect(c, village.CatapultBuildings, false, centre, range, into);
        Collect(c, village.TerritoryBuildings, false, centre, range, into);
        Collect(c, village.CatapultBuildings, false, centre, range, into);
        Collect(c, village.TerritoryBuildings, true, centre, range, into);
    }

    /// <summary>
    /// <c>CatapultTargetSearch::CollectFromList</c> S 00567ac0: the buildings of <paramref name="list"/> in its order that are
    /// targets (<see cref="IsValidTarget"/> of the top), of a headquarters type or not as <paramref name="headquarters"/> says, and
    /// within the range, added to <paramref name="into"/>.
    /// </summary>
    public void Collect(in CatapultContext c, IReadOnlyList<Building> list, bool headquarters, MapPos centre, int range, List<Building> into)
    {
        var top = Top;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (top.IsValidTarget(c, b) && VillageSystem.IsHeadquartersType(b.Definition) == headquarters && HexGrid.Distance(b.Cell, centre) <= range)
                into.Add(b);
        }
    }

    /// <summary>
    /// <c>Catapult::SelectTarget</c> S 00567d20: <c>candidates[targetSeed mod count]</c> (unsigned), the catapult's target seed
    /// (<see cref="Catapults.AimCatapult"/> counts it up at every aim); the first without a catapult.
    /// </summary>
    public virtual Building? Select(in CatapultContext c, List<Building> candidates)
    {
        if (Below is { } below) return below.Select(c, candidates);
        if (candidates.Count == 0) return null;
        uint seed = c.Catapult is { } catapult ? (uint)catapult.Military.Catapult.TargetSeed : 0u;
        return candidates[(int)(seed % (uint)candidates.Count)];
    }

    /// <summary>
    /// <c>Building::OnCatapultHit</c> S 0055e080 (read 2026-10-16): <c>!Building hit by Catapult</c> (type 1, the hit building's
    /// type name) to the owner at the projectile's source cell (<c>MilitaryProjectile +0xc0</c>, the catapult's anchor), posted or
    /// refreshed (<c>PlayerMessages_FindNearWithArgForPlayer</c> + <c>Timer_ResetTo600AndRegister</c> S 005c0230: one row per
    /// catapult, not one per hit); <c>trunc(damage / buildingArmorFactor)</c> of the hit building's owner
    /// (<see cref="Catapults.DamageAfterArmor"/>); when it reaches the hit points, <c>!Building destroyed by Catapult</c> to the
    /// owner at the source cell and <c>!Enemy Building destroyed by Catapult</c> to the attacker at the hit building's anchor (both
    /// posted); then <see cref="BuildingHit"/> [the remake's event] and the damage applied (<c>Hitpoints::ApplyDamage</c>
    /// S 0055b970, not while the cinematic flag is set) through the village's change handler.
    /// </summary>
    public virtual void OnHit(in CatapultContext c, Building target, Projectile p)
    {
        if (Below is { } below)
        {
            below.OnHit(c, target, p);
            return;
        }
        var military = c.Military;
        var village = military.Village;
        village.PostMilitaryMessage(target.Owner, "!Building hit by Catapult", target, p.Source.Cell, refresh: true);
        float armor = military.Sacrifices?.BuildingArmorFactor(target.Owner) ?? 1f;
        int damage = Catapults.DamageAfterArmor(p.Damage, armor);
        bool destroyed = damage >= target.Hitpoints;
        if (destroyed)
        {
            village.PostMilitaryMessage(target.Owner, "!Building destroyed by Catapult", target, p.Source.Cell);
            village.PostMilitaryMessage(p.Source.Player, "!Enemy Building destroyed by Catapult", target);
            target.RemovalReason = RemoveReason.Destroyed;
        }
        bool applied = !military.CinematicActive;
        military.World.Emit(new BuildingHit(target.Id, target.Owner, p.Source.Building, p.Source.Player, applied ? damage : 0, applied && destroyed));
        if (applied) village.ApplyBuildingDamage(target, damage);
    }
}
