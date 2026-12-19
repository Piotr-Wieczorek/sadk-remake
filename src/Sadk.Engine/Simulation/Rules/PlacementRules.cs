using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A placement rule (mods.md §14.1): one condition a site must meet for a building type whose definition names the rule
/// in <see cref="PlacementSection.Rules"/>. The site check runs a type's rules after the original's tests
/// (<c>GameQuery.CanPlaceBuildingTypeAt</c>), so the place command, an upgrade and build mode all see them. An
/// implementation is a class with <see cref="PlacementRuleAttribute"/> in a simulation assembly: a named implementation of
/// the registry <see cref="PlacementRules.Registry"/> (<see cref="NamedImplementations"/>, in
/// <see cref="SimulationCatalog.Named"/>), so a match records a mod's rules with the other named implementations.
/// <para>
/// A rule reads the world and writes nothing, draws no random number and keeps no state of a match, so build mode may ask it
/// between two ticks as the command asks it in the tick.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation("mymod.onContinent")]          // <Rule use="mymod.onContinent" continent="2"/>
/// public sealed class OnContinent : IPlacementRule
/// {
///     public bool Allows(in PlacementSite site) =>
///         site.World.Map is { } map && map.ContinentAt(site.Cell) == site.Use.Int("continent", 0);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot(PlacementRules.Registry, Pieces = true)]
public interface IPlacementRule : ISlotUseCheck
{
    /// <summary>
    /// The problems of one use's parameters (missing, not a number, out of range), asked once for every use when the mod
    /// set is loaded; a problem is a load error naming the building. None by default.
    /// </summary>
    IEnumerable<string> CheckParameters(SlotUse use) => Array.Empty<string>();

    /// <summary>
    /// The load's check of a use (<see cref="SlotUses.Check"/>): <see cref="CheckParameters(SlotUse)"/>.
    /// </summary>
    IEnumerable<string> ISlotUseCheck.CheckParameters(SlotUse use, Registry.Registry registry) => CheckParameters(use);

    /// <summary>
    /// Whether the rule allows the site.
    /// </summary>
    bool Allows(in PlacementSite site);
}

/// <summary>
/// The site a placement rule is asked about: the world, the building type, the anchor cell, the placing player and the use
/// that names the rule (its parameters).
/// </summary>
[ModApi]
public readonly record struct PlacementSite(World World, BuildingDef Type, MapPos Cell, int Player, SlotUse Use);

/// <summary>
/// Registers an <see cref="IPlacementRule"/> under a name (<c>placement.nearWater</c>) in the registry
/// <see cref="PlacementRules.Registry"/> (<see cref="NamedAttribute"/>: a concrete class with a public constructor without
/// parameters). A later mod's class with a name an earlier mod registered replaces it for the mod set; a mod's own rules
/// take its id as prefix by convention.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class PlacementRuleAttribute(string name) : NamedAttribute(name);

/// <summary>
/// Runs the placement rules of a type (mods.md §14.1).
/// </summary>
[ModApi]
public static class PlacementRules
{
    /// <summary>
    /// The registry of the placement rules in <see cref="SimulationCatalog.Named"/> (a match's: <see cref="World.Named"/>).
    /// </summary>
    public const string Registry = "placement";

    /// <summary>
    /// Whether every placement rule of <c>type</c> allows the site, in the order the definition lists them; true for a type
    /// without rules (every type of the original). A rule the world's catalog does not know throws: the load refuses such a
    /// definition (<see cref="SlotUses.Check"/>).
    /// </summary>
    public static bool Allow(World world, BuildingDef type, MapPos cell, int player)
    {
        var uses = type.Placement.Rules;
        if (uses.Count == 0) return true;
        foreach (var use in uses)
        {
            if (!world.Named.TryGet<IPlacementRule>(Registry, use.Use, out var rule))
                throw new InvalidOperationException($"{type}: no placement rule '{use.Use}' is registered");
            if (!rule.Allows(new PlacementSite(world, type, cell, player, use))) return false;
        }
        return true;
    }
}
