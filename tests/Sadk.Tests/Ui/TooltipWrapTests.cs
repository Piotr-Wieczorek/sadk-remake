using Sadk.Presentation.Ui;

namespace Sadk.Tests.Ui;

/// <summary>
/// The line breaks of a plain tooltip (<see cref="TooltipWrap.Wrap"/>), measured here at one unit per character.
/// </summary>
public sealed class TooltipWrapTests
{
    static float Chars(string s) => s.Length;

    [Fact]
    public void AShortTextStaysOneLine() => Assert.Equal("Shadows of the trees", TooltipWrap.Wrap("Shadows of the trees", 30, Chars));

    [Fact]
    public void ALongTextBreaksAtTheLastSpaceThatFits()
    {
        // "aaaa bbbb" is 9 wide and fits 10; adding " cccc" would make 14
        Assert.Equal("aaaa bbbb\ncccc dddd\neeee", TooltipWrap.Wrap("aaaa bbbb cccc dddd eeee", 10, Chars));
        // exactly the width still fits
        Assert.Equal("aaaa bbbbb\ncc", TooltipWrap.Wrap("aaaa bbbbb cc", 10, Chars));
    }

    [Fact]
    public void GivenLineBreaksStayAndEachParagraphWrapsOnItsOwn()
    {
        Assert.Equal("aaaa\nbbbb cccc\ndddd", TooltipWrap.Wrap("aaaa\nbbbb cccc dddd", 10, Chars));
        Assert.Equal("aaaa\n\nbbbb", TooltipWrap.Wrap("aaaa\n\nbbbb", 10, Chars));
    }

    [Fact]
    public void AWordWiderThanTheLineKeepsALineOfItsOwn() =>
        Assert.Equal("a\nverylongwordindeed\nb", TooltipWrap.Wrap("a verylongwordindeed b", 10, Chars));
}
