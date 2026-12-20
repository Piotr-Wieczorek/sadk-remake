using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// What <see cref="IRegenerationRule"/> is asked for one soldier in one tick.
/// </summary>
/// <param name="Player">The soldier's owner.</param>
/// <param name="Home">Its home building; none without one.</param>
/// <param name="Present">Whether it is present in its building and in no fight (<see cref="Garrisons.IsPresentInBuilding"/>).</param>
/// <param name="LifePoints">Its life points now.</param>
/// <param name="Health">Its good's life points, the most it regains to.</param>
/// <param name="Rate">The military's regeneration rate (<c>mi_setRegenerationRate</c>, <see cref="Sadk.Engine.Content.MilitaryConfigDef.RegenerationRate"/>).</param>
[ModApi(Since = "0.4")]
public readonly record struct RegenerationQuery(int Player, EntityId Home, bool Present, int LifePoints, int Health, int Rate);

/// <summary>
/// The answer of <see cref="IRegenerationRule"/>: the soldier's counter climbs while it is not above <paramref name="Period"/>;
/// past it <paramref name="Points"/> life points are added (up to its health; a negative number takes them, down to 0) and the
/// counter restarts. <paramref name="Points"/> 0: no regeneration, the counter is 0.
/// </summary>
/// <param name="Period">The ticks the counter climbs before the points (one point every <c>Period + 2</c> ticks).</param>
/// <param name="Points">The life points each period adds.</param>
[ModApi(Since = "0.4")]
public readonly record struct Regeneration(int Period, int Points);

/// <summary>
/// <c>military.regeneration</c>: how a soldier regains its life points (<c>Livepoints::UpdateRegeneration</c> S 0065dbc0), asked
/// for every soldier in every tick after the death test. core.game's (<see cref="CoreGameRegeneration"/>) is the original's: one
/// point per period of the military's rate, in its building and in no fight only.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class FieldDressing(IRegenerationRule below) : RegenerationLayer(below)
/// {
///     // a soldier outside its building regains a point every 300 ticks
///     public override Regeneration Regenerate(in RegenerationQuery q) => q.Present ? base.Regenerate(q) : new(298, 1);
/// }
/// ]]></code>
/// <para>
/// Asked for every soldier every tick: the answer must not allocate. Without a mod's layer the military runs the original's
/// rule directly and asks nothing.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("military.regeneration")]
public interface IRegenerationRule
{
    /// <summary>
    /// The period and the points of the soldier's regeneration.
    /// </summary>
    Regeneration Regenerate(in RegenerationQuery query);
}

/// <summary>
/// core.game's <c>military.regeneration</c> (<see cref="IRegenerationRule"/>), S 0065dbc0: <c>(Rate, Present ? 1 : 0)</c>.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public sealed class CoreGameRegeneration : IRegenerationRule
{
    /// <summary>
    /// The one object the military falls back on without a rule set that holds the rule (tests).
    /// </summary>
    public static CoreGameRegeneration Instance { get; } = new();

    /// <inheritdoc/>
    public Regeneration Regenerate(in RegenerationQuery query) => new(query.Rate, query.Present ? 1 : 0);
}
