using Core.Game.Village.Kernels;
using Sadk.Engine.Content;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The six buff effects of a building (<c>S2CG::Building</c>'s handles <c>fxShipSpeedUpA</c>, <c>fxBuildingArmor</c>,
/// <c>fxShipSpeedUpB</c>, <c>fxSacrificeBuff</c>, <c>fxScaleBuff</c>, <c>fxWorkerPause</c>), in the order
/// <c>Building::Update</c> S 006abcf0 tests them.
/// </summary>
public enum BuildingBuff : byte
{
    /// <summary>
    /// A mine whose miners need no food (sacrifice flag 7).
    /// </summary>
    MinersFed = 0,

    /// <summary>
    /// An active military building whose catapult damage is scaled down (sacrifice type 11).
    /// </summary>
    Armor = 1,

    /// <summary>
    /// A territory building whose range is changed (sacrifice flag 14).
    /// </summary>
    Territory = 2,

    /// <summary>
    /// A farm whose product is doubled (sacrifice flag 12).
    /// </summary>
    Product = 3,

    /// <summary>
    /// A producer whose production time is scaled (sacrifice type 4).
    /// </summary>
    ProductionTime = 4,

    /// <summary>
    /// A producer whose workers' rest is lengthened (sacrifice type 13).
    /// </summary>
    WorkerPause = 5,
}

/// <summary>
/// What a buff test reads: the owner's sacrifice modifier table (<see cref="Sadk.Engine.Simulation.ISacrificesView"/>) and
/// whether the building is an active military building.
/// </summary>
/// <param name="Effective">the owner's <c>effective[type]</c></param>
/// <param name="Flag">the owner's <c>flags[type]</c></param>
/// <param name="ActiveMilitary"><c>Military::IsActiveMilitaryBuilding</c> S 0055fea0</param>
/// <param name="Owner">the building's owner, for the product rule's query</param>
/// <param name="ProductAmount">the match's rule <c>production.productAmount</c>
/// (<see cref="Sadk.Engine.Simulation.IWorldView.Rules"/>), which <c>GetEntryWithModifiers</c> S 00661c50 asks; null: core.game's
/// own, the original's (<see cref="Core.Game.Rules.OriginalProductAmount"/>)</param>
public readonly record struct BuffInputs(Func<int, float> Effective, Func<int, int> Flag, bool ActiveMilitary, int Owner = 0,
    Sadk.Engine.Simulation.IProductAmountRule? ProductAmount = null);

/// <summary>
/// The buff rules of <c>Building::Update</c> S 006abcf0 (run every frame for a building without a scaffold whose
/// <c>showEffects</c> is set): each buff's effect runs while its test holds (<c>Particles::StartByName</c>, a no-op on a running
/// handle) and is stopped with <c>Stop(true)</c> while it does not. A test that does not apply to the building's type leaves its
/// handle alone. The effects play at the building's position with no rotation. These are presentation only.
/// </summary>
public static class BuildingBuffs
{
    /// <summary>
    /// The effect of every buff but two (the string at S 007fa390).
    /// </summary>
    public const string SpeedUp = "ShipSpeedUp";

    /// <summary>
    /// The armor buff's effect (S 007fa82c).
    /// </summary>
    public const string Armor = "BuildingArmor";

    /// <summary>
    /// The rest buff's effect (S 007fa820).
    /// </summary>
    public const string Pause = "WorkerPause";

    /// <summary>
    /// The effect a buff runs.
    /// </summary>
    public static string EffectOf(BuildingBuff buff) => buff switch
    {
        BuildingBuff.Armor => Armor,
        BuildingBuff.WorkerPause => Pause,
        _ => SpeedUp,
    };

    /// <summary>
    /// Whether a buff's test concerns a building type at all (else its handle is not touched), and if so whether the effect
    /// runs:
    /// <list type="bullet">
    /// <item><description><see cref="BuildingBuff.MinersFed"/>: a mine, that is <c>size == 8</c> (<c>SizeMine</c>) and working
    /// mode 6 (<c>Producing</c>; <c>S2CG::Building::Update</c> S 006abcf0 compares <c>+0x3c</c> and <c>+0x80</c>); runs unless
    /// <c>MinersNeedFood</c> (S 00663430: <c>flags[7] != 1</c>).</description></item>
    /// <item><description><see cref="BuildingBuff.Armor"/>: an active military building; runs while
    /// <c>ScaleCatapultDamage(100)</c> (S 006633f0: <c>trunc(100 / effective[11])</c>) is below 100.</description></item>
    /// <item><description><see cref="BuildingBuff.Territory"/>: a territory building; runs while <c>GetTerritoryRange</c>
    /// (S 006634d0: <c>territoryRange + flags[14]</c> for a type with <c>territoryRange &gt; 0</c>) differs from
    /// <c>territoryRange</c>.</description></item>
    /// <item><description><see cref="BuildingBuff.Product"/>: working mode 2; runs while <c>GetEntryWithModifiers</c> of product
    /// slot 0 (S 00661c50, the rule <c>production.productAmount</c>: the corn doubling) differs from the slot.</description></item>
    /// <item><description><see cref="BuildingBuff.ProductionTime"/>: a type with a product in slot 0 (<c>HasGoods(0)</c>); runs while
    /// <c>GetProductionTime</c> (S 00663390) differs from <c>productionTime</c>.</description></item>
    /// <item><description><see cref="BuildingBuff.WorkerPause"/>: a type with a product in slot 0; runs while <c>restTime</c> is below
    /// <c>trunc(restTime · effective[13])</c> (S 00663410).</description></item>
    /// </list>
    /// </summary>
    public static bool? Runs(BuildingBuff buff, BuildingDef def, in BuffInputs at)
    {
        var p = def.Production;
        bool hasProduct = p.Product.Good is { IsResolved: true };
        switch (buff)
        {
            case BuildingBuff.MinersFed:
                if (def.Size != 8 || p.WorkingMode != BuildingWorkingMode.Producing) return null;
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
                return ProductionRules.Duration(def, at.Effective((int)SacrificeEffectType.ProductionSpeed)) != p.ProductionTime;
            case BuildingBuff.WorkerPause:
                if (!hasProduct) return null;
                return p.RestTime < (int)(p.RestTime * at.Effective((int)SacrificeEffectType.WorkerPause));
            default:
                return null;
        }
    }
}
