using Sadk.Engine;
using Sadk.Engine.Mods;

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
public sealed class RenderServices : ServiceContainer
{
}

/// <summary>
/// The services a mod puts over a world kind's layers (<see cref="RenderServices"/>, docs/remake/mods.md §14.5): each world
/// kind has a registry of its own (<see cref="Of"/>) whose entries are asked, every time a renderer of that kind shows a world
/// and after its layers offered theirs, for their service, and are handed the one in place (a layer's, or an earlier entry's)
/// to wrap or replace. Entries are asked in the order they were registered. The entry goes with the mod that registered it;
/// a renderer that shows a world after that has the service it covered again:
/// <code><![CDATA[
/// ctx.Register(WorldServices.Of("core.game.map"), "mymod.revealAll",
///     ScopeService<WorldRenderer>.Of<IFogOfWar>((renderer, fog) => new RevealAll(fog)));
/// ]]></code>
/// A renderer showing its world when an entry comes or goes keeps the services it resolved until it shows a world
/// again, as it keeps its layers (<see cref="WorldLayers"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class WorldServices
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, RegistryKey<ScopeService<WorldRenderer>>> keys = new(StringComparer.Ordinal);

    /// <summary>
    /// The registry of a world kind's services (<see cref="WorldRenderer.WorldKind"/>): <c>engine.worldServices.&lt;kind&gt;</c>.
    /// </summary>
    public static RegistryKey<ScopeService<WorldRenderer>> Of(string world) =>
        keys.GetOrAdd(world, w => new RegistryKey<ScopeService<WorldRenderer>>("engine.worldServices." + w, RegistryTie.Registration));

    /// <summary>
    /// Puts the entries of a world kind over the services its layers offered, in the order they were registered.
    /// </summary>
    public static void ApplyAll(string world, WorldRenderer renderer, RenderServices services) =>
        ScopeService<WorldRenderer>.ApplyAll(RegistrySet.Current.Get(Of(world)), renderer, services);
}
