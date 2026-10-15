using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The game's two clocks (docs/remake/renderer.md §17): presentation time follows the scaled process step and stops while
/// paused; real time follows the wall clock whatever the time scale and the pause.
/// </summary>
public sealed class PresentationClockTests
{
    [Fact]
    public void GameTimeTakesTheScaledStepRealTimeTheWallClock()
    {
        var clock = new PresentationClock();
        clock.Advance(0.016, realNow: 100.0, paused: false);
        Assert.Equal(0, clock.Real);
        Assert.Equal(0.016, clock.Game, 9);
        // a time scale of 3: Godot's step is three times the real one
        clock.Advance(0.048, realNow: 100.016, paused: false);
        Assert.Equal(0.064, clock.Game, 9);
        Assert.Equal(0.048, clock.GameDelta, 9);
        Assert.Equal(0.016, clock.Real, 9);
        Assert.Equal(0.016, clock.RealDelta, 9);
    }

    [Fact]
    public void PauseStopsGameTimeOnly()
    {
        var clock = new PresentationClock();
        clock.Advance(0.5, 10, paused: false);
        clock.Advance(0.5, 10.5, paused: true);
        clock.Advance(0.5, 11.0, paused: true);
        Assert.True(clock.Paused);
        Assert.Equal(0, clock.GameDelta);
        Assert.Equal(0.5, clock.Game, 9);
        Assert.Equal(1.0, clock.Real, 9);
        Assert.Equal(0.5, clock.RealDelta, 9);
        clock.Advance(0.25, 11.25, paused: false);
        Assert.False(clock.Paused);
        Assert.Equal(0.75, clock.Game, 9);
    }

    [Fact]
    public void NoStepGoesBackwards()
    {
        var clock = new PresentationClock();
        clock.Advance(0.1, 5, paused: false);
        clock.Advance(-0.1, 4, paused: false);
        Assert.Equal(0, clock.RealDelta);
        Assert.Equal(0, clock.GameDelta);
        Assert.Equal(0.1, clock.Game, 9);
    }

    [Fact]
    public void TheGameSpeedIsNeverZero() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PresentationClock.SetGameSpeed(0));
}
