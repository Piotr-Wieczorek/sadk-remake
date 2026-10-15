using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The action timer and the movement's float32 timing against settlers-jobs.md §2.5 and §3.8.1.
/// </summary>
public sealed class StepTimingTests
{
    [Fact]
    public void ADurationOf3Point3LastsFourTicks()
    {
        var t = new ActionTimer();
        t.Start(ActionKinds.HandlingFirstHalf, 3.3f);
        var kinds = new List<int>();
        var remaining = new List<float>();
        for (int i = 0; i < 4; i++)
        {
            t.Tick();
            kinds.Add(t.Kind);
            remaining.Add(t.Remaining);
        }
        // the kind is visible for 3 ticks (2.3, 1.3, 0.3 in float32) and the timer runs out in the 4th
        Assert.Equal(new[] { 2, 2, 2, 0 }, kinds);
        float r = 3.3f;
        var expected = new List<float>();
        for (int i = 0; i < 3; i++)
        {
            r -= 1f;
            expected.Add(r);
        }
        expected.Add(0f);
        Assert.Equal(expected, remaining);
        Assert.Equal(0.3f, remaining[2], 5);
        Assert.True(t.RanOut);
        Assert.Equal(3.3f, t.Total);
        // Reset keeps the total; a stopped timer does not tick
        t.Start(ActionKinds.Work, 55f);
        t.Reset();
        Assert.Equal((0, 0f, 55f), (t.Kind, t.Remaining, t.Total));
        t.Tick();
        Assert.Equal(0f, t.Remaining);
    }

    [Fact]
    public void TheShippedSpeedGivesTheOriginalsFloat32Rates()
    {
        // 1/(1/(1.0*0.058f)) is not 0.058f in single precision
        Assert.Equal(0.057999995f, StepRate.Cell(1, 1.0f, 0.058f));
        Assert.NotEqual(0.058f, StepRate.Cell(1, 1.0f, 0.058f));
        Assert.Equal(0.23199998f, StepRate.Fine(1, 1.0f, 0.058f));
        Assert.Equal(0.046400003f, StepRate.Cell(1, SlopeRules.SpeedFactor(1), 0.058f));
        Assert.Equal(0.0348f, StepRate.Cell(1, SlopeRules.SpeedFactor(2), 0.058f));
        Assert.Equal(0.023200002f, StepRate.Cell(1, SlopeRules.SpeedFactor(3), 0.058f));
        Assert.Equal(0.023200002f, StepRate.Cell(1, SlopeRules.SpeedFactor(4), 0.058f));
    }

    [Fact]
    public void SlopeClassesAndFactors()
    {
        Assert.Equal(new[] { 4, 3, 2, 1, 0, 0, 0, -1, -2, -3, -4 },
            new[] { 2401, 2400, 1200, 600, 200, 0, -200, -201, -601, -1201, -2401 }.Select(SlopeRules.SlopeClass).ToArray());
        // uphill only: classes 1, 2, 3/4 slow the walker; flat and downhill do not
        Assert.Equal(new[] { 1.0f, 1.0f, 0.8f, 0.6f, 0.4f, 0.4f }, new[] { -3, 0, 1, 2, 3, 4 }.Select(SlopeRules.SpeedFactor).ToArray());
    }

    static List<int> InterpolatorTicks(float rate, int steps)
    {
        // a walk: Zero at the start, then per step BeginStep (progress = carry) and advances until progress > 1
        var i = new Interpolator();
        i.Zero();
        var ticks = new List<int>();
        for (int s = 0; s < steps; s++)
        {
            i.SyncValue();
            i.StepRate = rate;
            int n = 0;
            do
            {
                i.Advance();
                n++;
            }
            while (!i.StepComplete);
            ticks.Add(n);
        }
        return ticks;
    }

    [Theory]
    [InlineData(1.0f, new[] { 18, 17, 17, 17, 18, 17, 17, 17, 18 })]
    [InlineData(0.8f, new[] { 22, 22, 21, 22, 21, 22, 21, 22 })]
    [InlineData(0.6f, new[] { 29, 29, 29, 28, 29, 29, 29, 28 })]
    [InlineData(0.4f, new[] { 44, 43, 43, 43, 43 })]
    public void CellTicksPerSlopeFactorMatchTheTable(float factor, int[] expected)
    {
        Assert.Equal(expected, InterpolatorTicks(StepRate.Cell(1, factor, 0.058f), expected.Length));
    }

    [Fact]
    public void FineStepsTakeFiveFourFour()
    {
        Assert.Equal(new[] { 5, 4, 4, 5, 4, 4 }, InterpolatorTicks(StepRate.Fine(1, 1.0f, 0.058f), 6));
    }

    /// <summary>
    /// Walks a settler east along row 0 (a corridor, so the path is forced) with the given height rise per cell and
    /// returns the ticks each cell took.
    /// </summary>
    static List<int> WalkedCellTicks(int risePerCell, int cells)
    {
        var w = new KernelWorld(width: cells + 2, height: 3);
        w.Terrain.OnlyWalkable(Enumerable.Range(0, cells + 2).Select(x => new GridCell(x, 0)));
        w.Terrain.Height = v => v.X / 4 * risePerCell;
        var s = w.Settler(new GridCell(0, 0));
        Assert.True(s.Movement.MoveToCell(new GridCell(cells, 0), false));
        var ticks = new List<int>();
        var prev = s.Movement.Cell;
        int last = 0;
        for (int t = 1; t < 100_000 && s.Movement.IsBusy; t++)
        {
            s.UpdateBody();
            if (s.Movement.Cell == prev) continue;
            ticks.Add(t - last);
            last = t;
            prev = s.Movement.Cell;
        }
        Assert.Equal(new GridCell(cells, 0), s.Movement.Cell);
        return ticks;
    }

    [Theory]
    [InlineData(0, new[] { 18, 17, 17, 17, 18, 17, 17, 17, 18 })]
    [InlineData(300, new[] { 22, 22, 21, 22, 21, 22, 21, 22 })]   // class 1: 0.8
    [InlineData(700, new[] { 29, 29, 29, 28, 29, 29, 29, 28 })]   // class 2: 0.6
    [InlineData(1500, new[] { 44, 43, 43, 43, 43 })]              // class 3: 0.4
    [InlineData(-1500, new[] { 18, 17, 17, 17, 18 })]             // downhill: full speed
    public void AWalkOnConstantSlopeTakesTheTablesTicks(int rise, int[] expected)
    {
        Assert.Equal(expected, WalkedCellTicks(rise, expected.Length));
    }

    [Fact]
    public void WaterCellsAreNotSlowedButFineStepsAre()
    {
        // a cell step touching water uses factor 1.0 whatever the slope (S 0052e250)
        var w = new KernelWorld(width: 8, height: 3);
        w.Terrain.Height = v => v.X / 4 * 1500;
        w.Terrain.Water.Add(new GridCell(1, 0));
        Assert.Equal(1.0f, SlopeRules.CellStepFactor(w.Grid, w.Terrain, new GridCell(0, 0), new GridCell(1, 0)));
        Assert.Equal(0.4f, SlopeRules.CellStepFactor(w.Grid, w.Terrain, new GridCell(1, 2), new GridCell(2, 2)));
        // a fine step reads the heights at the two vertices themselves (S 0052dd10): a rise of 1500 between the vertices
        w.Terrain.Height = v => v.X * 1500;
        Assert.Equal(0.4f, SlopeRules.FineStepFactor(w.Terrain, new FinePoint(0, 0), new FinePoint(1, 0)));
    }

    [Fact]
    public void AFineWalkTakesFiveFourFourPerFineStep()
    {
        var w = new KernelWorld(width: 6, height: 3);
        var s = w.Settler(new GridCell(0, 0));
        Assert.True(s.Movement.MoveToFinePos(new FinePoint(6, 0)));
        var ticks = new List<int>();
        var prev = s.Movement.FinePos;
        int last = 0;
        for (int t = 1; t < 1000 && s.Movement.IsBusy; t++)
        {
            s.UpdateBody();
            if (s.Movement.FinePos == prev) continue;
            ticks.Add(t - last);
            last = t;
            prev = s.Movement.FinePos;
        }
        Assert.Equal(new[] { 5, 4, 4, 5, 4, 4 }, ticks);
        Assert.Equal(new FinePoint(6, 0), s.Movement.FinePos);
        // the logic cell follows the fine position: (6, 0) lies in cell 1 (SetFromFinePos truncates)
        Assert.Equal(new GridCell(1, 0), s.Movement.Cell);
    }
}
