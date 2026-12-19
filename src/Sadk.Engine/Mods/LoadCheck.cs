using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// A mod's own check of the loaded mod set (docs/remake/mods.md §6.1 step 6b): run once, after the registry is frozen, the
/// set's simulation code is collected and the engine's check of the definitions' pieces (<see cref="SlotUses.Check"/>) is
/// done, in load order. What a mod's rules need of the definitions and cannot say as a piece's
/// <see cref="ISlotUseCheck"/> is reported here as a load error naming the definition's owner, instead of failing in a tick
/// (core.game: a profile names no base task, a good with a settler class has a settler type). A mod adds one in
/// <see cref="IMod.OnLoad"/> (<see cref="ModContext.AddLoadCheck"/>). It reads; it changes nothing.
/// </summary>
[ModApi(Since = "0.4")]
public interface ILoadCheck
{
    void Check(LoadCheckContext ctx);
}

/// <summary>
/// What a load check sees: the frozen registry, the set's simulation code with its rules and pieces, and where its
/// problems go (an error stops the load).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class LoadCheckContext
{
    public required string ModId { get; init; }
    public required Registry.Registry Registry { get; init; }
    public required SimulationCatalog Simulation { get; init; }

    /// <summary>
    /// The load's problems: <c>Problems.Error(owner, message, where)</c> with the owner of the definition the problem is in
    /// (<c>RegistryEntry.Owner</c>).
    /// </summary>
    public required Diagnostics Problems { get; init; }
}
