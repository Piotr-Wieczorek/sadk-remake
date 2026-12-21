using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The names of the garrison policies (<see cref="IGarrisonPolicy"/>).
/// </summary>
[ModApi]
public static class GarrisonPolicies
{
    /// <summary>
    /// The registry of the garrison policies.
    /// </summary>
    public const string Registry = "garrisonPolicy";

    /// <summary>
    /// The original's policy (<see cref="GarrisonPolicy"/>), which a type that names none runs.
    /// </summary>
    public const string Original = "garrison.original";

    /// <summary>
    /// The policy a building type runs: the name of <see cref="MilitarySection.Garrison"/>, or <see cref="Original"/>.
    /// </summary>
    public static string Of(BuildingDef type) => type.Military.Garrison.Use.Length > 0 ? type.Military.Garrison.Use : Original;
}

/// <summary>
/// The building a garrison policy decides for, in its military.
/// </summary>
[ModApi]
public readonly record struct GarrisonContext(MilitarySystem Military, Building Building)
{
    /// <summary>
    /// The military's garrisons (the links, the presence tests, the levels).
    /// </summary>
    public Garrisons Garrisons => Military.Garrisons;
}

/// <summary>
/// The soldier an exchange orders (<see cref="IGarrisonPolicy.Replacement"/>): <paramref name="Good"/>, through order slot 1
/// (category 4: the supply sends any soldier of the good's kind, <c>OrderSystem_GetAcceptableSoldierGoods</c> S 005619d0,
/// the highest level in its stock, <c>SpawnSoldierForOrder</c> S 00565020) or, <paramref name="Exact"/>, through order slot 2
/// (category 5: exactly the good, as the original's replacement of the wounded orders, <c>Military::ReplaceSoldiers</c>
/// S 00560110).
/// </summary>
[ModApi]
public readonly record struct GarrisonOrder(RegistryEntry Good, bool Exact = false);

/// <summary>
/// How a military building keeps its garrison (military.md §3.1–§3.3, §3.8): a garrison policy, registered by name
/// (<see cref="GarrisonPolicyAttribute"/>) and named by the building type (<see cref="MilitarySection.Garrison"/>, else
/// <see cref="GarrisonPolicies.Original"/>). Its members are the decision points the original's garrison code passes through;
/// the mechanics around them (the orders, the exchanges through the order slots, the links, the cooldowns, the messages)
/// stay the military's. Implement it through <see cref="GarrisonPolicy"/>, the original's, and override what changes.
/// <para>
/// One object serves every match of the mod set: a policy keeps no state of a match. What it needs to remember of a building
/// (a mod's slot levels) lives in a component on the building (<see cref="Building.Component{T}(string)"/>). The base game's
/// policy runs the original's code in its order; a mod that adds or replaces one makes the match remake-only, and the match
/// records it (<see cref="NamedImplementations.Record"/>).
/// </para>
/// </summary>
[ModApi]
[Slot(GarrisonPolicies.Registry, Pieces = true)]
public interface IGarrisonPolicy
{
    /// <summary>
    /// How many soldiers the building holds now (<c>Building::GetHpScaledSoldierCapacity</c> S 0055c1a0); the conquest's room,
    /// the info box's count.
    /// </summary>
    int Capacity(in GarrisonContext g);

    /// <summary>
    /// How many soldiers the allocation keeps in it (<c>Military_GetDesiredGarrisonSize</c> S 00574980).
    /// </summary>
    int WantedSize(in GarrisonContext g);

    /// <summary>
    /// The soldier good the allocation orders while the garrison and its open orders are below <see cref="WantedSize"/>, one
    /// per pass (<c>NMilitary::Allocation::Update</c> S 00574a00); null orders nothing. The order is a building's (category 0):
    /// the supply sends any soldier of the good's kind, the highest level in its stock (S 005619d0, S 00565020); a policy
    /// that wants a level exactly exchanges what arrives (<see cref="Replacement"/> with <see cref="GarrisonOrder.Exact"/>).
    /// </summary>
    RegistryEntry? NextOrder(in GarrisonContext g);

    /// <summary>
    /// The soldier the allocation dismisses while the garrison is above <see cref="WantedSize"/> and the release cooldown is
    /// 0 (<c>Soldiers::FindWeakestSoldier(true)</c> S 00566220); null dismisses nobody.
    /// </summary>
    Soldier? Surplus(in GarrisonContext g);

    /// <summary>
    /// Whether the building takes a soldier of <paramref name="good"/> for its <paramref name="order"/> from a supplier's stock:
    /// the supply sends the highest level of the kind in stock that the policy accepts (<c>SpawnSoldierForOrder</c>
    /// S 00565020, where the original accepts every one).
    /// </summary>
    bool Accepts(in GarrisonContext g, Village.Orders.SettlerOrder order, RegistryEntry good);

    /// <summary>
    /// Whether a garrison soldier belongs where it is (<c>NVillage::Military::Update</c> S 005609b0: every soldier of the
    /// building's kind). While one does not, the upkeep exchanges the misfits and does nothing else.
    /// </summary>
    bool Fits(in GarrisonContext g, Soldier s);

    /// <summary>
    /// The soldier an idle misfit is exchanged for (<c>Military::ExchangeWrongKindSoldiers</c> S 00560190: through order slot 1);
    /// null exchanges it for nothing.
    /// </summary>
    GarrisonOrder? Replacement(in GarrisonContext g, Soldier s);

    /// <summary>
    /// The promotion of the upkeep, every 20th tick of the building away from the far zone (<c>Military::UpgradeLowestSoldier</c>
    /// S 00560250): the soldier and the good it is exchanged for through order slot 0; null promotes nobody.
    /// </summary>
    (Soldier Soldier, RegistryEntry Good)? Promotion(in GarrisonContext g);

    /// <summary>
    /// Whether an attacker standing at the flag of the fight's target (<see cref="GarrisonContext.Building"/>) may enter it
    /// (<c>Fight::CanSoldierEnterTargetBuilding</c> S 00571440).
    /// </summary>
    bool CanEnter(in GarrisonContext g, Fight fight, Soldier s);

    /// <summary>
    /// The building has just been captured by <paramref name="capturer"/> (<c>Military_SoldierCaptureTargetBuilding</c>
    /// S 00571af0): what the garrison keeps of its new owner's first soldier.
    /// </summary>
    void Captured(in GarrisonContext g, Soldier capturer);

    /// <summary>
    /// Whether a soldier that entered the building after its capture is taken into the garrison, open orders cancelled to make
    /// room (<c>Military_TryAssignSoldierToBuilding</c> S 00574c50).
    /// </summary>
    bool TakeIn(in GarrisonContext g, Soldier s);

    /// <summary>
    /// The computer players' threat of the building with its garrison, from the type's <c>bp_setAiThreat</c>
    /// (<c>AI::MilitaryMap</c>'s sector pass, ai-player.md §3.4).
    /// </summary>
    int Threat(in GarrisonContext g, int typeThreat);
}

/// <summary>
/// Registers a garrison policy (<see cref="IGarrisonPolicy"/>) under its name; a later mod's class under the same name wraps
/// the earlier one when its constructor takes <see cref="IGarrisonPolicy"/> (<see cref="StackedPiece{TSelf, TContract}"/>),
/// else replaces it.
/// <code><![CDATA[
/// [SlotImplementation("garrisonslots.slots")]
/// public sealed class SlotPolicy : GarrisonPolicy { ... }
/// ]]></code>
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class GarrisonPolicyAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The original's garrison policy, <see cref="GarrisonPolicies.Original"/>: a building holds up to its HP-scaled soldier
/// limit of soldiers of its kind, fills itself with level-0 soldiers to the owner's zone fraction, promotes its lowest idle
/// soldier toward the tribe's maximum, dismisses the weakest. Each member is the original's code at the address it names; a
/// mod's policy derives from it and overrides what it changes. A policy over the one registered before it under its name
/// (its constructor takes <see cref="IGarrisonPolicy"/>) leaves the members it does not override, and <c>base</c>, to that one.
/// </summary>
[ModApi]
[SlotImplementation(GarrisonPolicies.Original)]
public class GarrisonPolicy : StackedPiece<GarrisonPolicy, IGarrisonPolicy>, IGarrisonPolicy
{
    /// <summary>
    /// The original's policy (or a mod's that replaces a name).
    /// </summary>
    public GarrisonPolicy() { }

    /// <summary>
    /// A policy over the one registered before it under its name.
    /// </summary>
    protected GarrisonPolicy(IGarrisonPolicy below) : base(below) { }

    /// <summary>
    /// The one object a military falls back on when no mod of the set registers <see cref="GarrisonPolicies.Original"/>.
    /// </summary>
    internal static GarrisonPolicy Base { get; } = new();

    /// <summary>
    /// <c>Building::GetHpScaledSoldierCapacity</c> S 0055c1a0: <c>max(1, trunc(hitpointRatio × soldierLimit))</c>.
    /// </summary>
    public virtual int Capacity(in GarrisonContext g) => Below?.Capacity(g) ?? Garrisons.Capacity(g.Building);

    /// <summary>
    /// <c>Military_GetDesiredGarrisonSize</c> S 00574980: <c>max(occupied ? 0 : 1, trunc(capacity × fraction[zone(A)] + 0.5))</c>,
    /// the product in the FPU's precision and the 0.5 the double at S 007d4a90.
    /// </summary>
    public virtual int WantedSize(in GarrisonContext g)
    {
        if (Below is { } below) return below.WantedSize(g);
        var b = g.Building;
        int zone = g.Garrisons.Zone(b.Military.EnemyDistanceA);
        int wanted = (int)(Top.Capacity(g) * (double)g.Garrisons.Fraction(b.Owner, zone) + 0.5);
        int minimum = b.TerritoryActive ? 0 : 1;
        return minimum <= wanted ? wanted : minimum;
    }

    /// <summary>
    /// S 00574a00: the level-0 soldier of the building's kind for the owner's tribe.
    /// </summary>
    public virtual RegistryEntry? NextOrder(in GarrisonContext g) =>
        Below is { } below ? below.NextOrder(g) :
        g.Garrisons.TribeOf(g.Building.Owner) is { } tribe ? SoldierTable.GetSoldier(g.Military.Config, tribe, g.Building.SoldierKind, 0)?.Entry : null;

    /// <summary>
    /// <c>Soldiers::FindWeakestSoldier(true)</c> S 00566220 (<see cref="Weakest"/> among the soldiers present in no fight).
    /// </summary>
    public virtual Soldier? Surplus(in GarrisonContext g) => Below is { } below ? below.Surplus(g) : Weakest(g, true);

    /// <summary>
    /// <c>Soldiers::FindWeakestSoldier(presentOnly)</c> S 00566220: the lowest level (from 5 down, strict, the first of that level
    /// in list order), with <paramref name="presentOnly"/> among the soldiers present in no fight; null for none.
    /// </summary>
    public Soldier? Weakest(in GarrisonContext g, bool presentOnly)
    {
        var garrisons = g.Garrisons;
        var b = g.Building;
        Soldier? best = null;
        int bestLevel = SoldierTable.Levels;
        for (int i = 0; i < b.Military.Garrison.Count; i++)
        {
            if (garrisons.GarrisonAt(b, i) is not { } s) continue;
            if (presentOnly && !garrisons.IsPresentInBuilding(s, false)) continue;
            int level = garrisons.LevelOf(s);
            if (level < bestLevel)
            {
                bestLevel = level;
                best = s;
            }
        }
        return best;
    }

    /// <summary>
    /// S 00565020: every soldier in stock (the highest level is taken).
    /// </summary>
    public virtual bool Accepts(in GarrisonContext g, Village.Orders.SettlerOrder order, RegistryEntry good) => Below?.Accepts(g, order, good) ?? true;

    /// <summary>
    /// S 005609b0 (<c>Soldiers::AllSoldiersOfKind</c>): the soldier is of the building's kind.
    /// </summary>
    public virtual bool Fits(in GarrisonContext g, Soldier s) => Below?.Fits(g, s) ?? s.SoldierKind == g.Building.SoldierKind;

    /// <summary>
    /// S 00560190: the level-0 soldier of the building's kind (<see cref="NextOrder"/>'s good) through order slot 1.
    /// </summary>
    public virtual GarrisonOrder? Replacement(in GarrisonContext g, Soldier s) =>
        Below is { } below ? below.Replacement(g, s) : Top.NextOrder(g) is { } good ? new GarrisonOrder(good) : null;

    /// <summary>
    /// <c>Military::UpgradeLowestSoldier</c> S 00560250: the lowest level among the idle soldiers; below the tribe's maximum of
    /// the building's kind, the first idle soldier of that level and the soldier of the next level of its own kind.
    /// </summary>
    public virtual (Soldier Soldier, RegistryEntry Good)? Promotion(in GarrisonContext g)
    {
        if (Below is { } below) return below.Promotion(g);
        var garrisons = g.Garrisons;
        var b = g.Building;
        var config = g.Military.Config;
        if (garrisons.TribeOf(b.Owner) is not { } tribe) return null;
        int minLevel = SoldierTable.Levels;
        int count = b.Military.Garrison.Count;              // by index: the garrison's iterator is an allocation a question
        for (int i = 0; i < count; i++)
            if (garrisons.GarrisonAt(b, i) is { } s && garrisons.IsIdleInBuilding(s))
            {
                int level = SoldierTable.FindSoldierLevel(config, tribe, s.Profession);
                if (level < minLevel) minLevel = level;
            }
        if (minLevel == SoldierTable.Levels || minLevel >= SoldierTable.GetMaxSoldierLevel(config, tribe, b.SoldierKind)) return null;
        for (int i = 0; i < count; i++)
            if (garrisons.GarrisonAt(b, i) is { } s && garrisons.IsIdleInBuilding(s) && SoldierTable.FindSoldierLevel(config, tribe, s.Profession) == minLevel)
                return SoldierTable.GetSoldier(config, tribe, s.SoldierKind, minLevel + 1)?.Entry is { } good ? (s, good) : null;
        return null;
    }

    /// <summary>
    /// <c>Fight::CanSoldierEnterTargetBuilding</c> S 00571440 with <c>CanSoldierOccupyTarget</c> S 005707d0 and
    /// <c>HasFreeSlotForSoldier</c> S 00576900: the target is the attacker's or the defenders have no engageable soldier; the
    /// soldier is of the required kind (the target's kind when it is the attacker's, else the majority kind of the attackers,
    /// sword on a tie: the kind with the most current attackers, the lowest number on a tie); fewer better attackers of its kind
    /// than the capacity left (<see cref="Capacity"/>).
    /// </summary>
    public virtual bool CanEnter(in GarrisonContext g, Fight fight, Soldier s)
    {
        if (Below is { } below) return below.CanEnter(g, fight, s);
        var target = g.Building;
        var fights = g.Military.FightController;
        bool owned = target.Owner == fight.AttackerPlayer;
        if (!owned && fights.SideHasEngageable(fight, 1)) return false;
        int required = owned ? target.SoldierKind : MajorityKind(fight.Sides[0]);
        if (s.SoldierKind != required) return false;
        int better = 0;
        foreach (var a in fights.SideSoldiers(fight, 0))
            if (a.SoldierKind == s.SoldierKind && a.Building != target.Id && a.HitPoints > s.HitPoints) better++;
        int inside = 0;
        for (int i = 0; i < target.Military.Garrison.Count; i++)
            if (g.Garrisons.GarrisonAt(target, i) is { } soldier && soldier.Player == s.Player) inside++;
        return better < Top.Capacity(g) - inside;
    }

    /// <summary>
    /// The kind a soldier needs to enter a target the attackers have not taken yet (<c>CanSoldierOccupyTarget</c> S 005707d0:
    /// <c>max(0, swords) &lt; bows ? bow : sword</c>): the kind with the most current attackers, the lowest number on a tie.
    /// </summary>
    public static int MajorityKind(FightSoldierList attackers)
    {
        var counts = attackers.CountByKind;
        int best = 0, most = Math.Max(0, counts[0]);
        for (int kind = 1; kind < counts.Count; kind++)
            if (most < counts[kind])
            {
                best = kind;
                most = counts[kind];
            }
        return best;
    }

    /// <summary>
    /// S 00571af0: the captured building takes the capturer's kind.
    /// </summary>
    public virtual void Captured(in GarrisonContext g, Soldier capturer)
    {
        if (Below is { } below) below.Captured(g, capturer);
        else g.Building.SoldierKind = capturer.SoldierKind;
    }

    /// <summary>
    /// <c>Military_TryAssignSoldierToBuilding</c> S 00574c50: while <c>wanted − garrison − orders − 1 &lt; 0</c> an open order is
    /// cancelled; with none left and still negative the soldier is not taken.
    /// </summary>
    public virtual bool TakeIn(in GarrisonContext g, Soldier s)
    {
        if (Below is { } below) return below.TakeIn(g, s);
        var b = g.Building;
        var top = Top;
        while (top.WantedSize(g) - b.Military.Garrison.Count - b.Orders.Count - 1 < 0)
        {
            if (b.Orders.Count == 0) return false;
            g.Military.Village.RemoveOrder(b.Orders[0]);
        }
        return true;
    }

    /// <summary>
    /// <c>AI::MilitaryMap</c>'s sector pass: <c>garrison × (threat / soldierLimit)</c> in integers, the garrison's entries
    /// whether present or not. A type without places (<c>soldierLimit</c> 0, a castle's) has no threat per place: 0 (the
    /// original's pass, S 00586790, skips such a type before it divides; asked here for any building, the rule answers 0
    /// where an integer division would throw).
    /// </summary>
    public virtual int Threat(in GarrisonContext g, int typeThreat) =>
        Below?.Threat(g, typeThreat) ??
        (g.Building.Definition.Military.SoldierLimit is > 0 and var limit ? g.Building.Military.Garrison.Count * (typeThreat / limit) : 0);
}
