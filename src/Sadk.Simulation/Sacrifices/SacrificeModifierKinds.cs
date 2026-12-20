using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// The names of the sacrifice modifiers (<see cref="ISacrificeModifier"/>): the registry, and the base game's fifteen, the
/// original's modifier types 0..14 (<c>type &lt; 0xf</c>, <c>ApplyEffectList</c> S 00663560) under the names of the effects
/// that set them (<see cref="SacrificeEffectNames.Of"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class SacrificeModifierNames
{
    /// <summary>
    /// The registry of the sacrifice modifiers.
    /// </summary>
    public const string Registry = "sacrifice.modifier";

    /// <summary>
    /// The name of one of the original's modifier types 0..14 (<see cref="SacrificeEffectNames.Of"/>); null for any other
    /// type.
    /// </summary>
    public static string? Of(SacrificeEffectType type) => (int)type is >= 0 and < SacrificeModifierSet.BaseCount ? SacrificeEffectNames.Of(type) : null;
}

/// <summary>
/// One modifier's value in one player's table (<see cref="SacrificeModifiers"/>: <c>flags[type]</c>, <c>ownBonus[type]</c>,
/// <c>hostileDivisor[type]</c>), as a modifier's combiner (<see cref="ISacrificeModifier.Own"/>,
/// <see cref="ISacrificeModifier.Hostile"/>) changes it; the table derives <c>effective = ownBonus / hostileDivisor</c> after
/// each call. Neutral: flag 0, the two factors 1.0 (<c>Slot_InitFloatDefaults</c> S 006634f0).
/// </summary>
[ModApi(Since = "0.4")]
public struct SacrificeModifierValue
{
    /// <summary>
    /// <c>flags[type]</c>.
    /// </summary>
    public int Flag;

    /// <summary>
    /// <c>ownBonus[type]</c>.
    /// </summary>
    public float OwnBonus;

    /// <summary>
    /// <c>hostileDivisor[type]</c>.
    /// </summary>
    public float HostileDivisor;
}

/// <summary>
/// A sacrifice modifier, a kind of the sacrifices (docs/remake/mods.md §14.6): a value of every player's modifier table that
/// the running sacrifices set and the game's rules read (a speed factor, an armor factor, a flag), and how an effect's value
/// combines into it: <see cref="Own"/> for a sacrifice of the table's player, <see cref="Hostile"/> for an enemy's
/// (<c>SacrificeModifiers::ApplySacrifice</c> S 00663630). The tables are rebuilt from the running sacrifices whenever one
/// starts or ends (<c>RecomputeModifiers</c> S 00662fb0), so the combiners see every running sacrifice's effects in order. The
/// base game's fifteen are the original's types 0..14 (<see cref="SacrificeModifierNames"/>); a mod adds one under a name of
/// its own with an id of 15 or more, sets it from its effect (<see cref="SacrificeModifiers.Apply"/>) and reads it in its rules
/// (<see cref="SacrificeModifiers.Effective(SacrificeModifier)"/>, the modifier found once with
/// <see cref="SacrificeModifierSet.Named"/>). Derive from one of the original's combiners (<see cref="RaisedPercentModifier"/>,
/// <see cref="LoweredPercentModifier"/>, <see cref="RaisedValueModifier"/>, <see cref="SwitchModifier"/>,
/// <see cref="FlagValueModifier"/>, <see cref="InversePercentModifier"/>) or override the two steps:
/// <code><![CDATA[
/// [SlotImplementation("humanWave.superiority")]
/// public sealed class Superiority : RaisedPercentModifier      // the stronger of two running ones, divided by an enemy's
/// {
///     public override int Id => 15;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(SacrificeModifierNames.Registry, Pieces = true)]
public interface ISacrificeModifier
{
    /// <summary>
    /// The modifier's number, its place in the tables: the original's type 0..14 for the base game's, 15 or more for a mod's.
    /// Unique in the mod set.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// An effect of a sacrifice of the table's own player with the value <paramref name="arg1"/> (<c>ApplyOwnEffect</c>
    /// S 006630b0).
    /// </summary>
    void Own(ref SacrificeModifierValue value, int arg1);

    /// <summary>
    /// An effect of an enemy's sacrifice aimed at the table's player with the value <paramref name="arg1"/>
    /// (<c>ApplyHostileEffect</c> S 006631e0).
    /// </summary>
    void Hostile(ref SacrificeModifierValue value, int arg1);
}

/// <summary>
/// The base of a sacrifice modifier (<see cref="ISacrificeModifier"/>): both steps change nothing (the original's type 0,
/// <c>NoEffect</c>), and the original's combine operations for a step of its own.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class SacrificeModifierKind : ISacrificeModifier
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual void Own(ref SacrificeModifierValue value, int arg1) { }

    /// <inheritdoc/>
    public virtual void Hostile(ref SacrificeModifierValue value, int arg1) { }

    /// <summary>
    /// <c>v = max(v, a / 100)</c> in float32 (<c>SacrificeModifiers_AssignMax</c> S 00663090 over <c>FILD; FDIV double
    /// 100.0</c>, one rounding of <c>a / 100</c>, S 006630b0).
    /// </summary>
    protected static void RaiseToPercent(ref float v, int a)
    {
        float x = a / 100f;
        if (v < x) v = x;
    }

    /// <summary>
    /// <c>v = min(v, a / 100)</c> in float32 (<c>SacrificeModifiers_AssignMin</c> S 00663070).
    /// </summary>
    protected static void LowerToPercent(ref float v, int a)
    {
        float x = a / 100f;
        if (x < v) v = x;
    }

    /// <summary>
    /// <c>v = max(v, a)</c> (<c>SacrificeModifiers_AssignMax</c> S 00663090).
    /// </summary>
    protected static void RaiseTo(ref float v, int a)
    {
        float x = a;
        if (v < x) v = x;
    }

    /// <summary>
    /// <c>v = min(v, 1 / (a / 100))</c> in float32 (<c>ApplyHostileEffect</c> S 006631e0, type 13).
    /// </summary>
    protected static void LowerToInversePercent(ref float v, int a)
    {
        float x = 1f / (a / 100f);
        if (x < v) v = x;
    }
}

/// <summary>
/// The original's types 1, 2, 3, 8, 9, 11: own <c>ownBonus = max(ownBonus, a / 100)</c>, hostile
/// <c>hostileDivisor = max(hostileDivisor, a)</c> (S 006630b0, S 006631e0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class RaisedPercentModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Own(ref SacrificeModifierValue value, int arg1) => RaiseToPercent(ref value.OwnBonus, arg1);

    /// <inheritdoc/>
    public override void Hostile(ref SacrificeModifierValue value, int arg1) => RaiseTo(ref value.HostileDivisor, arg1);
}

/// <summary>
/// The original's types 4 and 5: own <c>ownBonus = min(ownBonus, a / 100)</c>, hostile
/// <c>hostileDivisor = max(hostileDivisor, a)</c> (S 006630b0, S 006631e0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class LoweredPercentModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Own(ref SacrificeModifierValue value, int arg1) => LowerToPercent(ref value.OwnBonus, arg1);

    /// <inheritdoc/>
    public override void Hostile(ref SacrificeModifierValue value, int arg1) => RaiseTo(ref value.HostileDivisor, arg1);
}

/// <summary>
/// The original's type 6: own <c>ownBonus = max(ownBonus, a)</c>, hostile <c>hostileDivisor = max(hostileDivisor, a)</c>
/// (S 006630b0, S 006631e0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class RaisedValueModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Own(ref SacrificeModifierValue value, int arg1) => RaiseTo(ref value.OwnBonus, arg1);

    /// <inheritdoc/>
    public override void Hostile(ref SacrificeModifierValue value, int arg1) => RaiseTo(ref value.HostileDivisor, arg1);
}

/// <summary>
/// The original's types 7, 10, 12: own <c>flags = 1</c>; an enemy's sacrifice changes nothing (S 006630b0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class SwitchModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Own(ref SacrificeModifierValue value, int arg1) => value.Flag = 1;
}

/// <summary>
/// The original's type 14: own <c>flags = a</c>; an enemy's sacrifice changes nothing (S 006630b0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class FlagValueModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Own(ref SacrificeModifierValue value, int arg1) => value.Flag = arg1;
}

/// <summary>
/// The original's type 13: an own sacrifice changes nothing; hostile <c>hostileDivisor = min(hostileDivisor, 1 / (a / 100))</c>
/// (S 006631e0).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class InversePercentModifier : SacrificeModifierKind
{
    /// <inheritdoc/>
    public override void Hostile(ref SacrificeModifierValue value, int arg1) => LowerToInversePercent(ref value.HostileDivisor, arg1);
}

#pragma warning disable CS1591 // each is the original's modifier type of its number (SacrificeEffectType)
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.noEffect")] public sealed class CoreGameNoEffectModifier : SacrificeModifierKind { public override int Id => 0; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.carrierSpeed")] public sealed class CoreGameCarrierSpeedModifier : RaisedPercentModifier { public override int Id => 1; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.soldierArmor")] public sealed class CoreGameSoldierArmorModifier : RaisedPercentModifier { public override int Id => 2; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.soldierDamage")] public sealed class CoreGameSoldierDamageModifier : RaisedPercentModifier { public override int Id => 3; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.productionSpeed")] public sealed class CoreGameProductionSpeedModifier : LoweredPercentModifier { public override int Id => 4; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.archerAttackSpeed")] public sealed class CoreGameArcherAttackSpeedModifier : LoweredPercentModifier { public override int Id => 5; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.archerHitChance")] public sealed class CoreGameArcherHitChanceModifier : RaisedValueModifier { public override int Id => 6; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.minerNeedNoFood")] public sealed class CoreGameMinerNeedNoFoodModifier : SwitchModifier { public override int Id => 7; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.soldierSpeed")] public sealed class CoreGameSoldierSpeedModifier : RaisedPercentModifier { public override int Id => 8; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.shipSpeed")] public sealed class CoreGameShipSpeedModifier : RaisedPercentModifier { public override int Id => 9; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.peaceTime")] public sealed class CoreGamePeaceTimeModifier : SwitchModifier { public override int Id => 10; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.buildingArmor")] public sealed class CoreGameBuildingArmorModifier : RaisedPercentModifier { public override int Id => 11; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.cornDoubleProduction")] public sealed class CoreGameCornDoubleProductionModifier : SwitchModifier { public override int Id => 12; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.workerPause")] public sealed class CoreGameWorkerPauseModifier : InversePercentModifier { public override int Id => 13; }
[ModApi(Since = "0.4"), SlotImplementation("sacrifice.expandTerritory")] public sealed class CoreGameExpandTerritoryModifier : FlagValueModifier { public override int Id => 14; }
#pragma warning restore CS1591

/// <summary>
/// A sacrifice modifier of the match (<see cref="ISacrificeModifier"/>), resolved once per world
/// (<see cref="SacrificeModifierSet"/>): its name, its number and its place in the tables.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SacrificeModifier
{
    internal SacrificeModifier(string name, int index, ISacrificeModifier kind)
    {
        Name = name;
        Index = index;
        Id = kind.Id;
        Kind = kind;
    }

    /// <summary>
    /// The modifier's name (<see cref="SacrificeModifierNames"/>, a mod's own).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// <see cref="ISacrificeModifier.Id"/>.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// The modifier's place in the tables (the modifiers in the order of their ids): the id for the base game's fifteen.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// The modifier's combiner, the top of its name's stack.
    /// </summary>
    public ISacrificeModifier Kind { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>
/// The sacrifice modifiers of a world (<see cref="SacrificeSystem.ModifierKinds"/>): every name of
/// <see cref="SacrificeModifierNames.Registry"/> in the order of their ids, each table's arrays in that order, and the base
/// game's fifteen as typed handles, which the game's rules read (<see cref="SacrificeSystem.ProductionSpeedFactor"/> …).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SacrificeModifierSet
{
    readonly SacrificeModifier[] all;
    readonly Dictionary<string, SacrificeModifier> byName;

    /// <summary>
    /// The original's modifier types (<c>type &lt; 0xf</c>, <c>ApplyEffectList</c> S 00663560).
    /// </summary>
    public const int BaseCount = 15;

    SacrificeModifierSet(SacrificeModifier[] all)
    {
        this.all = all;
        byName = all.ToDictionary(m => m.Name, StringComparer.Ordinal);
        CarrierSpeed = Base(SacrificeEffectType.CarrierSpeed);
        SoldierArmor = Base(SacrificeEffectType.SoldierArmor);
        SoldierDamage = Base(SacrificeEffectType.SoldierDamage);
        ProductionSpeed = Base(SacrificeEffectType.ProductionSpeed);
        ArcherAttackSpeed = Base(SacrificeEffectType.ArcherAttackSpeed);
        ArcherHitChance = Base(SacrificeEffectType.ArcherHitChance);
        MinerNeedNoFood = Base(SacrificeEffectType.MinerNeedNoFood);
        SoldierSpeed = Base(SacrificeEffectType.SoldierSpeed);
        ShipSpeed = Base(SacrificeEffectType.ShipSpeed);
        PeaceTime = Base(SacrificeEffectType.PeaceTime);
        BuildingArmor = Base(SacrificeEffectType.BuildingArmor);
        CornDoubleProduction = Base(SacrificeEffectType.CornDoubleProduction);
        WorkerPause = Base(SacrificeEffectType.WorkerPause);
        ExpandTerritory = Base(SacrificeEffectType.ExpandTerritory);
    }

    // a base game's modifier by its name (its id is its type, Resolve checks)
    SacrificeModifier Base(SacrificeEffectType type) => byName[SacrificeModifierNames.Of(type)!];

    /// <summary>
    /// The modifiers in the order of their ids (the tables' order).
    /// </summary>
    public IReadOnlyList<SacrificeModifier> All => all;

    /// <summary>
    /// The number of modifiers, the length of each table's arrays.
    /// </summary>
    public int Count => all.Length;

    /// <summary>
    /// The modifier registered under <paramref name="name"/>, or null (a dictionary lookup: fetch it once and keep it).
    /// </summary>
    public SacrificeModifier? Named(string name) => byName.GetValueOrDefault(name);

#pragma warning disable CS1591 // each is the original's modifier type of its name
    public SacrificeModifier CarrierSpeed { get; }
    public SacrificeModifier SoldierArmor { get; }
    public SacrificeModifier SoldierDamage { get; }
    public SacrificeModifier ProductionSpeed { get; }
    public SacrificeModifier ArcherAttackSpeed { get; }
    public SacrificeModifier ArcherHitChance { get; }
    public SacrificeModifier MinerNeedNoFood { get; }
    public SacrificeModifier SoldierSpeed { get; }
    public SacrificeModifier ShipSpeed { get; }
    public SacrificeModifier PeaceTime { get; }
    public SacrificeModifier BuildingArmor { get; }
    public SacrificeModifier CornDoubleProduction { get; }
    public SacrificeModifier WorkerPause { get; }
    public SacrificeModifier ExpandTerritory { get; }
#pragma warning restore CS1591

    /// <summary>
    /// The modifiers of a mod set's pieces (a world resolves its own once, <see cref="SacrificeSystem.ModifierKinds"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">a base modifier is missing or under another id, two modifiers share an id,
    /// or a mod's id is below 15</exception>
    public static SacrificeModifierSet Resolve(NamedImplementations named)
    {
        var kinds = new List<(string Name, ISacrificeModifier Kind)>();
        if (named.Registry(SacrificeModifierNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<ISacrificeModifier>(SacrificeModifierNames.Registry, e.Name, out var kind)) kinds.Add((e.Name, kind));
        kinds.Sort((a, b) => a.Kind.Id.CompareTo(b.Kind.Id));
        var all = new SacrificeModifier[kinds.Count];
        for (int i = 0; i < all.Length; i++)
        {
            var (name, kind) = kinds[i];
            if (i > 0 && kind.Id == all[i - 1].Id)
                throw new InvalidOperationException($"the sacrifice modifiers {all[i - 1].Name} and {name} share the id {kind.Id}");
            all[i] = new SacrificeModifier(name, i, kind);
        }
        for (int id = 0; id < BaseCount; id++)
            if (id >= all.Length || all[id].Id != id || all[id].Name != SacrificeModifierNames.Of((SacrificeEffectType)id))
                throw new InvalidOperationException($"the sacrifice modifier {SacrificeModifierNames.Of((SacrificeEffectType)id)} (type {id}) of the base game is missing or has another id (a mod's modifier needs an id of {BaseCount} or more)");
        return new SacrificeModifierSet(all);
    }
}
