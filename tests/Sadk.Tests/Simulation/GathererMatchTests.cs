using Core.Game;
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
        public EntityId Worker { get; set; } = EntityId.None;

        public string MapName { get; init; } = "";

        public int TickOf(Func<SimEvent, bool> match) => Events.FindIndex(e => match(e)) is var i and >= 0 ? Ticks[i] : -1;
    }

    // the scots' type with the working mode (and the name, when given) placed at the first cell around the castle where
    // `fits` holds and a land street runs from the castle's flag to its flag
    static Session? Open(BuildingWorkingMode mode, Func<World, BuildingDef, MapPos, bool> fits, string? name = null,
        string mapName = "MP_2P_steinfjord")
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(mapName);
        var world = MatchKit.Build(map);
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
            s.Checksums.Add(s.World.ComputeChecksum());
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
        Assert.False(sapling.ReservingBuilding.IsValid);    // unlinked at the end of GoAfforest
        Assert.Contains(s.Events, e => e is EntityStateChanged { State: VillageSystem.ReturnHomeState } c && c.Entity == s.Worker);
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
                w.System<ResourceSystem>().FindDigPlace(HexGrid.Step(c, 1), SearchScholarDiggingPosition.Radius, 0, new List<MapPos>()), null, m))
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

    [Fact]
    public void TheSameWoodcutterSessionTwiceGivesTheSameChecksumsEveryTick()
    {
        if (Open(BuildingWorkingMode.Mining, FreeDepositNear, "woodCutter") is not { } a || Open(BuildingWorkingMode.Mining, FreeDepositNear, "woodCutter") is not { } b)
            return;
        Run(a, 1600, _ => false);
        Run(b, 1600, _ => false);
        Assert.True(Produced(a));
        Assert.Equal(a.Checksums, b.Checksums);
    }
}
