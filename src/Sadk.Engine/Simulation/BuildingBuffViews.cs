namespace Sadk.Engine.Simulation;

/// <summary>
/// The six buffs a building shows (<c>S2CG::Building</c>'s effect handles <c>fxShipSpeedUpA</c>, <c>fxBuildingArmor</c>,
/// <c>fxShipSpeedUpB</c>, <c>fxSacrificeBuff</c>, <c>fxScaleBuff</c>, <c>fxWorkerPause</c>), in the order
/// <c>Building::Update</c> S 006abcf0 tests them.
/// </summary>
[ModApi]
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
/// A building's buff tests (<c>Building::Update</c> S 006abcf0): per buff whether its test concerns the building's type at
/// all, and if so whether the buff holds. The default value concerns no buff.
/// </summary>
/// <param name="Applies">bit <c>1 &lt;&lt; buff</c>: the buff's test concerns the building</param>
/// <param name="Holds">bit <c>1 &lt;&lt; buff</c>: the buff holds (only where it applies)</param>
[ModApi]
public readonly record struct BuildingBuffState(byte Applies, byte Holds)
{
    /// <summary>
    /// The number of buffs (<see cref="BuildingBuff"/>).
    /// </summary>
    public const int Count = 6;

    /// <summary>
    /// Null when the buff's test does not concern the building (its effect handle is left alone), else whether it holds.
    /// </summary>
    public bool? this[BuildingBuff buff] =>
        (Applies & (1 << (int)buff)) == 0 ? null : (Holds & (1 << (int)buff)) != 0;
}

/// <summary>
/// The buffs of the buildings, tested by the simulation's rules over the owner's sacrifice modifiers
/// (<see cref="ISacrificesView.Effective"/>, <see cref="ISacrificesView.Flag"/>) and the match's product rule
/// (<see cref="IProductAmountRule"/>), as the original's building renderer tests them every frame (<c>Building::Update</c>
/// S 006abcf0).
/// </summary>
[ModApi]
public interface IBuildingBuffsView
{
    /// <summary>
    /// The buff tests of a building; the default value for an id that is no building.
    /// </summary>
    BuildingBuffState BuffsOf(EntityId building);
}
