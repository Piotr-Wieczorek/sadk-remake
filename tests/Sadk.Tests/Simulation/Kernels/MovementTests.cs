using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// Paths, stop distances, the fine-mode latch and street legs against settlers-jobs.md §3.8.2..§3.8.5.
/// </summary>
public sealed class MovementTests
{
    /// <summary>
    /// Runs body updates until the movement is idle; returns the number of ticks.
    /// </summary>
    static int RunUntilIdle(TestSettler s, int limit = 10_000)
    {
        int t = 0;
        while (s.Movement.IsBusy && t < limit)
        {
            s.UpdateBody();
            t++;
        }
        Assert.False(s.Movement.IsBusy);
        return t;
    }

    [Fact]
    public void FreePathsAreStoredTargetFirstAndConsumedFromTheBack()
    {
        var w = new KernelWorld(width: 10, height: 3);
        var s = w.Settler(new GridCell(1, 0));
        Assert.True(s.Movement.MoveToCell(new GridCell(6, 0), false));
        var free = s.Movement.Rough.Path.Free;
        // [to .. from], six cells; the index starts at count - 1 (the from end) and was decremented once by the first step
        Assert.Equal(new GridCell(6, 0), free.Cells[0]);
        Assert.Equal(new GridCell(1, 0), free.Cells[^1]);
        Assert.Equal(4, free.Index); // walking toward element 4 = (2,0); four steps follow
        Assert.Equal(new GridCell(2, 0), s.Movement.Rough.RequestedCell);
        Assert.Equal(4, s.Movement.Rough.Path.GetRemainingDistance(w.Grid));
        Assert.Equal(18 + 17 + 17 + 17 + 18, RunUntilIdle(s));
        Assert.Equal(new GridCell(6, 0), s.Movement.Cell);
        Assert.False(free.Valid);
        Assert.Empty(free.Cells);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AStopDistanceOfNEndsNCellsShort(int n)
    {
        var w = new KernelWorld(width: 10, height: 3);
        var s = w.Settler(new GridCell(1, 0));
        Assert.True(s.Movement.MoveToCell(new GridCell(6, 0), false));
        s.Movement.SetStopDistance(n);
        int ticks = RunUntilIdle(s);
        Assert.Equal(new GridCell(6 - n, 0), s.Movement.Cell);
        // the walk stops in the tick in which the step toward element n - 1 would begin: when the step to element n completes
        int[] perCell = { 18, 17, 17, 17, 18 };
        Assert.Equal(perCell.Take(5 - n).Sum(), ticks);
        Assert.False(s.Movement.Interpolator.IsMoving);
        Assert.False(s.Movement.Rough.Path.Free.Valid);
    }

    [Fact]
    public void ANeighbourWalkWithStopDistanceOneDoesNotMove()
    {
        var w = new KernelWorld(width: 6, height: 3);
        var s = w.Settler(new GridCell(2, 1));
        var start = s.Movement.Cell;
        Assert.True(s.Movement.MoveToCell(w.Grid.Step(start, 0), false));
        s.Movement.SetStopDistance(1);
        // it advances once, the stop test (remaining 0 < 1) stops it on its start cell
        s.UpdateBody();
        Assert.False(s.Movement.IsBusy);
        Assert.Equal(start, s.Movement.Cell);
        Assert.Equal(w.Grid.CenterOf(start), s.Movement.FinePos);
    }

    [Fact]
    public void WalkStartsResetTheActionTimerAndZeroTheCarry()
    {
        var w = new KernelWorld(width: 10, height: 3);
        var s = w.Settler(new GridCell(1, 0));
        s.Timer.Start(ActionKinds.Work, 55f);
        Assert.True(s.Movement.MoveToCell(new GridCell(3, 0), false));
        Assert.Equal((0, 0f, 55f), (s.Timer.Kind, s.Timer.Remaining, s.Timer.Total));
        Assert.Equal(35, RunUntilIdle(s));
        // a second walk starts at 0 again: 18 for its first cell, not 17
        s.Timer.Start(ActionKinds.Work, 5f);
        Assert.True(s.Movement.MoveToCell(new GridCell(5, 0), false));
        Assert.Equal(0, s.Timer.Kind);
        Assert.Equal(35, RunUntilIdle(s));
        // a walk that cannot start resets the timer too
        w.Terrain.Blocked.UnionWith(Enumerable.Range(0, 10).SelectMany(x => new[] { new GridCell(x, 1), new GridCell(x, 2) }));
        w.Terrain.Blocked.Add(new GridCell(7, 0));
        s.Timer.Start(ActionKinds.Work, 5f);
        Assert.False(s.Movement.MoveToCell(new GridCell(9, 0), false));
        Assert.Equal(0, s.Timer.Kind);
        // already on the cell: true, nothing started, the timer kept (StartRoughMove is not reached)
        s.Timer.Start(ActionKinds.Work, 5f);
        Assert.True(s.Movement.MoveToCell(s.Movement.Cell, false));
        Assert.Equal(ActionKinds.Work, s.Timer.Kind);
    }

    [Fact]
    public void AstarModeLastsForOneWalk()
    {
        var w = new KernelWorld(width: 8, height: 7);
        for (int y = 0; y < 7; y++) w.Terrain.Blocked.Add(new GridCell(4, y));
        var s = w.Settler(new GridCell(2, 3));
        Assert.True(s.Movement.MoveToCell(new GridCell(6, 3), true));
        Assert.True(s.Movement.Rough.Path.Free.AstarMode);
        RunUntilIdle(s);
        Assert.Equal(new GridCell(6, 3), s.Movement.Cell);
        // cleared by the free path's reset at the end of the walk: the way back through the wall is refused
        Assert.False(s.Movement.Rough.Path.Free.AstarMode);
        Assert.False(s.Movement.MoveToCell(new GridCell(2, 3), false));
        // a byte written by a movie before a walk that passes false is used (ReturnToWorkingPlace, WaitForShip)
        s.Movement.Rough.Path.Free.AstarMode = true;
        Assert.True(s.Movement.MoveToCell(new GridCell(2, 3), false));
    }

    [Fact]
    public void TheFineModeLatchStaysUntilTheNextWalkStart()
    {
        var w = new KernelWorld(width: 8, height: 4);
        var s = w.Settler(new GridCell(2, 2));
        var m = s.Movement;
        Assert.False(m.FineMode);
        Assert.True(m.MoveToFinePos(new FinePoint(11, 9)));
        Assert.True(m.FineMode);
        RunUntilIdle(s);
        Assert.Equal(new FinePoint(11, 9), m.FinePos);
        // the walk ended, fine mode stays set; the cell is derived from the fine position
        Assert.True(m.FineMode);
        Assert.Equal(w.Grid.CellOf(new FinePoint(11, 9)), m.Cell);
        // a fine walk to where the walker stands leaves fine mode and starts nothing
        Assert.True(m.MoveToFinePos(new FinePoint(11, 9)));
        Assert.False(m.FineMode);
        Assert.False(m.IsBusy);
        // a cell walk clears it as well
        Assert.True(m.MoveToFinePos(new FinePoint(13, 9)));
        RunUntilIdle(s);
        Assert.True(m.FineMode);
        Assert.True(m.MoveToCell(new GridCell(5, 2), false));
        Assert.False(m.FineMode);
    }

    [Fact]
    public void FinePathsAreStraightLinesWithoutAnObstacleTest()
    {
        var w = new KernelWorld(width: 8, height: 4);
        // a fine walk crosses blocked cells: no obstacle test
        for (int x = 0; x < 8; x++) w.Terrain.Blocked.Add(new GridCell(x, 1));
        var s = w.Settler(new GridCell(1, 0));
        var from = s.Movement.FinePos;
        var to = new FinePoint(4, 8);
        Assert.True(s.Movement.MoveToFinePos(to));
        var path = s.Movement.Fine.Path.Cells;
        Assert.Equal(to, path[0]);
        Assert.Equal(from, path[^1]);
        for (int i = 1; i < path.Count; i++)
        {
            Assert.Equal(1, w.Grid.Distance(path[i - 1], path[i]));
            // built from the target, each step in GetHexDirectionTo(pos, from)
            Assert.Equal(w.Grid.Step(path[i - 1], w.Grid.DirectionTo(path[i - 1], from)), path[i]);
        }
        RunUntilIdle(s);
        Assert.Equal(to, s.Movement.FinePos);
        // a target outside the fine grid fails; fine mode is set by the attempt and stays
        Assert.False(s.Movement.MoveToFinePos(new FinePoint(-1, 0)));
        Assert.True(s.Movement.FineMode);
    }

    [Fact]
    public void AFineStopDistanceComparesTheFinePathIndex()
    {
        var w = new KernelWorld(width: 8, height: 4);
        var s = w.Settler(new GridCell(0, 0));
        Assert.True(s.Movement.MoveToFinePos(new FinePoint(8, 0)));
        s.Movement.SetStopDistance(2);
        RunUntilIdle(s);
        Assert.Equal(new FinePoint(6, 0), s.Movement.FinePos);
    }

    static (KernelWorld World, TestStreetLine Net, GridCell[] Line) StreetWorld(int[] flags, int length)
    {
        var w = new KernelWorld(width: length + 2, height: 3);
        var line = Enumerable.Range(0, length).Select(x => new GridCell(x + 1, 0)).ToArray();
        return (w, new TestStreetLine(line, flags.ToHashSet()), line);
    }

    static List<int> StreetCellTicks(TestSettler s)
    {
        var ticks = new List<int>();
        var prev = s.Movement.Cell;
        int last = 0;
        for (int t = 1; t < 10_000 && s.Movement.IsBusy; t++)
        {
            s.UpdateBody();
            if (s.Movement.Cell == prev) continue;
            ticks.Add(t - last);
            last = t;
            prev = s.Movement.Cell;
        }
        return ticks;
    }

    [Fact]
    public void AStreetCarrierWalksItsStreetIn18Plus17AndAFlagToFlagLegIn18Plus17Plus17Plus17()
    {
        // A - m1 - m2 - m3 - B, flags at A and B, the carrier waits on the middle cell m2
        var (w, net, line) = StreetWorld(new[] { 0, 4 }, 5);
        var s = w.Settler(line[2]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[0]));
        Assert.Equal(line[0], s.Movement.NextFlag); // kind 1: from a street cell to the flag
        Assert.Equal(new[] { 18, 17 }, StreetCellTicks(s));
        Assert.Equal(line[0], s.Movement.Cell);
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        Assert.Equal(new[] { 18, 17, 17, 17 }, StreetCellTicks(s));
        Assert.Equal(line[4], s.Movement.Cell);
        Assert.Equal(new[] { (line[2], line[0]), (line[0], line[4]) }, net.Legs);
        Assert.Equal(0, w.Random.Draws);
    }

    [Fact]
    public void EveryStreetLegRestartsTheCarry()
    {
        // A - m - C - m' - B: the walk A → B is two legs, each starting at 0 (18 for its first cell)
        var (w, net, line) = StreetWorld(new[] { 0, 2, 4 }, 5);
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        Assert.Equal(new[] { 18, 17, 18, 17 }, StreetCellTicks(s));
        Assert.Equal(new[] { (line[0], line[2]), (line[2], line[4]) }, net.Legs);
        // the next leg starts in the tick the first one ends: no tick is lost between legs
    }

    /// <summary>
    /// <c>StreetPath+0x48</c> is only ever written 0 (<c>StreetPath::ctor</c> S 00774950, <c>ReplanFromCurrentCell</c>
    /// S 007746a0 at 00774764; <c>ComputeRoute</c> S 007741e0 does not touch it), so <c>Rough::UpdateStep</c> S 00773cd0 returns
    /// false for every street step (00773d37), the replan at the middle flag included.
    /// </summary>
    [Fact]
    public void AStreetStepNeverReportsANewPathNotEvenAtAReplan()
    {
        var (w, net, line) = StreetWorld(new[] { 0, 2, 4 }, 5);
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        for (int t = 0; t < 10_000 && s.Movement.IsBusy; t++)
        {
            s.UpdateBody();
            Assert.False(s.Movement.Rough.Path.Street.ReplanPending);
        }
        Assert.Equal(line[4], s.Movement.Cell);
        Assert.Equal(new[] { (line[0], line[2]), (line[2], line[4]) }, net.Legs);
    }

    [Fact]
    public void AStreetWalkToTheCellItStandsOnIsTrueAndClearsTheRoute()
    {
        var (w, net, line) = StreetWorld(new[] { 0, 4 }, 5);
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[0]));
        Assert.True(s.Movement.RouteTarget.IsNone);
        Assert.Equal(PathMode.None, s.Movement.Rough.Path.Mode);
        Assert.False(s.Movement.IsBusy);
        // with a street stop distance on the last leg the base stop distance follows it and the walk ends short
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        s.Movement.SetStopDistance(1);
        Assert.Equal(1, s.Movement.StopDistance);
        StreetCellTicks(s);
        Assert.Equal(line[3], s.Movement.Cell);
        Assert.True(s.Movement.IsAtStopDistance());
    }

    [Fact]
    public void CancelRouteFinishesTheLegAndStartsNoOther()
    {
        var (w, net, line) = StreetWorld(new[] { 0, 2, 4 }, 5);
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        s.UpdateBody();
        s.Movement.CancelRoute();
        Assert.True(s.Movement.Rough.Path.Street.NoReplanAtFlags);
        StreetCellTicks(s);
        Assert.Equal(line[2], s.Movement.Cell); // stopped on the next flag of the owner
        Assert.False(s.Movement.RouteEndRequested); // cleared once the route ended
        Assert.Single(net.Legs);
    }

    [Fact]
    public void ATornUpStreetStopsTheWalkerOnTheFirstCellWithoutTheBit()
    {
        var (w, _, line) = StreetWorld(new[] { 0, 4 }, 5);
        var torn = new HashSet<GridCell> { line[3] };
        var net = new TornStreet(line, torn);
        var s = w.Settler(line[0]);
        s.Movement.Streets = net;
        Assert.True(s.Movement.StartStreetMoveTo(line[4]));
        StreetCellTicks(s);
        // CanAdvance reads the cell just reached (StreetPath::CanAdvance S 007747b0)
        Assert.Equal(line[3], s.Movement.Cell);
    }

    sealed class TornStreet(IReadOnlyList<GridCell> line, ISet<GridCell> torn) : IStreetNetwork
    {
        readonly TestStreetLine inner = new(line, new HashSet<int> { 0, line.Count - 1 });
        public StreetRoutePlan Plan(GridCell from, GridCell to, long currentStreet) => inner.Plan(from, to, currentStreet);
        public bool ComputeLeg(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells) => inner.ComputeLeg(from, waypoint, currentStreet, cells);
        public bool HasStreetBit(GridCell c) => inner.HasStreetBit(c) && !torn.Contains(c);
        public bool HasOwnFlag(GridCell c) => inner.HasOwnFlag(c);
    }
}
