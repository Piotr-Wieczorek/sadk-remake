using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Import;
using Core.MapEditor.Logic;
using Core.MapEditor.Objects;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// File, Import DnG map (docs/remake/map-editor.md §6.5; <see cref="DngImport"/>) over maps written in DnG's layout
/// (<see cref="DngTestMaps"/>) from a shipped map: read to its end, plain and in DnG's container; made a new map whose flags come
/// from AdK's textures, with its harbour pavement swapped, the ids AdK lacks reported and the triggers left out; a map that passes
/// Check map, saves in both formats and starts a match. The maps of DnG itself are read by <see cref="DngImportSampleTests"/>.
/// </summary>
public sealed class DngImportTests(ITestOutputHelper output) : IDisposable
{
    const string Shipped = "MP_2P_steinfjord";
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-dng-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    static int Id(string kind, string key) => MatchKit.Registry.Get(kind, key).Id;

    // the import's data as the editor reads it: core.mapeditor's assets
    internal static DngImportRules Rules()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("core.mapeditor", Path.Combine(LogicTests.Repo(), "src", "Base", "core.mapeditor", "assets")));
        return DngImportRules.Read(vfs, m => Assert.Fail(m));
    }

    // a shipped map as a DnG map maker could have made it: harbour pavement on a row of land cells, a texture and a doodad AdK
    // has not, a trigger, nations in the slots, the portal as the mission target, and flags in the file that are not AdK's
    static S2mMap DngLike(out int pavement, out MapPos unknownCell)
    {
        var m = MatchKit.Map(Shipped).Map;
        int pave = Id(BaseKinds.Pattern, "pattern_pavement");
        pavement = 0;
        unknownCell = default;
        for (int x = 20; x < 30; x++)
        {
            m.Patterns[30 * m.Width + x] = pave;
            pavement++;
        }
        unknownCell = new MapPos(40, 40);
        m.Patterns[40 * m.Width + 40] = 0x12345678;
        m.Doodads[0].Add(new Doodad { PropertyId = 0x0badf00d, Id = 99999, FinePos = new Cell(161, 161) });
        m.Triggers.Add(new MapTrigger(12345, 2, new Cell(10, 10), 3, true, "gate", 0, 1.5f));
        m.Info.Players[0] = (2, 3, 0, 1);
        m.Info.Players[1] = (1, 5, 1, 2);
        m.Info.WinCondition = 4;
        Array.Fill(m.GridStates, 0xffffffffu);
        return m;
    }

    /// <summary>
    /// The import leaves the object list's obsolete entries off the map and counts them: the geologist's water sign (the
    /// maintainer's tester, 2026-12-13).
    /// </summary>
    [Fact]
    public void TheImportLeavesTheWaterSignsOff()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var m = DngLike(out _, out _);
        m.Doodads[0].Add(new Doodad { PropertyId = 0x121aa343, Id = 99998, FinePos = new Cell(165, 165), Lifetime = 0 });
        m.Doodads[0].Add(new Doodad { PropertyId = 0x121aa343, Id = 99997, FinePos = new Cell(169, 165), Lifetime = 0 });
        var dng = DngMapReader.Parse(DngTestMaps.Write(m), DngImport.LifetimeOf(registry));
        var data = new ObjectData();
        data.Add(XDocument.Load(Path.Combine(LogicTests.Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "objects.xml")).Root);
        var (s, report) = DngImport.Convert(dng, "steinfjord_dng", MatchKit.Catalog(), registry, Rules() with { Obsolete = data.Obsolete });
        Assert.Contains(new DngImportLeftOut(DngImportKinds.Doodads, DngImportReasons.Obsolete, 2, "Water"), report.LeftOut);
        var doodads = s.World.System<Core.Game.Entities.DoodadSystem>();
        Assert.DoesNotContain(Enum.GetValues<Core.Game.Entities.DoodadClass>().SelectMany(doodads.Of), d => d.Type?.Key == "doodad_waterSign");
    }

    /// <summary>
    /// A map in DnG's layout reads to its end with every section, in the map infos of versions 7, 8 and 9, plain and in DnG's
    /// container; AdK's container, an AdK map's layout and a saved game of DnG are refused.
    /// </summary>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void AMapInDngsLayoutReadsToItsEnd(int version)
    {
        if (!MatchKit.Available) return;
        var m = DngLike(out _, out _);
        m.Info.PlayerNames[1] = "Erik";
        m.Info.SaveGeneration = 4;
        var lifetime = DngImport.LifetimeOf(MatchKit.Registry);
        var plain = DngTestMaps.Write(m, version, lifetime);
        var read = DngMapReader.Parse(plain, lifetime).Map;
        Assert.Equal(version, read.Info.Version);
        Assert.Equal(7, read.LogicVersion);
        Assert.Equal(m.Heights, read.Heights);
        Assert.Equal(m.Patterns, read.Patterns);
        Assert.Equal(m.GroundResources, read.GroundResources);
        Assert.Equal(m.Deposits.Count, read.Deposits.Count);
        Assert.Equal(m.Animals.Count, read.Animals.Count);
        Assert.Equal(m.Doodads.Select(l => l.Count), read.Doodads.Select(l => l.Count));
        Assert.Equal(m.Ambients, read.Ambients);
        Assert.Equal(m.Triggers, read.Triggers);
        Assert.Equal(m.Info.StartPositions, read.Info.StartPositions);
        Assert.Equal(m.Info.Players, read.Info.Players);
        Assert.Equal(version >= 8 ? "Erik" : "", read.Info.PlayerNames[1]);
        Assert.Equal(version >= 9 ? 4 : 0, read.Info.SaveGeneration);
        Assert.Equal(m.UidCounter, read.UidCounter);
        Assert.Equal(m.TickCounter, read.TickCounter);

        // in DnG's container, under any name of its own extension
        var blob = SadkContainer.Encrypt(plain, "island.s2m", ContainerGame.Dng);
        var (fromBlob, encrypted) = DngMapReader.Decrypt(blob, "Other Name.s2m");
        Assert.True(encrypted);
        Assert.Equal(plain, fromBlob);
        Assert.False(DngMapReader.Decrypt(plain, "x.s2m").Encrypted);
        var file = Path.Combine(root, "island.s2m");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(file, blob);
        var loaded = DngImport.Read(file, MatchKit.Registry);
        Assert.True(loaded.Encrypted);
        Assert.Equal(m.Patterns, loaded.Map.Patterns);

        // what is no DnG map
        Assert.Throws<InvalidDataException>(() => DngMapReader.Decrypt(SadkContainer.Encrypt(plain, "x.s2m"), "x.s2m"));
        Assert.Throws<InvalidDataException>(() => DngMapReader.Parse(S2mWriter.Write(MatchKit.Map(Shipped).Map), lifetime));
        // type 1 in the map's layout is a map (DnG's scripted maps); type 1 with a save's logic after it is a saved game
        m.Info.MapType = 1;
        Assert.Equal(m.Patterns, DngMapReader.Parse(DngTestMaps.Write(m, version, lifetime), lifetime).Map.Patterns);
        var save = DngTestMaps.Write(m, version, lifetime).Concat(new byte[] { 0x42, 0x53, 0x41, 0x56 }).ToArray();
        var refused = Assert.Throws<InvalidDataException>(() => DngMapReader.Parse(save, lifetime));
        Assert.Contains("saved game", refused.Message);
    }

    /// <summary>
    /// The import makes a new map: heights, textures and objects as the DnG map has them, the harbour pavement made sand and
    /// counted, a texture AdK lacks made the first ground, a doodad AdK lacks and the trigger left out and counted; the cells'
    /// flags derived from AdK's textures (the file's are not taken: the save's passes change none of them, the water is the
    /// shipped map's), the slots' nations left to the match setup, the portal target made none; no undo step before it.
    /// </summary>
    [Fact]
    public void ADngMapBecomesANewMap()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var shipped = MatchKit.Map(Shipped).Map;
        var dng = DngMapReader.Parse(DngTestMaps.Write(DngLike(out int pavement, out var unknownCell)), DngImport.LifetimeOf(registry));
        var (s, report) = DngImport.Convert(dng, "steinfjord_dng", MatchKit.Catalog(), registry, Rules());
        foreach (var c in report.Converted) output.WriteLine($"converted {c}");
        foreach (var c in report.Swapped) output.WriteLine($"swapped {c}");
        foreach (var c in report.LeftOut) output.WriteLine($"left out {c}");
        Assert.NotEmpty(report.Lines());
        var map = s.World.System<MapSystem>();

        Assert.True(s.IsNew);
        Assert.Equal("steinfjord_dng", s.Name);
        Assert.False(s.History.CanUndo);
        Assert.Equal((shipped.Width, shipped.Height), (map.Width, map.Height));
        Assert.Equal(shipped.Heights, map.Heights.ToArray());
        int pave = Id(BaseKinds.Pattern, "pattern_pavement"), stones = Id(BaseKinds.Pattern, "pattern_sand1");
        Assert.DoesNotContain(pave, map.Patterns.ToArray());
        for (int x = 20; x < 30; x++)
        {
            // DnG's pavement is a building spot, and so is what it becomes
            Assert.Equal(stones, map.PatternAt(new MapPos(x, 30)));
            Assert.True(map.HasBits(new MapPos(x, 30), GridBits.Buildable));
        }
        Assert.Equal(NewMaps.Grounds(registry)[0].Id, map.PatternAt(unknownCell));
        Assert.Contains(new DngImportSwap(DngImportKinds.Textures, "pattern_pavement", "pattern_sand1", pavement), report.Swapped);
        Assert.Contains(new DngImportSwap(DngImportKinds.Textures, "0x12345678", NewMaps.Grounds(registry)[0].Key, 1), report.Swapped);
        Assert.Contains(new DngImportLeftOut(DngImportKinds.Doodads, DngImportReasons.Unknown, 1, "0x0badf00d"), report.LeftOut);
        Assert.Contains(report.LeftOut, l => l is { Kind: DngImportKinds.Triggers, Count: 1, Detail: "gate" });
        Assert.Contains(report.LeftOut, l => l is { Kind: DngImportKinds.Tribes, Count: 2 });

        // the flags are AdK's: none of the file's, the water where the shipped map has it, nothing for the save's passes to do
        Assert.DoesNotContain(0xffffffffu, map.GridStates.ToArray());
        var opened = EditorSession.Open(MatchKit.Catalog(), registry, MatchKit.Map(Shipped)).World.System<MapSystem>();
        int differ = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                if (map.HasBits(c, GridBits.Water) != opened.HasBits(c, GridBits.Water)) differ++;
            }
        Assert.Equal(0, differ);
        var bits = map.GridStates.ToArray();
        s.Edit.Begin("refresh");
        s.Edit.RefreshForSave();
        Assert.True(s.Edit.End().IsEmpty);

        // the objects: every one converted or counted
        Assert.Equal(shipped.Deposits.Count, report.ConvertedOf(DngImportKinds.Deposits) + report.LeftOutOf(DngImportKinds.Deposits));
        Assert.Equal(shipped.Animals.Count, report.ConvertedOf(DngImportKinds.Animals) + report.LeftOutOf(DngImportKinds.Animals));
        Assert.Equal(shipped.Doodads.Sum(l => l.Count) + 1, report.ConvertedOf(DngImportKinds.Doodads) + report.LeftOutOf(DngImportKinds.Doodads));
        Assert.Equal(shipped.Ambients.Count, report.ConvertedOf(DngImportKinds.Ambients) + report.LeftOutOf(DngImportKinds.Ambients));
        Assert.Equal(shipped.Deposits.Count, report.ConvertedOf(DngImportKinds.Deposits));
        Assert.Equal(shipped.Animals.Count, report.ConvertedOf(DngImportKinds.Animals));
        Assert.Equal(shipped.Info.StartPositions.Select(c => new MapPos(c.X, c.Y)), s.Edit.StartPositions);

        // the map info: the nations left to the setup, colours and teams kept, the portal made none
        var info = EditorWorlds.ExportMap(s.World, s.Opened).Info;
        Assert.All(info.Players, p => Assert.Equal(-1, p.Tribe));
        Assert.Equal((3, 0, 1), (info.Players[0].Colour, info.Players[0].Team, info.Players[0].Ai));
        Assert.Equal(0, info.WinCondition);
        Assert.True(info.GuidValid);
        Assert.NotEqual(shipped.Info.Guid, info.Guid);
        Assert.Equal(15, info.Version);
        Assert.NotEmpty(info.InitialGoods);
        Assert.NotEmpty(info.Sacrifices);
        Assert.Equal(bits.Length, map.GridStates.Length);
    }

    /// <summary>
    /// The imported map passes Check map without an error, is saved as a remake package and in the Original format's files
    /// (which pass its rules), reads back, and a match starts on it and runs.
    /// </summary>
    [Fact]
    public void AnImportedMapPassesCheckMapSavesAndPlays()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var catalog = MatchKit.Catalog();
        var dng = DngMapReader.Parse(DngTestMaps.Write(DngLike(out _, out _)), DngImport.LifetimeOf(registry));
        var (s, _) = DngImport.Convert(dng, "steinfjord_dng", catalog, registry, Rules());
        s.Edit.Begin("refresh");
        s.Edit.RefreshForSave();
        s.History.Add(s.Edit.End());
        var exported = EditorWorlds.ExportMap(s.World, s.Opened);
        var input = new MapCheckInput(s.World, exported, registry) { Name = "steinfjord_dng", Catalog = catalog };
        var problems = new List<MapProblem>([.. MapChecks.Starts(input), .. MapChecks.MapInfo(input), .. MapChecks.Harbours(input), .. MapChecks.Objects(input)]);
        foreach (var p in problems) output.WriteLine($"{p.Level}: {p.Text} {p.Cell}");
        Assert.DoesNotContain(problems, p => p.Level == ProblemLevel.Error);
        var original = OriginalChecks.Run(input with { Format = MapFormat.Original }).ToList();
        foreach (var p in original) output.WriteLine($"original {p.Level}: {p.Text}");
        Assert.DoesNotContain(original, p => p.Level == ProblemLevel.Error);

        var remake = MapPackages.Build("steinfjord_dng", exported, null, null, new Dictionary<string, byte[]>(), null);
        var originalPackage = MapPackages.Build("steinfjord_dng", exported, null, null, new Dictionary<string, byte[]>(), null, MapFormat.Original);
        var files = OriginalFiles.Of("steinfjord_dng", originalPackage, new Preview(4, 4, new byte[64]));
        Assert.Contains("steinfjord_dng.s2m", files.Keys);
        Assert.Same(ContainerGame.Adk, SadkContainer.GameOf(files["steinfjord_dng.s2m"]));
        var back = MatchMaps.Parse(SadkContainer.Decrypt(files["steinfjord_dng.s2m"], "steinfjord_dng.s2m"), registry);
        Assert.Equal(exported.Patterns, back.Patterns);

        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "steinfjord_dng.sadkmap"), remake);
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, root));
        var loaded = MatchMaps.Load(vfs, registry, EditorMaps.LogicalPath("steinfjord_dng"));
        Assert.Equal(exported.Heights, loaded.Map.Heights);
        var world = MatchKit.Build(loaded, MatchSetups.ForMap(loaded, registry, "human:bavarians,computer:scots"), catalog);
        var host = MatchKit.Host(world);
        host.Step(50);
        Assert.Equal(49, world.Tick);
    }

    /// <summary>
    /// The import's data: the harbour pavement's swap and the presets it offers from core.mapeditor's file, every line naming
    /// entries the registry has; a mod's file replaces a line of the same texture and takes a line or an offer away.
    /// </summary>
    [Fact]
    public void TheImportsDataReadsAndAModChangesIt()
    {
        var rules = Rules();
        var line = Assert.Single(rules.Swaps);
        Assert.Equal(("pattern_pavement", "pattern_sand1"), (line.From, line.To));
        Assert.Equal(["core.mapeditor.swap.preset.dng.gems", "core.mapeditor.swap.preset.dng.salt"], rules.Offers);
        foreach (var id in rules.Offers) Assert.NotEmpty(Swaps.FromXml(LogicTests.Preset(SwapDialog.Kind, id)));
        if (MatchKit.Available)
        {
            Assert.True(MatchKit.Registry.TryGet(BaseKinds.Pattern, line.From, out _));
            Assert.True(MatchKit.Registry.TryGet(BaseKinds.Pattern, line.To, out _));
            foreach (var id in rules.Offers)
                foreach (var l in Swaps.FromXml(LogicTests.Preset(SwapDialog.Kind, id)))
                {
                    Assert.True(MatchKit.Registry.TryGet(BaseKinds.Good, l.From, out _), l.From);
                    Assert.True(MatchKit.Registry.TryGet(BaseKinds.Good, l.To, out _), l.To);
                }
        }
        var changed = rules.With(XElement.Parse("""
            <DngImport>
              <Swap kind="core.mapeditor.logic.textures" from="pattern_pavement" to="pattern_meadow"/>
              <Offer preset="core.mapeditor.swap.preset.dng.salt" remove="true"/>
            </DngImport>
            """));
        Assert.Equal("pattern_meadow", Assert.Single(changed.Swaps).To);
        Assert.Equal(["core.mapeditor.swap.preset.dng.gems"], changed.Offers);
        Assert.Empty(changed.With(XElement.Parse("""<DngImport><Swap kind="core.mapeditor.logic.textures" from="pattern_pavement" remove="true"/></DngImport>""")).Swaps);
    }

    /// <summary>
    /// The map info's upgrades of an older version (<c>MapInfo::Load</c> S 0052bd40): a tribe's starting goods of another tribe's
    /// kind (gemstones of the Scots in the Bavarians' list) become the tribe's own of the same mining good
    /// (<c>NormalizeInitialGoodsForTribes</c> S 0052a670), a good the tribe cannot use goes, the tribe's own stay.
    /// </summary>
    [Fact]
    public void AnOlderMapInfoIsUpgradedAsTheOriginalDoes()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        int bav = Id(BaseKinds.Tribe, "bavarians");
        int gemsScots = Id(BaseKinds.Good, "gemstonesScots"), gemsBav = Id(BaseKinds.Good, "gemstonesBav");
        var tribe = (TribeDef)registry.Get(BaseKinds.Tribe, "bavarians").Definition!;
        var own = tribe.Goods.First(g => g.Entry is not null).Entry!.Id;
        var info = new MapInfo();
        info.InitialGoods[bav] = [(own, 7), (gemsScots, 5)];
        MapInfoUpgrades.NormalizeInitialGoods(info, registry);
        Assert.Contains((own, 7), info.InitialGoods[bav]);
        Assert.Contains((gemsBav, 5), info.InitialGoods[bav]);
        Assert.DoesNotContain(info.InitialGoods[bav], e => e.Good == gemsScots);

        // a map info of version 9 gets the tribes' goods and sacrifices, normalized
        var old = new MapInfo();
        MapInfoUpgrades.Apply(old, 9, registry);
        Assert.NotEmpty(old.InitialGoods);
        Assert.NotEmpty(old.Sacrifices);
        var v15 = new MapInfo();
        v15.InitialGoods[bav] = [(gemsScots, 5)];
        MapInfoUpgrades.Apply(v15, 15, registry);
        Assert.Equal([(gemsScots, 5)], v15.InitialGoods[bav]);
    }
}
