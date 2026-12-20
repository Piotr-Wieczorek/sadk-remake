using Sadk.Presentation.Diagnostics;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The statistics' per-frame accounting (docs/development.md "Game", <c>--stats</c> and <c>--frame-log</c>): the window's
/// longest frame with the collector's pause inside it beside the window's longest pause, and the per-frame record written off
/// the main thread.
/// </summary>
public sealed class FrameStatisticsTests
{
    /// <summary>
    /// A long frame with a short pause and a shorter frame with a long pause: the window names the long frame, the pause inside
    /// it and the longest pause apart, so it does not take the long frame for the collector's.
    /// </summary>
    [Fact]
    public void TheWorstFrameKeepsItsOwnPauseBesideTheLongestPause()
    {
        var w = new FrameWindow(settleSeconds: 0, windowSeconds: 2);
        Assert.True(w.Add(0.090, 1));
        Assert.True(w.Add(0.040, 24));
        Assert.Equal(2, w.Frames);
        Assert.Equal(90, w.WorstFrameMs, 9);
        Assert.Equal(1, w.WorstFrameGcMs, 9);
        Assert.Equal(24, w.WorstGcMs, 9);
        Assert.False(w.Full);
        // a frame of the same length as the worst does not take its place
        w.Add(0.090, 30);
        Assert.Equal(1, w.WorstFrameGcMs, 9);
        Assert.Equal(30, w.WorstGcMs, 9);
    }

    /// <summary>
    /// The frames of the start's settling time count nowhere; a window is full at its length of real time and starts from
    /// nothing after its reset, while the clock goes on.
    /// </summary>
    [Fact]
    public void TheSettlingFramesCountNowhereAndAWindowStartsFromNothing()
    {
        // frames of 1/8 s add up exactly
        var w = new FrameWindow(settleSeconds: 3, windowSeconds: 2);
        Assert.True(w.Settling);
        for (int i = 0; i < 23; i++) Assert.False(w.Add(0.125, 50));
        Assert.True(w.Settling);
        Assert.Equal(0, w.Frames);
        Assert.Equal(0, w.WorstFrameMs);
        Assert.Equal(0, w.WorstGcMs);
        // the 24th frame ends the settling time and is the first that counts
        Assert.True(w.Add(0.125, 2));
        Assert.False(w.Settling);
        for (int i = 0; i < 14; i++) w.Add(0.125, 0);
        Assert.False(w.Full);
        w.Add(0.25, 5);
        Assert.True(w.Full);
        Assert.Equal(16, w.Frames);
        Assert.Equal(250, w.WorstFrameMs, 9);
        Assert.Equal(5, w.WorstFrameGcMs, 9);
        Assert.Equal(5, w.WorstGcMs, 9);
        w.Reset();
        Assert.Equal(0, w.Frames);
        Assert.Equal(0, w.Seconds);
        Assert.Equal(0, w.WorstFrameMs);
        Assert.Equal(0, w.WorstFrameGcMs);
        Assert.Equal(0, w.WorstGcMs);
        Assert.Equal(5.0, w.Clock, 9);
        w.Add(0.016, 0);
        Assert.Equal(1, w.Frames);
        Assert.Equal(16, w.WorstFrameMs, 9);
    }

    /// <summary>
    /// The per-frame record: the samples reach the file in order with the interval between two samples from their timestamps,
    /// after a window's flush and at the end.
    /// </summary>
    [Fact]
    public void TheFrameLogWritesEverySampleInOrder()
    {
        var dir = Directory.CreateTempSubdirectory("sadk-framelog-");
        try
        {
            var path = Path.Combine(dir.FullName, "frames.csv");
            long tick = System.Diagnostics.Stopwatch.Frequency / 1000;   // a millisecond
            var log = new FrameLog(path);
            for (int i = 0; i < 5; i++)
                log.Add(new FrameSample { Timestamp = 1000 + i * 16 * tick, ProcessFrame = (ulong)(100 + i), RealMs = 16, GcMs = i == 3 ? 12.5f : 0, Gen0 = i == 3 ? 1 : 0, DriverFrame = 100 + i, Records = i, Ticks = i });
            log.Flush();
            log.Add(new FrameSample { Timestamp = 1000 + 5 * 16 * tick + 90 * tick, ProcessFrame = 105, RealMs = 106, DriverFrame = 105, KeepBacks = 2, SamplesCopied = 300 });
            log.Dispose();
            Assert.Null(log.Failure);
            Assert.Equal(6, log.Count);
            var lines = File.ReadAllLines(path);
            Assert.Equal(FrameLog.Header, lines[0]);
            Assert.Equal(7, lines.Length);
            var columns = FrameLog.Header.Split(',');
            string Cell(int row, string column) => lines[row + 1].Split(',')[Array.IndexOf(columns, column)];
            for (int i = 0; i < 6; i++) Assert.Equal(i.ToString(System.Globalization.CultureInfo.InvariantCulture), Cell(i, "seq"));
            Assert.Equal("0", Cell(0, "interval_ms"));
            Assert.Equal("16", Cell(1, "interval_ms"));
            Assert.Equal("12.5", Cell(3, "gc_ms"));
            Assert.Equal("1", Cell(3, "gen0"));
            Assert.Equal("106", Cell(5, "interval_ms"));
            Assert.Equal("2", Cell(5, "keep_backs"));
            Assert.Equal("300", Cell(5, "samples_copied"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// A ring the writer has not emptied before the main thread wraps it: the file says how many samples were lost and goes
    /// on with the newest.
    /// </summary>
    [Fact]
    public void AWrappedFrameLogSaysWhatItLost()
    {
        var dir = Directory.CreateTempSubdirectory("sadk-framelog-");
        try
        {
            var path = Path.Combine(dir.FullName, "frames.csv");
            var log = new FrameLog(path);
            int n = FrameLog.Capacity + 10;
            for (int i = 0; i < n; i++) log.Add(new FrameSample { Timestamp = 1 + i, ProcessFrame = (ulong)i });
            log.Dispose();
            var lines = File.ReadAllLines(path);
            Assert.Equal("# 10 samples lost", lines[1]);
            Assert.Equal(FrameLog.Capacity + 2, lines.Length);
            Assert.StartsWith("10,10,", lines[2]);
            Assert.StartsWith($"{n - 1},{n - 1},", lines[^1]);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
