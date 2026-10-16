using Core.Game;
using Core.Game.Rendering.Streets;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The sea routes as the street layer's source hands them out (<c>Scene::OnSeaRouteCreated</c> S 00683040, the scene's slots
/// +0x90 / +0x94): every ship route of the world with its path, also to a sink that connects later, and gone with the route.
/// </summary>
public sealed class SeaRouteTests
{
    sealed class Sink : IStreetSink
    {
        public List<SeaRouteSpawn> Added { get; } = new();
        public List<long> Removed { get; } = new();
        public void Add(StreetSpawn street) { }
        public void Remove(long id) { }
        public void Upgrade(long id) { }
        public void HeightsChanged(GridRect vertices) { }
        public void AddSeaRoute(SeaRouteSpawn route) => Added.Add(route);
        public void RemoveSeaRoute(long id) => Removed.Add(id);
    }

    [Fact]
    public void TheSourceHandsOutEverySeaRouteWithItsPathAndTakesItAwayAgain()
    {
        var source = new SimulationStreets();
        var path = new[] { new MapPos(10, 10), new MapPos(11, 10), new MapPos(12, 11) };
        source.Apply(new ShipRouteAdded(new EntityId(7), null, -1, path[0], default, AddReason.Loaded, path, true));
        // a sink connecting later gets the routes made before
        var sink = new Sink();
        using var connection = source.Connect(sink);
        Assert.Equal(7, sink.Added.Single().Id);
        Assert.Equal(path, sink.Added.Single().Path);
        source.Apply(new ShipRouteAdded(new EntityId(8), null, -1, path[0], default, AddReason.Placed, path[..1], false));
        Assert.Equal(new long[] { 7, 8 }, sink.Added.Select(r => r.Id).ToArray());
        source.Apply(new EntityRemoved(new EntityId(7), EntityKind.ShipRoute, null, -1, path[0], default, RemoveReason.Removed));
        Assert.Equal(new long[] { 7 }, sink.Removed.ToArray());
        Assert.Equal(1, source.SeaRouteCount);
    }

    [Fact]
    public void TheMapsSeaRoutesReachTheStreetLayerFromTheWorldsBuild()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var source = new SimulationStreets();
        foreach (var e in world.TakeEvents()) source.Apply(e);
        var sink = new Sink();
        using var connection = source.Connect(sink);
        var routes = world.System<NavySystem>().Routes;
        Assert.NotEmpty(routes);
        Assert.Equal(routes.Select(r => r.Id.Value).OrderBy(i => i), sink.Added.Select(r => r.Id).OrderBy(i => i));
        foreach (var r in routes) Assert.Equal(r.Path, sink.Added.Single(a => a.Id == r.Id.Value).Path);
    }
}
