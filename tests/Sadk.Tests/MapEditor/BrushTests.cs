using System.Runtime.CompilerServices;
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

    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static BrushStore Empty(string folder, VirtualFileSystem? vfs = null) =>
        BrushStore.Load(vfs ?? new VirtualFileSystem(), new Sadk.Engine.Registry.Registry(), folder, _ => { });

    /// <summary>
    /// A name as the part of an id: lower case, every run of other characters one <c>_</c>, none at the ends.
    /// </summary>
    [Fact]
    public void ANameMakesItsIdPart()
    {
        Assert.Equal("mushrooms", BrushStore.Slug("Mushrooms"));
        Assert.Equal("med_rocks", BrushStore.Slug("!!!MED Rocks"));
        Assert.Equal("highland_rocks", BrushStore.Slug("__Highland Rocks"));
        Assert.Equal("meadow_flowers_red", BrushStore.Slug("Meadow flowers (red)"));
        Assert.Equal("cactus_agave", BrushStore.Slug("Cactus & Agave"));
        Assert.Equal("brush", BrushStore.Slug("!!! --"));
        Assert.True(BrushStore.FitsName(new Brush("user.mushrooms_2", "Mushrooms", BrushSource.User)));
        Assert.False(BrushStore.FitsName(new Brush("user.mushrooms_02", "Mushrooms", BrushSource.User)));
        Assert.False(BrushStore.FitsName(new Brush("user.new_brush_3", "Mushrooms", BrushSource.User)));
    }

    /// <summary>
    /// A brush of the user's own follows its name (the tester's issue: every brush stayed <c>user.new_brush_3.xml</c>): renamed and
    /// saved, it has the id and the file of its new name, the old file is gone, the move is announced and followed; a second
    /// brush of the name gets <c>_2</c>; the user's changed copy of the game's brush keeps the id it covers.
    /// </summary>
    [Fact]
    public void AUsersBrushFollowsItsName()
    {
        var store = Empty(folder);
        var moves = new List<(string, string)>();
        store.Moved += (a, b) => moves.Add((a, b));
        var b = store.Create("New brush");
        Assert.Equal("user.new_brush", b.Id);
        b.Name = "Mushrooms";
        store.Save(b);
        Assert.Equal("user.mushrooms", b.Id);
        Assert.Equal(("user.new_brush", "user.mushrooms"), Assert.Single(moves));
        Assert.Equal("user.mushrooms", store.Follow("user.new_brush"));
        Assert.Equal(new[] { "user.mushrooms.xml" }, Directory.GetFiles(folder, "*.xml").Select(Path.GetFileName));
        var other = store.Create("New brush");
        other.Name = "Mushrooms";
        store.Save(other);
        Assert.Equal("user.mushrooms_2", other.Id);
        // saving again with the same name moves nothing
        store.Save(b);
        Assert.Equal(2, moves.Count);

        var again = Empty(folder);
        Assert.Equal(new[] { "user.mushrooms", "user.mushrooms_2" }, again.All.Select(x => x.Id).Order(StringComparer.Ordinal));
        Assert.All(again.All, x => Assert.Equal("Mushrooms", x.Name));

        if (!MatchKit.Available) return;
        var full = BrushStore.Load(MatchKit.Vfs, MatchKit.Registry, folder, _ => { });
        var trees = full.Get("original.trees")!;
        trees.Name = "My trees";
        full.Save(trees);
        Assert.Equal("original.trees", trees.Id);
        Assert.True(full.IsChangedCopy(trees));
    }

    /// <summary>
    /// The brushes of an older list whose ids do not fit their names (a placeholder, a copy's) are moved when the list is read, their
    /// files renamed; one that fits stays; a kept choice of the old id is followed.
    /// </summary>
    [Fact]
    public void PlaceholderIdsMoveWhenTheListIsRead()
    {
        Directory.CreateDirectory(folder);
        void Write(string file, string id, string name) => File.WriteAllText(Path.Combine(folder, file),
            $"""<Brush id="{id}" name="{name}" form="spread" size="7"><Entry kind="doodad" key="doodad_mushroom_0" weight="11"/></Brush>""");
        Write("user.new_brush_3.xml", "user.new_brush_3", "Mushrooms");
        Write("user.___med_rocks__copy_.xml", "user.___med_rocks__copy_", "__Highland Rocks");
        Write("user.forest.xml", "user.forest", "Forest");
        var store = Empty(folder);
        Assert.Equal(new[] { "user.forest", "user.highland_rocks", "user.mushrooms" }, store.All.Select(b => b.Id).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "user.forest.xml", "user.highland_rocks.xml", "user.mushrooms.xml" },
            Directory.GetFiles(folder, "*.xml").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("user.mushrooms", store.Follow("user.new_brush_3"));
        Assert.Equal("user.forest", store.Follow("user.forest"));
        Assert.Single(store.Get("user.mushrooms")!.Entries);
    }

    /// <summary>
    /// core.mapeditor's own brushes (the tester's 68, after DnG-AdK-Mapedit's brushes and the shipped maps): each in one of the six
    /// groups, whose texts exist in English and German, every id its name's, and every entry one of the converted installation's.
    /// </summary>
    [Fact]
    public void TheShippedBrushesNameTheInstallationsEntries()
    {
        var assets = Path.Combine(Repo(), "src", "Base", "core.mapeditor", "assets");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("core.mapeditor", assets));
        var store = Empty(Path.Combine(folder, "user"), vfs);
        var shipped = store.All.Where(b => b.Source == BrushSource.Mod).ToList();
        Assert.Equal(68, shipped.Count);
        string[] groups = ["forests", "plants", "rocks", "ground", "water", "animals"];
        Assert.All(shipped, b =>
        {
            Assert.Equal("core.mapeditor." + BrushStore.Slug(b.Name), b.Id);
            Assert.Contains(b.Group, groups.Select(g => "!core.mapeditor.brushes.group." + g));
            Assert.NotEmpty(b.Entries);
        });
        foreach (var language in new[] { "en", "de" })
        {
            var texts = File.ReadAllText(Path.Combine(assets, "game", "language", language, "core.mapeditor.objects.txt"));
            Assert.All(groups.Append("original").Append("mods").Append("yours"), g => Assert.Contains($"!core.mapeditor.brushes.group.{g}\t", texts));
        }
        if (!MatchKit.Available) return;
        var missing = shipped.SelectMany(b => b.Entries.Where(e => Brush.Resolve(MatchKit.Registry, e) is null).Select(e => $"{b.Id}: {e.Kind} {e.Key}")).ToList();
        foreach (var m in missing) output.WriteLine(m);
        Assert.Empty(missing);
    }

    /// <summary>
    /// The list in groups (<see cref="BrushListing"/>): the groups by their shown names, each group's brushes by name without the
    /// characters before the first letter, a brush without a group in its source's; a biome shows the brushes of its own and those
    /// of every biome; the search finds names, ids and groups. A brush's biomes are those all its entries share, else any of theirs.
    /// </summary>
    [Fact]
    public void TheListIsGroupedSortedAndNarrowed()
    {
        Directory.CreateDirectory(Path.Combine(folder, "mod", "mapeditor", "brushes"));
        File.WriteAllText(Path.Combine(folder, "mod", "mapeditor", "brushes", "b.xml"), """
            <Brushes>
              <Brush id="m.snowfir" name="--Snow fir" group="Forests"/>
              <Brush id="m.birch" name="Birch" group="Forests"/>
              <Brush id="m.highrocks" name="__Highland Rocks" group="Rocks" biomes="highland"/>
              <Brush id="m.free" name="Anything"/>
            </Brushes>
            """);
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("m", Path.Combine(folder, "mod")));
        var store = Empty(Path.Combine(folder, "user"), vfs);
        var own = store.Create("Zebra");
        IReadOnlySet<string> Biomes(Brush b) => b.Id switch
        {
            "m.snowfir" => new HashSet<string> { "snow" },
            _ => BrushListing.BiomesOf(b, _ => null),
        };
        var all = BrushListing.Groups(store, Biomes, null, "");
        // the groups in the order of their shown names (the default groups' names are texts of the language)
        // the named groups by name, then the sources' groups in their own order (here the original's has no brush)
        Assert.Equal(new[] { "Forests", "Rocks", BrushListing.ModGroup, BrushListing.UserGroup }, all.Select(g => g.Group));
        Assert.Equal(new[] { "Forests", "Rocks", BrushListing.ModGroup, BrushListing.UserGroup }, BrushListing.KnownGroups(store));
        Assert.Equal(new[] { "m.birch", "m.snowfir" }, all.Single(g => g.Group == "Forests").Brushes.Select(b => b.Id));
        Assert.Equal(new[] { "m.free" }, all.Single(g => g.Group == BrushListing.ModGroup).Brushes.Select(b => b.Id));
        Assert.Same(own, Assert.Single(all.Single(g => g.Group == BrushListing.UserGroup).Brushes));
        var highland = BrushListing.Groups(store, Biomes, "highland", "");
        Assert.DoesNotContain(highland.SelectMany(g => g.Brushes), b => b.Id == "m.snowfir");
        Assert.Contains(highland.SelectMany(g => g.Brushes), b => b.Id == "m.highrocks");
        Assert.Contains(highland.SelectMany(g => g.Brushes), b => b.Id == "m.free");
        Assert.DoesNotContain(BrushListing.Groups(store, Biomes, "snow", "").SelectMany(g => g.Brushes), b => b.Id == "m.highrocks");
        Assert.Equal(new[] { "m.highrocks" }, BrushListing.Groups(store, Biomes, null, "rocks").SelectMany(g => g.Brushes).Select(b => b.Id));
        Assert.Equal(2, BrushListing.Groups(store, Biomes, null, "forests").SelectMany(g => g.Brushes).Count());

        // the entries' biomes: those all share, else any of them
        var mixed = new Brush("x", "x", BrushSource.User);
        mixed.Entries.Add(new BrushEntry("pattern", "common", 1));
        mixed.Entries.Add(new BrushEntry("pattern", "high", 1));
        mixed.Entries.Add(new BrushEntry("animal", "deer", 1));
        IReadOnlySet<string>? Of(BrushEntry e) => e.Key switch
        {
            "common" => new HashSet<string> { "meadow", "highland", "snow" },
            "high" => new HashSet<string> { "highland" },
            "snowy" => new HashSet<string> { "snow" },
            _ => null,
        };
        Assert.Equal(new[] { "highland" }, BrushListing.BiomesOf(mixed, Of));
        mixed.Entries.Add(new BrushEntry("pattern", "snowy", 1));
        Assert.Equal(new[] { "highland", "meadow", "snow" }, BrushListing.BiomesOf(mixed, Of).Order(StringComparer.Ordinal));
        Assert.Empty(BrushListing.BiomesOf(new Brush("y", "y", BrushSource.User), Of));
    }

    /// <summary>
    /// A brush's group and biomes are kept in its file.
    /// </summary>
    [Fact]
    public void GroupAndBiomesRoundTrip()
    {
        var b = new Brush("user.x", "X", BrushSource.User) { Group = "!core.mapeditor.brushes.group.rocks" };
        b.Biomes.Add("highland");
        b.Biomes.Add("snow");
        var back = Brush.FromXml(XElement.Parse(b.ToXml().ToString()), BrushSource.User)!;
        Assert.Equal((b.Group, "highland snow"), (back.Group, string.Join(' ', back.Biomes)));
        var plain = Brush.FromXml(XElement.Parse(new Brush("user.y", "Y", BrushSource.User).ToXml().ToString()), BrushSource.User)!;
        Assert.Null(plain.Group);
        Assert.Empty(plain.Biomes);
        Assert.Equal((b.Group, 2), (b.Copy("c", "C", BrushSource.User).Group, b.Copy("c", "C", BrushSource.User).Biomes.Count));
    }
}
