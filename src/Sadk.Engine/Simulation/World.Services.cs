namespace Sadk.Engine.Simulation;

public sealed partial class World
{
    /// <summary>
    /// The offers of each service asked for, by interface: made once per world, at the first question.
    /// </summary>
    readonly Dictionary<Type, Array> serviceOffers = new();

    /// <summary>
    /// The service <typeparamref name="T"/> (an interface marked <see cref="ServiceAttribute"/>): the system of the world
    /// that implements it of the mod loaded last (<see cref="SimulationCatalog.MatchSet"/>; the base game's before every mod's;
    /// within one mod the last in tick order), null when no system does. The same answer for every question in the world's
    /// life: a system asks once, in its <see cref="SimSystem.Start"/> (which a loaded world runs too), and keeps it. An
    /// <c>InvalidOperationException</c> for an interface that is not marked.
    /// </summary>
    [ModApi(Since = "0.4")]
    public T? Service<T>() where T : class => ServiceOffers<T>() is { Count: > 0 } offers ? offers[^1] : null;

    /// <summary>
    /// The service <paramref name="self"/> covers (<see cref="Service{T}"/>'s order, one step down): what a wrapping system
    /// passes on to, null when it covers none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public T? ServiceBelow<T>(T self) where T : class
    {
        var offers = ServiceOffers<T>();
        for (int i = offers.Count - 1; i > 0; i--)
            if (ReferenceEquals(offers[i], self)) return offers[i - 1];
        return null;
    }

    /// <summary>
    /// Every system that offers the service <typeparamref name="T"/>, in the order of <see cref="Service{T}"/>: the service
    /// last.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<T> ServiceOffers<T>() where T : class
    {
        if (serviceOffers.TryGetValue(typeof(T), out var known)) return (T[])known;
        if (!typeof(T).IsInterface || !typeof(T).IsDefined(typeof(ServiceAttribute), false))
            throw new InvalidOperationException($"{typeof(T).FullName} is no service: mark the interface [Service(\"area.side\")]");
        var order = new List<(int Mod, int Tick, T Offer)>();
        for (int i = 0; i < systems.Length; i++)
            if (systems[i] is T offer) order.Add((ModRank(systemTypes[i]), i, offer));
        var found = order.OrderBy(o => o.Mod).ThenBy(o => o.Tick).Select(o => o.Offer).ToArray();
        serviceOffers[typeof(T)] = found;
        return found;
    }

    /// <summary>
    /// The services the world's systems offer, by name: each declared service interface one of them implements, with the
    /// system that serves it (<see cref="Service{T}"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<(string Name, Type Service, string System)> ServiceProviders
    {
        get
        {
            var byInterface = new Dictionary<Type, (int Mod, int Tick)>();
            for (int i = 0; i < systems.Length; i++)
                foreach (var type in systems[i].GetType().GetInterfaces())
                    if (type.IsDefined(typeof(ServiceAttribute), false))
                    {
                        var rank = (ModRank(systemTypes[i]), i);
                        if (!byInterface.TryGetValue(type, out var best) || rank.CompareTo(best) > 0) byInterface[type] = rank;
                    }
            return byInterface.Select(p => (((ServiceAttribute)Attribute.GetCustomAttribute(p.Key, typeof(ServiceAttribute), false)!).Name,
                    p.Key, systemTypes[p.Value.Tick].Id))
                .OrderBy(p => p.Item1, StringComparer.Ordinal).ToList();
        }
    }

    // the base game's systems first, then each mod's in load order; a mod outside the match set (a catalog without a mod set)
    // after them
    int ModRank(SystemType type)
    {
        if (type.Base) return -1;
        var set = Catalog.MatchSet;
        for (int i = 0; i < set.Count; i++)
            if (set[i].Id == type.Owner) return i;
        return set.Count;
    }
}
