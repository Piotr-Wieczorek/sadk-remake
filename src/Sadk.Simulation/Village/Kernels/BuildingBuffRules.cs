using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

/// <summary>
/// What a buff test reads: the owner's sacrifice modifier table (<see cref="ISacrificesView"/>) and whether the building is an
/// active military building. Read from the sacrifices view itself (what the presentation's per-frame test passes, without an
/// allocation) or through two lookups (a table of a test's own).
/// </summary>
public readonly record struct BuffInputs
{
    readonly ISacrificesView? sacrifices;
    readonly Func<int, float>? effective;
    readonly Func<int, int>? flag;

    /// <summary>
    /// The inputs over the owner's row of the sacrifices view.
    /// </summary>
    /// <param name="sacrifices">the view whose <see cref="ISacrificesView.Effective"/> and <see cref="ISacrificesView.Flag"/>
    /// of <paramref name="owner"/> the tests read</param>
    /// <param name="owner">the building's owner, for the table and the product rule's query</param>
    /// <param name="activeMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
    /// <param name="productAmount">the match's rule <c>production.productAmount</c> (<see cref="IWorldView.Rules"/>), which
    /// <c>GetEntryWithModifiers</c> S 00661c50 asks; null: core.game's own
    /// (<see cref="Core.Game.Rules.CoreGameProductAmount"/>)</param>
    public BuffInputs(ISacrificesView sacrifices, int owner, bool activeMilitary, IProductAmountRule? productAmount = null)
    {
        this.sacrifices = sacrifices;
        Owner = owner;
        ActiveMilitary = activeMilitary;
        ProductAmount = productAmount;
    }

    /// <summary>
    /// The inputs over two lookups of the owner's table.
    /// </summary>
    /// <param name="effective">the owner's <c>effective[type]</c></param>
    /// <param name="flag">the owner's <c>flags[type]</c></param>
    /// <param name="activeMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
    /// <param name="owner">the building's owner, for the product rule's query</param>
    /// <param name="productAmount">the match's rule <c>production.productAmount</c>; null: core.game's own</param>
    public BuffInputs(Func<int, float> effective, Func<int, int> flag, bool activeMilitary, int owner = 0,
        IProductAmountRule? productAmount = null)
    {
        this.effective = effective;
        this.flag = flag;
        ActiveMilitary = activeMilitary;
        Owner = owner;
        ProductAmount = productAmount;
    }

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
    /// The owner's <c>effective[type]</c>.
    /// </summary>
    public float Effective(int type) => sacrifices is { } s ? s.Effective(Owner, type) : effective!(type);

    /// <summary>
    /// The owner's <c>flags[type]</c>.
    /// </summary>
    public int Flag(int type) => sacrifices is { } s ? s.Flag(Owner, type) : flag!(type);
}

/// <summary>
/// The buff tests of <c>S2CG::Building::Update</c> S 006abcf0 (run every frame for a building without a scaffold whose
/// <c>showEffects</c> is set; the presentation starts each buff's effect while its test holds and stops it while it does not,
/// and leaves the handle of a test that does not concern the building's type alone).
/// </summary>
public static class BuildingBuffRules
{
    /// <summary>
    /// Whether a buff's test concerns a building type at all, and if so whether the buff holds:
    /// <list type="bullet">
    /// <item><description><see cref="BuildingBuff.MinersFed"/>: a mine, that is <c>size == 8</c> (<c>SizeMine</c>) and working
    /// mode 6 (<c>Producing</c>; S 006abcf0 compares <c>+0x3c</c> and <c>+0x80</c>; <see cref="IWorkBehaviour.IsMine"/> of the
    /// type's <paramref name="work"/>); holds unless <c>MinersNeedFood</c>
    /// (S 00663430: <c>flags[7] != 1</c>).</description></item>
    /// <item><description><see cref="BuildingBuff.Armor"/>: an active military building; holds while
    /// <c>ScaleCatapultDamage(100)</c> (S 006633f0: <c>trunc(100 / effective[11])</c>) is below 100.</description></item>
    /// <item><description><see cref="BuildingBuff.Territory"/>: a territory building; holds while <c>GetTerritoryRange</c>
    /// (S 006634d0: <c>territoryRange + flags[14]</c> for a type with <c>territoryRange &gt; 0</c>) differs from
    /// <c>territoryRange</c>.</description></item>
    /// <item><description><see cref="BuildingBuff.Product"/>: working mode 2; holds while <c>GetEntryWithModifiers</c> of product
    /// slot 0 (S 00661c50, the rule <c>production.productAmount</c>: the corn doubling) differs from the slot. The test reads
    /// the data value, as the rule does.</description></item>
    /// <item><description><see cref="BuildingBuff.ProductionTime"/>: a type with a product in slot 0 (<c>HasGoods(0)</c>); holds
    /// while <c>GetProductionTime</c> (S 00663390, <see cref="ProductionRules.Duration"/>) differs from <c>productionTime</c>.</description></item>
    /// <item><description><see cref="BuildingBuff.WorkerPause"/>: a type with a product in slot 0; holds while <c>restTime</c> is
    /// below <c>trunc(restTime · effective[13])</c> (S 00663410).</description></item>
    /// </list>
    /// </summary>
    public static bool? Runs(BuildingBuff buff, BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        var p = def.Production;
        bool hasProduct = p.Product.Good is { IsResolved: true };
        switch (buff)
        {
            case BuildingBuff.MinersFed:
                if (!work.IsMine(def)) return null;
                return at.Flag((int)SacrificeEffectType.MinerNeedNoFood) == 1;
            case BuildingBuff.Armor:
                if (!at.ActiveMilitary) return null;
                // an armor factor not above 0 (a mod's sacrifices view; core.game's is above 0) is no armor: no buff
                return at.Effective((int)SacrificeEffectType.BuildingArmor) is var armor && armor > 0f && (int)(100f / armor) < 100;
            case BuildingBuff.Territory:
                if (!def.Military.TerritoryBuilding) return null;
                int range = def.Military.TerritoryRange;
                return (range > 0 ? range + at.Flag((int)SacrificeEffectType.ExpandTerritory) : range) != range;
            case BuildingBuff.Product:
                if (p.WorkingMode != BuildingWorkingMode.Farming) return null;
                return ProductionRules.ProductOutput(def, 0, at.Owner, at.Flag((int)SacrificeEffectType.CornDoubleProduction),
                           at.ProductAmount ?? Core.Game.Rules.CoreGameProductAmount.Instance) is { } o
                       && o.Amount != p.Product.Amount;
            case BuildingBuff.ProductionTime:
                if (!hasProduct) return null;
                return ProductionRules.Duration(def, work, at.Effective((int)SacrificeEffectType.ProductionSpeed)) != p.ProductionTime;
            case BuildingBuff.WorkerPause:
                if (!hasProduct) return null;
                return p.RestTime < (int)(p.RestTime * at.Effective((int)SacrificeEffectType.WorkerPause));
            default:
                return null;
        }
    }

    /// <summary>
    /// The tests of all six buffs (<see cref="Runs"/>), in the order S 006abcf0 runs them.
    /// </summary>
    public static BuildingBuffState All(BuildingDef def, IWorkBehaviour work, in BuffInputs at)
    {
        int applies = 0, holds = 0;
        for (int i = 0; i < BuildingBuffState.Count; i++)
        {
            if (Runs((BuildingBuff)i, def, work, at) is not { } runs) continue;
            applies |= 1 << i;
            if (runs) holds |= 1 << i;
        }
        return new BuildingBuffState((byte)applies, (byte)holds);
    }
}
