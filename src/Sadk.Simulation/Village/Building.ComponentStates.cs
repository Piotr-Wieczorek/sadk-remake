using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// One component instance of a building (mods.md §14.2): the use of its type's definition that names it, the component type
/// and its state.
/// </summary>
[ModApi]
public sealed record BuildingComponent(SlotUse Use, IComponentType Type, ComponentState State)
{
    /// <summary>
    /// The component's name, the name of its type (<see cref="SlotUse.Use"/>).
    /// </summary>
    public string Name => Use.Use;
}

/// <remarks>
/// <para>
/// The remake's components with their own state (mods.md §14.2), made from the type's Def.Components by the village
/// (VillageSystem.Components.cs); none for every building of the original's data.
/// </para>
/// </remarks>
public sealed partial class Building
{
    List<BuildingComponent>? componentStates;

    /// <summary>
    /// The building's components in the order its type lists them; empty for a type without components (every type of the
    /// original) and for a construction site whose components are made when it is finished.
    /// </summary>
    [ModApi]
    public IReadOnlyList<BuildingComponent> ComponentStates => (IReadOnlyList<BuildingComponent>?)componentStates ?? Array.Empty<BuildingComponent>();

    /// <summary>
    /// The state of the component of a name, or null when the building has none of that name (or one of another state class).
    /// A work behaviour reaches its building's components so: <c>job.Building.Component&lt;YeastState&gt;("brewery.yeast")</c>.
    /// </summary>
    [ModApi]
    public T? Component<T>(string name) where T : ComponentState => Component(name)?.State as T;

    /// <summary>
    /// The component of a name, or null.
    /// </summary>
    [ModApi]
    public BuildingComponent? Component(string name)
    {
        if (componentStates is null) return null;
        foreach (var c in componentStates)
            if (c.Name == name) return c;
        return null;
    }

    /// <summary>
    /// Replaces the components (null or empty: none).
    /// </summary>
    internal void SetComponents(List<BuildingComponent>? components) => componentStates = components is { Count: > 0 } ? components : null;

    /// <summary>
    /// Takes the components away (the building keeps none).
    /// </summary>
    internal List<BuildingComponent>? TakeComponents()
    {
        var taken = componentStates;
        componentStates = null;
        return taken;
    }
}
