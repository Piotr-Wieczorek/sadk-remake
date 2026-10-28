using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Sacrifices;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The maintainer's idea 3, several ships per route and a dock action (accessibility pass): the test mod
/// <c>tests/TestMods/FleetMod</c>, loaded as a player's mod after core.game, raises <c>navy.routeCapacity</c> to two ferries,
/// derives the ships' state machine <c>navy.ferry</c> (a docked state off the routes, docks shared by one player's ships),
/// adds the command <c>fleet.dock</c> and replaces the sink sacrifice's effect so docked ships are spared. On
/// MP_6P_ship_ahoi player 0 holds both ends of a route: two new ships both take it up (the base game: one), a docked ship
/// stays off the routes and afloat at its anchorage, and undocked takes the route up again. Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class FleetModTests : IDisposable
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71), the free harbour across its route (45, 55) and the route (as SeaCargoTests)
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [Fact]
    public void TwoFerriesServeARouteAndADockedShipStaysOffItAfloat()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        // the base game: the second ship finds no room on the route
        var (baseWorld, _, baseShips) = Open(MatchKit.Build(MatchKit.Map(Map)));
        Step(baseWorld, 400);
        Assert.Equal(1, baseShips.Count(s => s.Movement.Route == Route));

        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "FleetMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "fleet", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var set = Load(conversion);
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "fleet" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var (world, navy, ships) = Open(new World(set.Simulation!, MatchKit.Setup(map), new WorldInputs(set.Registry, map.Map)));
        Assert.Equal("TwoFerriesPerRoute", world.Rules.Get<IRouteCapacityRule>().GetType().Name);
        Assert.Equal("FleetFerry", navy.Ferry.GetType().Name);
        Assert.True(world.Catalog.Named.TryGet<ISacrificeEffect>(SacrificeEffectNames.Registry, "sacrifice.functionDestroyShips", out var sink));
        Assert.Equal("SpareDockedShips", sink.GetType().Name);

        // both new ships take up the route and each reserves a dock
        Step(world, 400);
        Assert.All(ships, s => Assert.Equal(Route, s.Movement.Route));
        Assert.Equal(2, navy.SeaRoutes.CountPlayerShips(navy.RouteById(Route)!, 0));

        // docked: off the route, anchored, afloat
        var docked = ships[0];
        var dock = set.Simulation!.Commands.Types.Single(t => t.Id == "fleet.dock").Type;
        var command = (IGameCommand)Activator.CreateInstance(dock, docked.Id.Value)!;
        Assert.False(world.Execute(command, 1).Accepted);
        Assert.True(world.Execute(command, 0).Accepted);
        Step(world, 600);
        Assert.Equal(ShipFerry.FirstModState, docked.State);
        Assert.False(docked.Movement.Route.IsValid);
        Assert.False(docked.Movement.MarkedTile.IsNone);
        Assert.Equal(100, docked.Condition);
        Assert.Equal(Route, ships[1].Movement.Route);

        // undocked: back on the route after the search's 100 still ticks
        Assert.True(world.Execute(command, 0).Accepted);
        Step(world, 400);
        Assert.Equal(Route, docked.Movement.Route);
    }

    // player 0 owns both ends of the route; two finished ships off the home harbour
    static (World World, NavySystem Navy, List<Ship> Ships) Open(World world)
    {
        world.TakeEvents();
        var navy = world.System<NavySystem>();
        Step(world, 1);
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        world.System<MapSystem>().AddTerritorySource(far.Cell, 8, 0, true);
        Step(world, 1);
        Assert.Equal(0, far.Owner);
        var exit = home.Exits[0].Cell;
        var second = HexGrid.Ring(exit, 1).First(c => navy.Coast.IsFreeWaterCell(c));
        var ships = new List<Ship> { navy.CreateShip(0, exit), navy.CreateShip(0, second) };
        return (world, navy, ships);
    }

    static void Step(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }
}
