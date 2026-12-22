using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The settlers from the change stream (sim-boundary.md §4.4, "The settlers from the change stream"; §6.2): what the
/// settlers' drawing uses, rebuilt only from the tick records (<see cref="SettlerMirror"/>: the settler events, the motion
/// samples, <see cref="SettlerRenderInputsChanged"/>, the cells of <see cref="SettlerPathChanged"/>), equals what the live
/// world's views say after every tick: the settlers there are, their profession, owner, state, workplace and carried good,
/// their motion (<see cref="ISettlerView.Motion"/>, the rough path against <see cref="ISettlerWorkView.RouteOf"/>), and every
/// value the render logic used to read of the world per frame (<see cref="LiveInputs"/>: <see cref="ISettlerWorkView"/>,
/// <see cref="ISettlerView.LookAt"/>, the soldier's opponent and presence, the workplace's behaviour trait). The host runs
/// with its fences, so announcing the inputs takes no random number and no id. The long runs cover work, carrying, fights and
/// deaths: on steinfjord and C01 player 0, a god, builds guard houses toward the nearest enemy building and attacks whatever it
/// can, and places two gatherers (their workers fell and face the deposits' objects, carriers carry what they bring); C01's
/// fight kills nobody, so there player 0 destroys its castle at tick 6000 and its settlers, without a home, stray and die. On
/// Ship Ahoi player 0 sends soldiers by ship against a castle of player 1 by the far harbour, with defenders in its store (the
/// setup of <c>FightEndTests.ASeaAttackEnds</c>), while the other computer players play.
/// </summary>
public sealed class SettlerStreamTests(ITestOutputHelper output)
{
    [Fact]
    public void TheSettlersFollowAFreeGameRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var run = new Run(world, output);
        for (int t = 0; t < 600; t++) run.Step();
        run.Report("MP_2P_steinfjord");
        Assert.True(run.Mirror.Count > 0);
        Assert.True(run.Coverage.Carried > 0 && run.Coverage.Routes > 0 && run.Coverage.FreeRoutes > 0, run.Coverage.ToString());
        // the announcement only reads: the same match ticked without any collection (no samples, no render inputs) ends in the
        // same state
        var plain = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        while (plain.Tick < world.Tick)
        {
            plain.BeginTick();
            plain.UpdateSystems();
            plain.TakeEvents();
        }
        Assert.Equal(plain.ComputeStateHash(), world.ComputeStateHash());
    }

    /// <summary>
    /// The record path's garbage: once the settlers' samples and inputs were collected for a tick, collecting them again (what
    /// changes then is only the moving settlers' samples, as from one tick to the next of a world at rest) announces nothing and
    /// allocates little, not in proportion to the settlers: the inputs are compared in place, as the samples are (measured on the
    /// test machine: 144 bytes with 32 settlers, 224 bytes with 158).
    /// </summary>
    [Fact]
    public void CollectingAnUnchangedTickAnnouncesNothingAndAllocatesLittle()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var host = MatchKit.GameSpeedHost(world);
        host.Step(2500);
        var motion = new List<MotionSample>(4096);
        world.CollectMotion(motion);
        world.TakeEvents();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            motion.Clear();
            world.CollectMotion(motion);
        }
        long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / 10;
        var system = world.System<SettlerSystem>();
        int settlers = system.All.Count();
        int events = world.TakeEvents().Length;
        // the time of a collection, and of the render inputs' part of it (what the tick's announcement costs the simulation
        // thread; Debug or Release as the test runs)
        var all = system.All.ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            motion.Clear();
            world.CollectMotion(motion);
        }
        double collectUs = watch.Elapsed.TotalMicroseconds / 100;
        watch.Restart();
        int changed = 0;
        for (int i = 0; i < 100; i++)
            foreach (var s in all)
                if (system.RenderInputsOf(s) != SettlerRenderInputs.None) changed++;
        double inputsUs = watch.Elapsed.TotalMicroseconds / 100;
        world.TakeEvents();
        output.WriteLine($"tick {world.Tick}: {settlers} settlers, {motion.Count} samples, {bytes} bytes per collection, {events} events; "
                         + $"{collectUs:F1} µs per collection, of it the render inputs {inputsUs:F1} µs");
        Assert.True(settlers > 100);
        Assert.Equal(0, events);
        Assert.True(bytes < 1024, $"{bytes} bytes per collection of {settlers} settlers");
    }

    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", 9000)]
    [InlineData("MP_6P_ship_ahoi", 15000)]
    [InlineData("C01", 12000)]
    public void TheSettlersFollowLongMatchesRecordByRecord(string map, int maxTicks)
    {
        if (!MatchKit.Available) return;
        // Ship Ahoi goes on until a path change was also sent again after its tick (a carrier's walk changed once more in the
        // tick, near tick 12,934)
        var run = LongMatch(map, maxTicks, output, done: map == "MP_6P_ship_ahoi" ? r => r.Coverage.Complete && r.Coverage.Resent > 0 && r.World.Tick >= 5000 : null);
        run.Report(map);
        var c = run.Coverage;
        Assert.True(c.Work > 0 && c.Carried > 0 && c.Routes > 0 && c.FreeRoutes > 0, $"{map}: {c}");
        Assert.True(c.Fights > 0 && c.Strikes > 0 && c.Deaths > 0, $"{map}: {c}");
        if (map == "MP_6P_ship_ahoi") Assert.True(c.Resent > 0, $"{map}: no path change sent again: {c}");
    }

    /// <summary>
    /// A long match of the three the stream proofs share (see the class): steinfjord and C01 with player 0, a god, building guard
    /// houses and gatherers and attacking, Ship Ahoi with the sea attack; stepped and compared record by record until
    /// <paramref name="done"/> (by default: work, carrying, a fight and a death seen and tick 5000 reached) or
    /// <paramref name="maxTicks"/>. <paramref name="probes"/> are the other groups' mirrors, applied and compared with the
    /// settlers' (<see cref="IStreamProbe"/>); <paramref name="compareSettlers"/> false leaves the settlers' comparison to the
    /// settlers' own test (their mirror still counts what the match covered).
    /// </summary>
    internal static Run LongMatch(string map, int maxTicks, ITestOutputHelper output, IReadOnlyList<IStreamProbe>? probes = null,
        bool compareSettlers = true, Func<Run, bool>? done = null)
    {
        done ??= r => r.Coverage.Complete && r.World.Tick >= 5000;
        var loaded = MatchKit.Map(map);
        if (map == "MP_6P_ship_ahoi") return SeaAttack(loaded, maxTicks, output, probes, compareSettlers, done);
        var world = map.StartsWith('C')
            ? new World(MatchKit.Catalog(), MatchSetups.ForMap(loaded, MatchKit.Registry) with { GodPlayers = new[] { 0 } },
                new WorldInputs(MatchKit.Registry, loaded.Map, loaded.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport, null)))
            : MatchKit.Build(loaded, MatchKit.Setup(loaded) with { GodPlayers = new[] { 0 } });
        // a castle without soldiers in its store gets three of each soldier its tribe trains, for the guard houses
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        if (!castle.OutputStock.Entries.Any(e => e.Key.Definition is GoodDef { SettlerType: SettlerType.Soldier } && e.Value > 0))
            foreach (var job in world.System<PlayerTable>()[0].TribeDef!.Jobs.Select(r => r.Entry!).Where(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier }))
                castle.OutputStock.AddEntry(job, 3);
        var run = new Run(world, output, probes, compareSettlers);
        var attacker = new Attacker(run);
        while (run.World.Tick < maxTicks && !done(run))
        {
            if (run.World.Tick % 100 == 0) attacker.Act();
            // the gatherers once the guard houses have their first places
            if (run.World.Tick == 1500) Gatherers(run.World, 2, c => run.Host.Submit(c).Queued);
            // no death by tick 6000 (C01's fight wounds and kills nobody): player 0 destroys its castle, and the settlers
            // without a home stray and die (settlers-jobs.md §3.4)
            if (run.World.Tick == 6000 && run.Coverage.Deaths == 0
                && run.World.System<VillageSystem>().Buildings.FirstOrDefault(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition)) is { } hq)
                output.WriteLine($"tick 6000: castle {hq.Id} destroyed: {run.Host.Submit(new DestroyBuilding(hq.Id.Value))}, standing {run.World.System<VillageSystem>().ById(hq.Id) is not null}");
            run.Step();
        }
        output.WriteLine($"{map}: player 0 {attacker}");
        return run;
    }

    // FightEndTests.ASeaAttackEnds' setup with the computer players kept: the harbours by their map ids, the far one in player 1's
    // territory with a castle of player 1 beside it, player 0's guard house by its own harbour and a ship; the attack once the
    // garrison stands in the guard house and the ship lies still at its harbour
    static Run SeaAttack(LoadedMap loaded, int maxTicks, ITestOutputHelper output, IReadOnlyList<IStreamProbe>? probes, bool compareSettlers,
        Func<Run, bool> done)
    {
        // set up before the first tick (a host takes a world that has run no tick): what FightEndTests sets up after one; player 1
        // plays nothing (as there), the other computer players play
        var setup = MatchKit.Setup(loaded, (i, slot) => i == 1 && slot.Kind == SlotKind.Computer ? slot with { Kind = SlotKind.RemoteHuman } : slot);
        var world = MatchKit.Build(loaded, setup with { GodPlayers = new[] { 0 } });
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var net = world.System<StreetNetSystem>();
        var home = navy.HarbourById(new EntityId(155019))!;
        var far = navy.HarbourById(new EntityId(175051))!;
        map.AddTerritorySource(far.Cell, 4, 1, true);
        var castle0 = village.Buildings.First(b => b.Owner == 0);
        var castle1 = village.Buildings.First(b => b.Owner == 1);
        var cell = far.Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
        var target = village.PlaceBuilding(world.System<PlayerTable>()[1], castle1.Type!, cell)!;
        // defenders in its store (a placed castle has none), the soldiers of player 1's own castle
        foreach (var (good, n) in castle1.OutputStock.Entries.Where(e => e.Key.Definition is GoodDef { SettlerType: SettlerType.Soldier }).ToList())
            target.OutputStock.AddEntry(good, Math.Max(n, 4));
        var guardType = MatchKit.GuardHouseOf(world, 0);
        Building? guard = null;
        foreach (var c in Attacker.Around(home.Cell, 8))
        {
            if (HexGrid.Distance(c, home.Cell) < 3 || !map.Query.CanPlaceBuildingTypeAt((BuildingDef)guardType.Definition!, c, 0)) continue;
            if (!world.Execute(new PlaceBuilding(guardType.OriginalId!.Value, c.X, c.Y), 0).Accepted) continue;
            guard = village.BuildingAt(c);
            break;
        }
        Assert.NotNull(guard);
        var flag = net.FlagById(guard!.EntranceFlag)!;
        var to = net.FlagById(castle0.EntranceFlag)!.Cell;
        Assert.True(world.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), 0).Accepted && world.Execute(new ExtendStreet(to.X, to.Y), 0).Accepted);
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        Gatherers(world, 2, c => world.Execute(c, 0).Accepted);
        // the host from here: the build record carries everything up to now
        var run = new Run(world, output, probes, compareSettlers);
        bool attacked = false;
        while (world.Tick < maxTicks && !done(run))
        {
            run.Step();
            if (attacked || guard.Military.Garrison.Count < 2
                || !guard.Military.Garrison.All(id => military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true))
                || ship.Movement.MarkedTile.IsNone || !ship.Movement.LyingStill) continue;
            run.Host.Submit(new StartAttack(target.Id.Value, 1f));
            attacked = military.Fights.Count > 0;
            output.WriteLine($"sea attack at tick {world.Tick}: {attacked}");
        }
        return run;
    }

    /// <summary>
    /// Player 0's gatherers (a god builds at once): <paramref name="count"/> buildings of its tribe whose work is at a deposit's
    /// drawn object (<see cref="WorkBehaviourTraits.WorksAtDeposit"/>: the woodcutter, the stonecutter), each on the first cell
    /// around its castle where it fits, its flag connected to the castle's: their workers face and fell the objects, the
    /// carriers carry what they bring.
    /// </summary>
    static void Gatherers(World world, int count, Func<IGameCommand, bool> execute)
    {
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var traits = ((IWorldView)world).View<IWorkBehaviourView>()!;
        var castle = village.Buildings.First(b => b.Owner == 0);
        var to = net.FlagById(castle.EntranceFlag)!.Cell;
        var types = world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .Where(e => e.Definition is BuildingDef d && traits.TraitsOf(d).WorksAtDeposit).OrderBy(e => e.Key, StringComparer.Ordinal).Take(count);
        foreach (var type in types)
            foreach (var c in Attacker.Around(castle.Cell, 9))
            {
                if (HexGrid.Distance(c, castle.Cell) < 4 || village.Buildings.Any(b => HexGrid.Distance(b.Cell, c) < 3)
                    || !map.Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, c, 0)
                    || !execute(new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y)) || village.BuildingAt(c) is not { Owner: 0 } placed) continue;
                var flag = net.FlagById(placed.EntranceFlag)!.Cell;
                if (execute(new StartStreet(flag.X, flag.Y, false))) execute(new ExtendStreet(to.X, to.Y));
                break;
            }
    }

    /// <summary>
    /// A host over the world and the mirror of its settlers, compared after every step.
    /// </summary>
    internal sealed class Run
    {
        public World World { get; }
        public SimHost Host { get; }
        public SettlerMirror Mirror { get; } = new();
        public Coverage Coverage { get; } = new();
        readonly ITestOutputHelper output;
        readonly List<EntityId> ids = new();
        readonly IReadOnlyList<IStreamProbe> probes;
        readonly bool compareSettlers;
        int compared;

        public Run(World world, ITestOutputHelper output, IReadOnlyList<IStreamProbe>? probes = null, bool compareSettlers = true)
        {
            World = world;
            this.output = output;
            this.probes = probes ?? [];
            this.compareSettlers = compareSettlers;
            // every collection also compares what it did not walk: a source written without its mark throws
            world.CheckRenderInputMarks = true;
            Host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed));
        }

        public void Step()
        {
            // the live world is at the end of the step: the mirror is compared once it has taken all of the step's records (the
            // build's record and the tick's)
            var records = Host.Step(1).Records;
            foreach (var record in records)
            {
                Mirror.Apply(record, Coverage);
                foreach (var probe in probes) probe.Apply(record);
            }
            if (records.Count == 0) return;
            if (compareSettlers) Compare(records[^1]);
            foreach (var probe in probes) probe.Compare(World, records[^1]);
        }

        // the mirror against the world's views, through IWorldView only (what the presentation could read)
        void Compare(TickRecord record)
        {
            IWorldView world = World;
            var map = world.Map!;
            ids.Clear();
            world.Query(EntityKind.Settler, new GridRect(-16, -16, map.Width + 16, map.Height + 16), ids);
            var where = $"after tick {world.Tick}";
            Assert.True(ids.Count == Mirror.Count, $"{where}: {ids.Count} settlers live, {Mirror.Count} from the records");
            // the stream's store (StreamStore, as a mod keeps one): what the events said, settler by settler (a settler at the
            // start's values, None, it answers as the start), and the settlers' values
            Assert.True(Mirror.Stream.Count <= Mirror.Count, $"{where}: {Mirror.Stream.Count} settlers in the stream's store, {Mirror.Count} from the records");
            var differences = StreamDifferential.Differences(Mirror.Stream, World.System<SettlerSystem>());
            Assert.True(differences.Count == 0, $"{where}: the stream's store:\n{string.Join("\n", differences)}");
            var work = world.View<ISettlerWorkView>()!;
            var traits = world.View<IWorkBehaviourView>();
            foreach (var id in ids)
            {
                Assert.True(Mirror.TryGet(id.Value, out var f), $"{where}: settler {id} is not in the records");
                Assert.True(world.TryGet<ISettlerView>(id, out var v));
                string who = $"{where}: settler {id} ({v.SettlerType} {v.Profession?.Key})";
                Assert.True(ReferenceEquals(v.Profession, f.Profession), $"{who}: profession {f.Profession?.Key} from the records");
                Assert.True(v.Owner == f.Owner, $"{who}: owner {v.Owner}, {f.Owner} from the records");
                Assert.True(v.State == f.State, $"{who}: state {v.State}, {f.State} from the records");
                Assert.True(ReferenceEquals(v.CarriedGood, f.Carried), $"{who}: carries {v.CarriedGood?.Key}, {f.Carried?.Key} from the records");
                if (v.SettlerType == SettlerType.Worker)
                    Assert.True(v.Workplace == f.Workplace, $"{who}: workplace {v.Workplace}, {f.Workplace} from the records");
                var motion = v.Motion;
                Assert.True(motion == f.Last, $"{who}: motion {motion}\n  from the records {f.Last}");
                if (motion.Moving)
                {
                    var route = work.RouteOf(id)!.Value;
                    Assert.True(route.Cells.Count == motion.PathCount && route.Index == motion.PathIndex
                        && (route.Cells.Count == 0 || route.Cells[^1] == motion.PathStart && route.Cells[0] == motion.PathTarget),
                        $"{who}: route of {route.Cells.Count} at {route.Index}, sample {motion.PathCount} at {motion.PathIndex}");
                    // a walk along no street whose path changed in this tick: its cells came with the change
                    if (f.PathChangedAt == record.Tick && (motion.Flags & MotionFlags.FineMode) == 0 && !motion.Street.IsValid)
                    {
                        Assert.True(f.RouteCells is { } cells && cells.SequenceEqual(route.Cells),
                            $"{who}: route [{string.Join(" ", route.Cells)}], from the records [{string.Join(" ", f.RouteCells ?? Array.Empty<MapPos>())}]");
                        Coverage.FreeRoutes++;
                    }
                }
                var live = LiveInputs(world, work, traits, id, v);
                Assert.True(live == f.Inputs, $"{who}: render inputs\n  live    {live}\n  records {f.Inputs}");
                Assert.True(Mirror.Stream.Get(id) == f.Inputs, $"{who}: render inputs\n  stream  {Mirror.Stream.Get(id)}\n  records {f.Inputs}");
                Coverage.Note(f.Inputs);
                compared++;
            }
        }

        public void Report(string map) =>
            output.WriteLine($"{map}: tick {World.Tick}, {Mirror.Count} settlers, {compared} settler comparisons; {Coverage}");
    }

    /// <summary>
    /// What the settlers' drawing read of the world per frame before the render inputs came with the records, read the way it
    /// read it: the work view's answers, the look-at cell, a soldier's opponent at its fine position and its presence in its
    /// building, the behaviour trait of a worker's workplace.
    /// </summary>
    static SettlerRenderInputs LiveInputs(IWorldView world, ISettlerWorkView work, IWorkBehaviourView? traits, EntityId id, ISettlerView v)
    {
        FinePos? opponent = null;
        bool present = false;
        if (world.TryGet<ISoldierView>(id, out var soldier))
        {
            opponent = soldier.Opponent.IsValid && world.TryGet<IEntityView>(soldier.Opponent, out var o) ? o.FinePos : null;
            present = soldier.PresentInBuilding;
        }
        bool atDeposit = v.SettlerType == SettlerType.Worker && v.Workplace.IsValid && traits is not null
                         && world.TryGet<IBuildingView>(v.Workplace, out var b) && b.Type?.Definition is BuildingDef type
                         && traits.TraitsOf(type).WorksAtDeposit;
        return new SettlerRenderInputs(v.LookAt, work.ShipRideTarget(id), opponent, work.SiteTarget(id), work.WorkTarget(id),
            work.WorkDeposit(id), atDeposit, work.WorkAnimSpeed(id), work.CarrierStreet(id), work.SpeedRaised(id), present);
    }

    /// <summary>
    /// What the records cover.
    /// </summary>
    internal sealed class Coverage
    {
        public int Work, Carried, Deaths, Routes, FreeRoutes, Resent, Strikes, EnemyBuildings;
        public int Fights, ShipRides, Sites, LookAts, Boats, Present, AnimSpeeds, Inputs;

        public bool Complete => Work > 0 && Carried > 0 && Deaths > 0 && Fights > 0 && Routes > 0;

        public void Note(SettlerRenderInputs i)
        {
            if (i.Opponent is not null) Fights++;
            if (i.ShipRide is not null) ShipRides++;
            if (i.Site is not null) Sites++;
            if (i.LookAt.X != -1) LookAts++;
            if (i.CarrierStreet.IsValid) Boats++;
            if (i.PresentInBuilding) Present++;
            if (i.WorkAnimSpeed is not null) AnimSpeeds++;
        }

        public override string ToString() =>
            $"work starts {Work}, packages carried {Carried}, deaths {Deaths}, path changes {Routes} ({FreeRoutes} along no street checked, "
            + $"{Resent} sent again after the tick), "
            + $"strikes {Strikes}, input changes {Inputs}; settler-ticks facing an opponent {Fights}, a ship {ShipRides}, a site {Sites}, "
            + $"a look-at cell {LookAts}, with a carrier street {Boats}, present in a building {Present}, with a work speed {AnimSpeeds}; "
            + $"enemy buildings {EnemyBuildings}";
    }

    /// <summary>
    /// The settlers' render-relevant state, built only from the tick records.
    /// </summary>
    internal sealed class SettlerMirror
    {
        public sealed class Figure
        {
            public RegistryEntry? Profession, Carried;
            public int Owner, State;
            public EntityId Workplace = EntityId.None;
            public MotionSample Last;
            public SettlerRenderInputs Inputs = SettlerRenderInputs.None;
            public IReadOnlyList<MapPos>? RouteCells;
            public int PathChangedAt = int.MinValue;
        }

        readonly Dictionary<long, Figure> figures = new();

        /// <summary>
        /// The render-input stream's store (docs/remake/mod-api.md §5.3), fed from the same records.
        /// </summary>
        public StreamStore<SettlerRenderInputs> Stream { get; } = new();

        public int Count => figures.Count;

        public bool TryGet(long id, out Figure f) => figures.TryGetValue(id, out f!);

        public void Apply(TickRecord record, Coverage coverage)
        {
            Stream.Apply(record.Events.Span);
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case EntityAdded a when a.Kind == EntityKind.Settler:
                        figures[a.Id.Value] = new Figure
                        {
                            Profession = a.Type, Owner = a.Owner,
                            Last = new MotionSample(a.Id, a.FinePos, a.FinePos, -1f, EntityId.None, 0, MotionFlags.None) { Cell = a.Cell },
                        };
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Settler:
                        figures.Remove(r.Id.Value);
                        if (r.Reason == RemoveReason.Died) coverage.Deaths++;
                        break;
                    case EntityStateChanged s when figures.TryGetValue(s.Entity.Value, out var f):
                        f.State = s.State;
                        break;
                    case CarriedPackageChanged c when figures.TryGetValue(c.Settler.Value, out var f):
                        f.Carried = c.Good;
                        if (c.Good is not null) coverage.Carried++;
                        break;
                    case WorkplaceChanged w when figures.TryGetValue(w.Settler.Value, out var f):
                        f.Workplace = w.Workplace;
                        break;
                    case SettlerPathChanged p when figures.TryGetValue(p.Id.Value, out var f):
                        // a second change of one record: the tick changed the walk's cells once more after the first
                        if (f.PathChangedAt == record.Tick) coverage.Resent++;
                        f.RouteCells = p.Cells;
                        f.PathChangedAt = record.Tick;
                        coverage.Routes++;
                        break;
                    case SettlerRenderInputsChanged i when figures.TryGetValue(i.Settler.Value, out var f):
                        f.Inputs = i.Inputs;
                        coverage.Inputs++;
                        break;
                    case ActionTimerStarted t when figures.ContainsKey(t.Entity.Value) && t.Kind is ActionKinds.Work or ActionKinds.AlternativeWork:
                        coverage.Work++;
                        break;
                    case StrikeLanded:
                        coverage.Strikes++;
                        break;
                }
            foreach (var m in record.Motion.Span)
                if (figures.TryGetValue(m.Id.Value, out var f)) f.Last = m;
        }
    }

    /// <summary>
    /// Player 0, a god, toward the nearest enemy building: a guard house on its own territory nearest to it (at least four
    /// cells from its other buildings) every fourth call while it has fewer than eight, connected to its nearest flag; then
    /// an attack on every enemy building it can attack (<c>FightEndTests.FightsAgainstTheComputerEnd</c>).
    /// </summary>
    internal sealed class Attacker(Run run)
    {
        readonly List<Building> own = new();
        int calls, attacks;

        int lastAvailability = -1;

        public override string ToString() => $"{own.Count} guard houses, {attacks} attacks, availability of the nearest {lastAvailability}";

        public static IEnumerable<MapPos> Around(MapPos centre, int max) =>
            Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d));

        public void Act()
        {
            var world = run.World;
            var village = world.System<VillageSystem>();
            var military = world.System<MilitarySystem>();
            var map = world.System<MapSystem>();
            var net = world.System<StreetNetSystem>();
            if (village.Buildings.FirstOrDefault(b => b.Owner == 0) is not { } castle) return;
            var enemies = village.Buildings.Where(b => b.Owner is > 0 and < 8).OrderBy(b => HexGrid.Distance(b.Cell, castle.Cell)).ToList();
            run.Coverage.EnemyBuildings = enemies.Count;
            if (enemies.Count == 0) return;
            lastAvailability = military.Availability(0, enemies[0].Id);
            foreach (var target in enemies)
                if (military.Availability(0, target.Id) == 0)
                {
                    run.Host.Submit(new StartAttack(target.Id.Value, 1f));
                    attacks++;
                    break;
                }
            own.RemoveAll(b => village.ById(b.Id) is null);
            if (calls++ % 4 != 0 || own.Count >= 8 || military.Fights.Count > 0) return;
            var guardType = MatchKit.GuardHouseOf(world, 0);
            var def = (BuildingDef)guardType.Definition!;
            var aim = enemies[0].Cell;
            MapPos best = MapPos.None;
            int bestD = int.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var c = new MapPos(x, y);
                    if (map.TerritoryAt(c) != 0) continue;
                    int d = HexGrid.Distance(c, aim);
                    if (d >= bestD || village.Buildings.Any(o => o.Owner == 0 && HexGrid.Distance(o.Cell, c) < 4)) continue;
                    if (!map.Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
                    best = c;
                    bestD = d;
                }
            if (best.IsNone) return;
            run.Host.Submit(new PlaceBuilding(guardType.OriginalId!.Value, best.X, best.Y));
            if (village.BuildingAt(best) is not { Owner: 0 } placed) return;
            own.Add(placed);
            var from = net.FlagById(placed.EntranceFlag)!.Cell;
            if (village.Buildings.Where(b => b.Owner == 0 && b != placed).OrderBy(b => HexGrid.Distance(b.Cell, placed.Cell)).FirstOrDefault() is { } near
                && net.FlagById(near.EntranceFlag) is { } to)
            {
                run.Host.Submit(new StartStreet(from.X, from.Y, false));
                run.Host.Submit(new ExtendStreet(to.Cell.X, to.Cell.Y));
            }
        }
    }
}

/// <summary>
/// One group of the world's drawing rebuilt from the tick records alone (sim-boundary.md §4.4, pattern 3), compared with the
/// live world's views after every step of a <see cref="SettlerStreamTests.Run"/>.
/// </summary>
internal interface IStreamProbe
{
    /// <summary>
    /// One record, in order: the only way anything reaches the probe.
    /// </summary>
    void Apply(TickRecord record);

    /// <summary>
    /// The probe's state against the world's views, read as the drawing read them before its group came with the records;
    /// <paramref name="last"/> is the step's last record.
    /// </summary>
    void Compare(IWorldView world, TickRecord last);
}
