using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The gatherers on a shipped map with the shipped data (MP_2P_steinfjord, player 0, scots): a woodcutter, a stone pit, a
/// forester, a hunter, a fisher and a farm, each placed by command 0x20002 next to the castle where its resource lies within
/// its working radius and connected to the castle's flag by a street. The site is built, its worker comes from the castle,
/// finds its target (the building's deposit or animal search, the planting place, the fishing spot), works, and puts the good
/// onto the building's flag (or plants). The worker's states and timer starts are reported with their ticks. The same
/// session twice gives the same per-tick checksums.
/// </summary>
public sealed class GathererMatchTests(ITestOutputHelper output)
{
    sealed record Session(World World, Building Site, RegistryEntry Type, List<SimEvent> Events, List<int> Ticks, List<uint> Checksums)
    {
        /// <summary>
        /// Whether every tick's state hash is kept in <see cref="Checksums"/>: only for a test that compares them. The hash of
        /// the whole world costs several times the tick it follows.
        /// </summary>
        public bool HashTicks { get; set; }

        public EntityId Worker { get; set; } = EntityId.None;

        public string MapName { get; init; } = "";

        public int TickOf(Func<SimEvent, bool> match) => Events.FindIndex(e => match(e)) is var i and >= 0 ? Ticks[i] : -1;
    }

    // the scots' type with the working mode (and the name, when given) placed at the first cell around the castle where
    // `fits` holds and a land street runs from the castle's flag to its flag
    static Session? Open(BuildingWorkingMode mode, Func<World, BuildingDef, MapPos, bool> fits, string? name = null,
        string mapName = "MP_2P_steinfjord", bool god = false)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(mapName);
        var world = MatchKit.Build(map, MatchKit.Setup(map) with { GodPlayers = god ? new[] { 0 } : Array.Empty<int>() });
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).FirstOrDefault(e => e.Definition is BuildingDef d && d.Production.WorkingMode == mode
            && (name is null || e.Key.Contains(name, StringComparison.OrdinalIgnoreCase)));
        if (type is null) return null;
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 12))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0) || !fits(world, def, c)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        if (cell.IsNone) return null;
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var s = new Session(world, site, type, new List<SimEvent>(), new List<int>(), new List<uint>()) { MapName = mapName };
        Take(s);
        // the gatherers' moments, made while wanted (docs/remake/mod-api.md M5): a harvest, a sowing
        world.Interest.Want<DepositHarvested>();
        world.Interest.Want<DepositSown>();
        return s;
    }

    static void Take(Session s)
    {
        foreach (var e in s.World.TakeEvents())
        {
            s.Events.Add(e);
            s.Ticks.Add(s.World.Tick);
            if (s.Worker == EntityId.None && e is EntityAdded { Kind.Name: "settler" } a && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Worker }
                && ReferenceEquals(a.Type, s.Site.Definition.Production.Worker?.Entry))
                s.Worker = a.Id;
        }
    }

    static void Run(Session s, int ticks, Func<Session, bool> done)
    {
        for (int i = 0; i < ticks; i++)
        {
            s.World.BeginTick();
            s.World.UpdateSystems();
            Take(s);
            if (s.HashTicks) s.Checksums.Add(s.World.ComputeStateHash());
            if (done(s)) break;
        }
    }

    // a package of the type's product made by the worker (the carried package appears in the worker's hands)
    static bool Produced(Session s) => s.Events.Any(e => e is CarriedPackageChanged c && c.Settler == s.Worker && c.Good is not null);

    // and put down again (on the building's flag: PutDownPackage puts down only there)
    static bool Delivered(Session s) =>
        s.Events.FindIndex(e => e is CarriedPackageChanged c && c.Settler == s.Worker && c.Good is not null) is var i and >= 0
        && s.Events.Skip(i).Any(e => e is CarriedPackageChanged { Good: null } c && c.Settler == s.Worker);

    void Report(Session s, string what)
    {
        var d = s.Site.Definition;
        output.WriteLine($"{what}: {s.MapName} {s.Type.Key} at {s.Site.Cell}, radius {d.Production.WorkingRadius}, production {d.Production.ProductionTime}, " +
                         $"rest {d.Production.RestTime}; completed at {s.TickOf(e => e is BuildingCompleted c && c.Id == s.Site.Id)}, " +
                         $"worker {s.Worker} added at {s.TickOf(e => e is EntityAdded a && a.Id == s.Worker)}");
        for (int i = 0; i < s.Events.Count; i++)
            switch (s.Events[i])
            {
                case EntityStateChanged c when c.Entity == s.Worker:
                    output.WriteLine($"  tick {s.Ticks[i]}: state 0x{c.State:x2}");
                    break;
                case ActionTimerStarted t when t.Entity == s.Worker:
                    output.WriteLine($"  tick {s.Ticks[i]}: timer kind {t.Kind} for {t.TotalTicks}");
                    break;
                case CarriedPackageChanged p when p.Settler == s.Worker:
                    output.WriteLine($"  tick {s.Ticks[i]}: hands {p.Good?.Key ?? "empty"}");
                    break;
                case EntityAdded { Kind.Name: "deposit" } a:
                    output.WriteLine($"  tick {s.Ticks[i]}: deposit {a.Id} ({a.Type?.Key}) shown at {a.Cell}");
                    break;
                case EntityRemoved { Kind.Name: "deposit" } r:
                    output.WriteLine($"  tick {s.Ticks[i]}: deposit {r.Id} ({r.Type?.Key}) removed at {r.Cell}");
                    break;
                case DepositDepleted dd:
                    output.WriteLine($"  tick {s.Ticks[i]}: deposit {dd.Id} depleted");
                    break;
                case EntityRemoved { Kind.Name: "animal" } r:
                    output.WriteLine($"  tick {s.Ticks[i]}: animal {r.Id} removed ({r.Reason}) at {r.Cell}");
                    break;
                case MessagePosted m when m.Player == 0 && m.MessageKey != "!Building constructed":
                    output.WriteLine($"  tick {s.Ticks[i]}: message {m.MessageKey}");
                    break;
            }
    }

    static bool FreeDepositNear(World w, BuildingDef d, MapPos c) =>
        d.Production.Product.Good?.Entry is { } product && w.System<ResourceSystem>().FindNearestFreeDeposit(c, product, d.Production.WorkingRadius) is not null;

    // one gatherer cycle up to its first product on the flag; the worker's last state is the way home or the rest after it
    void OneHarvest(BuildingWorkingMode mode, string? name, string what)
    {
        if (Open(mode, FreeDepositNear, name) is not { } s) return;
        // the building's search links a deposit every 51 ticks, first in the 51st update after completion; another search
        // from the same anchor passes over the reserved one
        int linkedAt = -1;
        EntityId first = EntityId.None;
        Deposit? second = null;
        Run(s, 6000, x =>
        {
            if (linkedAt < 0 && x.Site.Deposit.IsValid)
            {
                linkedAt = x.World.Tick;
                first = x.Site.Deposit;
                second = x.World.System<ResourceSystem>().FindNearestFreeDeposit(x.Site.Cell, x.Site.Definition.Production.Product.Good!.Entry!,
                    x.Site.Definition.Production.WorkingRadius);
            }
            return Delivered(x);
        });
        Report(s, what);
        int completed = s.TickOf(e => e is BuildingCompleted c && c.Id == s.Site.Id);
        output.WriteLine($"deposit linked at {linkedAt} ({linkedAt - completed} ticks after completion); the next free one: {second?.Id.ToString() ?? "none"}");
        Assert.Equal(51, linkedAt - completed);
        Assert.NotEqual(first, second?.Id ?? EntityId.None);
        Assert.True(Delivered(s));
        // the harvest of the linked deposit, by this building (mod-api.md M5, api-27)
        var harvest = Assert.Single(s.Events.OfType<DepositHarvested>());
        Assert.Equal((first, s.Site.Id), (harvest.Deposit, harvest.By));
        var product = s.Site.Definition.Production.Product.Good!.Entry!;
        Assert.Contains(s.Events, e => e is CarriedPackageChanged c && c.Settler == s.Worker && ReferenceEquals(c.Good, product));
        // the package was put down on the building's flag
        var flag = s.World.System<StreetNetSystem>().FlagById(s.Site.EntranceFlag)!;
        Assert.True(s.World.System<TransportSystem>().Packages.Any(p => ReferenceEquals(p.Good, product)) || s.Events.Any(e => e is EntityRemoved { Kind.Name: "package" }));
        Assert.Contains(s.Events, e => e is ActionTimerStarted { Kind: 4 } t && t.Entity == s.Worker);
        output.WriteLine($"flag {flag.Cell}; first product in the hands at {s.TickOf(e => e is CarriedPackageChanged c && c.Settler == s.Worker && c.Good is not null)}");
    }

    [Fact]
    public void AWoodcutterFellsATreeAndPutsTheWoodOnItsFlag() => OneHarvest(BuildingWorkingMode.Mining, "woodCutter", "woodcutter");

    [Fact]
    public void AStonePitCutsAStonePileAndPutsTheStoneOnItsFlag() => OneHarvest(BuildingWorkingMode.Mining, "stonePit", "stone pit");

    [Fact]
    public void AForesterPlantsASaplingThatGrows()
    {
        if (Open(BuildingWorkingMode.Foresting, (_, _, _) => true) is not { } s) return;
        Run(s, 6000, x => x.Events.Any(e => e is DepositShown { Growth: > 0f } && x.Worker.IsValid));
        Run(s, 50, _ => false);
        Report(s, "forester");
        var shown = s.Events.OfType<DepositShown>().Where(d => d.Growth > 0f && d.Growth < 1f).ToList();
        Assert.NotEmpty(shown);
        var sapling = s.World.System<ResourceSystem>().DepositById(shown[0].Id)!;
        output.WriteLine($"sapling {sapling.Id} ({sapling.Type?.Key}) at {sapling.Cell}: growth {sapling.Growth}, sown at {s.TickOf(e => e == shown[0])}");
        Assert.True(sapling.Growth > shown[0].Growth);       // the living map grows it
        // the sowing, by this building, after the deposit was shown (mod-api.md M5, api-27)
        var sown = Assert.Single(s.Events.OfType<DepositSown>());
        Assert.Equal((sapling.Id, s.Site.Id, sapling.Cell), (sown.Deposit, sown.By, sown.Cell));
        Assert.True(s.Events.IndexOf(shown[0]) < s.Events.IndexOf(sown));
        Assert.False(sapling.ReservingBuilding.IsValid);    // unlinked at the end of GoAfforest
        Assert.Contains(s.Events, e => e is EntityStateChanged { State: SettlerStates.ReturnHome } c && c.Entity == s.Worker);
    }

    /// <summary>
    /// On lava ground a forester plants the meadow's trees (core.game's <c>defs/lava-ground-trees.xml</c>; in the original's
    /// data no tree has the lava textures' tree type, [original-bug] S 005477e0), never the dead lava trees.
    /// </summary>
    [Fact]
    public void AForesterPlantsLivingTreesOnLavaGround()
    {
        if (Open(BuildingWorkingMode.Foresting, (_, _, _) => true) is not { } s) return;
        var lava = MatchKit.Registry.Get(BaseKinds.Pattern, "pattern_l_ground_00");
        var map = s.World.System<MapSystem>();
        foreach (var c in HexGrid.Spiral(s.Site.Cell, s.Site.Definition.Production.WorkingRadius + 6))
            if (map.InMap(c)) map.SetPattern(c, lava.Id);
        Run(s, 6000, x => x.Events.Any(e => e is DepositShown { Growth: > 0f } && x.Worker.IsValid));
        Report(s, "forester on lava");
        var shown = s.Events.OfType<DepositShown>().First(d => d.Growth is > 0f and < 1f);
        var sapling = s.World.System<ResourceSystem>().DepositById(shown.Id)!;
        Assert.Equal(lava.Id, map.PatternAt(sapling.Cell));
        Assert.Contains(sapling.Type!.Key, new[] { "tree_31", "tree_32", "tree_33", "tree_34", "tree_35" });
    }

    [Fact]
    public void AHunterKillsAnAnimalAndCarriesItsGoodToTheFlag()
    {
        if (MatchKit.FreeGameMaps.Select(m => Open(BuildingWorkingMode.Hunting, (w, d, c) => w.System<ResourceSystem>().FindNearestHuntableAnimal(0,
                w.System<PlayerTable>()[0].Tribe, c, d.Production.WorkingRadius) is not null, null, m)).FirstOrDefault(x => x is not null) is not { } s)
        {
            output.WriteLine("no huntable animal within a hunter's radius of a free place near the castle");
            return;
        }
        Run(s, 8000, Delivered);
        Report(s, "hunter");
        Assert.True(Delivered(s));
        Assert.Contains(s.Events, e => e is EntityRemoved { Kind.Name: "animal" });   // the carcass disappears after the pickup
    }

    // the first tick at whose end the worker is in the work state 0x1d: a start that fails sets 0x1d and then rest (0x23)
    // in the same tick (Settler::SetStateAndStartMovie, then RestOrIdleOutside), so the last state of a tick counts
    static int HuntStart(Session s)
    {
        var last = new SortedDictionary<int, int>();
        for (int i = 0; i < s.Events.Count; i++)
            if (s.Events[i] is EntityStateChanged c && c.Entity == s.Worker) last[s.Ticks[i]] = c.State;
        foreach (var (tick, state) in last)
            if (state == SettlerStates.Work) return tick;
        return -1;
    }

    /// <summary>
    /// The hunter's start (the maintainer: "it took forever for him to start"): the worker arrives (<c>Worker::Update</c>
    /// S 0065d7f0 state 4: <c>lastWorkTick</c> stamped, <c>ChooseNextWork</c> S 0065d660), whose <c>GoHunting</c> starts with
    /// <c>LookForAnimal::Start</c> S 00778e40: true only while the building holds an animal, which only the building's search links
    /// (<c>UpdateHuntTargetSearch</c> S 0055c050: first in the 51st finished update, then every 51 ticks). Without one the start
    /// fails and <c>RestOrIdleOutside</c> S 0065d3b0 rests (state 0x23; no idle walk, the work tick was just stamped) for the
    /// type's <c>restTime</c> (<c>Rest::Start</c> S 0077b6d0: 1500 ticks for the hunting lodges, scaled by the sacrifice factor),
    /// then tries again. So a hunter who arrives before his lodge's first search waits 1500 ticks (150 s at speed 1).
    /// </summary>
    [Fact]
    public void AHunterWhoArrivesBeforeHisLodgesFirstSearchRestsHisRestTime()
    {
        if (MatchKit.FreeGameMaps.Select(m => Open(BuildingWorkingMode.Hunting, (w, d, c) => w.System<ResourceSystem>().FindNearestHuntableAnimal(0,
                w.System<PlayerTable>()[0].Tribe, c, d.Production.WorkingRadius) is not null, null, m)).FirstOrDefault(x => x is not null) is not { } s)
        {
            output.WriteLine("no huntable animal within a hunter's radius of a free place near the castle");
            return;
        }
        int linked = -1;
        Run(s, 8000, x =>
        {
            if (linked < 0 && x.Site.Animal.IsValid) linked = x.World.Tick;
            return HuntStart(x) >= 0;
        });
        int completed = s.TickOf(e => e is BuildingCompleted c && c.Id == s.Site.Id);
        // the arrival: the first state the worker takes after GoToWorkingPlace (4)
        int arrival = -1, arrivalState = -1;
        bool walking = false;
        for (int i = 0; i < s.Events.Count; i++)
            if (s.Events[i] is EntityStateChanged c && c.Entity == s.Worker)
            {
                if (c.State == SettlerStates.GoToWorkingPlace) walking = true;
                else if (walking && arrival < 0) arrival = s.Ticks[i];
                if (arrival >= 0 && s.Ticks[i] == arrival) arrivalState = c.State;     // the tick's last state
            }
        int hunt = HuntStart(s);
        int rest = s.Site.Definition.Production.RestTime;
        Report(s, "hunter");
        output.WriteLine($"{s.MapName} {s.Type.Key} at {s.Site.Cell}: completed {completed}, first search {completed + 51}, animal linked {linked}, " +
                         $"worker arrived {arrival} (state 0x{arrivalState:x2}), first hunt {hunt}: {hunt - arrival} ticks after the arrival; rest time {rest}");
        Assert.True(arrival > 0 && hunt > 0 && linked > 0);
        Assert.True(linked > completed, "the lodge links an animal only once finished");
        if (linked <= arrival) Assert.Equal(arrival, hunt);
        else
        {
            // no animal at the arrival: the rest of restTime ticks, then the retry finds the linked one
            Assert.Equal(SettlerStates.Rest, arrivalState);
            Assert.Equal(arrival + rest, hunt);
        }
    }

    /// <summary>
    /// A god's hunter (the maintainer plays with god mode): the lodge is complete at its placement with its worker inside
    /// (<c>Building::ctor_Place</c> S 0055d980, batch branch: <c>Workers::SpawnWorker</c> S 0055b6a0 → state 0x23 with the rest
    /// counter 0), so <c>ChooseNextWork</c> runs in the first update, long before the lodge's first search (its 51st update):
    /// <c>LookForAnimal::Start</c> S 00778e40 fails and the worker rests the type's whole <c>restTime</c> (1500 ticks, S 0077b6d0)
    /// before he looks again. The original's rule, measured.
    /// </summary>
    [Fact]
    public void AGodsHunterRestsHisRestTimeBeforeTheFirstHunt()
    {
        if (MatchKit.FreeGameMaps.Select(m => Open(BuildingWorkingMode.Hunting, (w, d, c) => w.System<ResourceSystem>().FindNearestHuntableAnimal(0,
                w.System<PlayerTable>()[0].Tribe, c, d.Production.WorkingRadius) is not null, null, m, god: true)).FirstOrDefault(x => x is not null) is not { } s)
        {
            output.WriteLine("no huntable animal within a hunter's radius of a free place near the castle");
            return;
        }
        int placed = s.World.Tick, linked = -1;
        Assert.False(s.Site.UnderConstruction);
        Run(s, 3000, x =>
        {
            if (linked < 0 && x.Site.Animal.IsValid) linked = x.World.Tick;
            return HuntStart(x) >= 0;
        });
        int hunt = HuntStart(s);
        int rest = s.Site.Definition.Production.RestTime;
        Report(s, "god's hunter");
        output.WriteLine($"placed after tick {placed}, animal linked {linked}, first hunt {hunt}: {hunt - placed} ticks; rest time {rest}");
        // the failed start in the first update (0x1d, then rest 0x23 in the same tick)
        Assert.Contains(s.Events.Select((e, i) => (e, i)), p => p.e is EntityStateChanged { State: SettlerStates.Rest } c && c.Entity == s.Worker
            && s.Ticks[p.i] == placed + 1);
        Assert.Equal(placed + 51, linked);                  // the 51st update of the finished lodge
        Assert.Equal(placed + 1 + rest, hunt);              // restTime ticks of rest, then the retry finds the animal
    }

    [Fact]
    public void AFisherCatchesAFish()
    {
        if (Open(BuildingWorkingMode.Fishing, (w, d, c) =>
            {
                var spots = new List<MapPos>();
                w.System<MapSystem>().FindFishingSpots(HexGrid.Step(c, 1), d.Production.WorkingRadius, w.System<VillageSystem>().GameConfig.FishingDistance, spots);
                return spots.Count > 0;
            }) is not { } s)
        {
            output.WriteLine("no fishing spot within a fisher's radius of a free place near the castle");
            return;
        }
        var map = s.World.System<MapSystem>();
        int type = VillageSystem.ProductMiningGood(s.Site.Definition)!.OriginalId!.Value;
        int Fish()
        {
            int n = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map.ResourceAt(new MapPos(x, y)) is { } r && r.Type == type) n += r.Amount;
            return n;
        }
        int before = Fish();
        Run(s, 8000, Delivered);
        Report(s, "fisher");
        Assert.True(Delivered(s));
        output.WriteLine($"fish on the map: {before} before, {Fish()} after");
        Assert.Equal(before - 1, Fish());
    }

    [Heavy]
    [Fact]
    public void AFarmSowsAFieldAndHarvestsItWhenItIsGrown()
    {
        if (MatchKit.FreeGameMaps.Select(m => Open(BuildingWorkingMode.Farming, (_, _, _) => true, null, m)).FirstOrDefault(x => x is not null) is not { } s)
        {
            output.WriteLine("no place for a farm near the castle");
            return;
        }
        Run(s, 12000, Delivered);
        Report(s, "farm");
        Assert.Contains(s.Events, e => e is ActionTimerStarted { Kind: 5 } t && t.Entity == s.Worker);   // sowing
        Assert.Contains(s.Events, e => e is ActionTimerStarted { Kind: 4 } t && t.Entity == s.Worker);   // reaping
        Assert.True(Delivered(s));
    }

    [Fact]
    public void AScholarDigsAndLeavesASign()
    {
        if (MatchKit.FreeGameMaps.Select(m => Open(BuildingWorkingMode.Scholar, (w, d, c) =>
                w.System<ResourceSystem>().FindDigPlace(HexGrid.Step(c, 1), 5, 0, new List<MapPos>()), null, m))
            .FirstOrDefault(x => x is not null) is not { } s)
        {
            output.WriteLine("no place for a scholar hut near mining ground");
            return;
        }
        static bool Sign(SimEvent e) => e is EntityAdded { Kind.Name: "doodad" } a && a.Type?.Definition is DoodadDef { Type: DoodadType.Sign };
        Run(s, 8000, x => x.Events.Count(Sign) >= 2);
        Report(s, "scholar");
        foreach (var (e, t) in s.Events.Zip(s.Ticks).Where(p => Sign(p.First)))
            output.WriteLine($"  tick {t}: sign {((EntityAdded)e).Type?.Key} at {((EntityAdded)e).Cell}");
        Assert.True(s.Events.Count(Sign) >= 2);
        Assert.Contains(s.Events, e => e is ActionTimerStarted { TotalTicks: 80f } t && t.Entity == s.Worker);
        // the dig cell is reserved while the scholar digs it and released after
        var map = s.World.System<MapSystem>();
        int reserved = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.ObjectAt(new MapPos(x, y), CellLayer.DigReservation).IsValid) reserved++;
        Assert.InRange(reserved, 0, 1);
    }

    [Fact]
    public void TheNearestPatternVerticesAreSortedByFineDistance()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var grid = world.System<MapSystem>().Grid;
        Span<Core.Game.Map.Kernels.FinePoint> near = stackalloc Core.Game.Map.Kernels.FinePoint[3];
        // on a cell centre: that centre alone
        var centre = grid.CenterOf(new Core.Game.Map.Kernels.GridCell(40, 41));
        Assert.Equal(1, ReturnToLogicGridAt.NearestPatternVertices(grid, centre, near));
        Assert.Equal(centre, near[0]);
        // between two centres of a row: both at distance 2, then the nearest of the rows above and below
        var between = new Core.Game.Map.Kernels.FinePoint(centre.X + 2, centre.Y);
        int n = ReturnToLogicGridAt.NearestPatternVertices(grid, between, near);
        Assert.Equal(3, n);
        int[] d = { grid.Distance(near[0], between), grid.Distance(near[1], between), grid.Distance(near[2], between) };
        Assert.True(d[0] <= d[1] && d[1] <= d[2]);
        Assert.Equal(2, d[0]);
    }

    [Heavy]
    [Fact]
    public void TheSameWoodcutterSessionTwiceGivesTheSameChecksumsEveryTick()
    {
        if (Open(BuildingWorkingMode.Mining, FreeDepositNear, "woodCutter") is not { } a || Open(BuildingWorkingMode.Mining, FreeDepositNear, "woodCutter") is not { } b)
            return;
        a.HashTicks = b.HashTicks = true;
        Run(a, 1600, _ => false);
        Run(b, 1600, _ => false);
        Assert.True(Produced(a));
        Assert.Equal(a.Checksums, b.Checksums);
    }
}
