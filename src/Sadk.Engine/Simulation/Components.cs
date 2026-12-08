using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A component type (docs/remake/mods.md §14.2): the code a definition names in <see cref="Registry.Def.Components"/>
/// (<c>&lt;Component use="brewery.yeast" limit="6"/&gt;</c>), registered by name with <see cref="ComponentTypeAttribute"/> in a
/// simulation assembly (a named implementation of <see cref="ComponentTypes.Registry"/>, <see cref="NamedImplementations"/>).
/// It checks a use's parameters when the mod set loads (<see cref="ISlotUseCheck.CheckParameters"/>), makes one
/// <see cref="ComponentState"/> per instance and validates and executes the actions its panel's buttons send. Building types
/// only so far: core.game makes a building's states when the building is finished (on its construction site already when
/// <see cref="OnConstructionSite"/>), ticks them after the village's update, saves, checksums and removes them with the
/// building.
/// <para>
/// One object serves every match of the mod set, so the type keeps no state of a match: that is the state's.
/// </para>
/// <code><![CDATA[
/// [ComponentType("brewery.yeast")]                  // <Component use="brewery.yeast" limit="6"/>
/// public sealed class Yeast : IComponentType
/// {
///     public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
///         use.Int("limit", 6) < 1 ? new[] { "limit must be 1 or more" } : Array.Empty<string>();
///
///     public ComponentState Create(in ComponentContext c) => new YeastState(c.Use.Int("limit", 6));
/// }
/// ]]></code>
/// </summary>
[ModApi]
[NamedContract(ComponentTypes.Registry)]
public interface IComponentType : ISlotUseCheck
{
    /// <summary>
    /// Whether the state is made at placement, for the construction site, instead of when the building is finished.
    /// </summary>
    bool OnConstructionSite => false;

    /// <summary>
    /// A new state for one instance (the entity of <paramref name="component"/>), at its parameters. It may read the world;
    /// it changes nothing but the state it returns (a load makes the state with this too, then reads it).
    /// </summary>
    ComponentState Create(in ComponentContext component);

    /// <summary>
    /// The check of an action of the component's command (a button of its panel section, <see cref="ComponentButton"/>) at
    /// execution, the same on every machine. Refused by default: a type without actions takes none.
    /// </summary>
    CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        CommandResult.Refused("component-action");

    /// <summary>
    /// Executes an action <see cref="Validate"/> accepted.
    /// </summary>
    void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command) { }
}

/// <summary>
/// Registers an <see cref="IComponentType"/> under a name in <see cref="ComponentTypes.Registry"/> (<see cref="NamedAttribute"/>:
/// a concrete class with a public constructor without parameters). A later mod's class under a name an earlier mod registered
/// replaces it for the mod set; a mod's own types take its id as prefix by convention.
/// </summary>
[ModApi]
public sealed class ComponentTypeAttribute(string name) : NamedAttribute(name);

/// <summary>
/// What a component's code sees of its instance: the world, the entity the state belongs to (a building) and the use that
/// names the type (its parameters).
/// </summary>
[ModApi]
public readonly record struct ComponentContext(World World, EntityId Entity, SlotUse Use);

/// <summary>
/// The state of one component instance (mods.md §14.2), made by its type (<see cref="IComponentType.Create"/>). Simulation
/// state: integers and the world's random generator only, so every machine of a lockstep match holds the same. The system
/// that owns the states ticks it, saves it into its own block of the save, reads it back into a state its type made, and
/// writes it into the checksum and the state hash; while no instance has a state, nothing of this is written.
/// <para>
/// A state that implements <see cref="IInspectable"/> brings rows into its building's info box.
/// </para>
/// </summary>
[ModApi]
public abstract class ComponentState
{
    /// <summary>
    /// One tick, after the village's update; the states are ticked building by building in the village's vector order, a
    /// building's in the order its definition lists them.
    /// </summary>
    public virtual void Tick(in ComponentContext component) { }

    /// <summary>
    /// Writes the state (its own block of the save: a load gives <see cref="Load"/> exactly these bytes).
    /// </summary>
    public abstract void Save(SaveWriter w);

    /// <summary>
    /// Reads what <see cref="Save"/> wrote into a state its type made for the loaded instance; problems go to
    /// <paramref name="load"/>'s warnings.
    /// </summary>
    public abstract void Load(SaveReader r, SaveLoad load);

    /// <summary>
    /// The state's part of the world's checksum (what lockstep compares every tick).
    /// </summary>
    public abstract void WriteChecksum(ChecksumWriter w);

    /// <summary>
    /// The state's part of the state hash (sim-boundary.md §10); the checksum's part by default.
    /// </summary>
    public virtual void WriteState(ChecksumWriter w) => WriteChecksum(w);
}

/// <summary>
/// The component types of a mod set (mods.md §14.2).
/// </summary>
[ModApi]
public static class ComponentTypes
{
    /// <summary>
    /// The registry of the component types in <see cref="SimulationCatalog.Named"/> (a match's: <see cref="World.Named"/>).
    /// </summary>
    public const string Registry = "component";

    /// <summary>
    /// The type a use names in the world's named implementations (<see cref="World.Named"/>), or null when no mod of the set registers it (the load refuses such a
    /// definition, <see cref="Check"/>).
    /// </summary>
    public static IComponentType? Of(World world, SlotUse use) =>
        world.Named.TryGet<IComponentType>(Registry, use.Use, out var type) ? type : null;

    /// <summary>
    /// The load's check of every definition's components against a catalog: a component on a definition that is no building
    /// (the only kind that makes states so far), a name no mod registers, a name listed twice on one definition, or a problem
    /// the type finds in the parameters (<see cref="ISlotUseCheck.CheckParameters"/>) is an error naming the definition's
    /// owner, the definition and the use.
    /// </summary>
    public static void Check(SimulationCatalog catalog, Registry.Registry registry, Diagnostics diagnostics)
    {
        foreach (var kind in registry.Kinds)
            foreach (var e in kind.Entries)
            {
                if (e.Definition is not { Components.Count: > 0 } d) continue;
                if (d is not BuildingDef)
                {
                    diagnostics.Error(e.Owner, $"components on a {kind.Name} are not made (buildings only): {string.Join(", ", d.Components)}", e.ToString());
                    continue;
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var use in d.Components)
                {
                    if (!seen.Add(use.Use))
                    {
                        diagnostics.Error(e.Owner, $"the component {use.Use} is listed twice", e.ToString());
                        continue;
                    }
                    if (!catalog.Named.TryGet<IComponentType>(Registry, use.Use, out var type))
                    {
                        diagnostics.Error(e.Owner, $"unknown component type '{use.Use}'", e.ToString());
                        continue;
                    }
                    IEnumerable<string> problems;
                    try { problems = type.CheckParameters(use, registry).ToList(); }
                    catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
                    foreach (var p in problems) diagnostics.Error(e.Owner, $"component {use}: {p}", e.ToString());
                }
            }
        ComponentSections.Check(catalog, registry, diagnostics);
    }
}
