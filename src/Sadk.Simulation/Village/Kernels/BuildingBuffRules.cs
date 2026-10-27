using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

/// <summary>
/// What a buff test reads: the owner's sacrifice modifier table (<see cref="ISacrificesView"/>) and whether the building is an
/// active military building.
/// </summary>
/// <param name="Effective">the owner's <c>effective[type]</c></param>
/// <param name="Flag">the owner's <c>flags[type]</c></param>
/// <param name="ActiveMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
/// <param name="Owner">the building's owner, for the product rule's query</param>
/// <param name="ProductAmount">the match's rule <c>production.productAmount</c> (<see cref="IWorldView.Rules"/>), which
/// <c>GetEntryWithModifiers</c> S 00661c50 asks; null: core.game's own, the original's
/// (<see cref="Core.Game.Rules.OriginalProductAmount"/>)</param>
public readonly record struct BuffInputs(Func<int, float> Effective, Func<int, int> Flag, bool ActiveMilitary, int Owner = 0,
    IProductAmountRule? ProductAmount = null);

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
                return (int)(100f / at.Effective((int)SacrificeEffectType.BuildingArmor)) < 100;
            case BuildingBuff.Territory:
                if (!def.Military.TerritoryBuilding) return null;
                int range = def.Military.TerritoryRange;
                return (range > 0 ? range + at.Flag((int)SacrificeEffectType.ExpandTerritory) : range) != range;
            case BuildingBuff.Product:
                if (p.WorkingMode != BuildingWorkingMode.Farming) return null;
                return ProductionRules.ProductOutput(def, 0, at.Owner, at.Flag((int)SacrificeEffectType.CornDoubleProduction),
                           at.ProductAmount ?? Core.Game.Rules.OriginalProductAmount.Instance) is { } o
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
