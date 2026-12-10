using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Demo;

/// <summary>
/// The passive features of the accessibility pass's first round, set up for player 0 (a god, the Scots) as a player would
/// do it, through the player's commands and the opened operations: each step posts a message at its place, so a click in
/// the message list moves the camera there.
/// <list type="bullet">
/// <item><description>a storehouse joined to the castle, the castle refusing planks (warehouseban): carriers take them
/// over;</description></item>
/// <item><description>the Scots' streets upgraded (scotsroads): the demo ends the streets' measuring period early, the
/// base game's upgrade asks the rules;</description></item>
/// <item><description>a guard house whose garrison is kept in slots by level, two set by hand (garrisonslots);</description></item>
/// <item><description>a temple ordering the mineral alchemy, the territory's deposits emptied first (alchemy);</description></item>
/// <item><description>two ferries on one sea route, one docked later (fleet);</description></item>
/// <item><description>a water street across water deeper than the original allows (with core.game's match setting
/// <c>core.game.longWaterStreets</c> on).</description></item>
/// </list>
/// </summary>
[SimSystem("demo.showcase", After = "core.game.village")]
public sealed class Showcase : GameSystem
{
    const int Me = 0;
    int tick;
    readonly List<Street> streets = new();
    Ship? toDock;
    Building? temple, guard, speedTemple;
    Street? waterStreet;


    public override void Start(MatchSetup setup)
    {
        // the alchemy's effect fires when its costs are delivered and it starts
        OnSacrificeStarted(s =>
        {
            if (s.Owner == Me && s.Definition.Key.StartsWith("alchemy.", StringComparison.Ordinal))
                Say("Demo: the mineral alchemy started: the territory's deposits are full again", World.Building(s.Building)?.Cell ?? MapPos.None);
        });
    }

    public override void Update()
    {
        tick++;
        if (tick == 2) SetUp();
        // the streets have carried for a while: their measuring period ends now instead of after 6001 ticks
        // the alchemy's carriers have shown the way; the rest of its costs arrive at once (the demo's shortcut)
        if (tick == 300 && temple is { } t) DeliverCosts(t);
        // the temple is no automatic sacrifice building: the player starts it once its costs are in (command 0x20026)
        if (tick == 310 && temple is { } u) StartAlchemy(u);
        // the Scots' ritual of nimble feet (sacrifice_carrierSpeed): the carriers run faster, with the running particles
        if (tick == 320 && speedTemple is { } v) StartSacrifice(v, "sacrifice_carrierSpeed", "Demo: the ritual of nimble feet runs: the carriers run faster, with their running particles");
        if (tick == 400) UpgradeStreets();
        if (tick == 900 && toDock is { } ship) Dock(ship);
        if (tick % 1500 == 0 && guard is { } g) ReportGarrison(g);
        if (tick == 1000) ReportExpeditions();
        if (tick % 600 == 0 && tick <= 1800 && waterStreet is { } w)
            Say(w.Carrier.IsValid ? "Demo: a carrier rows the water street" : "Demo: the water street has no carrier yet", w.Path[w.Path.Count / 2]);
    }

    void SetUp()
    {
        if (Village.Buildings.FirstOrDefault(b => b.Owner == Me && b.Definition.Entry?.Key == "castle") is not { } castle)
        {
            Say("Demo: no Scots castle for player 0", MapPos.None);
            return;
        }
        Warehouse(castle);
        Garrison(castle);
        Alchemy(castle);
        Fleet();
        if (Place("sacrifice", castle, 8, 14) is { } second)
        {
            speedTemple = second;
            Connect(castle, second);
            var speed = World.Registry!.Get(BaseKinds.Sacrifice, "sacrifice_carrierSpeed");
            var sacrifices = World.System<SacrificeSystem>();
            int refusal = sacrifices.CheckCanOrder(second, speed.Id);
            if (refusal == 0) sacrifices.Order(second, speed.Id);
            else Say($"Demo: the second temple cannot order the ritual of nimble feet (reason {refusal})", second.Cell);
        }
        WaterStreet(castle);
    }

    // ── idea 2: a warehouse refuses a good ──────────────────────────────────────────────────────────────────────────────
    void Warehouse(Building castle)
    {
        if (Place("depot", castle, 5, 9) is not { } store) return;
        Connect(castle, store);
        var plank = World.Registry!.Good("plank").Entry!;
        World.System<WarehouseBanMod.Bans>().Forbid(castle, plank);
        Say("Demo: the castle refuses planks; carriers take them to the storehouse", store.Cell);
    }

    // ── idea 7: garrison slots by soldier level ────────────────────────────────────────────────────────────────────────
    void Garrison(Building castle)
    {
        if (Place("guardHouse", castle, 7, 11) is not { } guard) return;
        this.guard = guard;
        Connect(castle, guard);
        if (guard.Component<GarrisonSlotsMod.SlotsState>(GarrisonSlotsMod.SlotsType.Name) is { } slots)
        {
            slots.Levels[0] = 2;             // a level-3 soldier, set by hand
            slots.Levels[1] = 0;             // four level-1 soldiers, set by hand
        }
        Say("Demo: guard house with slots: one level 3, four level 1 (set by hand), the rest by default", guard.Cell);
    }

    // why an expedition can or cannot start on the player's routes (0 it can; 1 no own end, 2 both ends own, 4 a ship of
    // the player on it, 3 no idle ship at the exit)
    void ReportExpeditions()
    {
        var navy = World.System<NavySystem>();
        foreach (var r in navy.Routes.Where(r => r.Linked && (navy.HarbourById(r.HarbourA)?.Owner == Me || navy.HarbourById(r.HarbourB)?.Owner == Me)))
        {
            int reason = navy.GetAssignShipBlockReason(r, Me);
            Console.WriteLine($"tick {tick}: route {r.Id.Value}: expedition block reason {reason}");
            if (reason == 0 && Environment.GetEnvironmentVariable("DEMO_EXPEDITION") == "1")
                Console.WriteLine($"tick {tick}: expedition started: {World.Execute(new AssignShipToRoute(r.Id.Value, Me), Me)}");
        }
    }

    void ReportGarrison(Building g)
    {
        var garrisons = World.System<MilitarySystem>().Garrisons;
        Say($"Demo: the guard house holds {g.Military.Garrison.Count} soldiers of {garrisons.CapacityOf(g)} places, wants {garrisons.WantedGarrison(g)}, {g.Orders.Count} orders open", g.Cell);
    }

    // ── idea 5: the blessing of mineral alchemy ────────────────────────────────────────────────────────────────────────
    void Alchemy(Building castle)
    {
        var map = World.System<MapSystem>();
        var emptied = new List<(MapPos, CellResource)>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                if (map.TerritoryAt(c) == Me && map.ResourceAt(c) is { Type: not -1 } r && r.Amount > 0) emptied.Add((c, r with { Amount = 0 }));
            }
        map.ChangeResources(emptied);
        if (Place("sacrifice", castle, 6, 12) is not { } temple) return;
        this.temple = temple;
        Connect(castle, temple);
        var sacrifices = World.System<SacrificeSystem>();
        var alchemy = World.Registry!.Get(BaseKinds.Sacrifice, "alchemy.mineralScots");
        int refusal = sacrifices.CheckCanOrder(temple, alchemy.Id);
        if (refusal == 0) sacrifices.Order(temple, alchemy.Id);
        Say(refusal == 0
            ? $"Demo: {emptied.Count} deposits of the territory emptied; the temple orders the mineral alchemy, which refills them when it starts"
            : $"Demo: the temple cannot order the alchemy (reason {refusal})", temple.Cell);
    }

    void DeliverCosts(Building t)
    {
        var alchemy = (SacrificeDef)World.Registry!.Get(BaseKinds.Sacrifice, "alchemy.mineralScots").Definition!;
        foreach (var cost in alchemy.Costs) t.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Say("Demo: the rest of the alchemy's costs delivered at once (a shortcut of the demo)", t.Cell);
    }

    // its costs delivered at once (the demo's shortcut), then started as the player's start button does
    void StartSacrifice(Building t, string key, string text)
    {
        var def = (SacrificeDef)World.Registry!.Get(BaseKinds.Sacrifice, key).Definition!;
        foreach (var cost in def.Costs) t.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        var sacrifices = World.System<SacrificeSystem>();
        int refusal = sacrifices.CheckCanStart(t);
        if (refusal == 0)
        {
            sacrifices.StartOrdered(t);
            Say(text, t.Cell);
        }
        else Say($"Demo: {key} cannot start (reason {refusal})", t.Cell);
    }

    void StartAlchemy(Building t)
    {
        var sacrifices = World.System<SacrificeSystem>();
        int refusal = sacrifices.CheckCanStart(t);
        if (refusal == 0) sacrifices.StartOrdered(t);
        else Say($"Demo: the alchemy cannot start (reason {refusal})", t.Cell);
    }

    // ── idea 3: several ferries per sea route ──────────────────────────────────────────────────────────────────────────
    void Fleet()
    {
        var navy = World.System<NavySystem>();
        var routes = navy.Routes.Where(r => r.Linked && (navy.HarbourById(r.HarbourA) is { Owner: Me } || navy.HarbourById(r.HarbourB) is { Owner: Me })).ToList();
        if (routes.Count == 0)
        {
            Say("Demo: player 0 has no harbour on a sea route", MapPos.None);
            return;
        }
        var route = routes[0];
        var home = navy.HarbourById(route.HarbourA) is { Owner: Me } h ? h : navy.HarbourById(route.HarbourB)!;
        var far = navy.HarbourById(route.Opposite(home.Id))!;
        // the far end becomes the player's, as a harbour taken over (the demo's shortcut)
        World.System<MapSystem>().AddTerritorySource(far.Cell, 8, Me, true);
        var exit = home.Exits[0].Cell;
        var ships = new List<Ship> { navy.CreateShip(Me, exit) };
        foreach (var c in HexGrid.Ring(exit, 1).Concat(HexGrid.Ring(exit, 2)))
        {
            if (ships.Count == 3) break;
            if (navy.Coast.IsFreeWaterCell(c)) ships.Add(navy.CreateShip(Me, c));
        }
        toDock = ships[0];
        Say($"Demo: {ships.Count} ships at the harbour; two serve the route (fleet.ferriesPerRoute), one is docked later", exit);
    }

    void Dock(Ship ship)
    {
        var result = World.Execute(new Fleet.Dock(ship.Id.Value), Me);
        Say(result.Accepted ? "Demo: a ferry docked off the route; the other keeps serving it" : $"Demo: docking refused ({result})", ship.Movement.Cell);
    }

    // ── idea 6: the Scots' streets upgraded ────────────────────────────────────────────────────────────────────────────
    void UpgradeStreets()
    {
        foreach (var s in streets)
        {
            s.Traffic.TickCounter = StreetTraffic.MeasuringLimit;
            // a busy street: the period's deliveries enough for the original's threshold
            s.Traffic.TrafficCount = Math.Max(s.Traffic.TrafficCount, (int)(StreetTraffic.UpgradeThreshold * 2 / Math.Max(1, s.Length)) + 1);
        }
        if (streets.Count > 0) Say($"Demo: {streets.Count} busy Scots streets end their measuring period: upgraded, carriers run faster", streets[0].Path[0]);
    }

    // ── idea 9: water streets by length (core.game.longWaterStreets) ───────────────────────────────────────────────────
    void WaterStreet(Building castle)
    {
        // across deep water only with core.game's match setting on (it is off by default, as in the original)
        if (!(World.MatchSettings.Has("core.game.longWaterStreets") && World.MatchSettings.Get<bool>("core.game.longWaterStreets")))
        {
            Say("Demo: a water street across deep water needs the match setting core.game.longWaterStreets", castle.Cell);
            return;
        }
        var map = World.System<MapSystem>();
        var net = World.System<StreetNetSystem>();
        (MapPos From, MapPos To, int Deep)? best = null;
        var home = Home(map, castle);
        // the territory reaches deep water: a tower on the castle's land nearest the deep water nearest the castle
        bool Deep(MapPos c) => map.InMap(c) && map.WaterLevel - map.HeightAt(c.SampleVertex) > net.MaxWaterStreetDepth;
        MapPos? sea = null;
        foreach (var c in HexGrid.Spiral(castle.Cell, 30))
            if (Deep(c)) { sea = c; break; }
        var tower = (BuildingDef)World.Registry!.Get(BaseKinds.Building, "tower").Definition!;
        if (sea is { } target && home.OrderBy(c => HexGrid.Distance(c, target)).FirstOrDefault(c => tower.CanPlaceAt(World, c, Me)) is { X: >= 0 } spot
            && World.Execute(new PlaceBuilding(World.Registry!.Get(BaseKinds.Building, "tower").OriginalId!.Value, spot.X, spot.Y), Me).Accepted)
        {
            Say("Demo: a tower carries the territory to the sea for the water street", spot);
            home = Home(map, castle);
        }
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var from = new MapPos(x, y);
                // a start on the castle's own land, near it, so a land street joins it to the castle and a carrier comes
                if (!home.Contains(from) || HexGrid.Distance(from, castle.Cell) > 16) continue;
                for (int dir = 0; dir < HexGrid.Directions; dir++)
                {
                    int deep = 0, water = 0;
                    var c = from;
                    for (int k = 1; k <= 11; k++)
                    {
                        c = HexGrid.Step(c, dir);
                        if (!map.InMap(c) || map.TerritoryAt(c) != Me) break;
                        if (!IsWater(map, c))
                        {
                            if (water >= 3 && deep > 0 && (best is null || HexGrid.Distance(from, c) < HexGrid.Distance(best.Value.From, best.Value.To))) best = (from, c, deep);
                            break;
                        }
                        water++;
                        if (map.WaterLevel - map.HeightAt(c.SampleVertex) > net.MaxWaterStreetDepth) deep++;
                    }
                }
            }
        if (best is not { } b)
        {
            Say("Demo: no deep water inside the territory for a water street", castle.Cell);
            return;
        }
        World.Execute(new CreateFlag(b.From.X, b.From.Y), Me);
        World.Execute(new CreateFlag(b.To.X, b.To.Y), Me);
        // the start joined by land to the nearest flag of the network (the nearest few tried), then the crossing
        var ends = net.Streets(Me).SelectMany(s => new[] { s.Path[0], s.Path[^1] }).Distinct()
            .OrderBy(c => HexGrid.Distance(c, b.From)).Take(6).ToList();
        foreach (var end in ends)
        {
            // a long street is laid click by click, as a player lays it: waypoints three cells apart toward the start
            World.Execute(new StartStreet(end.X, end.Y, false), Me);
            var at = end;
            for (int guard = 0; guard < 20 && at != b.From; guard++)
            {
                var next = at;
                for (int k = 0; k < 3 && next != b.From; k++) next = HexGrid.Step(next, HexGrid.DirectionTo(next, b.From));
                World.Execute(new ExtendStreet(next.X, next.Y), Me);
                at = next;
            }
            if (net.Streets(Me).Any(s => s.StreetType != StreetType.Water && (s.Path[0] == b.From || s.Path[^1] == b.From))) break;
            World.Execute(new CancelStreet(), Me);
        }
        bool joined = net.Streets(Me).Any(s => s.StreetType != StreetType.Water && (s.Path[0] == b.From || s.Path[^1] == b.From));
        Console.WriteLine($"tick {tick}: the crossing's start ({b.From.X}, {b.From.Y}) {(joined ? "is" : "is not")} joined to the castle by land");
        World.Execute(new StartStreet(b.From.X, b.From.Y, true), Me);
        World.Execute(new ExtendStreet(b.To.X, b.To.Y), Me);
        var built = waterStreet = net.Streets(Me).LastOrDefault(s => s.StreetType == StreetType.Water);
        Say(built is { Path.Count: > 2 }
            ? $"Demo: a water street of {built.Path.Count} cells, {b.Deep} of them deeper than the original allows (core.game.waterStreetLength)"
            : $"Demo: the water street from ({b.From.X}, {b.From.Y}) to ({b.To.X}, {b.To.Y}) was not built ({built?.Path.Count ?? 0} cells)", b.From);
    }

    // the player's land joined to the castle through its own territory (a street cannot cross land of no one)
    static HashSet<MapPos> Home(MapSystem map, Building castle)
    {
        var home = new HashSet<MapPos> { castle.Cell };
        var open = new Queue<MapPos>(home);
        while (open.Count > 0)
            foreach (var n in HexGrid.Ring(open.Dequeue(), 1))
                if (map.InMap(n) && map.TerritoryAt(n) == Me && !IsWater(map, n) && home.Add(n)) open.Enqueue(n);
        return home;
    }

    static bool IsWater(MapSystem map, MapPos c) => map.WaterLevel - map.HeightAt(c.SampleVertex) > 0;

    // ── helpers: what a player does ────────────────────────────────────────────────────────────────────────────────────

    // the placeable cell nearest the castle in the ring band, placed by the player's command (a god's building is finished)
    Building? Place(string key, Building castle, int near, int far)
    {
        var type = World.Registry!.Get(BaseKinds.Building, key);
        var def = (BuildingDef)type.Definition!;
        foreach (var cell in Enumerable.Range(near, far - near + 1).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
        {
            if (!def.CanPlaceAt(World, cell, Me)) continue;
            if (!World.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), Me).Accepted) continue;
            if (World.BuildingAt(cell) is { } b) return b;
        }
        Say($"Demo: no place for {key}", castle.Cell);
        return null;
    }

    // a street from one building's flag to the other's, planned as the player plans it
    void Connect(Building a, Building b)
    {
        if (a.Flag() is not { } from || b.Flag() is not { } to) return;
        World.Execute(new StartStreet(from.Cell.X, from.Cell.Y, false), Me);
        World.Execute(new ExtendStreet(to.Cell.X, to.Cell.Y), Me);
        if (World.System<StreetNetSystem>().Streets(Me).LastOrDefault() is { } s && !streets.Contains(s)) streets.Add(s);
    }

    // in the message list (a click moves the camera to the cell) and on the console (a headless run)
    void Say(string text, MapPos cell)
    {
        World.Emit(new MessagePosted(Me, text, 3, cell));
        Console.WriteLine($"tick {tick}: {text} at ({cell.X}, {cell.Y})");
    }
}
