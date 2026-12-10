using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public static partial class EditObjectKinds
{
    /// <summary>
    /// The harbours' kind (docs/remake/map-editor.md §4.3, Harbours): a harbour taken off the map with the routes that end at it
    /// (the original's <c>Harbor::dtor</c> S 005b5530 erases them through its exits, S 005bc450) and put back with them, the same
    /// objects and ids. Its buoys are its exits that a route ends at: they come and go with the harbour and the route. The map
    /// editor registers it while it is loaded.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static IEditObjectKind Harbours { get; } = new HarbourKind();

    /// <summary>
    /// The sea routes' kind (docs/remake/map-editor.md §4.3, Routes): a route taken off the map and put back, the same object and
    /// id, its harbours' exits linked again. The map editor registers it while it is loaded.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static IEditObjectKind ShipRoutes { get; } = new ShipRouteKind();

    sealed record RouteToken(ShipRoute Route, int Index);

    sealed record HarbourToken(Harbour Harbour, int Index, IReadOnlyList<RouteToken> Routes);

    // both kinds put back only what is off the map and take off only what is on it, so an edit that records a harbour and one of
    // its routes separately (a tracked removal) undoes and redoes in either order
    sealed class ShipRouteKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.ShipRoute;

        public object? Capture(World world, EntityId id)
        {
            var navy = world.System<NavySystem>();
            return navy.RouteById(id) is { } r ? new RouteToken(r, IndexOf(navy.Routes, r)) : null;
        }

        public void Detach(World world, object token)
        {
            var navy = world.System<NavySystem>();
            var r = ((RouteToken)token).Route;
            if (navy.RouteById(r.Id) == r) navy.DetachRoute(r);
        }

        public void Reattach(World world, object token)
        {
            var navy = world.System<NavySystem>();
            var t = (RouteToken)token;
            if (navy.RouteById(t.Route.Id) is null) navy.ReattachRoute(t.Route, t.Index);
        }
    }

    sealed class HarbourKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Harbour;

        public object? Capture(World world, EntityId id)
        {
            var navy = world.System<NavySystem>();
            if (navy.HarbourById(id) is not { } h) return null;
            var routes = navy.RoutesOf(id).Select(r => new RouteToken(r, IndexOf(navy.Routes, r))).ToList();
            return new HarbourToken(h, IndexOf(navy.Harbours, h), routes);
        }

        public void Detach(World world, object token)
        {
            var navy = world.System<NavySystem>();
            var t = (HarbourToken)token;
            // the routes last first, so each one's index is its place while the later ones are still there
            for (int i = t.Routes.Count - 1; i >= 0; i--)
                if (navy.RouteById(t.Routes[i].Route.Id) == t.Routes[i].Route) navy.DetachRoute(t.Routes[i].Route);
            if (navy.HarbourById(t.Harbour.Id) == t.Harbour) navy.DetachHarbour(t.Harbour);
        }

        public void Reattach(World world, object token)
        {
            var navy = world.System<NavySystem>();
            var t = (HarbourToken)token;
            if (navy.HarbourById(t.Harbour.Id) is null) navy.ReattachHarbour(t.Harbour, t.Index);
            foreach (var r in t.Routes)
                if (navy.RouteById(r.Route.Id) is null) navy.ReattachRoute(r.Route, r.Index);
        }
    }

    static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
    {
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], item)) return i;
        return -1;
    }
}
