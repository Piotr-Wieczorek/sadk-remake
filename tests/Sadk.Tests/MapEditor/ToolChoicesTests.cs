using Core.MapEditor;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine.Mods;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The user's choices kept between sessions and runs (<see cref="ToolMemory"/>; docs/remake/map-editor.md §2, "The user's choices"):
/// one setting of <c>key=value</c> lines, the options asked when the editor writes them, written once for all and only when they
/// changed, and given back to the next editor.
/// </summary>
public sealed class ToolChoicesTests
{
    static ModSettings Declared()
    {
        var s = new ModSettings();
        new EditorSettings().Declare(s);
        return s;
    }

    /// <summary>
    /// The stored form keeps any text (an equals sign, a line break, a bar), sorted by key; a key that could not be read back is
    /// left out, and a malformed line is skipped.
    /// </summary>
    [Fact]
    public void TheStoredFormKeepsAnyText()
    {
        var choices = new Dictionary<string, string>
        {
            ["view.overlay.grid"] = "1", ["mirror.symmetry"] = "4,1,60", ["odd"] = "x=y\nz|%20 ü", ["bad=key"] = "no", [""] = "none",
        };
        var text = ToolMemory.Format(choices);
        Assert.DoesNotContain("bad", text);
        Assert.Equal(
            choices.Where(c => c.Key is not ("bad=key" or "")).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value)),
            ToolMemory.Parse(text));
        Assert.Equal([("a", "b")], ToolMemory.Parse("novalue\n=x\n\na=b\n"));
    }

    /// <summary>
    /// The options kept in one editor come back in the next: yes-or-no, whole numbers, numbers, an enumeration, a text; the setting is
    /// written once for all of them and only when one changed; a stored value that no longer reads leaves the option as it is.
    /// </summary>
    [Fact]
    public void KeptChoicesComeBackInTheNextEditor()
    {
        var s = Declared();
        int writes = 0;
        s.Changed += name =>
        {
            if (name == EditorSettings.Choices) writes++;
        };
        bool flag = false;
        int radius = 3;
        float share = 0.5f;
        var form = BrushForm.Spread;
        string? name = null;
        var m = new ToolMemory(s);
        m.Keep("t.flag", () => flag, v => flag = v);
        m.Keep("t.radius", () => radius, v => radius = v);
        m.Keep("t.share", () => share, v => share = v);
        m.Keep("t.form", () => form, v => form = v);
        m.Keep("t.name", () => name, v => name = v);
        m.Flush();
        Assert.Equal(1, writes);
        m.Flush();
        Assert.Equal(1, writes);
        (flag, radius, share, form, name) = (true, 9, 0.25f, BrushForm.Scatter, "birches = tall");
        m.Flush();
        Assert.Equal(2, writes);

        bool flag2 = false;
        int radius2 = 1;
        float share2 = 1;
        var form2 = BrushForm.Spread;
        string? name2 = null;
        var next = new ToolMemory(s);
        next.Keep("t.flag", () => flag2, v => flag2 = v);
        next.Keep("t.radius", () => radius2, v => radius2 = v);
        next.Keep("t.share", () => share2, v => share2 = v);
        next.Keep("t.form", () => form2, v => form2 = v);
        next.Keep("t.name", () => name2, v => name2 = v);
        Assert.Equal((true, 9, 0.25f, BrushForm.Scatter, "birches = tall"), (flag2, radius2, share2, form2, name2));
        Assert.Equal(["t.flag", "t.radius", "t.share", "t.form", "t.name"], next.Kept);

        next.Put("t.radius", "lots");
        next.Put("t.form", "Sideways");
        next.Flush();
        int radius3 = 4;
        var form3 = BrushForm.Spread;
        var third = new ToolMemory(s);
        third.Keep("t.radius", () => radius3, v => radius3 = v);
        third.Keep("t.form", () => form3, v => form3 = v);
        Assert.Equal((9, BrushForm.Scatter), (radius3, form3));
    }

    /// <summary>
    /// An editor whose settings do not declare the choices (a test's, a mod's own) keeps nothing and writes nothing.
    /// </summary>
    [Fact]
    public void WithoutTheSettingNothingIsKept()
    {
        var m = new ToolMemory(null);
        int radius = 3;
        m.Keep("t.radius", () => radius, v => radius = v);
        radius = 5;
        m.Flush();
        Assert.Equal("5", m["t.radius"]);
        var other = new ToolMemory(new ModSettings());
        other.Keep("t.radius", () => radius, v => radius = v);
        other.Flush();
        Assert.Equal(5, radius);
    }

    /// <summary>
    /// What a copy puts down is kept as a whole: each layer, the height, Replace, the flips, the drawn cliffs, the owner and the types
    /// left out.
    /// </summary>
    [Fact]
    public void ThePasteOptionsComeBack()
    {
        var s = Declared();
        var o = new PasteOptions { Height = HeightPaste.Add, Replace = true, FlipX = true, Cliffs = false, Owner = 2, Patterns = false };
        o.Skipped.Add("tree_02");
        o.Skipped.Add("doodad_stones_0");
        var m = new ToolMemory(s);
        EditorSettings.KeepPaste(m, "paste", o);
        m.Flush();

        var back = new PasteOptions();
        EditorSettings.KeepPaste(new ToolMemory(s), "paste", back);
        Assert.Equal((HeightPaste.Add, true, true, false, false, 2, false), (back.Height, back.Replace, back.FlipX, back.FlipY, back.Cliffs, back.Owner, back.Patterns));
        Assert.True(back.Deposits);
        Assert.Equal(["doodad_stones_0", "tree_02"], back.Skipped.Order(StringComparer.Ordinal));
    }
}
