using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map's sections and the Original format (docs/remake/map-editor.md §6.4): File, Set map format lists what they hold and takes
/// it off the map as one undoable step, whatever the section: the named points, the fixed tribes, the objects of a Remake-only
/// object section, a loaded mod's section the editor knows nothing of, a section of a mod that is not loaded. Check map says which
/// sections nobody reads and which Save leaves out.
/// </summary>
public sealed class SectionFormatTests : IDisposable
{
    readonly TestScope scope = new();

    public void Dispose() => scope.Dispose();

    [SimSystem("test.towers")]
    sealed class Towers : SimSystem, IMapSectionSource
    {
        public SortedDictionary<MapPos, int> At { get; } = new(Comparer<MapPos>.Create((a, b) => (a.Y, a.X).CompareTo((b.Y, b.X))));
        public bool Weather { get; set; }

        static readonly MapSectionType Cells = new("test.towers"), Sky = new("test.weather");

        public IReadOnlyList<MapSectionType> SectionTypes => [Cells, Sky];

        public IEnumerable<XElement> ExportSection(MapSectionType type) =>
            type == Sky ? Weather ? [new XElement("Rain")] : []
            : At.Select(t => new XElement("Tower", new XAttribute("x", t.Key.X), new XAttribute("y", t.Key.Y), new XAttribute("height", t.Value)));
    }

    sealed record TowerChange(MapPos Cell, int? From, int? To) : IEditChange
    {
        public void Undo(World world) => Set(world, From);
        public void Redo(World world) => Set(world, To);

        void Set(World world, int? height)
        {
            var at = world.System<Towers>().At;
            if (height is { } h) at[Cell] = h;
            else at.Remove(Cell);
        }
    }

    sealed class TowerSection() : ObjectSection("test.towers.section", "!test.towers", 900)
    {
        public override bool RemakeOnly => true;

        public override IEnumerable<ObjectEntry> Entries(EditorContext c) => [new ObjectEntry(Id, "tower", "Tower")];

        public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
        {
            var towers = c.Session.World.System<Towers>();
            if (towers.At.ContainsKey(at.Cell)) return false;
            Do(c, new TowerChange(at.Cell, null, 3));
            return true;
        }

        public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
        {
            var gone = c.Session.World.System<Towers>().At.Where(t => area.Contains(t.Key)).ToList();
            foreach (var (cell, height) in gone) Do(c, new TowerChange(cell, height, null));
            return gone.Count;
        }

        static void Do(EditorContext c, TowerChange change)
        {
            change.Redo(c.Session.World);
            c.Edit.Note(change);
        }
    }

    static string Bytes(EditorSession s) =>
        string.Join('\n', EditorWorlds.ExportMap(s.World, s.Opened).Sections.Select(x => x.Id + "\n" + System.Text.Encoding.UTF8.GetString(x.Bytes)));

    static IDisposable[] Registered() =>
        [TestRegistrar.To.Register(ObjectParts.Sections, new TowerSection()), .. MapSectionParts.Own.Select(p => TestRegistrar.To.Register(MapSectionParts.Registry, p))];

    // a map with something in every kind of section
    static EditorContext Full()
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        map.Map.Sections.Put(MapSection.Make("gone.layer", "gone", 1, [new XElement("Layer"), new XElement("Layer")]));
        map.Map.Sections.Put(MapSection.Make("test.weather", "test", 7, [new XElement("Storm")]));
        var s = EditorSession.Open(MatchKit.Catalog(SimulationSource.Of("test", typeof(Towers))), MatchKit.Registry, map);
        var c = EditorKit.Context(s);
        c.BeginEdit("all");
        s.Edit.AddPoint("well", new(20, 20));
        s.Edit.AddPoint("ambush", new(30, 31));
        s.Edit.SetTribeFixed(0, true);
        var section = new TowerSection();
        foreach (var cell in new MapPos[] { new(10, 10), new(11, 12), new(40, 3) })
            Assert.True(section.Place(c, section.Find(c, "tower")!, ObjectPlace.OfCell(cell), false));
        c.EndEdit();
        return c;
    }

    /// <summary>
    /// The dialog's list names each kind with its count and leaves the map as it was; setting the format takes all of it off the
    /// map but the named points, which the editor keeps beside an Original map; one Undo brings everything and the format back.
    /// </summary>
    [Fact]
    public void SetToOriginalListsAndTakesWhatTheSectionsHold()
    {
        if (!MatchKit.Available) return;
        var registered = Registered();
        try
        {
            var c = Full();
            var s = c.Session;
            string before = Bytes(s);
            var found = FormatDialog.Survey(c);
            Assert.False(found.IsEmpty);
            Assert.Equal(
            [
                new(MapSectionParts.ObjectsText, 3, "!test.towers", ""),
                new("!core.mapeditor.sections.points", 2, MapPoints.SectionId, ""),
                new("!core.mapeditor.sections.tribes", 1, FixedTribes.SectionId, ""),
                new(MapSectionParts.KeptText, 2, "gone.layer", "gone"),
                new(MapSectionParts.NewerText, 1, "test.weather", "test"),
            ], found.Sections);
            Assert.Null(s.Edit.Open);
            Assert.Equal(before, Bytes(s));

            FormatDialog.Set(c, MapFormat.Original);
            Assert.Equal(MapFormat.Original, s.Format);
            Assert.Equal([MapPoints.SectionId], EditorWorlds.ExportMap(s.World, s.Opened).Sections.Select(x => x.Id));
            Assert.Empty(s.World.System<Towers>().At);
            Assert.Empty(s.World.KeptSections);
            Assert.Equal(["!core.mapeditor.sections.points"], MapSectionParts.Survey(c).Select(u => u.Text));
            Assert.Empty(SectionChecks.Sections(Input(c)));

            Assert.True(c.Undo());
            Assert.Equal(MapFormat.Remake, s.Format);
            Assert.Equal(before, Bytes(s));
            Assert.True(c.Redo());
            Assert.Equal([MapPoints.SectionId], EditorWorlds.ExportMap(s.World, s.Opened).Sections.Select(x => x.Id));
        }
        finally { foreach (var r in registered) r.Dispose(); }
    }

    /// <summary>
    /// A map with core.game's own objects of the Remake format (buildings, a ship, a chest, a turned doodad): each is listed with its
    /// count, set to Original none is left, and the map part is that of a map that never had them but for the ground the buildings
    /// levelled; one Undo brings them back.
    /// </summary>
    [Fact]
    public void SetToOriginalTakesTheBuildingsShipsAndChests()
    {
        if (!MatchKit.Available) return;
        IDisposable[] registered = [TestRegistrar.To.Register(ObjectParts.Sections, new BuildingSection()), TestRegistrar.To.Register(ObjectParts.Sections, new ShipSection()),
            TestRegistrar.To.Register(ObjectParts.Sections, new ChestSection()), .. MapSectionParts.Own.Select(p => TestRegistrar.To.Register(MapSectionParts.Registry, p))];
        try
        {
            var s = PlacedToolTests.Settled();
            var c = EditorKit.Context(s);
            c.BeginEdit("turn");
            Assert.True(s.Edit.Turn(s.World.System<Core.Game.Entities.DoodadSystem>().Of(Core.Game.Entities.DoodadClass.Blocking).First().Id, 45));
            c.EndEdit();
            var before = PlacedBuildingTests.State(s);
            string sections = Bytes(s);
            Assert.Equal(
            [
                new(MapSectionParts.ObjectsText, 4, "!core.mapeditor.objects.buildings", ""),
                new(MapSectionParts.ObjectsText, 1, "!core.mapeditor.objects.ships", ""),
                new(MapSectionParts.ObjectsText, 1, "!core.mapeditor.objects.chests", ""),
                new("!core.mapeditor.sections.tribes", 1, FixedTribes.SectionId, ""),
                new("!core.mapeditor.sections.directions", 1, MapDirections.SectionId, ""),
            ], FormatDialog.Survey(c).Sections);
            PlacedBuildingTests.SameState(before, PlacedBuildingTests.State(s), "surveyed");

            FormatDialog.Set(c, MapFormat.Original);
            Assert.Equal(MapFormat.Original, s.Format);
            Assert.True(EditorWorlds.ExportMap(s.World, s.Opened).Sections.Count == 0);
            Assert.Empty(s.Edit.Buildings);
            Assert.Empty(s.Edit.Ships);
            Assert.Empty(s.Edit.Chests);

            Assert.True(c.Undo());
            Assert.Equal(MapFormat.Remake, s.Format);
            Assert.Equal(sections, Bytes(s));
            PlacedBuildingTests.SameState(before, PlacedBuildingTests.State(s), "undone");
        }
        finally { foreach (var r in registered) r.Dispose(); }
    }

    static MapCheckInput Input(EditorContext c) =>
        new(c.Session.World, EditorWorlds.ExportMap(c.Session.World, c.Session.Opened), MatchKit.Registry) { Format = c.Session.Format };

    /// <summary>
    /// A loaded mod's section that the editor has neither an object section nor an entry for is listed by its id and stays where it
    /// is: Save leaves it out, and Check map says so. In the Remake format Check map names the sections nobody reads.
    /// </summary>
    [Fact]
    public void ASectionTheEditorDoesNotKnowIsSaid()
    {
        if (!MatchKit.Available) return;
        var registered = Registered();
        try
        {
            var map = MatchKit.Map("MP_2P_steinfjord");
            map.Map.Sections.Put(MapSection.Make("gone.layer", "gone", 1, [new XElement("Layer")]));
            var s = EditorSession.Open(MatchKit.Catalog(SimulationSource.Of("test", typeof(Towers))), MatchKit.Registry, map);
            var c = EditorKit.Context(s);
            Assert.Equal(MapFormat.Remake, s.Format);
            s.World.System<Towers>().Weather = true;
            var problem = Assert.Single(SectionChecks.Sections(Input(c)));
            Assert.Equal((ProblemLevel.Warning, (MapPos?)null), (problem.Level, problem.Cell));

            Assert.Equal([new(MapSectionParts.OtherText, 1, "test.weather", "test"), new(MapSectionParts.KeptText, 1, "gone.layer", "gone")],
                MapSectionParts.Survey(c));
            FormatDialog.Set(c, MapFormat.Original);
            Assert.True(s.World.System<Towers>().Weather);
            Assert.Single(SectionChecks.Sections(Input(c)));
        }
        finally { foreach (var r in registered) r.Dispose(); }
    }

    /// <summary>
    /// In the Original format nothing of a Remake-only section can be placed; the rest can.
    /// </summary>
    [Fact]
    public void ARemakeOnlySectionIsOffInTheOriginalFormat()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(SimulationSource.Of("test", typeof(Towers))), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var c = EditorKit.Context(s);
        var section = new TowerSection();
        var points = new NamedPointSection();
        Assert.Null(ObjectTools.WhyNot(c, section, section.Find(c, "tower")));
        s.Format = MapFormat.Original;
        Assert.Equal("!core.mapeditor.remakeonly", ObjectTools.WhyNot(c, section, section.Find(c, "tower")));
        Assert.Null(ObjectTools.WhyNot(c, points, points.Entries(c).First()));
    }
}
