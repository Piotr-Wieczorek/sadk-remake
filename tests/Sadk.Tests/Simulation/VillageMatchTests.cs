using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A construction site on a shipped map with the shipped data (MP_2P_steinfjord): placed by command 0x20002 next to the start
/// castle and connected to the castle's flag by a street: the street orders its carrier, the site its builder, both come from
/// the castle; the carrier brings the materials, the builder builds the site stroke by stroke until <c>!Building
/// constructed</c>. A workshop then gets its worker, who produces from the delivered inputs and brings the products out. A
/// street built through the commands at any tick, of any length or direction, gets its carrier and the site its materials. The
/// same session twice gives the same per-tick checksums.
/// </summary>
public sealed class VillageMatchTests(ITestOutputHelper output)
{
    sealed record Session(World World, Building Site, List<SimEvent> Events, List<uint> Checksums)
    {
        /// <summary>
        /// Whether every tick's state hash is kept in <see cref="Checksums"/>: only for a test that compares them. The hash of
        /// the whole world costs several times the tick it follows.
        /// </summary>
        public bool HashTicks { get; set; }

        public List<int> EventTicks { get; } = new();

        // the tick of the first event that matches, −1 for none
        public int TickOf(Func<SimEvent, bool> match) => Events.FindIndex(e => match(e)) is var i and >= 0 ? EventTicks[i] : -1;
    }

    static Session? Open(Func<BuildingDef, bool>? pick = null)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        // the tribe's first small (or, picked, medium) building with both cost lists and a construction time (that the caller accepts)
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && (d.Size == 7 || pick is not null && d.Size == 6) && c.FrameCost.Count > 0 && c.Cost.Count > 0 && (pick is null || pick(d)));
        var def = (BuildingDef)type.Definition;
        // the first cell around the castle where the type may stand and a land street can run from the castle's flag to its flag
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 7))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        Assert.False(cell.IsNone);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        var street = net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land);
        Assert.NotNull(street);
        var session = new Session(world, site, new List<SimEvent>(), new List<uint>());
        foreach (var e in world.TakeEvents())
        {
            session.Events.Add(e);
            session.EventTicks.Add(world.Tick);
        }
        return session;
    }

    static void Run(Session s, int ticks, Func<Session, bool>? done = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            s.World.BeginTick();
            s.World.UpdateSystems();
            foreach (var e in s.World.TakeEvents())
            {
                s.Events.Add(e);
                s.EventTicks.Add(s.World.Tick);
            }
            if (s.HashTicks) s.Checksums.Add(s.World.ComputeStateHash());
            if (done is not null ? done(s) : !s.Site.UnderConstruction && s.Site.Builder == EntityId.None && s.Events.OfType<MessagePosted>().Any())
                break;
        }
    }

    [Fact]
    public void ABuilderComesFromTheCastleOverTheStreetAndBuildsTheSite()
    {
        if (Open() is not { } s) return;
        var village = s.World.System<VillageSystem>();
        output.WriteLine($"site {s.Site} frame {s.Site.Definition.Construction.FrameCost.Count} cost {s.Site.Definition.Construction.Cost.Count}");
        Run(s, 6000);
        var builderAdded = s.Events.OfType<EntityAdded>().FirstOrDefault(e => e.Kind == EntityKind.Settler && e.Type?.Definition is GoodDef { SettlerType: SettlerType.Constructor });
        Assert.NotNull(builderAdded);
        var message = Assert.Single(s.Events.OfType<MessagePosted>(), m => m.MessageKey == "!Building constructed");
        Assert.Equal(s.Site.Cell, message.Cell);
        Assert.False(s.Site.UnderConstruction);
        Assert.Single(s.Events.OfType<BuildingCompleted>(), c => c.Id == s.Site.Id);
        int strokes = s.Events.OfType<ConstructionChanged>().Count(c => c.Id == s.Site.Id);
        int units = Core.Game.Logic.GoodLists.TotalUnits(s.Site.Definition.Construction.FrameCost) + Core.Game.Logic.GoodLists.TotalUnits(s.Site.Definition.Construction.Cost);
        output.WriteLine($"builder {builderAdded!.Id}; {strokes} strokes for {units} units; done at tick {s.World.Tick}");
        var street = s.World.System<StreetNetSystem>().Streets(0)[^1];
        output.WriteLine($"carrier spawned at tick {s.TickOf(e => e is EntityAdded { Kind.Name: "settler" } a && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Carrier })}, " +
            $"first package at {s.TickOf(e => e is EntityAdded { Kind.Name: "package" })}, first delivery at {s.TickOf(e => e is EntityRemoved { Kind.Name: "package" })}, " +
            $"builder at {s.TickOf(e => e == builderAdded)}, first stroke at {s.TickOf(e => e is ConstructionChanged)}, " +
            $"completed at {s.TickOf(e => e is BuildingCompleted)}, message at {s.TickOf(e => e is MessagePosted { MessageKey: "!Building constructed" })}");
        Assert.True(street.Carrier.IsValid);
        Assert.True(s.TickOf(e => e is EntityAdded { Kind.Name: "package" }) > 0);
        Assert.InRange(strokes, 120 * units - units, 121 * units);
        Assert.Equal(EntityId.None, s.Site.Builder);
        Assert.Empty(s.Site.NeedGoods);
    }

    [Fact]
    public void AFinishedWorkshopGetsItsWorkerWhoProducesFromTheDeliveredInputs()
    {
        if (Open(d => d.Production.WorkingMode == BuildingWorkingMode.Producing && d.Production.WorkerLimit > 0
                && d.Production.Product.Good?.Entry?.Definition is GoodDef { Costs.Count: > 0 }) is not { } s) return;
        var product = s.Site.Definition.Production.Product.Good!.Entry!;
        int Cycles(Session x) => x.Events.Count(e => e is ProductionChanged { Running: false } p && p.Id == x.Site.Id);
        Run(s, 6000, x => Cycles(x) >= 2);
        int packages = s.Events.Count(e => e is EntityAdded { Kind.Name: "package" } a && ReferenceEquals(a.Type, product));
        output.WriteLine($"site {s.Site}: {Cycles(s)} cycles, {packages} {product.Key} packages at tick {s.World.Tick}");
        Assert.Equal(1, s.Site.WorkerCount);
        Assert.Equal(2, Cycles(s));
        Assert.True(packages >= 1);                             // the worker brings the products out onto the flag
        Assert.Contains(s.Events, e => e is EntityAdded { Kind.Name: "settler" } a && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Worker });
        Assert.Contains(s.Events, e => e is ProductionChanged { Running: true } p && p.Id == s.Site.Id);
        Assert.True(s.World.System<StatisticsSystem>().Productivity.TryGet((ulong)s.Site.Id.Value, out _));
    }

    /// <summary>
    /// The scripted sessions of the headless <c>world --commands</c> runs on MP_2P_steinfjord, through the command pipeline: the
    /// scots' woodcutter placed at <c>(x, y)</c> on <c>placeTick</c> (command 0x20002), a street started at its flag on
    /// <c>startTick</c> (0x20006) and extended to the castle's flag (46, 55) on <c>extendTick</c> (0x20008). Whatever the timing,
    /// the length or the direction of the street: the street orders its carrier (<c>Street::Update</c> S 00668e10), the castle's
    /// <c>SettlerSpawn</c> releases the builder first (its order is older) and the carrier one spawn cooldown later
    /// (<c>ConsumeSettlerGood</c> S 00564360), the construction materials leave the castle as packages and every one of them
    /// reaches the site, which is completed.
    /// </summary>
    [Theory]
    [InlineData(0, 46, 60, 1, 1)]           // the street right after the placement
    [InlineData(0, 46, 60, 5, 5)]           // a few ticks later
    [InlineData(0, 46, 60, 15, 15)]         // after the first spawn cooldown has run out
    [InlineData(1, 46, 60, 30, 31)]         // started and extended on two ticks
    [InlineData(0, 51, 60, 1, 1)]           // a longer street of 8 cells
    [InlineData(1, 51, 60, 30, 31)]         // the longer street, late
    public void AStreetBuiltAnyTimeGetsItsCarrierAndTheSiteItsMaterials(int placeTick, int x, int y, int startTick, int extendTick)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var host = MatchKit.Host(world);
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castleFlag = net.FlagById(village.Buildings.First(b => b.Owner == 0).EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Key.Equals("woodCutter", StringComparison.OrdinalIgnoreCase));
        var events = new List<(int Tick, SimEvent Event)>();
        void Take(Sadk.Session.FrameTicks frame)
        {
            foreach (var r in frame.Records)
                foreach (var e in r.Events.ToArray()) events.Add((r.Tick, e));
        }
        // as the headless runner: a command is submitted when the world has run up to its tick
        void At(int tick, IGameCommand command)
        {
            if (tick > world.Tick) Take(host.Step(tick - world.Tick));
            Assert.True(host.Submit(command, force: true).Queued);
        }
        var flagCell = HexGrid.Step(new MapPos(x, y), 1);
        At(placeTick, new PlaceBuilding(type.OriginalId!.Value, x, y));
        At(startTick, new StartStreet(flagCell.X, flagCell.Y, false));
        At(extendTick, new ExtendStreet(castleFlag.Cell.X, castleFlag.Cell.Y));
        var site = village.BuildingAt(new MapPos(x, y))!;
        Assert.NotNull(site);
        for (int i = 0; i < 2000 && !events.Exists(e => e.Event is BuildingCompleted c && c.Id == site.Id); i++) Take(host.Step(1));
        Assert.All(events.Where(e => e.Event is CommandResolved), e => Assert.True(((CommandResolved)e.Event).Result.Accepted, e.Event.ToString()));

        var street = Assert.Single(net.Streets(0), s => s.Attached && s.Path.Contains(flagCell));
        int TickOf(Func<SimEvent, bool> match) => events.FindIndex(e => match(e.Event)) is var k and >= 0 ? events[k].Tick : -1;
        var carrier = events.Select(e => e.Event).OfType<EntityAdded>().FirstOrDefault(a => a.Kind == EntityKind.Settler
            && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Carrier });
        Assert.NotNull(carrier);
        Assert.Equal(carrier!.Id, street.Carrier);
        int carrierTick = TickOf(e => e == carrier);
        int builderTick = TickOf(e => e is EntityAdded { Kind.Name: "settler" } a && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Constructor });
        int completedTick = TickOf(e => e is BuildingCompleted c && c.Id == site.Id);
        // the builder's order is older: it takes the first spawn once the street connects the site, the carrier the next one
        Assert.Equal(extendTick + 1, builderTick);
        Assert.Equal(builderTick + 10, carrierTick);    // the spawn cooldown, S 00564360
        // every unit of the construction leaves the castle as a package and is taken off the map at the site before completion
        var made = events.Where(e => e.Event is EntityAdded { Kind.Name: "package" }).ToList();
        var gone = events.Where(e => e.Event is EntityRemoved { Kind.Name: "package" }).ToList();
        int units = Core.Game.Logic.GoodLists.TotalUnits(site.Definition.Construction.FrameCost) + Core.Game.Logic.GoodLists.TotalUnits(site.Definition.Construction.Cost);
        output.WriteLine($"builder at {builderTick}, carrier at {carrierTick}, {made.Count} packages from {made.FirstOrDefault().Tick}, " +
                         $"first delivery at {gone.FirstOrDefault().Tick}, last at {gone.LastOrDefault().Tick}, completed at {completedTick}");
        Assert.Equal(units, made.Count);
        Assert.Equal(made.Select(e => ((EntityAdded)e.Event).Id).Order(), gone.Select(e => ((EntityRemoved)e.Event).Id).Order());
        Assert.True(completedTick > gone[^1].Tick);
        Assert.False(site.UnderConstruction);
    }

    [Heavy]
    [Fact]
    public void TheSameSessionTwiceGivesTheSameChecksumsEveryTick()
    {
        if (Open() is not { } a || Open() is not { } b) return;
        a.HashTicks = b.HashTicks = true;
        Run(a, 1500, _ => false);
        Run(b, 1500, _ => false);
        Assert.Equal(a.Checksums, b.Checksums);
        Assert.True(a.Checksums.Distinct().Count() > 100);
    }
}
