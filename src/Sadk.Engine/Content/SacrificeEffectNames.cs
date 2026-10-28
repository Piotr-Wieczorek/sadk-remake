using Sadk.Engine.Simulation;

namespace Sadk.Engine.Content;

/// <summary>
/// The names of the sacrifice effects (mods.md §14.4): what an effect of a sacrifice does is the code registered under its
/// name in the mod set's registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is core.game's
/// <c>ISacrificeEffect</c>). An effect of the original's table (<see cref="SacrificeDef.Effects"/>) is named by its type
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
    public const string Registry = "sacrificeEffect";

    /// <summary>
    /// The name of an effect type of the original's table: <c>sacrifice.</c> and the type's name with a small first letter
    /// (<c>sacrifice.carrierSpeed</c>, <c>sacrifice.functionGoodExchange</c>); null for a value the original has no name for
    /// (15, 1002, ...), which runs as the original runs an unknown type.
    /// </summary>
    public static string? Of(SacrificeEffectType type) =>
        Enum.IsDefined(type) && type.ToString() is var n ? "sacrifice." + char.ToLowerInvariant(n[0]) + n[1..] : null;

    /// <summary>
    /// The load's check of a mod set's sacrifice definitions against its effects: every effect of
    /// <see cref="SacrificeDef.NamedEffects"/> names an effect some mod registers, and the effect finds no problem in its
    /// parameters (<see cref="ISlotUseCheck.CheckParameters"/>); each error names the definition's owner, the definition and the
    /// use. A set without sacrifice effects (no mod declares the contract) checks nothing.
    /// </summary>
    public static void Check(Registry.Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is null) return;
        foreach (var e in registry.Entries(BaseKinds.Sacrifice))
        {
            if (e.Definition is not SacrificeDef d) continue;
            foreach (var use in d.NamedEffects)
            {
                if (!named.TryGet<ISlotUseCheck>(Registry, use.Use, out var effect))
                {
                    diagnostics.Error(e.Owner, $"the sacrifice effect {use.Use}{(use.Source is { } at ? $" ({at})" : "")} is registered by no mod of the set", e.ToString());
                    continue;
                }
                IEnumerable<string> problems;
                try { problems = effect.CheckParameters(use, registry).ToList(); }
                catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
                foreach (var p in problems) diagnostics.Error(e.Owner, $"sacrifice effect {use.Use}: {p}", e.ToString());
            }
        }
    }
}
