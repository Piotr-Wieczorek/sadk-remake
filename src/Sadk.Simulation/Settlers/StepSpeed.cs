using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// What <see cref="IStepSpeedRule"/> is asked: a settler beginning a step (<c>Rough::BeginStep</c> S 00773a40 between cells,
/// <c>Fine::BeginStep</c> S 00773ec0 between fine positions).
/// </summary>
/// <param name="Player">the walker's owner</param>
/// <param name="Tribe">the owner's tribe (null for none)</param>
/// <param name="Settler">the walker's kind (from his profession's good)</param>
/// <param name="Profession">the walker's profession (his settler good)</param>
/// <param name="Fine">a fine step (inside a building's or a flag's surroundings), else a step between cells</param>
/// <param name="SlopeFactor">the slope factor the original gives the step (<c>SlopeRules.CellStepFactor</c> S 0052e250 /
/// <c>FineStepFactor</c>: 1.0 on flat ground and on water, 0.8 / 0.6 / 0.4 by the slope class)</param>
/// <param name="Speed">the walker's base speed (<c>cfg SettlerSpeed</c> times the owner's sacrifice factor of his kind,
/// S 00663310), float32</param>
/// <param name="OwnStreet">for a street carrier who steps from a cell of his own street, that street's type (land, upgraded,
/// water); null otherwise</param>
[ModApi]
public readonly record struct StepSpeedQuery(int Player, TribeDef? Tribe, SettlerType Settler, RegistryEntry Profession, bool Fine,
    float SlopeFactor, float Speed, StreetType? OwnStreet);

/// <summary>
/// The answer of <see cref="IStepSpeedRule"/>: the step's slope factor and speed. The step rate is computed from them in the
/// original's float32 order (<see cref="Kernels.StepRate.Cell"/>: <c>1 / (distance / (factor × speed))</c>).
/// </summary>
[ModApi]
public readonly record struct StepSpeed(float SlopeFactor, float Speed);

/// <summary>
/// <c>movement.stepSpeed</c>: how fast a settler takes a step. The base game's (core.game, <see cref="OriginalStepSpeed"/>):
/// the original's slope factor and speed unchanged. A mod speeds up the carriers of upgraded streets of one tribe, or lets
/// them ignore the slope (<see cref="StepSpeedQuery.OwnStreet"/>, <c>net.streetUpgrade</c>).
/// </summary>
[ModApi]
[GameRule("movement.stepSpeed")]
public interface IStepSpeedRule
{
    /// <summary>
    /// The step's slope factor and speed (the query's own two when nothing applies).
    /// </summary>
    StepSpeed Step(in StepSpeedQuery query);
}

/// <summary>
/// The base of a layer of <c>movement.stepSpeed</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class StepSpeedLayer(IStepSpeedRule below) : StackedRule<IStepSpeedRule>(below), IStepSpeedRule
{
    /// <inheritdoc cref="IStepSpeedRule.Step"/>
    public virtual StepSpeed Step(in StepSpeedQuery query) => Below.Step(query);
}

/// <summary>
/// core.game's <c>movement.stepSpeed</c> (<see cref="IStepSpeedRule"/>): the original's slope factor and speed
/// (S 00773a40, S 00773ec0).
/// </summary>
[Rule]
public sealed class OriginalStepSpeed : IStepSpeedRule
{
    public StepSpeed Step(in StepSpeedQuery query) => new(query.SlopeFactor, query.Speed);
}
