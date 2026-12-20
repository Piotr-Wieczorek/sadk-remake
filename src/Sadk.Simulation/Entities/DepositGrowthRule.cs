using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// What <see cref="IDepositGrowthRule.Next"/> is asked: a deposit of the active list grows in the resource system's update
/// (<c>NResources::Deposit::Update</c> S 005431a0).
/// </summary>
/// <param name="Deposit">the deposit</param>
/// <param name="Type">its type (the defaults of <c>GetOrInsertDepositProperty</c> for a type without a record)</param>
/// <param name="Growth">its growth before the update (0..1 for a deposit the scene knows, negative for one it does not)</param>
[ModApi(Since = "0.4")]
public readonly record struct DepositGrowthQuery(Deposit Deposit, DepositDef Type, float Growth);

/// <summary>
/// <c>resources.depositGrowth</c> (mod-surface.md E7): a deposit's growth after one update, so a mod can make trees grow
/// faster in a season, slower on a player's land or not at all. The base game's (core.game, <see cref="CoreGameDepositGrowth"/>)
/// is the original's: while the growth is below 1 and at least the type's start size, the type's speed is added (float32,
/// <c>speed + growth</c>); otherwise it stands.
/// <para>
/// <see cref="ResourceSystem"/> asks it for every deposit of its active list at every update, only while a mod layers the rule;
/// <see cref="ResourceSystem.PerTickOf"/> asks it the same way, so the growth the screen extrapolates is the rule's. An answer
/// is finite and keeps the growth's sign (a deposit the scene knows stays known, one it does not stays hidden); any other is
/// refused.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("resources.depositGrowth")]
public interface IDepositGrowthRule
{
    /// <summary>
    /// The deposit's growth after the update.
    /// </summary>
    float Next(in DepositGrowthQuery query);
}

/// <summary>
/// core.game's <c>resources.depositGrowth</c> (<see cref="IDepositGrowthRule"/>): S 005431a0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameDepositGrowth : IDepositGrowthRule
{
    /// <inheritdoc/>
    public virtual float Next(in DepositGrowthQuery q) => Original(q.Growth, q.Type);

    /// <summary>
    /// <c>Deposit::Update</c> S 005431a0's growth: <c>speed + growth</c> (float32) while the growth is below 1 and at least the
    /// type's start size, else the growth unchanged.
    /// </summary>
    public static float Original(float growth, DepositDef type) =>
        growth < 1.0f && growth >= type.GrowingStartSize ? type.GrowingSpeed + growth : growth;
}
