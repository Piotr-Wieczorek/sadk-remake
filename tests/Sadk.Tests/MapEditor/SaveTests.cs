using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map package the editor saves (docs/remake/map-editor.md §6, version 1; <see cref="MapPackages"/>): an edited map read back
/// gives the edit, carries over what the package it came from had, and the game starts a match on it; File, New's empty map
/// (<see cref="NewMaps"/>) is consistent and round-trips too.
/// </summary>
public sealed class SaveTests(ITestOutputHelper output) : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-save-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    // a package as Save writes it (EditorView.PackageBytes without the view): the world's map part after the save's passes, the
    // opened package's companions and manifest
    static byte[] Save(EditorSession s, string name, XElement? editor = null)
    {
        s.Edit.Begin("refresh");
        s.Edit.RefreshForSave();
        s.History.Add(s.Edit.End());
        var map = EditorWorlds.ExportMap(s.World, s.Opened);
        var old = MatchKit.Vfs.ReadAllBytes(MatchKit.Vfs.Find(s.Loaded.Ref.Path)!);
        using var zip = new ZipArchive(new MemoryStream(old), ZipArchiveMode.Read);
        using var manifest = zip.GetEntry("map.xml")!.Open();
        var previous = XDocument.Load(manifest).Root;
        return MapPackages.Build(name, map, [1, 2, 3], editor, MapPackages.Companions(old, Path.GetFileNameWithoutExtension(s.Loaded.Ref.Path), name), previous);
    }

    // the package as the game finds it: a saved maps' folder mounted as the editor mounts it
    LoadedMap Read(string name, byte[] package, out VirtualFileSystem vfs)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"), package);
        vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath(name));
    }

    /// <summary>
    /// An edited map saved under a new name and read back: its heights are the edit's, its derived bits the passes', its manifest
    /// names the map (a new version 1 under a new name, the player count, the size, s2m), its environment and texts came along,
    /// the editor's file reads back, and the content hash is the converter's rule.
    /// </summary>
    [Fact]
    public void ASavedMapReadsBackAsEdited()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = s.World.System<MapSystem>();
        s.Edit.Begin("raise");
        var centre = new FinePos(map.VertexWidth / 2, map.VertexHeight / 2);
        foreach (var v in HexGrid.Spiral(centre, 6))
            if (map.InVertexGrid(v)) s.Edit.SetHeight(v, map.HeightAt(v) + 400);
        s.History.Add(s.Edit.End());
        var editor = new XElement("Editor", new XAttribute("version", 1), new XElement("Part", new XAttribute("id", "test.part"), new XElement("Marks", "1 2 3")));
        var package = Save(s, "steinfjord_edited", editor);

        var loaded = Read("steinfjord_edited", package, out var vfs);
        using (vfs)
        {
            Assert.Equal("steinfjord_edited", loaded.Map.Info.Name);
            Assert.Equal(map.Width, loaded.Map.Width);
            Assert.Equal(map.Heights.ToArray(), loaded.Map.Heights);
            Assert.Equal(map.GridStates.ToArray(), loaded.Map.GridStates);
            Assert.Equal(map.Info.StartPositions.Count, loaded.Map.Info.StartPositions.Count);

            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            output.WriteLine(string.Join(", ", names));
            Assert.Contains("world/steinfjord_edited.s2m", names);
            Assert.Contains("world/environment.xml", names);
            Assert.Contains("locale/de/map.txt", names);
            Assert.Contains("preview.png", names);
            Assert.Contains(MapPackages.EditorFile, names);
            Assert.DoesNotContain(names, n => n.StartsWith("world/", StringComparison.Ordinal) && n.EndsWith(".s2m", StringComparison.Ordinal)
                                                  && n != "world/steinfjord_edited.s2m");
            using var m = zip.GetEntry("map.xml")!.Open();
            var manifest = XDocument.Load(m).Root!;
            Assert.Equal("steinfjord_edited", (string?)manifest.Attribute("name"));
            Assert.Equal("1", (string?)manifest.Attribute("version"));
            Assert.Equal(MapPackages.S2mFormat, (string?)manifest.Attribute("format"));
            Assert.Equal(map.Info.StartPositions.Count.ToString(), (string?)manifest.Attribute("players"));
            var files = zip.Entries.Where(e => e.FullName != "map.xml").ToDictionary(e => e.FullName, e =>
            {
                using var x = e.Open();
                using var ms = new MemoryStream();
                x.CopyTo(ms);
                return ms.ToArray();
            });
            Assert.Equal(MapPackages.ContentHash(files), (string?)manifest.Attribute("contentHash"));
            var read = MapPackages.ReadEditorXml(package);
            Assert.Equal("1 2 3", read?.Element("Part")?.Element("Marks")?.Value);
        }
    }

    /// <summary>
    /// The same map saved twice gives the same bytes (entries in name order with a fixed time), so a save that changed nothing
    /// changes no file.
    /// </summary>
    [Fact]
    public void SavingTwiceGivesTheSameBytes()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        Assert.Equal(Save(s, "again"), Save(s, "again"));
    }

    /// <summary>
    /// The game starts a free game on a saved, edited map: the world builds from the package (headquarters at the start positions,
    /// the map's script) and runs 50 ticks.
    /// </summary>
    [Fact]
    public void TheGameStartsAMatchOnASavedMap()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = s.World.System<MapSystem>();
        s.Edit.Begin("lower");
        foreach (var v in HexGrid.Spiral(new FinePos(40, 40), 5))
            if (map.InVertexGrid(v)) s.Edit.SetHeight(v, map.HeightAt(v) - 300);
        s.History.Add(s.Edit.End());
        var loaded = Read("steinfjord_played", Save(s, "steinfjord_played"), out var vfs);
        using (vfs)
        {
            var world = MatchKit.Build(loaded, MatchSetups.ForMap(loaded, MatchKit.Registry));
            var host = MatchKit.Host(world);
            host.Step(50);
            Assert.Equal(49, world.Tick);
            var buildings = new List<EntityId>();
            var played = world.System<MapSystem>();
            world.Query(EntityKind.Building, new GridRect(0, 0, played.Width - 1, played.Height - 1), buildings);
            output.WriteLine($"{buildings.Count} buildings after 50 ticks");
            Assert.True(buildings.Count >= 2);
        }
    }

    /// <summary>
    /// File, New: an empty map of the meadow is consistent at once (the save's passes change none of its bits), carries every
    /// tribe's starting goods and sacrifices (a version-15 map info must) and its own identity, and reads back as written.
    /// </summary>
    [Fact]
    public void ANewMapIsConsistentAndReadsBack()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        int ground = NewMaps.Grounds(registry)[0].Id;
        var created = NewMaps.Create(registry, "blank", 64, 48, ground);
        Assert.True(created.Info.GuidValid);
        Assert.NotEmpty(created.Info.InitialGoods);
        Assert.NotEmpty(created.Info.Sacrifices);
        var s = NewMaps.Session(MatchKit.Catalog(), registry, created);
        var map = s.World.System<MapSystem>();
        var bits = map.GridStates.ToArray();
        s.Edit.Begin("refresh");
        s.Edit.RefreshForSave();
        Assert.True(s.Edit.End().IsEmpty);
        Assert.Equal(bits, map.GridStates.ToArray());

        var exported = EditorWorlds.ExportMap(s.World, s.Opened);
        var package = MapPackages.Build("blank", exported, null, null, new Dictionary<string, byte[]>(), null);
        var loaded = Read("blank", package, out var vfs);
        using (vfs)
        {
            Assert.Equal(64, loaded.Map.Width);
            Assert.Equal(48, loaded.Map.Height);
            Assert.All(loaded.Map.Patterns, p => Assert.Equal(ground, p));
            Assert.Equal(created.Info.Guid, loaded.Map.Info.Guid);
            Assert.Equal(created.Info.InitialGoods.Keys.Order(), loaded.Map.Info.InitialGoods.Keys.Order());
        }
    }

    /// <summary>
    /// A saved map is offered by the free game: the edited copy of a free-game map under its own name and a new map from File,
    /// New, both in the saved maps' folder as the editor mounts it, are in the list the free game's Select map shows
    /// (<see cref="Core.Game.Rendering.FreeGame.FreeGameMaps.List"/>), with their player counts and sizes.
    /// </summary>
    [Fact]
    public void ASavedMapIsOfferedByTheFreeGame()
    {
        if (!MatchKit.Available) return;
        var edited = Save(EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord")), "steinfjord_mine");
        var registry = MatchKit.Registry;
        var created = NewMaps.Create(registry, "blank_mine", 64, 48, NewMaps.Grounds(registry)[0].Id);
        var s = NewMaps.Session(MatchKit.Catalog(), registry, created);
        s.Edit.Begin("start");
        s.Edit.AddStartPosition(new MapPos(20, 20));
        s.History.Add(s.Edit.End());
        var blank = MapPackages.Build("blank_mine", EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null);

        Read("steinfjord_mine", edited, out var first);
        first.Dispose();
        Read("blank_mine", blank, out var vfs);
        using (vfs)
        {
            var maps = Core.Game.Rendering.FreeGame.FreeGameMaps.List(vfs, "en", "en");
            var mine = Assert.Single(maps, m => m.Path == EditorMaps.LogicalPath("steinfjord_mine"));
            Assert.Equal(2, mine.Players);
            var made = Assert.Single(maps, m => m.Path == EditorMaps.LogicalPath("blank_mine"));
            Assert.Equal((1, 64, 48), (made.Players, made.Width, made.Height));
        }
    }

    /// <summary>
    /// A save is one operation: when what is written beside the package fails, the old package stays whole and no staged file is
    /// left; when it works, the package is the new one.
    /// </summary>
    [Fact]
    public void AFailingSecondWriteLeavesTheOldPackage()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sadk-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = EditorMaps.Write(folder, "old", [1, 2, 3]);
            Assert.Throws<InvalidDataException>(() => EditorMaps.Write(folder, "old", [9, 9], () => throw new InvalidDataException("no s2m")));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
            Assert.Equal([file], Directory.GetFiles(folder));
            EditorMaps.Write(folder, "old", [9, 9], () => { });
            Assert.Equal([9, 9], File.ReadAllBytes(file));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// A map's name as a file name: the characters <c>GameFile_Save</c> replaces, and the two it leaves that Windows refuses.
    /// </summary>
    [Theory]
    [InlineData("my map", "my map")]
    [InlineData("a/b:c*d?e<f>g\\h", "a_b_c_d_e_f_g_h")]
    [InlineData("quote\"pipe|", "quote_pipe_")]
    [InlineData("  dots... ", "dots")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("Com3", "_Com3")]
    [InlineData("console", "console")]
    [InlineData("lpt10", "lpt10")]
    public void NamesAreSafeFileNames(string name, string expected) => Assert.Equal(expected, EditorMaps.Sanitize(name));
}
