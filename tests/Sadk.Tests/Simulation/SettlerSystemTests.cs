using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using SimTestTypes;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The settler system in a world (settlers-jobs.md §3.1..§3.4, §3.8, §4, §7): the list loop and the creation-tick rule, the
/// base update with going home, straying and dying, the NPC's walks, movement on the world's map, the checksum and the
/// presentation output, on small maps made here with types made through the <c>properties</c> API (the shipped data:
/// <see cref="SettlerMatchTests"/>).
/// </summary>
public sealed class SettlerSystemTests
{
    sealed class Run
    {
        public required World World { get; init; }
        public SettlerSystem Settlers => World.System<SettlerSystem>();
        public List<(int Tick, SimEvent Event)> Events { get; } = new();

        public RegistryEntry Good(string key) => World.Registry!.Get(BaseKinds.Good, key);

        public void Tick(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
            }
        }

        public void Gap()
        {
            foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
        }
    }

    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("tp_addBuilding", G("bavarians"), G("castle"));
        foreach (var (name, id, type) in new[] { ("woodcutter", "00000501", 0), ("builder", "00000502", 1), ("helper", "00000503", 2),
                     ("swordman", "00000504", 3), ("scholar", "00000505", 4), ("merchant", "00000506", 5) })
        {
            h.Create(name, "gp_create", id);
            h.Call("gp_setSettlerType", G(name), type);
        }
        h.Call("gp_setHealth", G("swordman"), 3);
        h.Create("plank", "gp_create", "00000507");
        h.Create("deadsettler", "dd_create", "00000601");
        // config.lua's values
        h.Call("cfg_setSettlerSpeed", 0.058);
        h.Call("cfg_setSettlerDyingTime", 28);
        h.Call("cfg_setSettlerSkeletonDoodad", G("deadsettler"));
        return h;
    }

    /// <summary>
    /// A flat map of <paramref name="w"/> × <paramref name="h"/> cells, every cell walkable and explored by player 0, one start
    /// position; <paramref name="height"/> gives each vertex its height.
    /// </summary>
    static S2mMap Flat(int w = 12, int h = 12, Func<int, int, int>? height = null)
    {
        var m = new S2mMap
        {
            Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int y = 0; y < m.VertexHeight; y++)
            for (int x = 0; x < m.VertexWidth; x++)
                m.Heights[y * m.VertexWidth + x] = height?.Invoke(x, y) ?? 0;
        m.Patterns = new int[w * h];
        m.GridStates = new uint[w * h];
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), w * h).ToArray();
        m.Territory = Enumerable.Repeat(-1, w * h).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(p => Enumerable.Repeat(p == 0 ? (byte)1 : (byte)0, w * h).ToArray()).ToArray();
        m.Continent = Enumerable.Repeat(-1, w * h).ToArray();
        m.Info.Name = "flat";
        m.Info.Width = w;
        m.Info.Height = h;
        m.Info.StartPositions.Add(new Cell(1, 1));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    static Run Make(S2mMap? map = null, params Type[] extra)
    {
        var types = Types();
        var setup = new MatchSetup
        {
            Map = new MapRef("maps/flat.sadkmap", ""),
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, 0) : new MatchSlot(Colour: i)).ToArray(),
        };
        var catalog = extra.Length == 0 ? MatchKit.Catalog() : MatchKit.Catalog(SimulationSource.Of("settlertest", extra));
        var world = new World(catalog, setup, new WorldInputs(types.Registry, map ?? Flat()));
        var run = new Run { World = world };
        run.Gap();
        return run;
    }

    // ── the list loop (settlers-jobs.md §3.1, §3.3, §4) ─────────────────────────────────────────────────────────────

    [Fact]
    public void ASettlerCreatedBeforeTheSettlerStepIsUpdatedInItsCreationTickOneCreatedAfterItFromTheNext()
    {
        var run = Make(null, typeof(SpawnBeforeSettlers), typeof(SpawnAfterSettlers));
        Settler? early = null, late = null;
        run.World.System<SpawnBeforeSettlers>().OnUpdate = w =>
        {
            if (w.Tick == 3) early = w.System<SettlerSystem>().CreateSettler(0, new MapPos(4, 4), run.Good("woodcutter"), false);
        };
        run.World.System<SpawnAfterSettlers>().OnUpdate = w =>
        {
            if (w.Tick == 3) late = w.System<SettlerSystem>().CreateSettler(0, new MapPos(6, 4), run.Good("woodcutter"), false);
        };
        run.Tick(4); // ticks 0..3
        // a worker without a workplace goes home in its first update (Worker::Update S 0065d7f0)
        Assert.Equal(SettlerStates.GoingHome, early!.State);
        Assert.Equal(SettlerStates.Ready, late!.State);
        run.Tick();
        Assert.Equal(SettlerStates.GoingHome, late.State);
    }

    [Fact]
    public void ASettlerAppendedToItsOwnListDuringTheLoopWaitsForTheNextTick()
    {
        // the count is read once (UpdateSettlerVector S 00654a10): a worker created by a worker's update is not updated
        var run = Make();
        var settlers = run.Settlers;
        var first = settlers.CreateSettler(0, new MapPos(4, 4), run.Good("woodcutter"), false)!;
        var lists = new SettlerLists<Probe>();
        var log = new List<string>();
        Probe? child = null;
        var parent = new Probe("parent", log) { OnUpdate = () => lists.Add(0, child = new Probe("child", log)) };
        lists.Add(0, parent);
        lists.Update();
        Assert.Equal(new[] { "parent" }, log);
        parent.OnUpdate = null;
        lists.Update();
        Assert.Equal(new[] { "parent", "parent", "child" }, log);
        Assert.NotNull(child);
        Assert.Equal(SettlerStates.Ready, first.State);
    }

    sealed class Probe(string name, List<string> log) : IListedSettler
    {
        public Action? OnUpdate { get; set; }
        public int State => 1;

        public void Update()
        {
            log.Add(name);
            OnUpdate?.Invoke();
        }
    }

    [Fact]
    public void TheListsAreUpdatedSoldierConstructorWorkerSpecialistCarrierNpc()
    {
        var run = Make();
        var s = run.Settlers;
        long first = (long)run.World.Ids.Next;
        // all leave a building: each walk is one flat cell, so all of them end in tick 17 and change state there
        var made = new[] { "merchant", "helper", "scholar", "woodcutter", "builder", "swordman" }
            .Select((g, i) => s.CreateSettler(0, new MapPos(2 + i, 6), run.Good(g), true)!).ToList();
        run.Gap();
        run.Events.Clear();
        run.Tick(18);
        Assert.DoesNotContain(run.Events, e => e.Tick < 17 && e.Event is EntityStateChanged);
        var order = run.Events.Where(e => e.Tick == 17).Select(e => e.Event).OfType<EntityStateChanged>()
            .Select(e => s.ById(e.Entity)!.SettlerType).Distinct().ToList();
        Assert.Equal(new[] { SettlerType.Soldier, SettlerType.Constructor, SettlerType.Worker, SettlerType.Specialist, SettlerType.Carrier, SettlerType.Npc }, order);
        // ids in creation order from the world's counter (the map stores 1000; the build's start castles draw first)
        Assert.Equal(Enumerable.Range(0, 6).Select(i => first + i), made.Select(m => m.Id.Value));
    }

    // ── going home, straying, dying (settlers-jobs.md §3.2, §3.4) ───────────────────────────────────────────────────

    [Fact]
    public void AHomelessSettlerStrays27TimesThenDiesWithTheSkeletonAt14AndIsRemovedAfter28()
    {
        var run = Make();
        var worker = run.Settlers.CreateSettler(0, new MapPos(5, 5), run.Good("woodcutter"), false)!;
        long draws = run.World.Random.Draws;
        var strayStarts = new List<int>();
        int dyingFrom = -1, deadAt = -1;
        int previousStep = -1;
        for (int i = 0; i < 700 && run.Settlers.Count > 0; i++)
        {
            run.Tick();
            int step = worker.LeaveMap.CurrentStep;
            if (step == MovieSteps.Stray && previousStep != MovieSteps.Stray) strayStarts.Add(run.World.Tick);
            previousStep = step;
            if (worker.State == SettlerStates.Dying && dyingFrom < 0) dyingFrom = run.World.Tick;
            if (worker.State == SettlerStates.Dead && deadAt < 0) deadAt = run.World.Tick;
        }
        // tick 0 the worker loses its job (no workplace), 1 waits for idle and re-centres, 2 the re-centring has ended, 3 the
        // first MoveToHome fails and the first stray walk starts; a one-cell walk takes 18 ticks on flat ground and the next
        // stray starts one tick after it ended: 19 ticks per stray
        Assert.Equal(27, strayStarts.Count);
        Assert.Equal(Enumerable.Range(0, 27).Select(k => 3 + 19 * k), strayStarts);
        Assert.Equal(27, run.World.Random.Draws - draws); // one draw per stray, none for the neighbour walks
        Assert.Equal(3 + 19 * 26 + 18, dyingFrom);
        Assert.Equal(dyingFrom + 28, deadAt);
        var skeleton = run.Events.Single(e => e.Event is EntityAdded { Kind.Name: "doodad" });
        Assert.Equal(dyingFrom + 14, skeleton.Tick);
        var added = (EntityAdded)skeleton.Event;
        Assert.Equal(run.World.Registry!.Get(BaseKinds.Doodad, "deadsettler"), added.Type);
        var removed = run.Events.Single(e => e.Event is EntityRemoved { Kind.Name: "settler" });
        Assert.Equal(deadAt + 1, removed.Tick); // state 6 is erased by the next tick's loop
        Assert.Equal(RemoveReason.Died, ((EntityRemoved)removed.Event).Reason);
        var started = run.Events.Select(e => e.Event).OfType<ActionTimerStarted>().Single();
        Assert.Equal((ActionKinds.Dying, 28f), (started.Kind, started.TotalTicks));
    }

    [Fact]
    public void ASoldierLosesAHitPointPerStrayAndDiesWithTheLast()
    {
        var run = Make();
        var soldier = (Soldier)run.Settlers.CreateSettler(0, new MapPos(5, 5), run.Good("swordman"), false)!;
        Assert.Equal(3, soldier.HitPoints);
        int strays = 0, previous = -1;
        for (int i = 0; i < 200 && soldier.State != SettlerStates.Dying; i++)
        {
            run.Tick();
            if (soldier.LeaveMap.CurrentStep == MovieSteps.Stray && previous != MovieSteps.Stray) strays++;
            previous = soldier.LeaveMap.CurrentStep;
        }
        Assert.Equal(3, strays);
        Assert.Equal(0, soldier.HitPoints);
        Assert.Equal(SettlerStates.Dying, soldier.State);
    }

    /// <summary>
    /// The named piece <c>settlers.noHome</c> (<see cref="HomelessSettler"/>): a piece over core.game's that takes the soldiers
    /// (<see cref="WaitingSoldiers"/>) is asked where <c>MoveToHome</c> cannot start, on every update of the soldier from its
    /// first failed search on; the soldier it takes waits in the move-home step, unharmed and without a random draw, while the
    /// worker it leaves to the piece below strays as in the original (<see cref="AHomelessSettlerStrays27TimesThenDiesWithTheSkeletonAt14AndIsRemovedAfter28"/>).
    /// </summary>
    [Fact]
    public void AHomelessPieceThatTakesASoldierKeepsItWaitingAndIsAskedAgain()
    {
        var run = Make(null, typeof(WaitingSoldiers), typeof(HomelessLog));
        var soldier = (Soldier)run.Settlers.CreateSettler(0, new MapPos(3, 3), run.Good("swordman"), false)!;
        var worker = run.Settlers.CreateSettler(0, new MapPos(8, 8), run.Good("woodcutter"), false)!;
        long draws = run.World.Random.Draws;
        var asked = run.World.System<HomelessLog>().NoHome;
        var workerStrays = new List<int>();
        int previous = -1;
        MapPos? waitsOn = null;
        for (int i = 0; i < 100; i++)
        {
            run.Tick();
            Assert.NotEqual(MovieSteps.Stray, soldier.LeaveMap.CurrentStep);
            // once taken, the soldier stands where it was
            if (asked.Any(a => a.Settler == soldier.Id)) Assert.Equal(waitsOn ??= soldier.Cell, soldier.Cell);
            if (worker.LeaveMap.CurrentStep == MovieSteps.Stray && previous != MovieSteps.Stray) workerStrays.Add(run.World.Tick);
            previous = worker.LeaveMap.CurrentStep;
        }
        Assert.Equal(SettlerStates.GoingHome, soldier.State);
        Assert.Equal(MovieSteps.MoveHome, soldier.LeaveMap.CurrentStep);
        Assert.Equal(3, soldier.HitPoints);
        var soldierAsked = asked.Where(a => a.Settler == soldier.Id).Select(a => a.Tick).ToList();
        Assert.NotEmpty(soldierAsked);
        Assert.Equal(Enumerable.Range(soldierAsked[0], 100 - soldierAsked[0]), soldierAsked);
        // the worker, asked once where each stray starts, is answered by core.game's piece: it strays every 19 ticks from tick 3
        Assert.Equal(new[] { 3, 22, 41, 60, 79, 98 }, workerStrays);
        Assert.Equal(workerStrays, asked.Where(a => a.Settler == worker.Id).Select(a => a.Tick));
        Assert.Equal(workerStrays.Count, run.World.Random.Draws - draws); // the worker's stray directions only
    }

    /// <summary>
    /// The named piece <c>settlers.noHome</c> decides after each stray walk whether the settler tries again: under
    /// <see cref="HarmlessStrays"/> a soldier strays six times without losing a life point (the piece counts in the movie's
    /// <see cref="LeaveMap.StrayRetries"/>), then <c>LeaveMap</c> ends and, with no home within two cells, the soldier dies.
    /// </summary>
    [Fact]
    public void AHomelessPieceDecidesWhetherASettlerTriesAgainAfterAStray()
    {
        var run = Make(null, typeof(HarmlessStrays), typeof(HomelessLog));
        var soldier = (Soldier)run.Settlers.CreateSettler(0, new MapPos(5, 5), run.Good("swordman"), false)!;
        int strays = 0, previous = -1;
        for (int i = 0; i < 400 && soldier.State != SettlerStates.Dying; i++)
        {
            run.Tick();
            if (soldier.LeaveMap.CurrentStep == MovieSteps.Stray && previous != MovieSteps.Stray) strays++;
            previous = soldier.LeaveMap.CurrentStep;
        }
        Assert.Equal(6, strays);
        Assert.Equal(6, run.World.System<HomelessLog>().AfterStray);
        Assert.Equal(5, soldier.LeaveMap.StrayRetries);
        Assert.Equal(3, soldier.HitPoints);
        Assert.Equal(SettlerStates.Dying, soldier.State);
    }

    [Fact]
    public void ASettlerGoingHomeEntersAHomeWithinHexDistanceTwo()
    {
        var run = Make(null, typeof(OneHome));
        var anchor = new MapPos(5, 6);
        run.World.System<OneHome>().Home = new HomeBuilding(new EntityId(77), anchor, EntityId.None);
        var worker = run.Settlers.CreateSettler(0, anchor, run.Good("woodcutter"), false)!;
        int enteredAt = -1;
        for (int i = 0; i < 100 && run.Settlers.Count > 0; i++)
        {
            run.Tick();
            if (worker.State == SettlerStates.Entered && enteredAt < 0) enteredAt = run.World.Tick;
        }
        // tick 3 MoveToHome walks to the cell in front (the street walk to the flag cell fails without streets), 18 ticks;
        // at 21 the building behind accepts it and EnterBuilding walks back in direction 4, 18 ticks; at 39 LeaveMap ends on
        // the anchor (distance 0 < 2): state 2, erased at 40 with the home's OnSettlerEntered (the street net removes the castle's
        // entrance flag on the map's edge row at tick 0: its cell is no territory cell of the owner, S 00665ef0)
        Assert.Equal(39, enteredAt);
        Assert.Equal(new[] { (new EntityId(77), worker.Id) }, run.World.System<OneHome>().Entered);
        var removed = run.Events.Single(e => e.Event is EntityRemoved { Kind.Name: "settler" });
        Assert.Equal(40, removed.Tick);
        Assert.Equal(RemoveReason.Entered, ((EntityRemoved)removed.Event).Reason);
        Assert.Equal(new EntityId(77), ((EntityRemoved)removed.Event).Into);
    }

    /// <summary>
    /// <c>settlers.home</c> (<see cref="ISettlerHomeRule"/>): asked at the original's searches in their order while a mod layers
    /// it, the walk unchanged by a layer that answers as below; a layer that gives an entered settler to no home keeps it from
    /// the home; an answer the homes do not resolve is refused.
    /// </summary>
    [Fact]
    public void TheHomeRuleIsAskedAtEachSearchAndDecidesTheHome()
    {
        var anchor = new MapPos(5, 6);
        var logged = Make(null, typeof(OneHome), typeof(HomeSearchLog));
        logged.World.System<OneHome>().Home = new HomeBuilding(new EntityId(77), anchor, EntityId.None);
        var worker = logged.Settlers.CreateSettler(0, anchor, logged.Good("woodcutter"), false)!;
        logged.Tick(45);
        var log = Assert.IsType<HomeSearchLog>(logged.World.Rules.Slot<ISettlerHomeRule>().Top);
        Assert.Equal(new[] { HomeSearchSite.TowardsHome, HomeSearchSite.FromFront, HomeSearchSite.Arrived, HomeSearchSite.Entered }, log.Sites);
        Assert.Equal(new[] { (new EntityId(77), worker.Id) }, logged.World.System<OneHome>().Entered);
        Assert.Equal(40, logged.Events.Single(e => e.Event is EntityRemoved { Kind.Name: "settler" }).Tick);

        var kept = Make(null, typeof(OneHome), typeof(NoHomeTakesTheEntered));
        kept.World.System<OneHome>().Home = new HomeBuilding(new EntityId(77), anchor, EntityId.None);
        kept.Settlers.CreateSettler(0, anchor, kept.Good("woodcutter"), false);
        kept.Tick(45);
        Assert.Empty(kept.World.System<OneHome>().Entered);
        var removed = (EntityRemoved)kept.Events.Single(e => e.Event is EntityRemoved { Kind.Name: "settler" }).Event;
        Assert.Equal(RemoveReason.Entered, removed.Reason);
        Assert.Equal(EntityId.None, removed.Into);

        var refused = Make(null, typeof(OneHome), typeof(UnknownHome));
        refused.World.System<OneHome>().Home = new HomeBuilding(new EntityId(77), anchor, EntityId.None);
        refused.Settlers.CreateSettler(0, anchor, refused.Good("woodcutter"), false);
        Assert.Throws<InvalidOperationException>(() => refused.Tick(5));
    }

    // ── walking on the map (settlers-jobs.md §3.8) ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ticks between the logic cell changes of a settler's walk: one entry per completed step.
    /// </summary>
    static List<int> StepTicks(Run run, Settler s, int maxTicks, Func<bool> done)
    {
        var ticks = new List<int>();
        var last = s.Movement.FinePos;
        int since = 0;
        for (int i = 0; i < maxTicks && !done(); i++)
        {
            run.Tick();
            since++;
            if (s.Movement.FinePos != last)
            {
                ticks.Add(since);
                since = 0;
                last = s.Movement.FinePos;
            }
        }
        return ticks;
    }

    [Fact]
    public void AnNpcWalksEightFlatCellsIn18_17_17_17_18_17_17_17Ticks()
    {
        var run = Make();
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(1, 4), run.Good("merchant"), false)!;
        run.Tick(); // 1 → 0x29
        npc.SetMoveTargetCell(new MapPos(9, 4));
        long draws = run.World.Random.Draws;
        run.Tick(); // 0x29 starts MoveToPosition (0x12): the free path, progress 0
        Assert.Equal(SettlerStates.ToPackageTargetOrNpcWalk, npc.State);
        // a straight path along the row, stored target first (map-resources.md §3.12)
        Assert.Equal(Enumerable.Range(1, 9).Reverse().Select(x => new Core.Game.Map.Kernels.GridCell(x, 4)), npc.Movement.Rough.Path.Free.Cells);
        Assert.True(run.World.Random.Draws - draws >= 1); // the ends are not neighbours: BuildPathReversed draws
        var ticks = StepTicks(run, npc, 300, () => npc.Cell == new MapPos(9, 4));
        Assert.Equal(new[] { 18, 17, 17, 17, 18, 17, 17, 17 }, ticks);
        run.Tick(); // MoveToPosition finished in the arrival tick already; the NPC is idle again
        Assert.Equal(SettlerStates.NpcIdle, npc.State);
        Assert.Equal(MapPos.None, npc.TargetCell);
    }

    [Theory]
    [InlineData(250, new[] { 22, 22, 21, 22, 21, 22 })]   // slope class 1: factor 0.8
    [InlineData(700, new[] { 29, 29, 29, 28, 29, 29 })]   // class 2: 0.6
    [InlineData(1300, new[] { 44, 43, 43, 43, 43, 43 })]  // class 3: 0.4
    [InlineData(-1300, new[] { 18, 17, 17, 17, 18, 17 })] // downhill: 1.0
    public void UphillCellsFollowTheSlopeFactorDownhillIsFlat(int risePerCell, int[] expected)
    {
        // heights rise by risePerCell per cell toward +x (4 fine units per cell)
        var run = Make(Flat(height: (x, y) => x * risePerCell / 4 + 20000));
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(2, 4), run.Good("merchant"), false)!;
        run.Tick();
        npc.SetMoveTargetCell(new MapPos(8, 4));
        run.Tick(); // the walk starts
        var ticks = StepTicks(run, npc, 600, () => npc.Cell == new MapPos(8, 4));
        Assert.Equal(expected, ticks);
    }

    [Fact]
    public void WaterCellsWalkFlatWhateverTheSlope()
    {
        var map = Flat(height: (x, y) => x * 250 / 4 + 20000);
        for (int x = 0; x < map.Width; x++) map.GridStates[4 * map.Width + x] = 0x4;
        var run = Make(map);
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(2, 4), run.Good("merchant"), false)!;
        run.Tick();
        // the water bit makes the cells unwalkable for A*, so the path is forced through blocked cells only with astarMode:
        // walk with the movement directly
        Assert.True(npc.Movement.MoveToCell(new Core.Game.Map.Kernels.GridCell(4, 4), true));
        var ticks = StepTicks(run, npc, 100, () => !npc.Movement.IsBusy);
        Assert.Equal(new[] { 18, 17 }, ticks);
    }

    [Fact]
    public void FineStepsTake5_4_4AndTheFineModeLatchStaysUntilTheNextWalk()
    {
        var run = Make();
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(4, 4), run.Good("merchant"), false)!;
        run.Tick();
        var start = npc.FinePos;
        npc.SetMoveTargetFinePos(new FinePos(start.X + 3, start.Y));
        run.Tick(); // 0x29 → MoveToFinePosition (0x1a)
        Assert.Equal(SettlerStates.CarrierStepBackOrNpcFineWalk, npc.State);
        var ticks = StepTicks(run, npc, 100, () => !npc.Movement.IsBusy);
        Assert.Equal(new[] { 5, 4, 4 }, ticks);
        Assert.True(npc.Movement.FineMode);
        run.Tick(3);
        Assert.True(npc.Movement.FineMode); // the latch stays after the walk
        Assert.Equal(new FinePos(start.X + 3, start.Y), npc.FinePos);
        // a cell target: not centred, so the NPC re-centres and, through the fall-through of 0x2f, stays (§3.10)
        npc.SetMoveTargetCell(new MapPos(8, 4));
        // 0x29: StopAndIsCellCentered clears the latch; not centred → ReturnToLogicGrid (0x2f), a fine walk back to the
        // centre of the rough mover's cell, which sets fine mode again
        run.Tick();
        Assert.Equal(SettlerStates.NpcReturnToGrid, npc.State);
        Assert.True(npc.Movement.FineMode);
        var back = StepTicks(run, npc, 100, () => !npc.Movement.IsBusy);
        Assert.Equal(new[] { 5, 4, 4 }, back);
        Assert.Equal(SettlerStates.NpcIdle, npc.State);
        Assert.Equal(MapPos.None, npc.TargetCell); // cleared by the fall-through: the NPC never walks to (8, 4)
        run.Tick(40);
        Assert.Equal((new MapPos(4, 4), new FinePos(16, 16)), (npc.Cell, npc.FinePos));
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 5)]
    [InlineData(3, 3)]
    public void AStopDistanceEndsTheWalkThatManyCellsShort(int stop, int endX)
    {
        var run = Make();
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(1, 4), run.Good("merchant"), false)!;
        run.Tick();
        Assert.True(npc.Movement.MoveToCell(new Core.Game.Map.Kernels.GridCell(6, 4), false));
        npc.Movement.StopDistance = stop;
        run.Tick(200);
        Assert.Equal(new MapPos(endX, 4), npc.Cell);
    }

    [Fact]
    public void LeavingTheBuildingWalksInDirectionOneAndStartsTheJobInTheSameTick()
    {
        var run = Make();
        var s = run.Settlers.CreateSettler(0, new MapPos(5, 6), run.Good("merchant"), true)!;
        Assert.Equal(SettlerStates.LeavingBuilding, s.State);
        Assert.True(s.Movement.IsBusy);
        run.Tick(17);
        Assert.Equal(SettlerStates.LeavingBuilding, s.State);
        run.Tick(); // the 18th advance ends the walk; state 0 → 1, and NPC::Update turns 1 into 0x29 in the same tick
        Assert.Equal(SettlerStates.NpcIdle, s.State);
        Assert.Equal(MapGrid.Of(run.Settlers.Walk.Grid.Step(new Core.Game.Map.Kernels.GridCell(5, 6), 1)), s.Cell);
    }

    // ── checksum, determinism, output (settlers-jobs.md §7, §8; sim-boundary.md §5, §6) ─────────────────────────────

    static uint SettlerChecksum(World w)
    {
        var c = new ChecksumWriter();
        w.System<SettlerSystem>().WriteChecksum(c);
        return c.Value;
    }

    [Fact]
    public void TheChecksumLeavesOutTheTimerAndTheMovementButNotTheState()
    {
        var run = Make();
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(1, 4), run.Good("merchant"), false)!;
        run.Tick(2);
        npc.SetMoveTargetCell(new MapPos(9, 4));
        uint before = SettlerChecksum(run.World);
        run.Tick(); // the walk starts: state 0x12
        uint walking = SettlerChecksum(run.World);
        Assert.NotEqual(before, walking);
        uint hash = run.World.ComputeStateHash();
        run.Tick(10); // only the interpolator and the cells change
        Assert.Equal(walking, SettlerChecksum(run.World));
        Assert.NotEqual(hash, run.World.ComputeStateHash());
    }

    [Fact]
    public void TheSameRunTwiceGivesTheSameChecksumsAndEvents()
    {
        static (List<uint> Sums, List<string> Events) Once()
        {
            var run = Make();
            foreach (var (g, x) in new[] { ("woodcutter", 3), ("swordman", 5), ("merchant", 7), ("helper", 8), ("builder", 9), ("scholar", 4) })
                run.Settlers.CreateSettler(0, new MapPos(x, 5), run.Good(g), x % 2 == 0);
            var sums = new List<uint>();
            for (int i = 0; i < 600; i++)
            {
                run.Tick();
                sums.Add(run.World.ComputeStateHash());
                sums.Add(run.World.ComputeStateHash());
            }
            return (sums, run.Events.Select(e => $"{e.Tick} {e.Event}").ToList());
        }
        var a = Once();
        var b = Once();
        Assert.Equal(a.Sums, b.Sums);
        Assert.Equal(a.Events, b.Events);
        Assert.True(a.Sums.Distinct().Count() > 100);
    }

    [Fact]
    public void ASettlerIsAnnouncedViewedAndSampled()
    {
        var run = Make();
        var npc = (Npc)run.Settlers.CreateSettler(0, new MapPos(1, 4), run.Good("merchant"), false)!;
        var added = Assert.Single(run.World.TakeEvents().OfType<EntityAdded>());
        Assert.Equal((npc.Id, EntityKind.Settler, run.Good("merchant"), 0, new MapPos(1, 4), new FinePos(4, 16), AddReason.Spawned),
            (added.Id, added.Kind, added.Type, added.Owner, added.Cell, added.FinePos, added.Reason));
        Assert.True(run.World.TryGet<ISettlerView>(npc.Id, out var view));
        Assert.Equal((SettlerType.Npc, MapPos.None, EntityId.None), (view.SettlerType, view.LookAt, view.Workplace));
        var into = new List<EntityId>();
        run.World.Query(EntityKind.Settler, new GridRect(0, 0, 3, 5), into);
        Assert.Equal(new[] { npc.Id }, into);

        run.Tick();
        npc.SetMoveTargetCell(new MapPos(3, 4));
        run.Tick();
        Assert.Contains(run.Events, e => e.Event is SettlerPathChanged p && p.Id == npc.Id);
        var motion = new List<MotionSample>();
        run.World.CollectMotion(motion);
        var sample = Assert.Single(motion);
        Assert.Equal((new FinePos(4, 16), new FinePos(8, 16), (byte)0, MotionFlags.None), (sample.From, sample.To, sample.Heading, sample.Flags));
        Assert.Equal(0f, sample.Progress); // started this tick; the first advance comes next tick
        run.Tick(40);
        motion.Clear();
        run.World.CollectMotion(motion);
        var still = Assert.Single(motion); // the stop
        Assert.Equal((-1f, new FinePos(12, 16)), (still.Progress, still.To));
        motion.Clear();
        run.Tick();
        run.World.CollectMotion(motion);
        Assert.Empty(motion); // nothing moved or changed
    }
}
