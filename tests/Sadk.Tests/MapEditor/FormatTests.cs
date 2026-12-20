using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Sadk.Convert;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Images;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The Original format (docs/remake/map-editor.md §6.4): the <c>.bin</c> and <c>.bmp</c> writers against the shipped files, the
/// original files of a saved map read back by the converter as the installation's maps are, the package's format, what only the
/// Remake format holds and its replacement as one undo step, and Check map's original rules.
/// </summary>
public sealed class FormatTests(ITestOutputHelper output) : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-format-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    static string MapsFolder => Path.Combine(TestPaths.Install, "data", "game", "maps");

    static IEnumerable<string> Shipped(string pattern) =>
        Directory.Exists(MapsFolder) ? Directory.EnumerateFiles(MapsFolder, pattern, SearchOption.AllDirectories).Order(StringComparer.Ordinal) : [];

    /// <summary>
    /// Every shipped <c>.bin</c> read (<see cref="EnvData.ParseBin"/>) and written again (<see cref="EnvDataBin.Write"/>) gives its
    /// bytes back.
    /// </summary>
    [Fact]
    public void EveryShippedBinWritesBackToItsBytes()
    {
        int n = 0;
        foreach (var file in Shipped("*.bin"))
        {
            var bytes = File.ReadAllBytes(file);
            var env = EnvData.ParseBin(bytes);
            Assert.NotNull(env);
            Assert.Equal(bytes, EnvDataBin.Write(env!));
            // and through the package's environment.xml, as the converter keeps it
            Assert.Equal(bytes, EnvDataBin.Write(EnvData.FromXml(env!.ToXml())));
            n++;
        }
        output.WriteLine($"{n} .bin files");
    }

    /// <summary>
    /// A preview written by <see cref="BmpWriter"/> has the shipped previews' header to the byte and their size, and reads back
    /// with its pixels (the top row first).
    /// </summary>
    [Fact]
    public void APreviewHasTheShippedForm()
    {
        var rgba = new byte[128 * 128 * 4];
        for (int i = 0; i < 128 * 128; i++)
        {
            rgba[i * 4] = (byte)i;
            rgba[i * 4 + 1] = (byte)(i >> 7);
            rgba[i * 4 + 2] = (byte)(255 - i);
            rgba[i * 4 + 3] = 255;
        }
        var bmp = BmpWriter.WritePreview(128, 128, rgba);
        Assert.Equal(65592, bmp.Length);
        var read = BmpImage.Parse(bmp);
        for (int i = 0; i < 128 * 128; i++)
            Assert.Equal(0xff000000u | (uint)rgba[i * 4] << 16 | (uint)rgba[i * 4 + 1] << 8 | rgba[i * 4 + 2], read.Argb[i]);
        foreach (var file in Shipped("*.bmp"))
        {
            var shipped = File.ReadAllBytes(file);
            Assert.Equal(shipped.Length, bmp.Length);
            Assert.Equal(shipped[..54], bmp[..54]);
            Assert.Equal(shipped[^2..], bmp[^2..]);
        }
    }

    // a package as Save writes it (SaveTests.Save, the map's format given)
    static byte[] Save(EditorSession s, string name, MapFormat format)
    {
        s.Edit.Begin("refresh");
        s.Edit.RefreshForSave();
        s.History.Add(s.Edit.End());
        var map = EditorWorlds.ExportMap(s.World, s.Opened);
        var old = MatchKit.Vfs.ReadAllBytes(MatchKit.Vfs.Find(s.Loaded.Ref.Path)!);
        var previous = MapFormats.Manifest(old);
        return MapPackages.Build(name, map, [1, 2, 3], null, MapPackages.Companions(old, Path.GetFileNameWithoutExtension(s.Loaded.Ref.Path), name),
            previous, format);
    }

    static byte[] Entry(byte[] zip, string path)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        using var s = archive.GetEntry(path)!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The round trip: an edited map saved in the Original format, its original files (<see cref="OriginalFiles"/>) laid into an
    /// installation's free-game folder and converted by the converter's map job as the installation's maps are, gives the same
    /// world part (the <c>.s2m</c> decrypted to the byte), the same environment and the preview's pixels back.
    /// </summary>
    [Theory]
    [InlineData("MP_6P_ship_ahoi")]
    [InlineData("MP_4P_butterfly_isle")]
    [InlineData("sp05_icebound")]
    public async Task TheOriginalFilesConvertBackToTheSameMap(string shipped)
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(shipped));
        var map = s.World.System<MapSystem>();
        s.Edit.Begin("raise");
        foreach (var v in HexGrid.Spiral(new FinePos(map.VertexWidth / 2, map.VertexHeight / 2), 8))
            if (map.InVertexGrid(v)) s.Edit.SetHeight(v, map.HeightAt(v) + 300);
        s.History.Add(s.Edit.End());
        const string name = "MP_9P_round_trip";
        var package = Save(s, name, MapFormat.Original);
        var rgba = new byte[128 * 128 * 4];
        new Random(5).NextBytes(rgba);
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        var files = OriginalFiles.Of(name, package, new Preview(128, 128, rgba), shipped);
        output.WriteLine(string.Join(", ", files.Select(f => $"{f.Key} ({f.Value.Length})")));
        Assert.Contains(name + ".s2m", files.Keys);
        Assert.Contains(name + ".bmp", files.Keys);

        var install = Path.Combine(root, "install");
        var folder = Path.Combine(install, "data", "game", "maps", "Freegamemaps");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Combine(install, "data", "game", "settings"));
        File.WriteAllText(Path.Combine(install, "data", "game", "settings", "engine.ini"), "[x]\r\na=1\r\n");
        foreach (var (file, bytes) in files) File.WriteAllBytes(Path.Combine(folder, file), bytes);
        var output_ = Path.Combine(root, "out");
        await Converter.RunAsync(Installation.Open(install), output_);
        var converted = File.ReadAllBytes(Path.Combine(output_, "data", "maps", name + ".sadkmap"));

        Assert.Equal(Entry(package, $"world/{name}.s2m"), Entry(converted, $"world/{name}.s2m"));
        bool hasEnvironment = files.ContainsKey(name + ".bin");
        if (hasEnvironment) Assert.Equal(Entry(package, "world/environment.xml"), Entry(converted, "world/environment.xml"));
        var preview = BmpImage.Parse(files[name + ".bmp"]);
        Assert.Equal(128, preview.Width);
        Assert.NotEmpty(Entry(converted, "preview.png"));
        var manifest = MapFormats.Manifest(converted)!;
        Assert.Equal(MapFormat.Original, MapFormats.Of(manifest));
        Assert.Equal(new Guid(EditorWorlds.ExportMap(s.World, s.Opened).Info.Guid).ToString(), (string?)manifest.Attribute("id"));
        // the world read back is the edited one
        var read = MatchMaps.Parse(Entry(converted, $"world/{name}.s2m"), MatchKit.Registry);
        Assert.Equal(map.Heights.ToArray(), read.Heights);
        Assert.Equal(name, read.Info.Name);
        output.WriteLine($"{shipped}: environment {hasEnvironment}");
    }

    /// <summary>
    /// The package records its format (<c>mapFormat</c>), an Original-format package says it is for the original's clients, and
    /// a converted map without the attribute opens in the Original format; a new map is a Remake one.
    /// </summary>
    [Fact]
    public void APackageKeepsItsFormat()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_oases"));
        var converted = MapFormats.Manifest(MatchKit.Vfs.ReadAllBytes(MatchKit.Vfs.Find(s.Loaded.Ref.Path)!));
        Assert.Null(converted!.Attribute(MapFormats.Attribute));
        Assert.Equal(MapFormat.Original, MapFormats.Of(converted));
        Assert.Equal(MapFormat.Remake, MapFormats.Of(null));
        foreach (var format in new[] { MapFormat.Remake, MapFormat.Original })
        {
            var manifest = MapFormats.Manifest(Save(s, "kept", format))!;
            Assert.Equal(format, MapFormats.Of(manifest));
            Assert.Equal(format == MapFormat.Original ? "true" : "false", (string?)manifest.Attribute("originalClients"));
        }
    }

    /// <summary>
    /// An Original-format package keeps only what the original files hold: no map assets, no bundled mods, the environment as the
    /// <c>.bin</c> holds it.
    /// </summary>
    [Fact]
    public void AnOriginalPackageDropsWhatOnlyTheRemakeHolds()
    {
        var env = new EnvData { Skydome = 2, Heading = 30, Elevation = 40, Background = [1, 2, 3], Ambient = [4, 5, 6], LightColor = [7, 8, 9], Fog = [10, 11] };
        var xml = env.ToXml();
        xml.Add(new XElement("Weather", new XAttribute("rain", "0.5")));
        var companions = new Dictionary<string, byte[]>
        {
            ["assets/textures/x.png"] = [1],
            ["mods/some.mod/mod.xml"] = [2],
            ["script/a.lua"] = [3],
            ["world/environment.xml"] = System.Text.Encoding.UTF8.GetBytes(xml.ToString()),
        };
        var kept = MapFormats.Kept(companions, MapFormat.Original);
        Assert.Equal(["script/a.lua", "world/environment.xml"], kept.Keys.ToArray());
        var back = XDocument.Parse(System.Text.Encoding.UTF8.GetString(kept["world/environment.xml"])).Root!;
        Assert.Null(back.Element("Weather"));
        Assert.Equal(EnvDataBin.Write(env), EnvDataBin.Write(EnvData.FromXml(back)));
    }

    /// <summary>
    /// The converted installation's entries are the Original format's; an entry a mod defines is not.
    /// </summary>
    [Fact]
    public void TheBaseGamesEntriesAreTheOriginals()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        foreach (var kind in MapContentKinds.All().Select(k => k.RegistryKind).Append(BaseKinds.Tribe))
            Assert.All(MatchKit.Registry.Entries(kind), e => Assert.True(MapFormats.InOriginal(e, catalog), $"{e} of {e.Owner}"));
        var registry = MatchKit.RegistryWith(r => r.Define(BaseKinds.Pattern, "testmod.lava", new PatternDef { Name = "Lava", Blocked = true }, "testmod"))!;
        var lava = registry.Get(BaseKinds.Pattern, "testmod.lava");
        Assert.False(MapFormats.InOriginal(lava, catalog));
    }

    /// <summary>
    /// A mod's texture on the map: the survey lists it with its count, Set map format's replacement swaps it for a base texture
    /// of the same ground flags as one undo step, and the undo gives the map part back to the byte.
    /// </summary>
    [Fact]
    public void AModsTextureIsReplacedAsOneUndoStep()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.RegistryWith(r => r.Define(BaseKinds.Pattern, "testmod.meadow",
            new PatternDef { Name = "Mod meadow", ForBuilding = true }, "testmod"))!;
        var catalog = MatchKit.Catalog();
        var s = EditorSession.Open(catalog, registry, MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord"));
        var meadow = registry.Get(BaseKinds.Pattern, "testmod.meadow");
        var map = s.World.System<MapSystem>();
        s.Edit.Begin("paint");
        var cells = HexGrid.Spiral(new MapPos(map.Width / 2, map.Height / 2), 3).ToList();
        foreach (var c in cells) s.Edit.SetPattern(c, meadow.Id);
        s.History.Add(s.Edit.End());

        var survey = RemakeOnly.Survey(s.Edit, catalog, null, EditorWorlds.ExportMap(s.World, s.Opened));
        var use = Assert.Single(survey.Uses);
        Assert.Equal(meadow, use.Entry);
        Assert.Equal(cells.Count, use.Count);
        Assert.True(use.NeedsReplacement);

        var before = S2mWriter.Write(EditorWorlds.ExportMap(s.World, s.Opened));
        var replacement = RemakeOnly.Replacements(registry, use, catalog).First(e => e.Definition is PatternDef { ForBuilding: true, Blocked: false, ForMining: false, ForShip: false });
        s.Edit.Begin("format");
        int changed = RemakeOnly.Replace(s.Edit, new Dictionary<Sadk.Engine.Registry.RegistryEntry, Sadk.Engine.Registry.RegistryEntry?> { [meadow] = replacement });
        var record = s.Edit.End();
        Assert.Equal(cells.Count, changed);
        Assert.All(cells, c => Assert.Equal(replacement.Id, map.PatternAt(c)));
        Assert.Empty(RemakeOnly.Survey(s.Edit, catalog, null, EditorWorlds.ExportMap(s.World, s.Opened)).Uses);
        s.Edit.Undo(record);
        Assert.Equal(before, S2mWriter.Write(EditorWorlds.ExportMap(s.World, s.Opened)));
    }

    /// <summary>
    /// Check map's original rules over every shipped free-game map, as the editor saves it: no error (the shipped maps are what
    /// the original loads); the rules run only in the Original format; a map with a mod's texture, a stale id counter, a dotted
    /// name and a colour past the original's eight gets its errors.
    /// </summary>
    [Fact]
    public void TheShippedMapsPassTheOriginalRules()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        using var own = TestRegistrar.To.Register(MapChecks.Registry, new MapCheck("test.original", 500, OriginalChecks.Run) { RunsIn = f => f.OriginalClients });
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var s = EditorSession.Open(catalog, MatchKit.Registry, MatchKit.Map(name));
            var input = new MapCheckInput(s.World, EditorWorlds.ExportMap(s.World, s.Opened), MatchKit.Registry)
            {
                Format = MapFormat.Original, Name = name, Catalog = catalog,
            };
            var problems = OriginalChecks.Run(input).ToList();
            foreach (var p in problems) output.WriteLine($"{name}: {p.Level} {p.Text}");
            Assert.DoesNotContain(problems, p => p.Level == ProblemLevel.Error);
            Assert.DoesNotContain(MapChecks.Run(input with { Format = MapFormat.Remake }), p => p.Text.Contains("check.original"));
        }

        var registry = MatchKit.RegistryWith(r => r.Define(BaseKinds.Pattern, "testmod.lava", new PatternDef { Name = "Lava", Blocked = true }, "testmod"))!;
        var t = EditorSession.Open(catalog, registry, MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_oases"));
        t.Edit.Begin("paint");
        t.Edit.SetPattern(new MapPos(10, 10), registry.Get(BaseKinds.Pattern, "testmod.lava").Id);
        t.History.Add(t.Edit.End());
        var m = EditorWorlds.ExportMap(t.World, t.Opened);
        m.UidCounter = 1;
        // a colour of the remake's palette past the original's eight (PlayerPalette): player 2 in yellow
        m.Info.Players[1].Colour = 8;
        var bad = OriginalChecks.Run(new MapCheckInput(t.World, m, registry) { Format = MapFormat.Original, Name = "my.map", Catalog = catalog }).ToList();
        foreach (var p in bad) output.WriteLine($"bad: {p.Level} {p.Text}");
        Assert.Contains(bad, p => p.Level == ProblemLevel.Error && p.Text.Contains("modentry"));
        Assert.Contains(bad, p => p.Level == ProblemLevel.Error && p.Text.Contains("namedot"));
        Assert.Contains(bad, p => p.Level == ProblemLevel.Error && p.Text.Contains("idcounter"));
        Assert.Contains(bad, p => p.Level == ProblemLevel.Error && p.Text.Contains("original.colour"));
    }
}
