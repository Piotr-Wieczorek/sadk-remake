using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// The names of the sacrifice effects (mods.md §14.4): what an effect of a sacrifice does is the code registered under its
/// name in the mod set's registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is
/// <see cref="ISacrificeEffect"/>). An effect of the original's table (<see cref="SacrificeDef.Effects"/>) is named by its type
/// (<see cref="Of"/>: <c>sacrifice.soldierDamage</c>, <c>sacrifice.functionDestroyShips</c>), whose names core.game registers;
/// an effect of <see cref="SacrificeDef.NamedEffects"/> names its code itself. A later mod's code under a name replaces the
/// earlier one, the base game's too.
/// </summary>
[ModApi]
public static class SacrificeEffectNames
{
    /// <summary>
    /// The registry of the sacrifice effects.
    /// </summary>
    public const string Registry = SlotRegistries.SacrificeEffect;

    /// <summary>
    /// The name of an effect type of the original's table: <c>sacrifice.</c> and the type's name with a small first letter
    /// (<c>sacrifice.carrierSpeed</c>, <c>sacrifice.functionGoodExchange</c>); null for a value the original has no name for
    /// (15, 1002, ...), which runs as the original runs an unknown type.
    /// </summary>
    public static string? Of(SacrificeEffectType type) =>
        Enum.IsDefined(type) && type.ToString() is var n ? "sacrifice." + char.ToLowerInvariant(n[0]) + n[1..] : null;
}
