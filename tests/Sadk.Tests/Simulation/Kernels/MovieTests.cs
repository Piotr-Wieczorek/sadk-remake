using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The movie framework and the job movies' timing against settlers-jobs.md §2.10, §3.5.5, §3.7 and §4.
/// </summary>
public sealed class MovieTests
{
    static readonly HandlingTimes Shipped = new(3.3f, 3.3f); // cfg_setPickupTime / cfg_setDropTime in config.lua

    /// <summary>
    /// A movie that records the ticks of its updates and what it sees then.
    /// </summary>
    sealed class Probe(SettlerCore owner, Func<int> now) : Movie(owner)
    {
        public readonly List<(int Tick, float TimerRemaining, float Progress)> Updates = new();

        public override bool Start()
        {
            Owner.Timer.Start(ActionKinds.Work, 2f);
            return true;
        }

        public override bool Update()
        {
            Updates.Add((now(), Owner.Timer.Remaining, Owner.Movement.Interpolator.Progress));
            return Owner.Timer.RanOut;
        }
    }

    [Fact]
    public void AMovieStartedInTickNIsFirstUpdatedInNPlus1AfterItsTimerAndWalkAdvanced()
    {
        var w = new KernelWorld(width: 8, height: 3);
        var s = w.Settler(new GridCell(1, 0));
        int tick = 0;
        var probe = new Probe(s, () => tick);
        Movie? running = null;
        s.ClassUpdate = t =>
        {
            if (t == 5)
            {
                // the class state machine starts the movie and returns: no update in the start tick
                probe.Start();
                s.Movement.MoveToCell(new GridCell(3, 0), false);
                s.Timer.Start(ActionKinds.Work, 2f); // MoveToCell reset it
                running = probe;
                return;
            }
            running?.Update();
        };
        for (tick = 1; tick <= 8; tick++) s.Update(tick);
        Assert.Equal(new[] { 6, 7, 8 }, probe.Updates.Select(u => u.Tick).ToArray());
        // in tick 6 the timer (started with 2 in tick 5) has ticked once and the walk has advanced once
        Assert.Equal(1f, probe.Updates[0].TimerRemaining);
        Assert.Equal(StepRate.Cell(1, 1f, KernelWorld.ShippedSpeed), probe.Updates[0].Progress);
        // the timer runs out in tick 7, and the movie sees that in tick 7
        Assert.Equal(0f, probe.Updates[1].TimerRemaining);
    }

    [Fact]
    public void APackageStartsASubMovieAndUpdatesItFromTheNextTick()
    {
        var w = new KernelWorld(width: 8, height: 3);
        var s = w.Settler(new GridCell(1, 0));
        int tick = 0;
        var inner = new Probe(s, () => tick);
        var package = new OneStepPackage(s, inner);
        Assert.True(package.Start());
        Assert.Equal(42, package.CurrentStep);
        Assert.Empty(inner.Updates); // Start does not update
        s.ClassUpdate = _ => package.Update();
        for (tick = 1; tick <= 2; tick++) s.Update(tick);
        Assert.Equal(new[] { 1, 2 }, inner.Updates.Select(u => u.Tick).ToArray());
    }

    sealed class OneStepPackage(SettlerCore owner, Movie sub) : MoviePackage(owner)
    {
        public override bool Start() => StartStep(sub, 42);
        public override bool Update() => sub.Update();
    }

    /// <summary>
    /// The village, flag and transport side of one workshop with its flag, logging every call with its tick.
    /// </summary>
    sealed class WorkshopWorld(GridCell anchor, GridCell flagCell, float production, int rest, Func<int> now)
        : ICarryWorld, IBuildingWorld, IWorkplaceWorld
    {
        public const long Building = 100, Flag = 200;
        public readonly List<(int Tick, string What)> Log = new();
        public bool Holding;
        public int Wares;

        void Note(string what) => Log.Add((now(), what));

        public long OwnFlagAt(SettlerCore settler, GridCell cell) => cell == flagCell ? Flag : -1;
        public bool HoldsPackage(SettlerCore settler) => Holding;

        public void CreateCarriedPackage(SettlerCore settler, int good)
        {
            Holding = true;
            Note($"package {good} created");
        }

        public void PickupPackageFromFlag(SettlerCore settler) => Note("taken from flag");
        public void BeginDropAtFlag(SettlerCore settler) => Note("drop begins");

        public void PutDownCarriedPackage(SettlerCore settler)
        {
            Holding = false;
            Note("handed over");
        }

        public bool TryPlacePackageOnFlag(SettlerCore settler, long flag)
        {
            Note("flag test");
            return flag == Flag;
        }

        public void OnPutDownFinished(SettlerCore settler) => Note("put down finished");
        public long BuildingAt(GridCell cell) => cell == anchor ? Building : -1;
        public int EntranceDirection(long building) => -1;
        public void OnEnteredBuilding(SettlerCore settler, long building) => Note($"entered {building}");
        public bool DepotHasAnyWare(SettlerCore worker) => Wares > 0;

        public int ChooseProductGood(SettlerCore worker)
        {
            if (Wares <= 0) return 7;
            Wares--;
            return 8;
        }

        public long WorkplaceFlag(SettlerCore worker) => Flag;
        public void StartProductionCycle(SettlerCore worker) => Note("production starts");
        public float ProductionDuration(SettlerCore worker) => production;
        public void OnProductionFinished(SettlerCore worker) => Note("production finished");
        public int RestTicks(SettlerCore worker) => rest;
    }

    [Theory]
    [InlineData(55, 55)]
    [InlineData(40, 222)]
    public void OneWorkshopCycleIsPPlus54PlusR(int p, int r)
    {
        // a mode-6 worker on the entrance (= anchor, no door offset) of a workshop whose flag is free, flat ground
        var w = new KernelWorld(width: 8, height: 6);
        var anchor = new GridCell(3, 3);
        var flagCell = w.Objects.AddBuildingWithFlag(w.Grid, anchor, WorkshopWorld.Building, WorkshopWorld.Flag);
        var s = w.Settler(anchor);
        int tick = 0;
        var world = new WorkshopWorld(anchor, flagCell, p, r, () => tick);
        var produce = new ProduceGood(s, world);
        var bringOut = new BringGoodOut(s, world, world, world, Shipped, new LeaveBuilding(s, world));
        var restMovie = new Rest(s, world);
        int state = 0;
        var steps = new List<(int Tick, int Step)>();
        // Worker::Update for the states of this cycle (§3.5.2): 0x1d ProduceGood → 0x35 BringGoodOut → 0x23 Rest →
        // ChooseNextWork → 0x1d; SetStateAndStartMovie writes the state, then starts the movie, and the class returns
        s.ClassUpdate = t =>
        {
            switch (state)
            {
                case 0x1d:
                    if (produce.Update())
                    {
                        state = 0x35;
                        bringOut.Start();
                    }
                    break;
                case 0x35:
                    if (bringOut.Update())
                    {
                        state = 0x23; // RestOrIdleOutside: not idle long enough → Rest
                        restMovie.Start();
                    }
                    break;
                case 0x23:
                    if (restMovie.Update())
                    {
                        state = 0x1d; // ChooseNextWork: no ware in the depot, production can start
                        produce.Start();
                    }
                    break;
            }
            if (state == 0x35 && (steps.Count == 0 || steps[^1].Step != bringOut.CurrentStep)) steps.Add((t, bringOut.CurrentStep));
        };
        state = 0x1d;
        produce.Start(); // t0 = 0
        for (tick = 1; tick <= p + 54 + r; tick++) s.Update(tick);

        int t0 = 0;
        Assert.Equal(new (int, string)[]
        {
            (t0, "production starts"),
            (t0 + p, "production finished"),
            (t0 + p + 4, "package 7 created"),
            (t0 + p + 9, "flag test"),
            (t0 + p + 28, "flag test"),
            (t0 + p + 28, "drop begins"),
            (t0 + p + 32, "handed over"),
            (t0 + p + 36, "put down finished"),
            (t0 + p + 54, $"entered {WorkshopWorld.Building}"),
            (t0 + p + 54 + r, "production starts"),
        }, world.Log);
        // the steps of BringGoodOut: pick up (0x12) at +0, wait for the flag (0x10) at +8, leave (8) at +9, put down
        // (0x11) at +27, enter (3) at +36; it finishes at +54
        Assert.Equal(new[] { (p, 0x12), (p + 8, 0x10), (p + 9, 8), (p + 27, 0x11), (p + 36, 3) }, steps);
        Assert.Equal(anchor, s.Movement.Cell);
        Assert.Equal(0, w.Random.Draws); // both walks are building-to-own-flag steps
        Assert.Equal(0x1d, state);
    }

    [Fact]
    public void BringGoodOutStartsItselfAgainInsideWhileTheDepotHoldsWares()
    {
        var w = new KernelWorld(width: 8, height: 6);
        var anchor = new GridCell(3, 3);
        var flagCell = w.Objects.AddBuildingWithFlag(w.Grid, anchor, WorkshopWorld.Building, WorkshopWorld.Flag);
        var s = w.Settler(anchor);
        int tick = 0;
        var world = new WorkshopWorld(anchor, flagCell, 10, 10, () => tick) { Wares = 2 };
        var bringOut = new BringGoodOut(s, world, world, world, Shipped, new LeaveBuilding(s, world));
        int finishedAt = -1;
        s.ClassUpdate = t =>
        {
            if (finishedAt < 0 && bringOut.Update()) finishedAt = t;
        };
        Assert.True(bringOut.Start()); // takes the first ware (good 8)
        for (tick = 1; tick <= 120; tick++) s.Update(tick);
        // back inside at 54 with one ware left: the movie starts itself again in that update (a new PickupProduct, its
        // timer started), so the second round runs 54..108 and the movie finishes when the depot is empty
        Assert.Equal(new (int, string)[] { (4, "package 8 created"), (58, "package 8 created") },
            world.Log.Where(e => e.What.StartsWith("package")).ToArray());
        Assert.Equal(new (int, string)[] { (54, "entered 100"), (108, "entered 100") },
            world.Log.Where(e => e.What.StartsWith("entered")).ToArray());
        Assert.Equal(108, finishedAt);
    }

    /// <summary>
    /// The transport side of one street carrier: a package lies on flag A and goes to flag B.
    /// </summary>
    sealed class CarrierWorld(GridCell flagA, GridCell flagB, Func<int> now) : ICarryWorld
    {
        public readonly List<(int Tick, string What)> Log = new();
        public bool Linked = true; // WaitForPackage linked the chosen package (Settler +0x30 valid)

        public long OwnFlagAt(SettlerCore settler, GridCell cell) => cell == flagA ? 1 : cell == flagB ? 2 : -1;
        public bool HoldsPackage(SettlerCore settler) => Linked;
        public void CreateCarriedPackage(SettlerCore settler, int good) => Log.Add((now(), "created"));
        public void PickupPackageFromFlag(SettlerCore settler) => Log.Add((now(), "taken from flag"));
        public void BeginDropAtFlag(SettlerCore settler) => Log.Add((now(), "drop begins"));

        public void PutDownCarriedPackage(SettlerCore settler)
        {
            Linked = false;
            Log.Add((now(), "handed over"));
        }

        public bool TryPlacePackageOnFlag(SettlerCore settler, long flag) => true;
        public void OnPutDownFinished(SettlerCore settler) => Log.Add((now(), "put down finished"));
    }

    [Fact]
    public void AStreetCarrierFetchesAndDeliversOnAStraightStreet()
    {
        // A - m1 - m2 - m3 - B; the carrier waits on m2 (Street +0x28); the package lies on A and goes to B
        var w = new KernelWorld(width: 8, height: 3);
        var line = Enumerable.Range(1, 5).Select(x => new GridCell(x, 0)).ToArray();
        var net = new TestStreetLine(line, new HashSet<int> { 0, 4 });
        var s = w.Settler(line[2]);
        s.Movement.Streets = net;
        int tick = 0;
        var world = new CarrierWorld(line[0], line[4], () => tick);
        var toFlag = new MoveToStreetPosition(s, () => line[2]);
        var pickup = new Pickup(s, world, Shipped);
        var toTarget = new MoveToStreetPosition(s, () => line[2]);
        var putDown = new PutDownPackage(s, world, Shipped);
        var events = new List<(int, int)>();
        int state = 0x17;
        // the street carrier's states (§3.6.2): 0x17 MoveToStreetPosition(pkg.flag) → 0x18 Pickup → 0x12 the walk to the
        // package's next waypoint → 0x19 PutDownPackage → 0x16 WaitForPackage
        s.ClassUpdate = t =>
        {
            switch (state)
            {
                case 0x17 when toFlag.Update():
                    state = 0x18;
                    pickup.Start();
                    events.Add((t, state));
                    break;
                case 0x18 when pickup.Update():
                    state = 0x12;
                    toTarget.Start(line[4]);
                    events.Add((t, state));
                    break;
                case 0x12 when toTarget.Update():
                    state = 0x19;
                    putDown.Start();
                    events.Add((t, state));
                    break;
                case 0x19 when putDown.Update():
                    state = 0x16;
                    events.Add((t, state));
                    break;
            }
        };
        Assert.True(toFlag.Start(line[0]));
        for (tick = 1; tick <= 130; tick++) s.Update(tick);
        // walk to A: 18 + 17; pick-up 4 + 4; walk to B: 18 + 17 + 17 + 17; put down: the flag test, then Drop 4 + 4
        Assert.Equal(new[] { (35, 0x18), (43, 0x12), (112, 0x19), (121, 0x16) }, events);
        Assert.Equal(new (int, string)[]
        {
            (39, "taken from flag"),
            (113, "drop begins"),
            (117, "handed over"),
            (121, "put down finished"),
        }, world.Log);
        Assert.Equal(line[4], s.Movement.Cell);
    }

    [Fact]
    public void LeaveBuildingStepsSidewaysWhenTheFlagIsBesideTheFrontCell()
    {
        var w = new KernelWorld(width: 8, height: 6);
        var start = new GridCell(3, 3);
        var front = w.Grid.Step(start, 1);
        var flagCell = w.Grid.Step(front, 0); // the flag stands east of the front cell
        var s = w.Settler(start);
        int tick = 0;
        var world = new WorkshopWorld(start, flagCell, 1, 1, () => tick);
        var leave = new LeaveBuilding(s, world);
        Assert.True(leave.Start());
        Assert.Equal(MovieSteps.LeaveSideways, leave.CurrentStep);
        int finishedAt = -1;
        s.ClassUpdate = t =>
        {
            if (finishedAt < 0 && leave.Update()) finishedAt = t;
        };
        for (tick = 1; tick <= 40; tick++) s.Update(tick);
        // one step east (18), then one in direction 1 started in the same update (18 more)
        Assert.Equal(36, finishedAt);
        Assert.Equal(flagCell, s.Movement.Cell);
        Assert.Equal(MovieSteps.LeaveStraight, leave.CurrentStep);
    }

    [Fact]
    public void LeaveBuildingFromTheIdlePositionRunsTheIntegrationsMovie()
    {
        var w = new KernelWorld(width: 8, height: 6);
        var s = w.Settler(new GridCell(3, 3));
        int tick = 0;
        var world = new WorkshopWorld(new GridCell(3, 3), w.Grid.Step(new GridCell(3, 3), 1), 1, 1, () => tick);
        var fromIdle = new Probe(s, () => tick);
        var leave = new LeaveBuilding(s, world, fromIdle, () => true);
        Assert.True(leave.Start());
        Assert.Equal(MovieSteps.LeaveFromIdleSpot, leave.CurrentStep);
        Assert.Equal(ActionKinds.Work, s.Timer.Kind); // the probe's start ran
        leave.Update();
        Assert.Single(fromIdle.Updates);
    }

    [Fact]
    public void EnterBuildingWalksThroughTheDoorOffsetAndNotifies()
    {
        var w = new KernelWorld(width: 8, height: 6);
        var flag = new GridCell(4, 2);
        var e = w.Grid.Step(flag, 4);
        var s = w.Settler(flag);
        int tick = 0;
        var buildings = new DoorBuilding(e, 4, () => tick);
        var enter = new EnterBuilding(s, buildings);
        Assert.True(enter.Start());
        int finishedAt = -1;
        s.ClassUpdate = t =>
        {
            if (finishedAt < 0 && enter.Update()) finishedAt = t;
        };
        for (tick = 1; tick <= 40; tick++) s.Update(tick);
        Assert.Equal(36, finishedAt);
        Assert.Equal(w.Grid.Step(e, 4), s.Movement.Cell);
        Assert.Equal(new[] { (36, 77L) }, buildings.Entered);
        // a settler standing on a building cannot start
        Assert.False(new EnterBuilding(w.Settler(e, 2), buildings).Start());
    }

    sealed class DoorBuilding(GridCell at, int door, Func<int> now) : IBuildingWorld
    {
        public readonly List<(int, long)> Entered = new();
        public long BuildingAt(GridCell cell) => cell == at ? 77 : -1;
        public int EntranceDirection(long building) => door;
        public void OnEnteredBuilding(SettlerCore settler, long building) => Entered.Add((now(), building));
    }

    [Fact]
    public void AWorkerOrderedOutWalksTheStreetLegsAndEntersItsWorkplace()
    {
        // HQ flag A - m - C - m - B workplace flag on row 2; the workplace stands on the cell one step in direction 4 of B
        var w = new KernelWorld(width: 8, height: 6);
        var line = Enumerable.Range(1, 5).Select(x => new GridCell(x, 2)).ToArray();
        var net = new TestStreetLine(line, new HashSet<int> { 0, 2, 4 });
        var workplace = w.Grid.Step(line[4], 4);
        Assert.Equal(line[4], w.Objects.AddBuildingWithFlag(w.Grid, workplace, 300, 400));
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        int tick = 0;
        var buildings = new DoorBuilding(workplace, -1, () => tick);
        var go = new GoToWorkingPlace(s, new MoveToStreetPosition(s, () => line[4]), new EnterBuilding(s, buildings));
        Assert.True(go.Start());
        int finishedAt = -1, enterStartedAt = -1;
        s.ClassUpdate = t =>
        {
            if (finishedAt >= 0) return;
            if (go.Update()) finishedAt = t;
            if (enterStartedAt < 0 && go.CurrentStep == MovieSteps.EnterBuilding) enterStartedAt = t;
        };
        for (tick = 1; tick <= 100; tick++) s.Update(tick);
        // two legs of 18 + 17 (the carry restarts at the flag C), then the building-to-flag step into the workplace
        Assert.Equal(70, enterStartedAt);
        Assert.Equal(88, finishedAt);
        Assert.Equal(new[] { (88, 77L) }, buildings.Entered); // DoorBuilding's id for the workplace cell
        Assert.Equal(workplace, s.Movement.Cell);
        Assert.Equal(0, w.Random.Draws);
    }

    [Fact]
    public void RestDecrementsFirst()
    {
        var w = new KernelWorld(width: 4, height: 3);
        var s = w.Settler(new GridCell(1, 1));
        int tick = 0;
        var world = new WorkshopWorld(new GridCell(1, 1), new GridCell(1, 0), 1, 3, () => tick);
        var rest = new Rest(s, world);
        // a fresh Rest (counter 0, as Workers::SpawnWorker leaves it in state 0x23) finishes at its first update
        Assert.True(rest.Update());
        rest.Start();
        Assert.Equal(new[] { false, false, true }, new[] { rest.Update(), rest.Update(), rest.Update() });
    }

    [Fact]
    public void ThePhaseSchedulesUseTheIdsLowDword()
    {
        Assert.True(PhaseSchedule.IsDue(17, 3, 20));
        Assert.False(PhaseSchedule.IsDue(18, 3, 20));
        // unsigned wrap-around as in the original's 32-bit addition
        Assert.True(PhaseSchedule.IsDue(1, uint.MaxValue, 10));
        var w = new KernelWorld(width: 4, height: 3);
        Assert.Equal(0x89ABCDEFu, w.Settler(new GridCell(1, 1), id: 0x0123_4567_89AB_CDEF).IdLo);
    }
}
