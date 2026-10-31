using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The load's check of a <see cref="SlotUse"/> by the code it names (mods.md §14.1): asked once for every use when a mod set
/// loads, so a malformed parameter or child is a load error, never an exception inside a tick. A named contract the engine
/// does not know (core.game's work behaviours) extends it, and the engine runs it over the uses that name an implementation
/// (<see cref="Content.WorkBehaviourNames.Check"/>).
/// </summary>
[ModApi]
public interface ISlotUseCheck
{
    /// <summary>
    /// The problems of one use's parameters and children (missing, not a number, out of range, a good the registry does not
    /// have), each a sentence the load prefixes with the definition and the use; none when the use is fine. A problem about a
    /// child names it by its <see cref="SlotUse.Source"/> and <see cref="SlotUse.ToElement"/>.
    /// </summary>
    IEnumerable<string> CheckParameters(SlotUse use, Registry.Registry registry);
}

/// <summary>
/// An <see cref="ISlotUseCheck"/> whose uses name further code of the mod set by name (a step list's steps of a mod's step
/// kinds): the load asks this form, with the set's named implementations, where it has them
/// (<see cref="Content.WorkBehaviourNames.Check"/>).
/// </summary>
[ModApi]
public interface INamedSlotUseCheck : ISlotUseCheck
{
    /// <summary>
    /// The problems of one use, as <see cref="ISlotUseCheck.CheckParameters"/>, with the names the mod set registers.
    /// </summary>
    IEnumerable<string> CheckParameters(SlotUse use, Registry.Registry registry, NamedImplementations named);
}
