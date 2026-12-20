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
/// The brush list (docs/remake/map-editor.md §4.2): the mods' brushes (core.mapeditor's 68 among them; the original's scatter
/// presets of <c>scripts\editor\scatter.lua</c> are not brushes), a brush's file, and the user's brushes kept in their folder.
/// </summary>
public sealed class BrushTests(ITestOutputHelper output) : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-brushes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>
    /// The installation's <c>scatter.lua</c> (the original editor's five scatter presets: Stones, Trees, Grass, Cactus, Animals) is
    /// not read as brushes: the tester asked for them to go (sadk-remake issue 2), core.mapeditor's brushes cover them.
    /// </summary>
    [Fact]
    public void TheOriginalsScatterPresetsAreNoBrushes()
    {
        if (!MatchKit.Available) return;
        Assert.NotNull(MatchKit.Vfs.Find("game/scripts/editor/scatter.lua"));
        var store = BrushStore.Load(MatchKit.Vfs, MatchKit.Registry, folder, _ => { });
        Assert.DoesNotContain(store.All, b => b.Id.StartsWith("original.", StringComparison.Ordinal));
        Assert.DoesNotContain(store.All, b => b.Name is "Stones" or "Trees" or "Grass" or "Cactus" or "Animals");
    }

    /// <summary>
    /// A brush's file holds its id, name, form, size, entries and the categories' strengths, and reads back as it was written.
    /// </summary>
    [Fact]
    public void ABrushFileRoundTrips()
    {
        var b = new Brush("user.birches", "Birches", BrushSource.User) { Form = BrushForms.SpreadId, Size = 9 };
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
    /// changed mod's brush becomes the user's copy, which wins, and deleting the copy brings the mod's back; a mod's brush itself
    /// cannot be deleted.
    /// </summary>
    [Fact]
    public void TheUsersBrushesAreKeptInTheirFolder()
    {
        using var vfs = TreesMod();
        var store = Empty(folder, vfs);
        int shipped = store.All.Count;
        var made = store.Create("My brush");
        made.Entries.Add(new BrushEntry(BaseKinds.Deposit, "tree_02", 1));
        store.Save(made);
        var copy = store.Duplicate(made, "My brush 2");
        Assert.NotEqual(made.Id, copy.Id);
        var trees = store.Get("mymod.trees")!;
        Assert.False(store.Delete(trees));
        Assert.False(store.IsChangedCopy(trees));
        trees.Size = 12;
        store.Save(trees);
        Assert.Equal(BrushSource.User, trees.Source);
        Assert.True(store.IsChangedCopy(trees));
        Assert.False(store.IsChangedCopy(made));
        Assert.Equal(Brush.DefaultSize, store.Below("mymod.trees")!.Size);

        var again = Empty(folder, vfs);
        Assert.Equal(shipped + 2, again.All.Count);
        Assert.Equal(new BrushEntry(BaseKinds.Deposit, "tree_02", 1), Assert.Single(again.Get(made.Id)!.Entries));
        Assert.NotNull(again.Get(copy.Id));
        var changed = again.Get("mymod.trees")!;
        Assert.Equal((12, BrushSource.User), (changed.Size, changed.Source));
        Assert.True(again.Delete(changed));
        var restored = again.Get("mymod.trees")!;
        Assert.Equal((Brush.DefaultSize, BrushSource.Mod), (restored.Size, restored.Source));
        Assert.True(again.Delete(again.Get(copy.Id)!));
        Assert.Null(again.Get(copy.Id));
        Assert.Equal(made.Id + ".xml", Path.GetFileName(Assert.Single(Directory.GetFiles(folder, "*.xml"))));
    }

    /// <summary>
    /// A mod ships brushes as <c>mapeditor/brushes/*.xml</c>.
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
        Assert.Equal(("mymod.rocks", BrushSource.Mod, BrushForms.SpreadId, 3f), (b.Id, b.Source, b.Form, b.Entries[0].Weight));
    }

    /// <summary>
    /// A user folder that cannot be written: Create, Save and Delete log the reason and do not throw into the interface, and a
    /// delete that fails leaves the brush as it was.
    /// </summary>
    [Fact]
    public void AFolderThatCannotBeWrittenIsLoggedNotThrown()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        var user = Path.Combine(folder, "user");
        var lines = new List<string>();
        var store = BrushStore.Load(new VirtualFileSystem(), new Sadk.Engine.Registry.Registry(), user, lines.Add);
        var made = store.Create("Stones");
        Assert.Single(Directory.GetFiles(user, "*.xml"));
        var mode = File.GetUnixFileMode(user);
        File.SetUnixFileMode(user, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var other = store.Create("Other");
            Assert.NotEmpty(lines);
            made.Name = "Renamed";
            store.Save(made);
            Assert.False(store.Delete(made));
            Assert.Same(made, store.Get(made.Id));
            Assert.Single(Directory.GetFiles(user, "*.xml"));
            Assert.NotNull(other);
        }
        finally
        {
            File.SetUnixFileMode(user, mode);
        }
        Assert.True(store.Delete(made));
        Assert.Null(store.Get(made.Id));
    }

    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static BrushStore Empty(string folder, VirtualFileSystem? vfs = null) =>
        BrushStore.Load(vfs ?? new VirtualFileSystem(), new Sadk.Engine.Registry.Registry(), folder, _ => { });

    // a mod with one brush, "mymod.trees" of the scatter form and the default size, beside the user folder
    VirtualFileSystem TreesMod()
    {
        var mod = Path.Combine(folder, "treesmod");
        Directory.CreateDirectory(Path.Combine(mod, "mapeditor", "brushes"));
        File.WriteAllText(Path.Combine(mod, "mapeditor", "brushes", "trees.xml"),
            """<Brushes><Brush id="mymod.trees" name="Trees" form="scatter"><Entry kind="deposit" key="tree_01" weight="0.2"/></Brush></Brushes>""");
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("mymod", mod));
        return vfs;
    }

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

        using var vfs = TreesMod();
        var full = Empty(folder, vfs);
        var trees = full.Get("mymod.trees")!;
        trees.Name = "My trees";
        full.Save(trees);
        Assert.Equal("mymod.trees", trees.Id);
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
            Assert.All(groups.Append("mods").Append("yours"), g => Assert.Contains($"!core.mapeditor.brushes.group.{g}\t", texts));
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
        // the named groups by name, then the sources' groups in their own order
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
