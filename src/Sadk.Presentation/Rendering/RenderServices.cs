using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// What a world renderer's layers offer one another, by interface (docs/remake/renderer.md §2.2): the fog of war a layer
/// hides its objects with, the particles it starts, the ground occlusion it reports its occluders to. A layer asks for the
/// interface, never for the layer behind it, so a mod replaces one service without the layers that use it noticing:
/// <code><![CDATA[
/// // a layer's Show: what it needs, resolved once
/// fog = renderer.Services.Get<IFogOfWar>();
/// // a layer that offers one, before any layer is shown
/// public void ProvideServices(RenderServices services) => services.Provide<IFogOfWar>(this);
/// ]]></code>
/// The renderer fills it each time it shows a world: first every layer in order (<see cref="IWorldLayer.ProvideServices"/>),
/// then the registrations of its world kind (<see cref="WorldServices"/>), each over what is there. It empties it when the
/// world is taken away, so it keeps no layer of a world no longer shown, nor any mod's object, alive.
/// </summary>
[ModApi]
public sealed class RenderServices
{
    // per interface, the services offered in order: the last one still offered is the interface's service
    readonly Dictionary<Type, List<Offer>> offered = new();

    sealed class Offer(RenderServices owner, Type type, object service) : IDisposable
    {
        public readonly Type Type = type;
        public readonly object Service = service;

        public void Dispose() => owner.Withdraw(this);
    }

    /// <summary>
    /// The service of an interface: the latest offer still standing, or null when nothing offers it (a renderer without the
    /// layer that does: a gallery, a mod's world).
    /// </summary>
    public T? Get<T>() where T : class =>
        offered.TryGetValue(typeof(T), out var offers) ? (T)offers[^1].Service : null;

    /// <summary>
    /// Offers <paramref name="service"/> as the renderer's <typeparamref name="T"/>, over any earlier offer. Disposing the
    /// result withdraws exactly this offer, so the one it covered is the service again; the renderer withdraws every offer
    /// when its world goes.
    /// </summary>
    public IDisposable Provide<T>(T service) where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        var offer = new Offer(this, typeof(T), service);
        if (!offered.TryGetValue(typeof(T), out var offers)) offered[typeof(T)] = offers = new List<Offer>();
        offers.Add(offer);
        return offer;
    }

    void Withdraw(Offer offer)
    {
        if (offered.TryGetValue(offer.Type, out var offers) && offers.Remove(offer) && offers.Count == 0) offered.Remove(offer.Type);
    }

    /// <summary>
    /// The interfaces offered, with the type of the object that serves each, by interface name (for the load report).
    /// </summary>
    public IReadOnlyList<(Type Service, Type By)> Offered =>
        offered.OrderBy(p => p.Key.FullName, StringComparer.Ordinal).Select(p => (p.Key, p.Value[^1].Service.GetType())).ToList();

    /// <summary>
    /// Withdraws every offer (the world is taken away).
    /// </summary>
    public void Clear() => offered.Clear();
}

/// <summary>
/// The services a mod puts over a world kind's layers (<see cref="RenderServices"/>): each registration is asked, every time
/// a renderer of that kind shows a world and after its layers offered theirs, for its service, and is handed the one in
/// place (a layer's, or an earlier registration's) to wrap or replace. Registrations are asked in the order they were made.
/// A mod hands the registration to its context, which disposes it with the mod; a renderer that shows a world after that
/// has the service it covered again:
/// <code><![CDATA[
/// ctx.Own(WorldServices.Register<IFogOfWar>("core.game.map", (renderer, fog) => new RevealAll(fog)));
/// ]]></code>
/// A renderer showing its world when a registration comes or goes keeps the services it resolved until it shows a world
/// again, as it keeps its layers (<see cref="WorldLayers"/>).
/// </summary>
public static class WorldServices
{
    sealed class Entry(string world, Action<WorldRenderer, RenderServices> apply) : IDisposable
    {
        public readonly string World = world;
        public readonly Action<WorldRenderer, RenderServices> Apply = apply;

        public void Dispose()
        {
            lock (entries) entries.Remove(this);
        }
    }

    static readonly List<Entry> entries = new();

    /// <summary>
    /// Registers a service of <typeparamref name="T"/> for renderers of one world kind (<see cref="WorldRenderer.WorldKind"/>):
    /// <paramref name="create"/> gets the renderer and the service in place (null when none is) and returns the renderer's
    /// service, or null to leave the one in place. Dispose the result to take it away again.
    /// </summary>
    [ModApi]
    public static IDisposable Register<T>(string world, Func<WorldRenderer, T?, T?> create) where T : class
    {
        var entry = new Entry(world, (renderer, services) =>
        {
            if (create(renderer, services.Get<T>()) is { } service) services.Provide(service);
        });
        lock (entries) entries.Add(entry);
        return entry;
    }

    /// <summary>
    /// Puts the registrations of a world kind over the services its layers offered, in the order they were made.
    /// </summary>
    public static void ApplyAll(string world, WorldRenderer renderer, RenderServices services)
    {
        List<Entry> of;
        lock (entries) of = entries.Where(e => e.World == world).ToList();
        foreach (var e in of) e.Apply(renderer, services);
    }
}
