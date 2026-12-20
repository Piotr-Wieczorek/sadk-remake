using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The names of the soldier kinds (<see cref="ISoldierKind"/>): the registry and the base game's two, the original's kinds
/// 0 sword and 1 bow (<c>gp_setSoldierType</c>, <c>soldierType_Sword</c> / <c>soldierType_Bow</c>; military.md §2.2).
/// </summary>
[ModApi(Since = "0.4")]
public static class SoldierKindNames
{
    /// <summary>
    /// The registry of the soldier kinds.
    /// </summary>
    public const string Registry = "military.soldierKind";

    /// <summary>
    /// 0: the sword, who fights at its opponent's side in groups of at most six.
    /// </summary>
    public const string Sword = "military.soldier.sword";

    /// <summary>
    /// 1: the bow, who shoots from afar.
    /// </summary>
    public const string Bow = "military.soldier.bow";
}

/// <summary>
/// The kind of a soldier, a kind of the military (docs/remake/mods.md §14.6): the number a soldier good names
/// (<see cref="SoldierSection.Kind"/>, <c>gp_setSoldierType</c>), its place in the military table
/// (<see cref="MilitaryConfigDef.SoldierKinds"/>), a military building's garrison kind (<see cref="Village.Building.SoldierKind"/>),
/// a fight group's kind and the fight's counts by kind; and what the original's fight decides by comparing that number. The
/// base game's two are the original's kinds under its numbers 0 and 1 (<see cref="CoreGameSwordSoldiers"/>,
/// <see cref="CoreGameBowSoldiers"/>). A mod adds a kind under a name of its own with the next number (2, then 3: the numbers of
/// a mod set are 0, 1, 2 … without a gap), the table of its soldiers at that place of the military table, and soldier goods that
/// name it; its soldiers then garrison a building of its kind, are sent to attack from it and fight, by the base game's rules
/// that its flags choose. The base game's interface, barracks and buildings know its own two kinds (decision 5 of
/// docs/remake/mod-api.md §4): what a mod's kind needs there (a button, its training, the building that wants it:
/// <see cref="Garrisons.ChangeSoldierKind"/>) is the mod's work.
/// <code><![CDATA[
/// [SlotImplementation("pikes.pikemen")]
/// public sealed class Pikemen : SoldierKindBase
/// {
///     public override int Id => 2;          // after the base game's sword and bow
///     public override int GroupCap => 3;    // at most three pikemen on one enemy
/// }
/// ]]></code>
/// A kind is behaviour (its group's strike, its gathering place), so it is a piece and not a definition: no entry of the registry,
/// out of its checksum, recorded in the match identity only when a mod registers one. A class with a parameterless constructor
/// under a base name replaces that kind (its number must stay the same).
/// </summary>
[ModApi(Since = "0.4")]
[Slot(SoldierKindNames.Registry, Pieces = true)]
public interface ISoldierKind
{
    /// <summary>
    /// The kind's number: the original's 0 and 1 for the base game's, the next ones for a mod's. The kinds of a mod set are
    /// numbered 0, 1, 2 … without a gap; the number is what saves, goods and the military table hold.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The kind fights from afar, as the original's bow: its soldiers shoot unless their good's <see cref="SoldierSection.Reach"/>
    /// says otherwise, and the fight treats its groups as the bow's (their members hold their cells,
    /// <c>Fight::IsCellFreeForGroup</c> S 00571300; their range shapes the gathering positions, S 00576fb0; they gather beside
    /// the side's slot, S 00576b80). A kind that does not is fought as the original's sword: its groups hold their cell
    /// (<c>Fight::IsCellFree</c> S 005711e0), the enemy fights its soldiers first (<c>FightAssigner::Update</c> S 00577ec0), a side
    /// without soldiers of such kinds sets the gathering mode (S 00577210) and opens fire at the start (S 005715a0), and its
    /// soldiers approach their opponent (<c>Fight::ComputeSoldierFightCell</c> S 005728e0).
    /// </summary>
    bool Ranged { get; }

    /// <summary>
    /// The most soldiers of the kind on one enemy (<c>FightGroupSizePlan::Init</c> S 00578aa0: the sword's 6, with one group of
    /// that size per enemy once there are six per enemy or more); 0 for no cap (the bow's).
    /// </summary>
    int GroupCap { get; }

    /// <summary>
    /// How many soldiers of the kind a depot under attack makes from its stock per round (<c>Military_SpawnAllStockedSoldiers</c>
    /// S 005750e0: two swords, then one bow, round after round; the kinds in the order of their numbers).
    /// </summary>
    int DepotSpawnsPerRound { get; }

    /// <summary>
    /// The multiplier of a strike by a member of a group of the kind (<c>FightGroup::GetStrikeMultiplier</c> S 005735b0).
    /// </summary>
    float StrikeMultiplier(in GroupStrikeQuery query);

    /// <summary>
    /// The gathering slot of a soldier of the kind (0 centre, 1 far, 2 near: <c>MilitaryFight_PickGatheringSlot</c> S 00576b80),
    /// on <paramref name="side"/> (0 attackers, 1 defenders) whose slot is <paramref name="sideSlot"/>; <paramref name="ranged"/>
    /// whether the soldier fights from afar (its good's reach, or the group's kind for a group's cell).
    /// </summary>
    int GatheringSlot(int side, int sideSlot, bool ranged);
}

/// <summary>
/// The query of <see cref="ISoldierKind.StrikeMultiplier"/>: the striker's owner, whether it fights from afar
/// (<see cref="Settlers.Soldier.IsRanged"/>), its group's members standing, its good's hit damage, its group target's armour (null
/// without a target that resolves), whether the group's target resolves, and the superiority per extra member (the world's
/// <c>military.groupSuperiority</c> for a soldier that fights at close quarters, the constant 0.2 for one that shoots).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct GroupStrikeQuery(int Player, bool Ranged, int Standing, int HitDamage, int? TargetArmor, bool TargetValid,
    double Superiority);

/// <summary>
/// The base of a soldier kind (<see cref="ISoldierKind"/>): a kind that fights at close quarters without a group cap, one
/// soldier per depot round, the original's group multiplier and gathering slot.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class SoldierKindBase : ISoldierKind
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual bool Ranged => false;

    /// <inheritdoc/>
    public virtual int GroupCap => 0;

    /// <inheritdoc/>
    public virtual int DepotSpawnsPerRound => 1;

    /// <summary>
    /// <c>FightGroup::GetStrikeMultiplier</c> S 005735b0 (<see cref="StrikeRules.StrikeMultiplier(bool, int, int, int?, bool, double)"/>):
    /// 1 for a soldier that shoots, the group's formula for one that fights at close quarters.
    /// </summary>
    public virtual float StrikeMultiplier(in GroupStrikeQuery query) =>
        StrikeRules.StrikeMultiplier(query.Ranged, query.Standing, query.HitDamage, query.TargetArmor, query.TargetValid, query.Superiority);

    /// <summary>
    /// <c>MilitaryFight_PickGatheringSide</c> S 00576b80: a soldier that fights at close quarters the side's slot; one that shoots,
    /// an attacker slot 1 when the side's slot is 0, else 0; a defender slot 2 when the side's slot is 0, else 0.
    /// </summary>
    public virtual int GatheringSlot(int side, int sideSlot, bool ranged)
    {
        if (!ranged) return sideSlot;
        if (side == 0) return sideSlot == 0 ? 1 : 0;
        return sideSlot == 0 ? 2 : 0;
    }
}

/// <summary>
/// The original's kind 0, the sword (<see cref="SoldierKindNames.Sword"/>): at close quarters, at most
/// <c>6</c> on one enemy (<c>FightGroupSizePlan::Init</c> S 00578aa0), two per round from a depot's stock (S 005750e0).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(SoldierKindNames.Sword)]
public sealed class CoreGameSwordSoldiers : SoldierKindBase
{
    /// <inheritdoc/>
    public override int Id => SoldierKind.Sword;

    /// <summary>
    /// The sword group cap of <c>FightGroupSizePlan::Init</c> S 00578aa0.
    /// </summary>
    public override int GroupCap => 6;

    /// <summary>
    /// The two swords of each round of <c>Military_SpawnAllStockedSoldiers</c> S 005750e0.
    /// </summary>
    public override int DepotSpawnsPerRound => 2;
}

/// <summary>
/// The original's kind 1, the bow (<see cref="SoldierKindNames.Bow"/>): from afar, without a group cap, one per round from a
/// depot's stock (S 005750e0).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(SoldierKindNames.Bow)]
public sealed class CoreGameBowSoldiers : SoldierKindBase
{
    /// <inheritdoc/>
    public override int Id => SoldierKind.Bow;

    /// <inheritdoc/>
    public override bool Ranged => true;
}

/// <summary>
/// A soldier kind of the match (<see cref="ISoldierKind"/>), resolved once per world (<see cref="MilitarySystem.Kinds"/>): its name,
/// its number and its data read into fields; its behaviour (<see cref="Kind"/>) asked per strike and per gathering.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoldierKind
{
    /// <summary>
    /// The original's kind 0, the sword (<see cref="SoldierKindNames.Sword"/>).
    /// </summary>
    public const int Sword = 0;

    /// <summary>
    /// The original's kind 1, the bow (<see cref="SoldierKindNames.Bow"/>).
    /// </summary>
    public const int Bow = 1;

    /// <summary>
    /// The kind <paramref name="kind"/> under its name, read into fields (the world resolves its kinds itself,
    /// <see cref="MilitarySystem.Kinds"/>).
    /// </summary>
    public SoldierKind(string name, ISoldierKind kind)
    {
        Name = name;
        Kind = kind;
        Id = kind.Id;
        Ranged = kind.Ranged;
        GroupCap = kind.GroupCap;
        DepotSpawnsPerRound = kind.DepotSpawnsPerRound;
    }

    /// <summary>
    /// The kind's name (<see cref="SoldierKindNames"/>, a mod's own).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The piece behind the kind.
    /// </summary>
    public ISoldierKind Kind { get; }

    /// <summary>
    /// <see cref="ISoldierKind.Id"/>: the kind's place in every per-kind array of the match.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// <see cref="ISoldierKind.Ranged"/>.
    /// </summary>
    public bool Ranged { get; }

    /// <summary>
    /// <see cref="ISoldierKind.GroupCap"/>.
    /// </summary>
    public int GroupCap { get; }

    /// <summary>
    /// <see cref="ISoldierKind.DepotSpawnsPerRound"/>.
    /// </summary>
    public int DepotSpawnsPerRound { get; }

    /// <summary>
    /// The base game's kinds (<see cref="SoldierKindNames"/>) are the original's two.
    /// </summary>
    public static int BaseCount => 2;

    /// <summary>
    /// Whether a soldier of the good fights from afar: its <see cref="SoldierSection.Reach"/>, else this kind's
    /// <see cref="Ranged"/>.
    /// </summary>
    public bool FightsFromAfar(SoldierSection good) => good.Reach switch
    {
        SoldierReach.Ranged => true,
        SoldierReach.Melee => false,
        _ => Ranged,
    };

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";

    /// <summary>
    /// The soldier kinds of a world: every name of <see cref="SoldierKindNames.Registry"/>, in the order of their numbers.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base kind is missing, two kinds share a number, the numbers have a gap, a
    /// kind's group cap or depot count is negative, or a soldier good of the registry names a kind no mod registers</exception>
    internal static SoldierKind[] Resolve(NamedImplementations named, Registry? registry)
    {
        var kinds = new List<SoldierKind>();
        if (named.Registry(SoldierKindNames.Registry) is { } slots)
            foreach (var e in slots.Entries)
                if (named.TryGet<ISoldierKind>(SoldierKindNames.Registry, e.Name, out var kind)) kinds.Add(new SoldierKind(e.Name, kind));
        kinds.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < kinds.Count; i++)
        {
            var k = kinds[i];
            if (i > 0 && k.Id == kinds[i - 1].Id)
                throw new InvalidOperationException($"the soldier kinds {kinds[i - 1].Name} and {k.Name} share the number {k.Id}");
            if (k.Id != i)
                throw new InvalidOperationException(i < BaseCount
                    ? $"the soldier kind {i} of the base game is missing (a mod's kind needs the number {BaseCount} or more)"
                    : $"no soldier kind has the number {i}, but {k.Name} has {k.Id}: the kinds are numbered without a gap");
            if (k.GroupCap < 0 || k.DepotSpawnsPerRound < 0)
                throw new InvalidOperationException($"the soldier kind {k.Name} has a negative group cap or depot count");
        }
        if (kinds.Count < BaseCount) throw new InvalidOperationException($"the soldier kind {kinds.Count} of the base game is missing");
        if (registry is not null)
            foreach (var e in registry.Entries(BaseKinds.Good))
                if (e.Definition is GoodDef { Type: GoodType.Settler, SettlerType: SettlerType.Soldier, Soldier.Kind: var n } && (n < 0 || n >= kinds.Count))
                    throw new InvalidOperationException($"the soldier good {e.Key} names the soldier kind {n}, which no mod registers");
        return kinds.ToArray();
    }
}
