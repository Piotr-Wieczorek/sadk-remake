namespace Sadk.Engine.Simulation;

/// <summary>
/// A building's buff tests (<c>Building::Update</c> S 006abcf0): per buff, by its place among the match's building buffs
/// (core.game's <c>BuildingBuffSet</c>: the original's six at 0..5, a mod's after them), whether its test concerns the
/// building's type at all, and if so whether the buff holds. The default value concerns no buff.
/// </summary>
/// <param name="Applies">bit <c>1 &lt;&lt; place</c>: the buff's test concerns the building</param>
/// <param name="Holds">bit <c>1 &lt;&lt; place</c>: the buff holds (only where it applies)</param>
[ModApi]
public readonly record struct BuildingBuffState(uint Applies, uint Holds)
{
    /// <summary>
    /// The most buffs a mod set may have: the tests travel as the bits of one <see cref="uint"/>, compared per building
    /// without an allocation [decision: closed — a fixed bit set keeps the drawing inputs a value].
    /// </summary>
    public const int MaxBuffs = 32;

    /// <summary>
    /// Null when the test of the buff at <paramref name="place"/> does not concern the building (its effect handle is left
    /// alone), else whether it holds.
    /// </summary>
    public bool? this[int place] =>
        (Applies & (1u << place)) == 0 ? null : (Holds & (1u << place)) != 0;
}

/// <summary>
/// The buffs of the buildings, tested by the simulation's rules over the owner's sacrifice modifiers
/// (<see cref="ISacrificesView.Effective"/>, <see cref="ISacrificesView.Flag"/>) and the match's product rule
/// (<see cref="IProductAmountRule"/>), as the original's building renderer tests them every frame (<c>Building::Update</c>
/// S 006abcf0).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(BuildingRenderInputsChanged))]
public interface IBuildingBuffsView
{
    /// <summary>
    /// The buff tests of a building; the default value for an id that is no building.
    /// </summary>
    BuildingBuffState BuffsOf(EntityId building);
}
