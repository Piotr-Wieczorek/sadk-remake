using Sadk.Engine.Text;
using Xunit;

namespace Sadk.Tests.Text;

/// <summary>
/// The trailing key hint of the original's tooltips: replaced by the bound keys, removed without keys, left alone when absent.
/// </summary>
public class KeyHintsTests
{
    [Theory]
    [InlineData("Statistiken (S)", "F5", "Statistiken (F5)")]
    [InlineData("Toggle building sites on/off (Space)", "Ctrl+Space", "Toggle building sites on/off (Ctrl+Space)")]
    [InlineData("Next/previous building of this type (,.)", "Comma", "Next/previous building of this type (Comma)")]
    public void HintIsReplacedByTheBoundKey(string text, string key, string expected) =>
        Assert.Equal(expected, KeyHints.Apply(text, new[] { key }));

    [Fact]
    public void SeveralKeysAreJoined() => Assert.Equal("Quests (F6, Q)", KeyHints.Apply("Quests (Q)", new[] { "F6", "Q" }));

    [Theory]
    [InlineData("Missionsziele anzeigen (Q)", "Missionsziele anzeigen")]
    [InlineData("Wirtschaftsanzeigen an/aus (E) ", "Wirtschaftsanzeigen an/aus")]
    public void HintIsRemovedWithoutKeys(string text, string expected) =>
        Assert.Equal(expected, KeyHints.Apply(text, Array.Empty<string>()));

    [Theory]
    [InlineData("Statistics")]
    [InlineData("(S) Statistics")]
    public void TextWithoutTrailingHintStaysAsItIs(string text)
    {
        Assert.Equal(text, KeyHints.Apply(text, new[] { "F5" }));
        Assert.Equal(text, KeyHints.Apply(text, Array.Empty<string>()));
    }
}
