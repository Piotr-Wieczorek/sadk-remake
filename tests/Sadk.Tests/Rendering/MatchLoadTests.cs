using Core.Game.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// A match's load (<see cref="MatchLoad"/>, <c>EmitTick</c> S 00683b50): the bar is the reports' accumulated weight over
/// 600 clamped to 1; the loading panel's frames come before the work of each new status text and while a worker's work runs;
/// the at-once run waits for the worker; a failure ends the load and reaches the caller as thrown; a load ended in the
/// middle runs no further work.
/// </summary>
public sealed class MatchLoadTests
{
    static LoadStep Report(string key, float weight) => new(key, weight);

    [Fact]
    public void TheBarIsTheAccumulatedWeightOverTheTotalClamped()
    {
        static IEnumerable<LoadStep> Steps()
        {
            yield return Report("!a", 150f);
            yield return Report("!b", 300f);
            yield return Report("!c", 300f);
        }
        var load = new MatchLoad(Steps());
        Assert.Equal(0f, load.Progress);
        Assert.True(load.Next());
        Assert.Equal(0.25f, load.Progress);
        Assert.True(load.Next());
        Assert.Equal(0.75f, load.Progress);
        Assert.True(load.Next());
        Assert.Equal(1f, load.Progress);
        Assert.False(load.Next());
        Assert.True(load.Finished);
    }

    [Fact]
    public void AFrameComesBeforeTheWorkOfEachNewStatusText()
    {
        var work = new List<string>();
        IEnumerable<LoadStep> Steps()
        {
            yield return Report("!a", 10f);
            work.Add("a1");
            yield return Report("!a", 10f);
            work.Add("a2");
            yield return Report("!b", 10f);
            work.Add("b");
        }
        var load = new MatchLoad(Steps());
        Assert.True(load.AdvanceToFrame());
        Assert.Equal("!a", load.Status);
        Assert.Empty(work);
        // the second "!a" moves the bar without a frame of its own
        Assert.True(load.AdvanceToFrame());
        Assert.Equal("!b", load.Status);
        Assert.Equal(new[] { "a1", "a2" }, work);
        Assert.Equal(30f / LoadStages.Total, load.Progress);
        Assert.False(load.AdvanceToFrame());
        Assert.Equal(new[] { "a1", "a2", "b" }, work);
    }

    [Fact]
    public void TheLoadWaitsAFrameAtATimeForTheWorkersWork()
    {
        var worker = new TaskCompletionSource<int>();
        int taken = 0;
        IEnumerable<LoadStep> Steps()
        {
            yield return Report("!rest", 50f);
            yield return LoadStep.Await(worker.Task);
            taken = worker.Task.Result;
        }
        var load = new MatchLoad(Steps());
        Assert.True(load.AdvanceToFrame());
        Assert.True(load.AdvanceToFrame());
        Assert.True(load.AdvanceToFrame());
        Assert.Equal("!rest", load.Status);
        Assert.Equal(0, taken);
        worker.SetResult(7);
        Assert.False(load.AdvanceToFrame());
        Assert.Equal(7, taken);
    }

    [Fact]
    public void RunToEndWaitsForTheWorker()
    {
        int taken = 0;
        IEnumerable<LoadStep> Steps()
        {
            var built = Task.Run(() => { Thread.Sleep(50); return 7; });
            yield return LoadStep.Await(built);
            taken = built.Result;
            yield return Report("!after", 10f);
        }
        var load = new MatchLoad(Steps());
        load.RunToEnd();
        Assert.Equal(7, taken);
        Assert.True(load.Finished);
        Assert.Equal("!after", load.Status);
    }

    [Fact]
    public void AFailedWorkerReachesTheCallerAsThrownAndEndsTheLoad()
    {
        IEnumerable<LoadStep> Steps()
        {
            var built = Task.Run(new Func<int>(() => throw new InvalidDataException("bad map")));
            yield return LoadStep.Await(built);
            built.GetAwaiter().GetResult();
            yield return Report("!never", 10f);
        }
        var load = new MatchLoad(Steps());
        var e = Assert.Throws<InvalidDataException>(load.RunToEnd);
        Assert.Equal("bad map", e.Message);
        Assert.True(load.Finished);
        Assert.False(load.Next());
        Assert.Null(load.Status);
    }

    [Fact]
    public void ALoadEndedInTheMiddleRunsNoFurtherWork()
    {
        bool released = false, ranOn = false;
        IEnumerable<LoadStep> Steps()
        {
            try
            {
                yield return Report("!a", 10f);
                ranOn = true;
                yield return Report("!b", 10f);
            }
            finally { released = true; }
        }
        var load = new MatchLoad(Steps());
        Assert.True(load.AdvanceToFrame());
        load.Dispose();
        Assert.True(released);
        Assert.False(load.AdvanceToFrame());
        Assert.False(ranOn);
    }
}
