using System.Runtime.CompilerServices;
using Core.Game.Village;
using Core.Game.Rendering.Selection;
using Core.Game;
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
/// The maintainer's idea 3, several ships per route and a dock action (accessibility pass): the mod
/// <c>src/Mods/Fleet</c>, loaded as a player's mod after core.game, raises <c>navy.routeCapacity</c> to two ferries,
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

    [Heavy]
    [Fact]
    public void TheSinkSacrificeSparesADockedShip()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "FleetMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "fleet", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var set = Load(conversion);
        PlaySink(set);
        Assert.True(set.Unload().Clean);
    }

    /// <summary>
    /// With two own routes a route gets its second ferry only when the other has its first (the maintainer's report of
    /// 2026-11-05: a route's second ferry was a ship another route then lacked): of two ships lying off the first route's
    /// exit each takes one route, and the third joins the nearer route.
    /// </summary>
    [Heavy]
    [Fact]
    public void ARouteGetsItsSecondFerryOnlyWhenEveryOwnRouteHasOne()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "FleetMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "fleet", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var set = Load(conversion);
        PlayTwoRoutes(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayTwoRoutes(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var (world, navy, ships) = Open(new World(set.Simulation!, MatchKit.Setup(map), new WorldInputs(set.Registry, map.Map)));
        // a second route of player 0: another route of the map, both its ends taken
        var first = navy.RouteById(Route)!;
        var second = navy.Routes.First(r => r.Id != Route);
        foreach (var end in new[] { second.HarbourA, second.HarbourB })
            if (navy.HarbourById(end) is { Owner: not 0 } other) world.System<MapSystem>().AddTerritorySource(other.Cell, 8, 0, true);
        Step(world, 1);
        Assert.Equal(0, navy.HarbourById(second.HarbourA)!.Owner);
        Assert.Equal(0, navy.HarbourById(second.HarbourB)!.Owner);

        Step(world, 400);
        Assert.Equal(1, navy.SeaRoutes.CountPlayerShips(first, 0));
        Assert.Equal(1, navy.SeaRoutes.CountPlayerShips(second, 0));

        // a third ship: both routes have a ferry, so it joins one of them
        var third = navy.CreateShip(0, HexGrid.Ring(navy.HarbourById(HomeHarbour)!.Exits[0].Cell, 2).First(c => navy.Coast.IsFreeWaterCell(c) && ships.All(s => s.Movement.Cell != c)));
        Step(world, 400);
        Assert.True(third.Movement.Route.IsValid);
        Assert.Equal(3, navy.SeaRoutes.CountPlayerShips(first, 0) + navy.SeaRoutes.CountPlayerShips(second, 0));
    }

    /// <summary>
    /// The fleet's client part (<c>src/Mods/Fleet/Client</c>) on core.game's opened surface: the sea route's box of
    /// both ships (the clicked one first, the other chosen in the box), the dock button on the route box's fourth button that
    /// docks the ship the box shows, and on the docked ship's own box the undock button. Taken away with its registration.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheRouteBoxShowsEveryShipAndItsButtonDocksTheShownOne()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "FleetMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "fleet", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var set = Load(conversion);
        RegisterPlayAndRemoveClient(set);
        Assert.Null(Core.Game.Rendering.Selection.SelectionActions.Find("fleet.dock"));
        Assert.True(set.Unload().Clean);
    }

    // in a frame of its own, so nothing of the mod's types stays referenced by the test's frame
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterPlayAndRemoveClient(ModSet set)
    {
        var registration = RegisterClient(set);
        try
        {
            PlayClient(set);
        }
        finally
        {
            registration.Dispose();
        }
    }

    // the client part into the mod's load context, registered as its client entry does (core.game's client entry needs a
    // running Godot, so the test loads no client code through the mod set)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static IDisposable RegisterClient(ModSet set)
    {
        Renderer.BaseSelection.Ensure();
        var sim = set.Mods.Single(m => m.Id == "fleet").Code.Single(a => a.GetName().Name == "FleetMod");
        var client = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sim)!
            .LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", "FleetMod.Client", "bin", "FleetMod.Client.dll"));
        var registration = new OwnerRegistration("test.fleet");
        client.GetType("Fleet.FleetClient")!.GetMethod("Register")!.Invoke(null, [registration.To]);
        return registration;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayClient(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var (world, navy, ships) = Open(new World(set.Simulation!, MatchKit.Setup(map), new WorldInputs(set.Registry, map.Map)));
        Step(world, 400);
        Assert.All(ships, x => Assert.Equal(Route, x.Movement.Route));
        var s = Renderer.BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        // a click on the second ship: the route's box (MakeUniqueFromState S 00615a10), the route's three actions and the dock
        s.RefreshFrom(new SelectionTarget(GameSelection.Ship, ships[1].Id), refreshPanel: false);
        Assert.Equal(SelectionKind.ShipRoute, s.Kind);
        Assert.Equal(new[] { GameActions.ShipRouteStartExpedition, GameActions.ShipRouteStopExpedition, GameActions.ShipRouteFinishExpedition, "fleet.dock" },
            s.Actions);
        var part = Assert.IsType<ShipBoxPart>(InfoBoxes.Read(world, s.Kind, s.Target, "", 0, s));
        var extension = Assert.Single(part.Extensions);
        Assert.Equal("RouteShips", extension.GetType().Name);
        // both ships of the player in the box (in the route's list order), the clicked one shown
        var onRoute = part.Content!.Ships;
        Assert.Equal(ships.Select(x => x.Id).Order(), onRoute.Order());
        Assert.Equal(ships[1].Id, part.Content.Ship);
        // the other chosen in the box: shown in the same frame, and the dock button acts on it
        extension.GetType().GetMethod("Choose")!.Invoke(extension, new object[] { onRoute.ToList().IndexOf(ships[0].Id) });
        part.Read(world, s.Target, 0);
        Assert.Equal(ships[0].Id, part.Content!.Ship);
        Assert.Equal("fleet.dock", s.Press(3));
        Assert.Equal("Dock", s.Sent[^1].GetType().Name);
        Assert.Equal(ships[0].Id.Value, (long)s.Sent[^1].GetType().GetProperty("Ship")!.GetValue(s.Sent[^1])!);
        Step(world, 600);
        Assert.Equal(ModStates.IdOf("fleet.docked"), ships[0].State);
        Assert.False(ships[0].Movement.Route.IsValid);
        // the docked ship: off the routes, its own box, the button shows undock, and its press sends the command again
        s.RefreshFrom(new SelectionTarget(GameSelection.Ship, ships[0].Id), refreshPanel: false);
        Assert.Equal(SelectionKind.Ship, s.Kind);
        Assert.Equal("fleet.dock", s.Actions[0]);
        Assert.Equal("fleet.undock", s.ShownAction(0));
        Assert.Equal("fleet.undock", s.Press(0));
        Step(world, 400);
        Assert.Equal(Route, ships[0].Movement.Route);
        // no ship selected: the button cannot be pressed
        s.Reset();
        Assert.Equal((false, 1), s.Availability("fleet.dock"));
    }

    // player 1, a god, runs its tribe's sink sacrifice at player 0 (the original's effect through the mod's SpareDockedShips):
    // the docked ship stays afloat, the ferries sink
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlaySink(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var (world, navy, ships) = Open(new World(set.Simulation!, MatchKit.Setup(map) with { GodPlayers = new[] { 1 } }, new WorldInputs(set.Registry, map.Map)));
        Step(world, 400);
        var dock = set.Simulation!.Commands.Types.Single(t => t.Id == "fleet.dock").Type;
        Assert.True(world.Execute((IGameCommand)Activator.CreateInstance(dock, ships[0].Id.Value)!, 0).Accepted);
        Step(world, 100);

        var village = world.System<VillageSystem>();
        var players = world.System<PlayerTable>();
        string tribe = players[1].TribeDef!.Entry!.Key;
        var templeType = set.Registry.Get(BaseKinds.Building, tribe switch { "bavarians" => "sacrificeBav", "egyptians" => "sacrificeClay", _ => "sacrifice" });
        var sinkKey = tribe switch { "bavarians" => "sacrifice_destroyShips", "egyptians" => "sacrifice_destroyShipsEgypt", _ => "sacrifice_destroyShipsScots" };
        var sink = set.Registry.Get(BaseKinds.Sacrifice, sinkKey);
        var castle = village.Buildings.First(b => b.Owner == 1);
        var q = world.System<MapSystem>().Query;
        var cell = HexGrid.Spiral(castle.Cell, 16).First(c => HexGrid.Distance(c, castle.Cell) >= 4 && q.CanPlaceBuildingTypeAt(templeType.As<BuildingDef>(), c, 1));
        var temple = village.PlaceBuilding(players[1], templeType, cell);
        var sacrifices = world.System<SacrificeSystem>();
        if (sacrifices.CheckCanOrder(temple, sink.Id) == 4)
        {
            Assert.True(world.Execute(new StartSacrificeResearch(temple.Id.Value, sink.Id), 1).Accepted);
            Step(world, sink.As<SacrificeDef>().ResearchDuration + 50);
        }
        Assert.Equal(0, sacrifices.CheckCanOrder(temple, sink.Id));
        sacrifices.Order(temple, sink.Id);
        sacrifices.SetTarget(temple, 0);
        foreach (var cost in sink.As<SacrificeDef>().Costs) temple.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(0, sacrifices.CheckCanStart(temple));
        sacrifices.StartOrdered(temple);
        Step(world, 60);
        Assert.False(NavySystem.IsSinkingOrSunk(ships[0]));
        Assert.Equal(ModStates.IdOf("fleet.docked"), ships[0].State);
        Assert.True(NavySystem.IsSinkingOrSunk(ships[1]));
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
        Assert.Equal("FerriesPerRoute", world.Rules.Get<IRouteCapacityRule>().GetType().Name);
        Assert.Equal("FleetFerry", navy.Ferry.GetType().Name);
        // the fleet changes the simulation: the match's saves are the remake's extended ones
        Assert.Equal(new[] { "fleet" }, set.Simulation!.ExtendedBy);
        Assert.Equal(SaveGame.ExtendedFileExtension, SaveGame.FileExtensionFor(set.Simulation));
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
        Assert.Equal(ModStates.IdOf("fleet.docked"), docked.State);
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
