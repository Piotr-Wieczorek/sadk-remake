using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Resize;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The sections of the remake's map format (docs/remake/map-editor.md §6): a mod's own section written by the editor's save and
/// read back by the world built from the package, the one of a mod that is not loaded kept to the byte, the map's reference, the
/// resize, the Original format, and core.game's first section, the fixed tribes.
/// </summary>
public sealed class SectionTests : IDisposable
{
    /// <summary>
    /// A mod's system with a section of its own: beacons on cells.
    /// </summary>
    [SimSystem("test.beacons")]
    sealed class Beacons : SimSystem, IMapSectionSource
    {
        public static readonly MapSectionType Type = new("test.beacons", 2);

        public List<MapPos> Cells { get; } = new();

        public IReadOnlyList<MapSectionType> SectionTypes => [Type];

        public override void Build(WorldBuildPhase phase, WorldBuild build)
        {
            if (phase == WorldBuildPhase.LoadMap && build.Section(Type.Id) is { } s) Cells.AddRange(Read(s));
        }

        static IEnumerable<MapPos> Read(MapSection s) =>
            s.Root.Elements("Beacon").Select(e => new MapPos((int)e.Attribute("x")!, (int)e.Attribute("y")!));

        static IEnumerable<XElement> Write(IEnumerable<MapPos> cells) =>
            cells.Select(c => new XElement("Beacon", new XAttribute("x", c.X), new XAttribute("y", c.Y)));

        public IEnumerable<XElement> ExportSection(MapSectionType type) => Write(Cells);

        public IEnumerable<XElement> MoveSection(MapSection section, IMapMove move) =>
            Write(Read(section).Select(move.Cell).OfType<MapPos>());
    }

    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-sections-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static SimulationCatalog WithBeacons => MatchKit.Catalog(SimulationSource.Of("test", typeof(Beacons)));

    static EditorSession Open(SimulationCatalog catalog, LoadedMap map) => EditorSession.Open(catalog, MatchKit.Registry, map);

    static byte[] Save(EditorSession s, string name, MapFormat format = MapFormat.Remake) =>
        MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null, format);

    LoadedMap Read(string name, byte[] package)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"), package);
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath(name));
    }

    static byte[]? File_(byte[] package, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        if (zip.GetEntry(path) is not { } e) return null;
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// What a mod's system holds is written as its section and is back in the world built from the package; without the mod the map
    /// opens, says so, and its save keeps the section's file to the byte; a map without sections has the reference it always had.
    /// </summary>
    [Fact]
    public void AModsSectionComesBackAndIsKeptWithoutTheMod()
    {
        if (!MatchKit.Available) return;
        var plain = MatchKit.Map("MP_2P_steinfjord");
        Assert.Empty(plain.Map.Sections);
        var s = Open(WithBeacons, plain);
        s.World.System<Beacons>().Cells.AddRange([new MapPos(7, 9), new MapPos(20, 3)]);
        var package = Save(s, "beacons");
        var loaded = Read("beacons", package);
        var section = Assert.Single(loaded.Map.Sections);
        Assert.Equal(("test.beacons", "test", 2), (section.Id, section.Owner, section.Version));

        var again = Open(WithBeacons, loaded);
        Assert.Equal([new MapPos(7, 9), new MapPos(20, 3)], again.World.System<Beacons>().Cells);
        Assert.Empty(again.World.KeptSections);

        var without = Open(MatchKit.Catalog(), loaded);
        Assert.Equal("test.beacons", Assert.Single(without.World.KeptSections).Id);
        Assert.Contains(without.World.BuildWarnings, w => w.Contains("belongs to test", StringComparison.Ordinal));
        Assert.Equal(File_(package, section.Path), File_(Save(without, "beacons"), section.Path));

        // the same world part with and without the section: two maps to a setup and a replay
        s.World.System<Beacons>().Cells.Clear();
        var none = Read("beacons", Save(s, "beacons"));
        Assert.Empty(none.Map.Sections);
        Assert.NotEqual(none.Ref.ContentHash, loaded.Ref.ContentHash);
        var s2m = File_(package, "world/beacons.s2m")!;
        Assert.Equal(System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s2m)).ToLowerInvariant(), none.Ref.ContentHash);
    }

    /// <summary>
    /// A section in a form newer than its owner reads is neither read nor replaced; one that is no section is refused by its path,
    /// and so is a file with a document type.
    /// </summary>
    [Fact]
    public void ANewerSectionIsKeptAndABrokenOneRefused()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var newer = MapSection.Make("test.beacons", "test", 3, [new XElement("Tower")]);
        map.Map.Sections.Put(newer);
        var s = Open(WithBeacons, map);
        Assert.Empty(s.World.System<Beacons>().Cells);
        s.World.System<Beacons>().Cells.Add(new MapPos(1, 1));
        Assert.Contains(s.World.BuildWarnings, w => w.Contains("newer", StringComparison.Ordinal));
        Assert.Equal(newer.Bytes, EditorWorlds.ExportMap(s.World, s.Opened).Sections.Find("test.beacons")!.Bytes);

        Assert.Null(MapSection.Read("world/environment.xml", () => throw new InvalidOperationException()));
        foreach (var text in new[] { "<Other/>", "<Section", "<!DOCTYPE a [<!ENTITY b \"c\">]><Section>&b;</Section>", "<Section version=\"x\"/>" })
            Assert.Contains("world/sections/a.b.xml",
                Assert.Throws<InvalidDataException>(() => MapSection.Read("world/sections/a.b.xml", () => Encoding.UTF8.GetBytes(text))).Message);
    }

    /// <summary>
    /// A resize moves a section's places with the map and leaves out what it cuts off; the section of a mod that is not loaded
    /// stays as it was, noted.
    /// </summary>
    [Fact]
    public void AResizeMovesTheSections()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var other = MapSection.Make("gone.layer", "gone", 1, [new XElement("Layer")]);
        map.Map.Sections.Put(other);
        var catalog = WithBeacons;
        var s = Open(catalog, map);
        s.World.System<Beacons>().Cells.AddRange([new MapPos(10, 10), new MapPos(0, 0)]);
        int w = s.Edit.Map.Width, h = s.Edit.Map.Height;
        var plan = new ResizePlan(w, h, w, h) { OffsetX = -4, OffsetY = -2 };
        var outcome = MapResize.Run(s, plan, catalog, MatchKit.Registry);
        Assert.Equal([new MapPos(6, 8)], outcome.Session.World.System<Beacons>().Cells);
        Assert.Equal(other.Bytes, EditorWorlds.ExportMap(outcome.Session.World, outcome.Session.Opened).Sections.Find("gone.layer")!.Bytes);
        Assert.Single(outcome.Notes, n => n.Kind == "section");
    }

    /// <summary>
    /// A slot's fixed tribe: set as one undoable step, kept in the package, given to the player of a match whatever its setup says;
    /// another slot keeps the setup's; the Original format has no place for it.
    /// </summary>
    [Fact]
    public void AFixedTribeIsTheMapsInAnyMatch()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Catalog(), MatchKit.Map("MP_2P_steinfjord"));
        var tribes = MatchKit.Registry.EntriesById(BaseKinds.Tribe).Select(t => t.Id).ToList();
        s.Edit.Begin("tribe");
        s.Edit.SetPlayerTribe(1, tribes[1]);
        Assert.True(s.Edit.SetTribeFixed(1, true));
        Assert.False(s.Edit.SetTribeFixed(1, true));
        Assert.False(s.Edit.SetTribeFixed(99, true));
        var record = s.Edit.End();
        s.Edit.Undo(record);
        Assert.Empty(EditorWorlds.ExportMap(s.World, s.Opened).Sections);
        s.Edit.Redo(record);

        var loaded = Read("fixed", Save(s, "fixed"));
        Assert.Equal([new(1, tribes[1])], FixedTribes.Of(loaded.Map));
        Assert.Equal([1], Open(MatchKit.Catalog(), loaded).Edit.Map.Info.FixedTribeSlots);
        var world = MatchKit.Build(loaded, MatchKit.Setup(loaded, (_, slot) => slot with { Kind = SlotKind.Computer, Tribe = tribes[2] }));
        var players = world.System<PlayerTable>();
        Assert.Equal((tribes[2], tribes[1]), (players[0].TribeId, players[1].TribeId));
        Assert.Equal(tribes[1], world.System<MapSystem>().Info.Slots[1].Tribe);

        Assert.Null(File_(Save(s, "fixed", MapFormat.Original), MapSection.Folder + FixedTribes.SectionId + ".xml"));
    }
}
