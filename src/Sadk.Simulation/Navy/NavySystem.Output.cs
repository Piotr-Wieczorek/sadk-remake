using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// What the presentation draws of the ships and routes besides the ships' motion (docs/remake/sim-boundary.md §4.4): each
/// ship's render inputs (<see cref="ShipRenderInputsChanged"/>) and whether a route is served
/// (<see cref="ShipRouteServedChanged"/>), announced where they changed.
/// </para>
/// </remarks>
public sealed partial class NavySystem : IRenderInputSource
{
    /// <summary>
    /// A ship's render inputs now, each as <see cref="IShipView"/> answers it. Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static ShipRenderInputs RenderInputsOf(Ship s) => new(s.State, s.RemainingMain, s.RemainingFrame);

    /// <summary>
    /// Whether a route is served now: one of the ships assigned to it is a live ship (what <c>S2CG::RouteBuoy::Tick</c>
    /// S 006dbd10 tests of the route's references at +0x58 for every buoy on every logic tick). Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool IsServed(ShipRoute route)
    {
        var assigned = route.Ships;
        for (int i = 0; i < assigned.Count; i++)
            if (shipById.ContainsKey(assigned[i])) return true;
        return false;
    }

    /// <summary>
    /// <see cref="ShipRenderInputsChanged"/> for every ship, in the ships' order, whose inputs differ from those it announced
    /// last, then <see cref="ShipRouteServedChanged"/> for every route, in the routes' order, whose being served changed
    /// (<see cref="Ship.AnnouncedInputs"/>, <see cref="ShipRoute.AnnouncedServed"/>, the presentation's bookkeeping: neither
    /// saved nor hashed). Only reads the world.
    /// </summary>
    public void AnnounceRenderInputs()
    {
        for (int i = 0; i < ships.Count; i++)
        {
            var s = ships[i];
            var inputs = RenderInputsOf(s);
            if (s.AnnouncedInputs == inputs) continue;
            s.AnnouncedInputs = inputs;
            World.Emit(new ShipRenderInputsChanged(s.Id, inputs));
        }
        for (int i = 0; i < routes.Count; i++)
        {
            var r = routes[i];
            bool served = IsServed(r);
            if (served == r.AnnouncedServed) continue;
            r.AnnouncedServed = served;
            World.Emit(new ShipRouteServedChanged(r.Id, served));
        }
    }
}
