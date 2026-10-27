using System.Xml.Linq;
using Core.Game.Navy;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Renderer;

/// <summary>
/// Ships and sea routes in the selection (sadk-resurrected docs/sim/ingame-ui.md §3.5, §3.6, game-commands.md §5.1): the click's
/// picks (<c>Cursor::SelectAtCursor</c> S 00788370), the selection kinds (<c>MenuSelection_ComputeSelectionKind</c> S 006156a0),
/// a ship on a route selecting the route (<c>MenuSelection_MakeUniqueFromState</c> S 00615a10), the route's actions 1..3
/// (<c>SetSelectionKind</c> S 00616f40, <c>RefreshAvailability</c> S 00623da0, <c>ExecuteAction</c> S 00623730), their commands'
/// binary forms, the boxes' content (<c>InfoBoxShip::Update</c> S 0063c100, <c>InfoBoxShipRoute::Update</c> S 0063cb70) and the
/// world picks' tests (<c>Ray::IntersectAABB</c> S 006ec680, <c>Ray::IntersectTriangle</c> S 006ec8a0). The world cases run on
/// MP_6P_ship_ahoi: player 0's harbour (36, 71) and the route from it to the free harbour (45, 55).
/// </summary>
public sealed class ShipSelectionTests
{
    const string Map = "MP_6P_ship_ahoi";
    static readonly EntityId HomeHarbour = new(155019), Route = new(175082);

    sealed record Run(World World, NavySystem Navy, MenuSelection Selection)
    {
        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }
    }

    static Run? Open(int local = 0)
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        var selection = BaseSelection.Selection(() => world, local, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, local) : 0,
            c => world.Execute(c, local).Accepted);
        var run = new Run(world, world.System<NavySystem>(), selection);
        run.Step();
        return run;
    }

    // an idle ship of player 0 anchored off its harbour
    static Ship AnchoredShip(Run run)
    {
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var ship = run.Navy.CreateShip(0, home.Exits[0].Cell);
        for (int t = 0; t < 300 && !(ship.Movement.LyingStill && !ship.Movement.MarkedTile.IsNone); t++) run.Step();
        Assert.True(ship.Movement.LyingStill);
        return ship;
    }

    [Fact]
    public void ARouteIsSelectableByTheOwnerOfOneOfItsHarbours()
    {
        if (Open() is not { } run) return;
        var target = new SelectionTarget(GameSelection.ShipRoute, Route);
        // harbour A or B set and the local player's (Harbor +0x08): kind 0; player 1 owns neither end
        Assert.Equal(SelectionKind.ShipRoute, SelectionRules.Compute(run.World, 0, target));
        Assert.Equal(SelectionKind.None, SelectionRules.Compute(run.World, 1, target));
        Assert.Equal(new string?[] { GameActions.ShipRouteStartExpedition, GameActions.ShipRouteStopExpedition, GameActions.ShipRouteFinishExpedition, null }, SelectionRules.Actions(SelectionKind.ShipRoute, true));
    }

    [Fact]
    public void AShipIsTheOwnersAndHasNoActions()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        var target = new SelectionTarget(GameSelection.Ship, ship.Id);
        Assert.Equal(SelectionKind.Ship, SelectionRules.Compute(run.World, 0, target));
        Assert.Equal(SelectionKind.None, SelectionRules.Compute(run.World, 1, target));
        // SetSelectionKind S 00616f40 puts nothing on the buttons for kind 1
        Assert.Equal(new string?[] { null, null, null, null }, SelectionRules.Actions(SelectionKind.Ship, true));
        // an idle ship stays itself; once on a route it selects the route (S 00615a10)
        Assert.Equal(target, SelectionRules.Resolve(run.World, target));
        Assert.True(run.Navy.AssignNearestIdleShip(run.Navy.RouteById(Route)!, 0));
        Assert.Equal(new SelectionTarget(GameSelection.ShipRoute, Route), SelectionRules.Resolve(run.World, target));
    }

    [Fact]
    public void TheClickPicksInTheOriginalsOrder()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        var water = ship.Cell;
        // the ship the ray hits, then the buoy: a ship hit wins over a route hit
        var both = new WorldHits(EntityId.None, ship.Id, Route);
        Assert.Equal(new SelectionTarget(GameSelection.Ship, ship.Id), SelectionRules.Pick(run.World, 0, water, both));
        Assert.Equal(new SelectionTarget(GameSelection.ShipRoute, Route),
            SelectionRules.Pick(run.World, 0, water, new WorldHits(EntityId.None, EntityId.None, Route)));
        // a building on the cell comes before both, the ray's building before it
        var castle = run.World.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        Assert.Equal(new SelectionTarget(GameSelection.Building, castle.Id), SelectionRules.Pick(run.World, 0, castle.Cell, both));
        Assert.Equal(new SelectionTarget(GameSelection.Building, castle.Id),
            SelectionRules.Pick(run.World, 0, water, new WorldHits(castle.Id, ship.Id, Route)));
        // a building without a render instance is not taken from the cell (PickSelectableEntityAtCell S 00787f40)
        Assert.Equal(new SelectionTarget(GameSelection.Ship, ship.Id), SelectionRules.Pick(run.World, 0, castle.Cell, both, _ => false));
    }

    [Fact]
    public void ARouteClickStartsAndStopsAnExpedition()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        var s = run.Selection;
        // a click on the ship: it has no route yet, so the ship box opens without actions
        Assert.True(s.SelectAt(ship.Cell, new WorldHits(EntityId.None, ship.Id, EntityId.None)));
        Assert.Equal(SelectionKind.Ship, s.Kind);
        Assert.Equal(new string?[] { null, null, null, null }, s.Actions);
        // a click on the route's buoy: the route box with start, stop and found
        Assert.True(s.SelectAt(ship.Cell, new WorldHits(EntityId.None, EntityId.None, Route)));
        Assert.Equal(SelectionKind.ShipRoute, s.Kind);
        Assert.Equal(new string?[] { GameActions.ShipRouteStartExpedition, GameActions.ShipRouteStopExpedition, GameActions.ShipRouteFinishExpedition, null }, s.Actions);
        Assert.Equal((true, 0), s.Availability(GameActions.ShipRouteStartExpedition));
        Assert.Equal((false, 1), s.Availability(GameActions.ShipRouteStopExpedition));
        Assert.Equal((false, 1), s.Availability(GameActions.ShipRouteFinishExpedition));
        // button 1: 0x2001A with the route and the local player
        Assert.Equal(GameActions.ShipRouteStartExpedition, s.Press(0));
        Assert.Equal(new AssignShipToRoute(Route.Value, 0), s.Sent[^1]);
        Assert.True(ship.ExpeditionActive);
        Assert.Equal(Route, ship.Movement.Route);
        Assert.Equal((false, 4), s.Availability(GameActions.ShipRouteStartExpedition));
        Assert.Equal((true, 0), s.Availability(GameActions.ShipRouteStopExpedition));
        Assert.Equal((false, 2), s.Availability(GameActions.ShipRouteFinishExpedition));
        // a click on the ship now selects its route
        Assert.True(s.SelectAt(ship.Cell, new WorldHits(EntityId.None, ship.Id, EntityId.None)));
        Assert.Equal(new SelectionTarget(GameSelection.ShipRoute, Route), s.Target);
        // the route box shows the ship's expedition
        var content = BaseSelection.Read<ShipBoxPart>(run.World, s.Kind, s.Target, "!SHIP ROUTE", 0);
        Assert.Equal(run.Navy.ShipNameKey(ship), content.Headline);
        Assert.Equal(InfoBoxShips.RouteHelp, content.Help);
        Assert.Equal(ShipRouteMode.Expedition, content.Content!.Mode);
        // button 2: 0x2001B; the ship turns back (state 7)
        Assert.Equal(GameActions.ShipRouteStopExpedition, s.Press(1));
        Assert.Equal(new AbortExpedition(Route.Value, 0), s.Sent[^1]);
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
    }

    [Fact]
    public void TheBoxesShowTheShipAndARouteWithoutOne()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        // the ship box: its name, the help text, nothing aboard
        var box = BaseSelection.Read<ShipBoxPart>(run.World, SelectionKind.Ship, new SelectionTarget(GameSelection.Ship, ship.Id), "!SHIP", 0);
        Assert.Equal(run.Navy.ShipNameKey(ship), box.Headline);
        Assert.Equal(InfoBoxShips.ShipHelp, box.Help);
        Assert.Empty(box.Content!.Goods);
        Assert.Empty(box.Content.Settlers);
        // the route without a ship of the local player: !NO SHIP, nothing shown
        var route = BaseSelection.Read<ShipBoxPart>(run.World, SelectionKind.ShipRoute, new SelectionTarget(GameSelection.ShipRoute, Route), "!SHIP ROUTE", 0);
        Assert.Equal(InfoBoxShips.NoShip, route.Headline);
        Assert.Equal(ShipRouteMode.None, route.Content!.Mode);
        // lying still in state 0: no state text
        Assert.Equal("", InfoBoxShips.StateKey(ship));
    }

    [Fact]
    public void TheRouteCommandsHaveTheOriginalsEvent()
    {
        // EventInt64_1Integer (class tag 0x22222020): the type, the sender's net id and slot, the route's unique (low, high), the
        // player (S 00782d80, S 00782e40, S 00782f00)
        var commands = SimKit.Catalog(SimKit.CoreGame).Commands;
        foreach (var (command, type) in new (IGameCommand, byte)[]
                 {
                     (new AssignShipToRoute(0x0000_0001_0002_AB2AL, 3), 0x1A), (new AbortExpedition(0x0000_0001_0002_AB2AL, 3), 0x1B),
                     (new FoundColony(0x0000_0001_0002_AB2AL, 3), 0x1C),
                 })
        {
            var w = new SimBinaryWriter();
            commands.WriteOriginal(w, command, 0xEFFFFFCC, 2);
            Assert.Equal(new byte[]
            {
                0x20, 0x20, 0x22, 0x22, type, 0x00, 0x02, 0x00, 0xCC, 0xFF, 0xFF, 0xEF, 0x02, 0x00, 0x00, 0x00,
                0x2A, 0xAB, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00,
            }, w.ToArray());
            Assert.Equal(command, commands.ReadOriginal(new SimBinaryReader(w.ToArray())).Command);
        }
    }

    [Fact]
    public void TheRouteBoxNarrowsForTheExpeditionAndTheSeaAttack()
    {
        if (Converted("game/ui/layout/menuingame.xml") is not { } layout) return;
        var templates = Converted("game/ui/layout/templates.xml");
        var boxes = SelectionLayout.Read(layout, templates);
        var box = boxes.Box("infoboxShipRoute")!;
        var element = new UiTemplates(templates).Element(box.Own!);
        // S 0063c8a0: the box's width; less the tab control's 352, plus the containers' 252
        Assert.Equal((518f, 418f, 418f), InfoBoxShips.Widths(element, box.Size.X));
    }

    [Fact]
    public void TheBoxTestOfTheMapObjectPickIsTheOriginals()
    {
        var box = new Aabb(new Vector3(-1, -1, -1), new Vector3(2, 2, 2));
        Assert.True(WorldPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Down, box));
        Assert.False(WorldPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Up, box));
        // parallel to a slab: inside below the maximum hits, on the maximum misses (S 006ec680's parity test)
        Assert.True(WorldPicks.RayHitsBox(new Vector3(0.5f, 10, 0), Vector3.Down, box));
        Assert.False(WorldPicks.RayHitsBox(new Vector3(1, 10, 0), Vector3.Down, box));
        // the triangle test ignores the distance along the ray: a triangle behind the origin counts
        var (a, b, c) = (new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(0, 0, 1));
        Assert.True(WorldPicks.CrossesTriangle(new Vector3(0, 5, 0), Vector3.Down, a, b, c));
        Assert.True(WorldPicks.CrossesTriangle(new Vector3(0, -5, 0), Vector3.Down, a, b, c));
        Assert.False(WorldPicks.CrossesTriangle(new Vector3(3, 5, 0), Vector3.Down, a, b, c));
        // a ray in the triangle's plane: the determinant is 0
        Assert.False(WorldPicks.CrossesTriangle(new Vector3(-5, 0, 0), Vector3.Right, a, b, c));
    }

    [Fact]
    public void ThePickListKeepsTheOriginalsOrder()
    {
        var list = new MapObjectPickList();
        var path = new[] { new MapPos(1, 1), new MapPos(2, 1) };
        list.Apply(new ShipRouteAdded(new EntityId(10), null, -1, path[0], default, AddReason.Loaded, path, true));
        list.Apply(new ShipRouteAdded(new EntityId(11), null, -1, path[0], default, AddReason.Loaded, path, false));
        list.Apply(new BuildingAdded(new EntityId(20), null, 0, new MapPos(5, 5), default, AddReason.Placed, null, new MapPos(5, 6), 1f, 1f));
        Assert.Equal(new[] { (8, 10L, 0), (8, 10L, 1), (8, 11L, 0), (6, 20L, 0) },
            list.Entries.Select(e => (e.Kind, e.Id.Value, e.End)));
        // a removal moves the last object into the place (MapObjLayer::RemoveObject S 0068cff0)
        list.Apply(new EntityRemoved(new EntityId(10), EntityKind.ShipRoute, null, -1, new MapPos(1, 1), default, RemoveReason.Removed));
        Assert.Equal(new[] { (6, 20L, 0), (8, 11L, 0) }, list.Entries.Select(e => (e.Kind, e.Id.Value, e.End)));
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;
}
