using System.Xml.Linq;
using Core.MapEditor.Objects;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The brush list (docs/remake/map-editor.md §4.2): the original's scatter presets read from <c>scripts\editor\scatter.lua</c> as
/// the first brushes (the <c>editor</c> table's scatter functions, map-editor-devtools.md §3.8), a brush's file, and the user's
/// brushes kept in their folder.
/// </summary>
public sealed class BrushTests(ITestOutputHelper output) : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-brushes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>
    /// The shipped script makes five presets (Stones, Trees, Grass, Cactus, Animals) of the size 7 (<c>EditorSetting</c>'s default,
    /// S 00605c60), each element and pattern with the weight 0.2; a name is found by display name in the original's table order
    /// (<c>FindIdByNameAnyTable</c> S 00546100), so "stone01" is the doodad; the four names no entry has (stone05 .. stone08) are
    /// left out and listed.
    /// </summary>
    [Fact]
    public void TheScatterPresetsAreTheFirstBrushes()
    {
        if (!MatchKit.Available) return;
        var log = new List<string>();
        var brushes = ScatterPresets.Read(MatchKit.Vfs, MatchKit.Registry, log.Add);
        foreach (var b in brushes) output.WriteLine($"{b.Id}: {string.Join(", ", b.Entries.Select(e => $"{e.Kind}:{e.Key}"))}");
        Assert.Equal(new[] { "original.stones", "original.trees", "original.grass", "original.cactus", "original.animals" }, brushes.Select(b => b.Id));
        Assert.All(brushes, b =>
        {
            Assert.Equal(BrushForm.Scatter, b.Form);
            Assert.Equal(Brush.DefaultSize, b.Size);
            Assert.Equal(BrushSource.Original, b.Source);
            Assert.All(b.Entries, e => Assert.Equal(0.2f, e.Weight));
        });
        var trees = brushes[1];
        Assert.Equal(10, trees.Entries.Count(e => e.Kind == BaseKinds.Deposit));
        Assert.Equal(8, trees.Entries.Count(e => e.Kind == BaseKinds.Pattern));
        Assert.All(brushes[0].Entries, e => Assert.Equal(BaseKinds.Doodad, e.Kind));
        Assert.Equal(4, brushes[0].Entries.Count);
        Assert.All(brushes[4].Entries, e => Assert.Equal(BaseKinds.Animal, e.Kind));
        var warning = Assert.Single(log);
        Assert.Contains("'stone05', 'stone06', 'stone07', 'stone08'", warning);
    }

    /// <summary>
    /// <c>editor.scatter_addElement</c> S 00609e80 lists an element once; <c>scatter_removeElement</c> S 00609fd0 takes it out;
    /// <c>scatter_setSize</c> sets the size; preset names are compared without case.
    /// </summary>
    [Fact]
    public void TheScatterFunctionsRecordAsTheOriginals()
    {
        if (!MatchKit.Available) return;
        var script = """
            editor.scatter_addElement("Mix", "BirchA", 0.5)
            editor.scatter_addElement("mix", "BirchA", 0.1)
            editor.scatter_addElement("MIX", "FirA", 0.3)
            editor.scatter_addPattern("Mix", "meadow", 1)
            editor.scatter_removeElement("Mix", "FirA")
            editor.scatter_setSize("Mix", 11)
            """u8;
        var brushes = ScatterPresets.Read(script, MatchKit.Registry, _ => { });
        var b = Assert.Single(brushes);
        Assert.Equal("original.mix", b.Id);
        Assert.Equal(11, b.Size);
        Assert.Equal(2, b.Entries.Count);
        Assert.Equal((BaseKinds.Deposit, 0.5f), (b.Entries[0].Kind, b.Entries[0].Weight));
        Assert.Equal(BaseKinds.Pattern, b.Entries[1].Kind);
    }

    /// <summary>
    /// A brush's file holds its id, name, form, size, entries and the categories' strengths, and reads back as it was written.
    /// </summary>
    [Fact]
    public void ABrushFileRoundTrips()
    {
        var b = new Brush("user.birches", "Birches", BrushSource.User) { Form = BrushForm.Spread, Size = 9 };
        b.Entries.Add(new BrushEntry(BaseKinds.Deposit, "tree_02", 2.5f));
        b.Entries.Add(new BrushEntry(BaseKinds.Pattern, "pattern_meadow", 1f));
        b.Strengths["core.mapeditor.objects.deposits"] = 6;
        b.Strengths["core.mapeditor.objects.textures"] = 70;
        var x = XElement.Parse(b.ToXml().ToString());
        var back = Brush.FromXml(x, BrushSource.Mod)!;
        Assert.Equal((b.Id, b.Name, b.Form, b.Size), (back.Id, back.Name, back.Form, back.Size));
        Assert.Equal(b.Entries, back.Entries);
        Assert.Equal(b.Strengths, back.Strengths);
        Assert.Equal((6f, 70f, Brush.FullStrength),
            (back.StrengthOf("core.mapeditor.objects.deposits"), back.StrengthOf("core.mapeditor.objects.textures"), back.StrengthOf("core.mapeditor.objects.animals")));
        Assert.Equal(b.Strengths, b.Copy("user.copy", "Copy", BrushSource.User).Strengths);
        // a strength out of range is clamped, one that is no number left out
        var odd = Brush.FromXml(XElement.Parse(
            """<Brush id="o"><Category section="a" strength="250"/><Category section="b" strength="x"/></Brush>"""), BrushSource.User)!;
        Assert.Equal((Brush.FullStrength, false), (odd.Strengths["a"], odd.Strengths.ContainsKey("b")));
        Assert.Null(Brush.FromXml(new XElement("Brush"), BrushSource.Mod));
        Assert.Equal("file", Brush.FromXml(new XElement("Brush"), BrushSource.Mod, "file")!.Id);
    }

    /// <summary>
    /// The user's brushes are files in their folder: a new brush and a duplicate are kept there and read again with the list; a
    /// changed original preset becomes the user's copy, which wins, and deleting the copy brings the original back; an original
    /// brush itself cannot be deleted.
    /// </summary>
    [Fact]
    public void TheUsersBrushesAreKeptInTheirFolder()
    {
        if (!MatchKit.Available) return;
        var store = BrushStore.Load(MatchKit.Vfs, MatchKit.Registry, folder, _ => { });
        int originals = store.All.Count;
        var made = store.Create("My brush");
        made.Entries.Add(new BrushEntry(BaseKinds.Deposit, "tree_02", 1));
        store.Save(made);
        var copy = store.Duplicate(made, "My brush 2");
        Assert.NotEqual(made.Id, copy.Id);
        var trees = store.Get("original.trees")!;
        Assert.False(store.Delete(trees));
        Assert.False(store.IsChangedCopy(trees));
        trees.Size = 12;
        store.Save(trees);
        Assert.Equal(BrushSource.User, trees.Source);
        Assert.True(store.IsChangedCopy(trees));
        Assert.False(store.IsChangedCopy(made));
        Assert.Equal(Brush.DefaultSize, store.Below("original.trees")!.Size);

        var again = BrushStore.Load(MatchKit.Vfs, MatchKit.Registry, folder, _ => { });
        Assert.Equal(originals + 2, again.All.Count);
        Assert.Equal(new BrushEntry(BaseKinds.Deposit, "tree_02", 1), Assert.Single(again.Get(made.Id)!.Entries));
        Assert.NotNull(again.Get(copy.Id));
        var changed = again.Get("original.trees")!;
        Assert.Equal((12, BrushSource.User), (changed.Size, changed.Source));
        Assert.True(again.Delete(changed));
        var restored = again.Get("original.trees")!;
        Assert.Equal((Brush.DefaultSize, BrushSource.Original), (restored.Size, restored.Source));
        Assert.True(again.Delete(again.Get(copy.Id)!));
        Assert.Null(again.Get(copy.Id));
        Assert.Equal(made.Id + ".xml", Path.GetFileName(Assert.Single(Directory.GetFiles(folder, "*.xml"))));
    }

    /// <summary>
    /// A mod ships brushes as <c>mapeditor/brushes/*.xml</c>; one with the id of an original preset covers it.
    /// </summary>
    [Fact]
    public void AModsBrushesJoinTheList()
    {
        var mod = Path.Combine(folder, "mod");
        Directory.CreateDirectory(Path.Combine(mod, "mapeditor", "brushes"));
        File.WriteAllText(Path.Combine(mod, "mapeditor", "brushes", "mine.xml"),
            """<Brushes><Brush id="mymod.rocks" name="Rocks" form="spread"><Entry kind="doodad" key="doodad_stones_0" weight="3"/></Brush></Brushes>""");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("mymod", mod));
        var store = BrushStore.Load(vfs, new Sadk.Engine.Registry.Registry(), Path.Combine(folder, "user"), _ => { });
        var b = Assert.Single(store.All);
        Assert.Equal(("mymod.rocks", BrushSource.Mod, BrushForm.Spread, 3f), (b.Id, b.Source, b.Form, b.Entries[0].Weight));
    }
}
