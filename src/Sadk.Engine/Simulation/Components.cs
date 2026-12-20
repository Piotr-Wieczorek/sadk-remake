using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A component type (docs/remake/mods.md §14.2): the code a definition names in <see cref="Registry.Def.Components"/>
/// (<c>&lt;Component use="brewery.yeast" limit="6"/&gt;</c>), registered by name with <see cref="ComponentTypeAttribute"/> in a
/// simulation assembly (a named implementation of <see cref="ComponentTypes.Registry"/>, <see cref="NamedImplementations"/>).
/// It checks a use's parameters when the mod set loads (<see cref="ISlotUseCheck.CheckParameters"/>), makes one
/// <see cref="ComponentState"/> per instance and validates and executes the actions its panel's buttons send. Any definition
/// may list components: every entity of that type gets them; a type may also attach itself to every holder of a kind
/// (<see cref="AttachTo"/>), and an operation attaches one to a single holder (<see cref="ComponentStore.Attach(EntityId, string)"/>).
/// The world's <see cref="ComponentStore"/> keeps the states, ticks them, saves and loads them, writes them into the checksum
/// and the state hash and drops them with their holder. core.game makes a building's states when the building is finished
/// (on its construction site already when <see cref="OnConstructionSite"/>) and ticks them after the village's update.
/// <para>
/// One object serves every match of the mod set, so the type keeps no state of a match: that is the state's.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation("brewery.yeast")]                  // <Component use="brewery.yeast" limit="6"/>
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
[Slot(ComponentTypes.Registry, Pieces = true)]
public interface IComponentType : ISlotUseCheck
{
    /// <summary>
    /// Whether the state is made at placement, for the construction site, instead of when the building is finished.
    /// </summary>
    bool OnConstructionSite => false;

    /// <summary>
    /// The kind of holder every one of which gets this component, with the bare name as its use: an entity kind's name
    /// (<see cref="EntityKind.Name"/>: <c>settler</c>, <c>ship</c>, <c>flag</c>, …), <see cref="ComponentHolder.PlayerKind"/>
    /// or <see cref="ComponentHolder.WorldKind"/>. Null, the default: only where a definition lists it or an operation
    /// attaches it.
    /// </summary>
    [ModApi(Since = "0.4")]
    string? AttachTo => null;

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
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class ComponentTypeAttribute(string name) : NamedAttribute(name);

/// <summary>
/// What a component's code sees of its instance: the world, the entity the state belongs to (<see cref="EntityId.None"/> for
/// a player's and the world's) and the use that names the type (its parameters).
/// </summary>
[ModApi]
public readonly record struct ComponentContext(World World, EntityId Entity, SlotUse Use)
{
    /// <summary>
    /// What the state is attached to: the entity with its kind, a player or the world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ComponentHolder Holder { get; init; }
}

/// <summary>
/// The state of one component instance (mods.md §14.2), made by its type (<see cref="IComponentType.Create"/>). Simulation
/// state: integers and the world's random generator only, so every machine of a lockstep match holds the same. The world's
/// store (<see cref="ComponentStore"/>; for a building core.game's village) ticks it, saves it into its own block of the
/// save, reads it back into a state its type made, and writes it into the checksum and the state hash; while no holder has
/// a state, nothing of this is written. <see cref="SavedComponentState"/> does the saving and hashing from <c>[Saved]</c>
/// members.
/// <para>
/// A state that implements <see cref="IInspectable"/> brings rows into its building's info box. Its setting properties
/// (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>, <see cref="SlotSettingAttribute"/>) take the
/// match's values on every state its type makes, as a system's do (<see cref="SimulationCatalog.Build"/> finds them).
/// </para>
/// </summary>
[ModApi]
public abstract class ComponentState
{
    /// <summary>
    /// One tick. A building's states tick after the village's update, building by building in the village's vector order;
    /// every other holder's after the tick's last system, in the holders' order (<see cref="ComponentHolder"/>); a holder's
    /// in its set's order. A state class that does not override this is never visited.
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
    /// The check of every definition's components against a catalog (a world built outside a mod set): their names and
    /// parameters (<see cref="SlotUses.Check"/> over <c>Def.Components</c>, on any kind of definition: a name no mod
    /// registers, a name listed twice on one definition, a problem the type finds in the parameters), then
    /// <see cref="CheckKinds"/>. Each problem is an error naming the definition's owner and the definition.
    /// </summary>
    public static void Check(SimulationCatalog catalog, Registry.Registry registry, Diagnostics diagnostics)
    {
        SlotUses.Check(registry, catalog.Named, diagnostics, Registry);
        CheckKinds(catalog, registry, diagnostics);
    }

    /// <summary>
    /// What a mod set's load checks of the components beside the definitions' names and parameters (which its check of every
    /// definition's pieces covers, <see cref="SlotUses.Check"/>): a type that attaches itself to a kind
    /// (<see cref="IComponentType.AttachTo"/>), checked with the bare name as its use, and the component sections
    /// (<see cref="ComponentSections.Check"/>).
    /// </summary>
    public static void CheckKinds(SimulationCatalog catalog, Registry.Registry registry, Diagnostics diagnostics)
    {
        if (catalog.Named.Registry(Registry) is { } types)
            foreach (string name in types.Names.Order(StringComparer.Ordinal))
            {
                if (!catalog.Named.TryGet<IComponentType>(Registry, name, out var type) || type.AttachTo is not { } kind) continue;
                if (kind.Length == 0) diagnostics.Error("", $"the component type {name} attaches itself to a kind without a name", name);
                IEnumerable<string> problems;
                try { problems = type.CheckParameters(new SlotUse(name), registry).ToList(); }
                catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
                foreach (var p in problems) diagnostics.Error("", $"component {name}, attached to every {kind}: {p}", name);
            }
        ComponentSections.Check(catalog, registry, diagnostics);
    }
}
