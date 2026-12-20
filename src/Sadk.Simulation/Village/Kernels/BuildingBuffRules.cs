using Core.Game.Sacrifices;
using Core.Game.Work;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

/// <summary>
/// What a buff test reads: the owner's sacrifice modifier table (<see cref="ISacrificesView"/>) and whether the building is an
/// active military building. Read from the sacrifices view itself (what the presentation's per-frame test passes, without an
/// allocation) or through two lookups (a table of a test's own).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct BuffInputs
{
    readonly ISacrificesView? sacrifices;
    readonly Func<int, float>? effective;
    readonly Func<int, int>? flag;

    /// <summary>
    /// The inputs over the owner's row of the sacrifices view.
    /// </summary>
    /// <param name="modifiers">the match's sacrifice modifiers (<see cref="SacrificeSystem.ModifierKinds"/>), whose handles the
    /// tests read</param>
    /// <param name="sacrifices">the view whose <see cref="ISacrificesView.Effective"/> and <see cref="ISacrificesView.Flag"/>
    /// of <paramref name="owner"/> the tests read</param>
    /// <param name="owner">the building's owner, for the table and the product rule's query</param>
    /// <param name="activeMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
    /// <param name="productAmount">the match's rule <c>production.productAmount</c> (<see cref="IWorldView.Rules"/>), which
    /// <c>GetEntryWithModifiers</c> S 00661c50 asks; null: core.game's own
    /// (<see cref="Core.Game.Rules.CoreGameProductAmount"/>)</param>
    public BuffInputs(SacrificeModifierSet modifiers, ISacrificesView sacrifices, int owner, bool activeMilitary, IProductAmountRule? productAmount = null)
    {
        Modifiers = modifiers;
        this.sacrifices = sacrifices;
        Owner = owner;
        ActiveMilitary = activeMilitary;
        ProductAmount = productAmount;
    }

    /// <summary>
    /// The inputs over two lookups of the owner's table.
    /// </summary>
    /// <param name="modifiers">the match's sacrifice modifiers, whose places the lookups take</param>
    /// <param name="effective">the owner's <c>effective[index]</c></param>
    /// <param name="flag">the owner's <c>flags[index]</c></param>
    /// <param name="activeMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
    /// <param name="owner">the building's owner, for the product rule's query</param>
    /// <param name="productAmount">the match's rule <c>production.productAmount</c>; null: core.game's own</param>
    public BuffInputs(SacrificeModifierSet modifiers, Func<int, float> effective, Func<int, int> flag, bool activeMilitary, int owner = 0,
        IProductAmountRule? productAmount = null)
    {
        Modifiers = modifiers;
        this.effective = effective;
        this.flag = flag;
        ActiveMilitary = activeMilitary;
        Owner = owner;
        ProductAmount = productAmount;
    }

    /// <summary>
    /// The match's sacrifice modifiers: the handles a test reads (<see cref="SacrificeModifierSet.MinerNeedNoFood"/> …).
    /// </summary>
    public SacrificeModifierSet Modifiers { get; }

    /// <summary>
    /// <c>Military::IsActiveMilitaryBuilding</c> S 0055fea0.
    /// </summary>
    public bool ActiveMilitary { get; }

    /// <summary>
    /// The building's owner, for the product rule's query.
    /// </summary>
    public int Owner { get; }

    /// <summary>
    /// The match's rule <c>production.productAmount</c>; null: core.game's own.
    /// </summary>
    public IProductAmountRule? ProductAmount { get; }

    /// <summary>
    /// The owner's <c>effective[type]</c> of a modifier.
    /// </summary>
    public float Effective(SacrificeModifier modifier) => sacrifices is { } s ? s.Effective(Owner, modifier.Index) : effective!(modifier.Index);

    /// <summary>
    /// The owner's <c>flags[type]</c> of a modifier.
    /// </summary>
    public int Flag(SacrificeModifier modifier) => sacrifices is { } s ? s.Flag(Owner, modifier.Index) : flag!(modifier.Index);
}

/// <summary>
/// The names of the building buffs (<see cref="IBuildingBuff"/>): the registry and the base game's six, the original's effect
/// handles of <c>S2CG::Building</c> (<c>fxShipSpeedUpA</c>, <c>fxBuildingArmor</c>, <c>fxShipSpeedUpB</c>,
/// <c>fxSacrificeBuff</c>, <c>fxScaleBuff</c>, <c>fxWorkerPause</c>) in the order <c>Building::Update</c> S 006abcf0 tests
/// them.
/// </summary>
[ModApi(Since = "0.4")]
public static class BuildingBuffNames
{
    /// <summary>
    /// The registry of the building buffs.
    /// </summary>
    public const string Registry = "village.buildingBuff";

    /// <summary>
    /// 0: a mine whose miners need no food.
    /// </summary>
    public const string MinersFed = "village.buff.minersFed";

    /// <summary>
    /// 1: an active military building whose catapult damage is scaled down.
    /// </summary>
    public const string Armor = "village.buff.armor";

    /// <summary>
    /// 2: a territory building whose range is changed.
    /// </summary>
    public const string Territory = "village.buff.territory";

    /// <summary>
    /// 3: a farm whose product is doubled.
    /// </summary>
    public const string Product = "village.buff.product";

    /// <summary>
    /// 4: a producer whose production time is scaled.
    /// </summary>
    public const string ProductionTime = "village.buff.productionTime";

    /// <summary>
    /// 5: a producer whose workers' rest is lengthened.
    /// </summary>
    public const string WorkerPause = "village.buff.workerPause";

    /// <summary>
    /// The effect of every base buff but two (the string at S 007fa390).
    /// </summary>
    public const string SpeedUpEffect = "ShipSpeedUp";

    /// <summary>
    /// The armor buff's effect (S 007fa82c).
    /// </summary>
    public const string ArmorEffect = "BuildingArmor";

    /// <summary>
    /// The rest buff's effect (S 007fa820).
    /// </summary>
    public const string PauseEffect = "WorkerPause";
}

/// <summary>
/// A building buff, a kind of the village (docs/remake/mods.md §14.6): a test of a building over its owner's sacrifice
/// modifiers (<see cref="BuffInputs"/>), and the effect the presentation plays on the building while the test holds
/// (<c>S2CG::Building::Update</c> S 006abcf0: run every frame for a building without a scaffold whose <c>showEffects</c> is
/// set; the effect starts while the test holds and stops while it does not, and a test that does not concern the building's
/// type leaves its handle alone). The simulation tests every building whose drawing inputs it announces
/// (<see cref="BuildingRenderInputs.Buffs"/>) and the presentation starts and stops the effects by the buffs' places. The base
/// game's six are the original's (<see cref="BuildingBuffNames"/>, ids 0..5); a mod adds one under a name of its own with an
/// id of 6 or more (at most <see cref="BuildingBuffState.MaxBuffs"/> in a mod set: the tests travel as bits):
/// <code><![CDATA[
/// [SlotImplementation("humanWave.superiorityBuff")]
/// public sealed class SuperiorityBuff : BuildingBuffKind
/// {
///     public override int Id => 6;
///     public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at) =>
///         at.ActiveMilitary ? at.Effective(at.Modifiers.Named("humanWave.superiority")!) > 1f : null;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(BuildingBuffNames.Registry, Pieces = true)]
public interface IBuildingBuff
{
    /// <summary>
    /// The buff's number, its place among the buffs (the bit of <see cref="BuildingBuffState"/>): the original's 0..5 for the
    /// base game's, 6 or more for a mod's. Unique in the mod set.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The particle effect the presentation plays on the building while the buff holds (a name of the effect library).
    /// </summary>
    string Effect { get; }

    /// <summary>
    /// Null when the buff's test does not concern the building's type (its effect is left alone), else whether the buff
    /// holds. A pure function of its arguments: no state, no random draw.
    /// </summary>
    bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at);
}

/// <summary>
/// The base of a building buff (<see cref="IBuildingBuff"/>): the original's common effect
/// (<see cref="BuildingBuffNames.SpeedUpEffect"/>).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class BuildingBuffKind : IBuildingBuff
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual string Effect => BuildingBuffNames.SpeedUpEffect;

    /// <inheritdoc/>
    public abstract bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at);
}

/// <summary>
/// 0: a mine, that is <c>size == 8</c> (<c>SizeMine</c>) and working mode 6 (<c>Producing</c>; S 006abcf0 compares
/// <c>+0x3c</c> and <c>+0x80</c>; <see cref="IWorkBehaviour.IsMine"/> of the type's work); holds unless <c>MinersNeedFood</c>
/// (S 00663430: <c>flags[7] != 1</c>).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.MinersFed)]
public sealed class CoreGameMinersFedBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 0;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at) =>
        work.IsMine(def) ? at.Flag(at.Modifiers.MinerNeedNoFood) == 1 : null;
}

/// <summary>
/// 1: an active military building; holds while <c>ScaleCatapultDamage(100)</c> (S 006633f0: <c>trunc(100 / effective[11])</c>)
/// is below 100. An armor factor not above 0 (a mod's sacrifices view; core.game's is above 0) is no armor: no buff.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.Armor)]
public sealed class CoreGameArmorBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 1;

    /// <inheritdoc/>
    public override string Effect => BuildingBuffNames.ArmorEffect;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at) =>
        at.ActiveMilitary ? at.Effective(at.Modifiers.BuildingArmor) is var armor && armor > 0f && (int)(100f / armor) < 100 : null;
}

/// <summary>
/// 2: a territory building; holds while <c>GetTerritoryRange</c> (S 006634d0: <c>territoryRange + flags[14]</c> for a type
/// with <c>territoryRange &gt; 0</c>) differs from <c>territoryRange</c>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.Territory)]
public sealed class CoreGameTerritoryBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 2;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        if (!def.Military.TerritoryBuilding) return null;
        int range = def.Military.TerritoryRange;
        return (range > 0 ? range + at.Flag(at.Modifiers.ExpandTerritory) : range) != range;
    }
}

/// <summary>
/// 3: working mode 2; holds while <c>GetEntryWithModifiers</c> of product slot 0 (S 00661c50, the rule
/// <c>production.productAmount</c>: the corn doubling) differs from the slot. The test reads the data value, as the rule does.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.Product)]
public sealed class CoreGameProductBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 3;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        var p = def.Production;
        if (p.WorkingMode != BuildingWorkingMode.Farming) return null;
        return ProductionRules.ProductOutput(def, 0, at.Owner, at.Flag(at.Modifiers.CornDoubleProduction),
                   at.ProductAmount ?? Core.Game.Rules.CoreGameProductAmount.Instance) is { } o
               && o.Amount != p.Product.Amount;
    }
}

/// <summary>
/// 4: a type with a product in slot 0 (<c>HasGoods(0)</c>); holds while <c>GetProductionTime</c> (S 00663390,
/// <see cref="ProductionRules.Duration"/>) differs from <c>productionTime</c>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.ProductionTime)]
public sealed class CoreGameProductionTimeBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 4;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at) =>
        def.Production.Product.Good is { IsResolved: true }
            ? ProductionRules.Duration(def, work, at.Effective(at.Modifiers.ProductionSpeed)) != def.Production.ProductionTime
            : null;
}

/// <summary>
/// 5: a type with a product in slot 0; holds while <c>restTime</c> is below <c>trunc(restTime · effective[13])</c>
/// (S 00663410).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(BuildingBuffNames.WorkerPause)]
public sealed class CoreGameWorkerPauseBuff : BuildingBuffKind
{
    /// <inheritdoc/>
    public override int Id => 5;

    /// <inheritdoc/>
    public override string Effect => BuildingBuffNames.PauseEffect;

    /// <inheritdoc/>
    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        var p = def.Production;
        return p.Product.Good is { IsResolved: true } ? p.RestTime < (int)(p.RestTime * at.Effective(at.Modifiers.WorkerPause)) : null;
    }
}

/// <summary>
/// The building buffs of a mod set (<see cref="IBuildingBuff"/>): every name of <see cref="BuildingBuffNames.Registry"/> in
/// the order of their ids, each buff's place its bit in <see cref="BuildingBuffState"/>. The simulation and the presentation
/// resolve the same from the match's pieces (<see cref="World.Named"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class BuildingBuffSet
{
    readonly (string Name, IBuildingBuff Kind)[] all;

    BuildingBuffSet((string, IBuildingBuff)[] all) => this.all = all;

    /// <summary>
    /// The buffs, in the order of their ids.
    /// </summary>
    public int Count => all.Length;

    /// <summary>
    /// The buff at a place (its bit).
    /// </summary>
    public IBuildingBuff this[int index] => all[index].Kind;

    /// <summary>
    /// The name of the buff at a place.
    /// </summary>
    public string NameAt(int index) => all[index].Name;

    /// <summary>
    /// The place of the buff registered under <paramref name="name"/>, or −1.
    /// </summary>
    public int IndexOf(string name) => Array.FindIndex(all, b => b.Name == name);

    /// <summary>
    /// The tests of every buff of the set, in their order (the order <c>Building::Update</c> S 006abcf0 runs the original's).
    /// </summary>
    public BuildingBuffState All(BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        uint applies = 0, holds = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].Kind.Runs(def, work, at) is not { } runs) continue;
            applies |= 1u << i;
            if (runs) holds |= 1u << i;
        }
        return new BuildingBuffState(applies, holds);
    }

    /// <summary>
    /// The buffs of a mod set's pieces.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base buff is missing or under another id, two buffs share an id, a mod's
    /// id is below 6, or the set has more than <see cref="BuildingBuffState.MaxBuffs"/></exception>
    public static BuildingBuffSet Resolve(NamedImplementations named)
    {
        var kinds = new List<(string Name, IBuildingBuff Kind)>();
        if (named.Registry(BuildingBuffNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IBuildingBuff>(BuildingBuffNames.Registry, e.Name, out var kind)) kinds.Add((e.Name, kind));
        kinds.Sort((a, b) => a.Kind.Id.CompareTo(b.Kind.Id));
        for (int i = 1; i < kinds.Count; i++)
            if (kinds[i].Kind.Id == kinds[i - 1].Kind.Id)
                throw new InvalidOperationException($"the building buffs {kinds[i - 1].Name} and {kinds[i].Name} share the id {kinds[i].Kind.Id}");
        string[] baseNames = { BuildingBuffNames.MinersFed, BuildingBuffNames.Armor, BuildingBuffNames.Territory, BuildingBuffNames.Product,
            BuildingBuffNames.ProductionTime, BuildingBuffNames.WorkerPause };
        for (int id = 0; id < baseNames.Length; id++)
            if (id >= kinds.Count || kinds[id].Kind.Id != id || kinds[id].Name != baseNames[id])
                throw new InvalidOperationException($"the building buff {baseNames[id]} (id {id}) of the base game is missing or has another id (a mod's buff needs an id of {baseNames.Length} or more)");
        if (kinds.Count > BuildingBuffState.MaxBuffs)
            throw new InvalidOperationException($"the mod set has {kinds.Count} building buffs, more than {BuildingBuffState.MaxBuffs}");
        return new BuildingBuffSet(kinds.ToArray());
    }
}
