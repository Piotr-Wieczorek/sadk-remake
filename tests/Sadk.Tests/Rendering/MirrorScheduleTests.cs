using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// When the planar mirror is drawn (<see cref="MirrorSchedule"/>, docs/remake/renderer.md §8.3): its first pictures as soon
/// as it is wanted, then only while a requested box is in view, at the settings' rate.
/// </summary>
public sealed class MirrorScheduleTests
{
    [Fact]
    public void TheFirstPicturesAreDrawnBeforeAnyBoxIsInView()
    {
        var schedule = new MirrorSchedule();
        Assert.False(schedule.Warming);
        for (int i = 0; i < MirrorSchedule.WarmFrames; i++)
        {
            Assert.Equal(MirrorDraw.Once, schedule.Next(wanted: true, inView: false, rate: 1));
            Assert.Equal(i < MirrorSchedule.WarmFrames - 1, schedule.Warming);
        }
        // warmed up: no box in view, no picture
        Assert.Equal(MirrorDraw.Off, schedule.Next(true, false, 1));
        Assert.Equal(MirrorDraw.Always, schedule.Next(true, true, 1));
        Assert.Equal(MirrorDraw.Off, schedule.Next(true, false, 1));
    }

    [Fact]
    public void AMirrorNobodyWantsIsNeverDrawn()
    {
        var schedule = new MirrorSchedule();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(MirrorDraw.Off, schedule.Next(wanted: false, inView: false, rate: 1));
            Assert.False(schedule.Warming);
        }
    }

    [Fact]
    public void ItWarmsUpAgainForTheNextWorldAndAfterTheModeWasOff()
    {
        var schedule = new MirrorSchedule();
        for (int i = 0; i < MirrorSchedule.WarmFrames + 3; i++) schedule.Next(true, false, 1);
        Assert.Equal(MirrorDraw.Off, schedule.Next(true, false, 1));
        // the world is taken away
        schedule.Rest();
        Assert.False(schedule.Warming);
        Assert.Equal(MirrorDraw.Once, schedule.Next(true, false, 1));
        Assert.True(schedule.Warming);
        // the reflection mode is switched off in the middle of the warm-up, and on again
        Assert.Equal(MirrorDraw.Off, schedule.Next(false, false, 1));
        Assert.False(schedule.Warming);
        for (int i = 0; i < MirrorSchedule.WarmFrames; i++) Assert.Equal(MirrorDraw.Once, schedule.Next(true, false, 1));
        Assert.Equal(MirrorDraw.Off, schedule.Next(true, false, 1));
    }

    [Fact]
    public void ALowerRateDrawsEveryNthFrameAndKeepsThePictureBetween()
    {
        var schedule = new MirrorSchedule();
        for (int i = 0; i < MirrorSchedule.WarmFrames; i++) schedule.Next(true, true, 3);
        var drawn = new List<MirrorDraw>();
        for (int i = 0; i < 6; i++) drawn.Add(schedule.Next(true, true, 3));
        Assert.Equal([MirrorDraw.Once, MirrorDraw.Keep, MirrorDraw.Keep, MirrorDraw.Once, MirrorDraw.Keep, MirrorDraw.Keep], drawn);
        // the settings changed: the count starts anew
        schedule.Next(true, true, 3);
        schedule.RestartRate();
        Assert.Equal(MirrorDraw.Once, schedule.Next(true, true, 3));
    }
}
