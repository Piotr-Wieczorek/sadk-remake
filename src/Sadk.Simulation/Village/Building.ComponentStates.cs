using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The remake's components with their own state (mods.md §14.2): the building's set in the world's store
/// (ComponentStore), which the village keeps in line with the building's life (VillageSystem.Components.cs); none for every
/// building of the original's data.
/// </para>
/// </remarks>
public sealed partial class Building
{
    // the building's set in the world's store; null while it has no component
    ComponentSet? componentStates;

    /// <summary>
    /// The building's components: those its type lists, in the type's order, then those its kind or an operation attached,
    /// by name; empty for a type without components (every type of the original) and for a construction site whose
    /// components are made when it is finished.
    /// </summary>
    [ModApi]
    public IReadOnlyList<ComponentInstance> ComponentStates => (IReadOnlyList<ComponentInstance>?)componentStates ?? Array.Empty<ComponentInstance>();

    /// <summary>
    /// The state of the component of a name, or null when the building has none of that name (or one of another state class).
    /// A work behaviour reaches its building's components so: <c>job.Building.Component&lt;YeastState&gt;("brewery.yeast")</c>.
    /// </summary>
    [ModApi]
    public T? Component<T>(string name) where T : ComponentState => componentStates?.Get(name)?.State as T;

    /// <summary>
    /// The component of a name, or null.
    /// </summary>
    [ModApi]
    public ComponentInstance? Component(string name) => componentStates?.Get(name);

    /// <summary>
    /// The building's set in the world's store (null: none), as the store has it now.
    /// </summary>
    internal ComponentSet? ComponentSet
    {
        get => componentStates;
        set => componentStates = value;
    }
}
