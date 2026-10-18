using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The save panel's rules without a scene tree (sadk-resurrected docs/sim/ui-toolkit.md §3.7, save-format.md §3.7): the edit
/// field's word boundaries (<c>UiText_*</c> S 004985e0, S 00498760, S 00498fd0, S 00499030), the default save name
/// (<c>SaveGame_BuildDefaultSaveName</c> S 0060dd90) and the name <c>GameFile_Save</c> S 005aa260 writes, the save list.
/// </summary>
public sealed class SavePanelTests
{
    [Theory]
    [InlineData(' ', 0)]
    [InlineData('\t', 0)]
    [InlineData('\n', 1)]
    [InlineData('\r', 1)]
    [InlineData('a', 2)]
    [InlineData('7', 2)]
    [InlineData('_', 2)]
    [InlineData('ä', 2)]          // every character from 0x80 is a word character
    [InlineData(' ', 2)]     // so is a no-break space (the C locale's isspace knows only the ASCII ones)
    [InlineData('-', 3)]
    [InlineData('.', 3)]
    public void CharactersFallIntoTheOriginalsClasses(char c, int cls) => Assert.Equal(cls, UiEdit.Class(c));

    [Theory]
    // "foo bar.baz": f0 o1 o2 _3 b4 a5 r6 .7 b8 a9 z10, length 11
    [InlineData(0, 3)]     // the next word end (3) before the next word start (4)
    [InlineData(3, 4)]     // from the space: the word start after it
    [InlineData(4, 7)]     // "bar" ends at the dot
    [InlineData(7, 8)]     // the dot is a class of its own
    [InlineData(8, 11)]
    [InlineData(11, 11)]
    public void CtrlRightStopsAtTheNearerWordBoundary(int from, int to) => Assert.Equal(to, UiEdit.NextWordBoundary("foo bar.baz", from));

    [Theory]
    [InlineData(11, 8)]
    [InlineData(8, 7)]
    [InlineData(7, 4)]
    [InlineData(4, 3)]     // the previous word end (3) beats its start (0)
    [InlineData(3, 0)]
    [InlineData(0, 0)]
    public void CtrlLeftStopsAtTheNearerWordBoundary(int from, int to) => Assert.Equal(to, UiEdit.PreviousWordBoundary("foo bar.baz", from));

    [Fact]
    public void ADoubleClickSelectsTheWordAroundTheCaret()
    {
        // OnDoubleClick S 0049bae0: from the word start backwards to the word end forwards
        Assert.Equal(4, UiEdit.WordStart("foo bar.baz", 5, -1));
        Assert.Equal(7, UiEdit.WordEnd("foo bar.baz", 5, 1));
        // between two words: back over the space and the word before, forward over the space and the next word
        Assert.Equal(0, UiEdit.WordStart("foo bar", 3, -1));
        Assert.Equal(7, UiEdit.WordEnd("foo bar", 3, 1));
        // a line break stops the scan over spaces and is a class of its own
        Assert.Equal(3, UiEdit.WordStart("foo\nbar", 4, -1));
        Assert.Equal(5, UiEdit.WordEnd("foo \nbar", 3, 1));
    }

    [Fact]
    public void TheDefaultNameIsTheTimeAndTheMap()
    {
        var now = new DateTime(2026, 3, 4, 5, 6, 7);
        Assert.Equal("2026-03-04 05-06-07 Steinfjord", CurrentMatch.DefaultSaveText("Steinfjord", now));
        // the edit line shows the name as built; the file's name has * / : < > ? \ replaced
        Assert.Equal("2026-03-04 05-06-07 a:b", CurrentMatch.DefaultSaveText("a:b", now));
        Assert.Equal("2026-03-04 05-06-07 a_b", CurrentMatch.DefaultSaveName("a:b", now));
        Assert.Equal("a_b_c_d_e_f_g_h", CurrentMatch.SafeSaveName("a*b/c:d<e>f?g\\h"));
        Assert.Equal("Mein Spiel - 1", CurrentMatch.SafeSaveName("Mein Spiel - 1"));
    }

    [Fact]
    public void TheListHoldsTheFolderssSavesByName()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sadk-savepanel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var n in new[] { "b.aav", "A.aav", "a.aav", "notes.txt" }) File.WriteAllText(Path.Combine(folder, n), "");
            Assert.Equal(new[] { "A", "a", "b" }, LoadSavePanel.List(folder));
            Assert.Empty(LoadSavePanel.List(Path.Combine(folder, "missing")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
