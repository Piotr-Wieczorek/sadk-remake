using System.Xml.Linq;
using Sadk.Presentation.Ui;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The mouse cursors' file and the animated cursor's step (<see cref="UiCursorDef"/>; <c>nUi::Cursor::LoadFromXml</c> S 00493190,
/// <c>StyleData::LoadCursorFromXml</c> S 00492d80, <c>StyleData::UpdateAnimation</c> S 00492260). The shipped file's case needs the
/// converted installation.
/// </summary>
public sealed class UiCursorTests
{
    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void TheShippedFileGivesFourCursorsTheSecondAnimated()
    {
        if (Converted(UiCursor.File) is not { Root: { } root }) return;
        var cursors = UiCursorDef.ReadFile(root);
        Assert.Equal(4, cursors.Count);
        // 0 and 2: the main cursor, one picture, hot spot 5 1
        foreach (var i in new[] { 0, 2 })
        {
            Assert.False(cursors[i].Animated);
            Assert.Single(cursors[i].Frames);
            Assert.Equal((5, 1), (cursors[i].HotSpotX, cursors[i].HotSpotY));
        }
        Assert.Equal(cursors[0].Frames, cursors[2].Frames);
        // 1: the clock, eight frames at 5 fps, hot spot 15 16
        Assert.True(cursors[1].Animated);
        Assert.Equal(8, cursors[1].Frames.Count);
        Assert.Equal(0.2f, cursors[1].FrameDuration, 6);
        Assert.Equal((15, 16), (cursors[1].HotSpotX, cursors[1].HotSpotY));
        Assert.Contains("BuildHouse", cursors[3].Frames.Single());
    }

    [Fact]
    public void TheFileEndsAtTheFirstMissingIndexAndAFrameListAtTheFirstMissingName()
    {
        var root = XElement.Parse("""
            <cursors>
              <cursor0 name="a.tga" />
              <cursor1 animated="true" fps="4" name0="f0.tga" name1="f1.tga" name3="f3.tga" />
              <cursor3 name="never.tga" />
            </cursors>
            """);
        var cursors = UiCursorDef.ReadFile(root);
        Assert.Equal(2, cursors.Count);
        // no hotSpot: 0 0
        Assert.Equal((0, 0), (cursors[0].HotSpotX, cursors[0].HotSpotY));
        Assert.Equal(new[] { "f0.tga", "f1.tga" }, cursors[1].Frames);
        Assert.Equal(0.25f, cursors[1].FrameDuration, 6);
    }

    [Fact]
    public void AnAnimatedCursorStepsByWholeFrameDurationsAndKeepsTheRest()
    {
        // 0.15 s of a 0.2 s frame: no step yet
        Assert.Equal((0, 0.15f), Round(UiCursorDef.Step(0, 0f, 0.15f, 8, 0.2f)));
        // 0.15 + 0.1: one frame, 0.05 left
        Assert.Equal((1, 0.05f), Round(UiCursorDef.Step(0, 0.15f, 0.1f, 8, 0.2f)));
        // a long frame (0.5 s) steps two frames at once and wraps past the last
        Assert.Equal((1, 0.1f), Round(UiCursorDef.Step(7, 0f, 0.5f, 8, 0.2f)));
        // not animated (no duration): nothing moves
        Assert.Equal((3, 0f), Round(UiCursorDef.Step(3, 0f, 1f, 8, 0f)));
    }

    static (int, float) Round((int Frame, float Elapsed) s) => (s.Frame, MathF.Round(s.Elapsed, 4));
}
