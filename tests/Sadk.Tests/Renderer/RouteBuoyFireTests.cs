using Core.Game.Navy;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The sea route buoys' fire (<see cref="RouteBuoyFires"/>, <c>RouteBuoy::Tick</c> S 006dbd10): a route's buoys burn while one of
/// its assigned ships is a live ship, read from the route's state, so a loaded save's buoys burn as the running match's did;
/// the emitter stands at the buoy-space point (0, 3.75, 0) of the bobbing buoy. MP_6P_ship_ahoi's route from player 0's
/// harbour (36, 71) to the free harbour (45, 55).
/// </summary>
public sealed class RouteBuoyFireTests
{
    static readonly EntityId HomeHarbour = new(155019), Route = new(175082);

    static void Step(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
    }

    [Fact]
    public void ABuoyBurnsWhileItsRouteHasALiveShipAndAfterALoad()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        world.TakeEvents();
        Step(world);
        var navy = world.System<NavySystem>();
        Assert.False(RouteBuoyFires.Burns(world, Route));

        // an idle ship anchored off the harbour, then assigned to the route
        var ship = navy.CreateShip(0, navy.HarbourById(HomeHarbour)!.Exits[0].Cell);
        for (int t = 0; t < 300 && !(ship.Movement.LyingStill && !ship.Movement.MarkedTile.IsNone); t++) Step(world);
        Assert.False(RouteBuoyFires.Burns(world, Route));
        Assert.True(navy.AssignNearestIdleShip(navy.RouteById(Route)!, 0));
        Step(world);
        Assert.True(RouteBuoyFires.Burns(world, Route));

        // the save's world: the same route burns from its state, with no event of the running match
        var bytes = world.Save(world.StartClock);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.True(RouteBuoyFires.Burns(loaded, Route));
        Assert.False(RouteBuoyFires.Burns(loaded, new EntityId(1)));
    }

    [Fact]
    public void TheFireStandsOnTheBobbingBuoy()
    {
        var buoy = new Transform3D(Basis.Identity.Scaled(new Vector3(1, 2, 1)), new Vector3(10, 4, -3));
        const float water = 1.5f;
        foreach (double t in new[] { 0.0, 1.25, 3605.5 })
        {
            var p = RouteBuoyFires.EmitterAt(buoy, water, t);
            float tt = (float)(t % 3600);
            float bob = 0.15f * MathF.Sin(tt * MathF.PI * 0.45f + 10f + 3f * 143.5f);
            Assert.Equal(10f, p.X, 4);
            Assert.Equal(-3f, p.Z, 4);
            Assert.Equal(water + bob + RouteBuoyFires.Height * 2f, p.Y, 4);
        }
    }
}
