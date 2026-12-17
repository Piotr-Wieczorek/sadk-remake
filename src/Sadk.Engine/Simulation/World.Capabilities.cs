namespace Sadk.Engine.Simulation;

public sealed partial class World
{
    /// <summary>
    /// The systems of each capability asked for, by interface: made once per world, at the first question.
    /// </summary>
    readonly Dictionary<Type, Array> capabilities = new();

    /// <summary>
    /// Every system of the world that implements the capability <typeparamref name="T"/> (an interface marked
    /// <see cref="CapabilityAttribute"/>), in tick order: the same list for every question in the world's life (no allocation
    /// after the first; iterate it with <c>for</c>). An <c>InvalidOperationException</c> for an interface that is not
    /// marked.
    /// <code><![CDATA[
    /// var handlers = World.Capabilities<INewPlayerHandler>();
    /// for (int i = 0; i < handlers.Count; i++) handlers[i].PlayerAdded(player);
    /// ]]></code>
    /// </summary>
    public IReadOnlyList<T> Capabilities<T>() where T : class => CapabilityArray<T>();

    T[] CapabilityArray<T>() where T : class
    {
        if (capabilities.TryGetValue(typeof(T), out var known)) return (T[])known;
        if (!typeof(T).IsInterface || !typeof(T).IsDefined(typeof(CapabilityAttribute), false))
            throw new InvalidOperationException($"{typeof(T).FullName} is no capability: mark the interface [Capability]");
        var found = systems.OfType<T>().ToArray();
        capabilities[typeof(T)] = found;
        return found;
    }
}
