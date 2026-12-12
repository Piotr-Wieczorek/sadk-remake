using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map's named points (docs/remake/map-editor.md §4.2, <see cref="MapPoints"/>): edited and undone in set-up mode, kept in the
/// map's section, there in a match and in one loaded from a save, moved by a resize, and in the Original format kept in the
/// editor's file.
/// </summary>
public sealed class PointTests : IDisposable
{
    const string Map = "MP_2P_steinfjord";

    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-points-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static EditorSession Open(LoadedMap map) => EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map);

    static EditorSession WithPoints(params (string Name, MapPos Cell)[] points)
    {
        var s = Open(MatchKit.Map(Map));
        s.Edit.Begin("points");
        foreach (var (name, cell) in points) Assert.True(s.Edit.AddPoint(name, cell));
        s.History.Add(s.Edit.End());
        return s;
    }

    // the saved map's folder as the game mounts it
    VirtualFileSystem Saved(EditorSession s, string name, MapFormat format = MapFormat.Remake, XElement? editor = null)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"),
            MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, editor, new Dictionary<string, byte[]>(), null, format));
        var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return vfs;
    }

    /// <summary>
    /// Made, moved, renamed and taken away in one edit; a name that is none or taken and a cell outside the map are refused;
    /// undone the list is the one before, redone the one after, in their order.
    /// </summary>
    [Fact]
    public void PointsAreEditedAndUndone()
    {
        if (!MatchKit.Available) return;
        var s = WithPoints(("well", new(20, 20)), ("ambush", new(30, 31)), ("gate", new(5, 6)));
        var points = s.World.System<MapPoints>();
        var before = points.All.ToList();
        Assert.Equal(new MapPos(30, 31), points.Find("ambush")?.Cell);
        Assert.Null(points.Find("Ambush"));
        Assert.Equal("gate", points.At(new(5, 6))?.Name);
        Assert.Null(points.At(new(6, 6)));

        s.Edit.Begin("points");
        Assert.False(s.Edit.AddPoint("well", new(1, 1)));
        Assert.False(s.Edit.AddPoint("", new(1, 1)));
        Assert.False(s.Edit.AddPoint(" spaced", new(1, 1)));
        Assert.False(s.Edit.AddPoint("far", new(-1, 1)));
        Assert.False(s.Edit.RenamePoint("well", "gate"));
        Assert.False(s.Edit.RemovePoint("nobody"));
        Assert.True(s.Edit.Open!.IsEmpty);
        Assert.True(s.Edit.MovePoint("well", new(21, 20)));
        Assert.False(s.Edit.MovePoint("well", new(21, 20)));
        Assert.True(s.Edit.RenamePoint("ambush", "raid"));
        Assert.True(s.Edit.RemovePoint("well"));
        var record = s.Edit.End();
        Assert.Equal(3, record.Changed);
        MapPoint[] after = [new("raid", new(30, 31)), new("gate", new(5, 6))];
        Assert.Equal(after, points.All);
        s.Edit.Undo(record);
        Assert.Equal(before, points.All);
        s.Edit.Redo(record);
        Assert.Equal(after, points.All);
    }

    /// <summary>
    /// The match built from the saved map has the points, and the match loaded from its save has them again from the map's
    /// package; its state goes on alike.
    /// </summary>
    [Fact]
    public void AMatchAndItsSaveHaveThePoints()
    {
        if (!MatchKit.Available) return;
        using var vfs = Saved(WithPoints(("well", new(20, 20)), ("ambush", new(30, 31))), "points");
        var map = MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath("points"));
        var world = MatchKit.Build(map);
        Assert.Equal(new MapPos(30, 31), world.System<MapPoints>().Find("ambush")?.Cell);
        var host = MatchKit.Host(world);
        host.Step(20);

        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        MatchMaps.ForSave(vfs, save);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
        Assert.Equal(world.System<MapPoints>().All, loaded.System<MapPoints>().All);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    /// <summary>
    /// A section written by hand with a name twice, none or a place outside the map: those points are left out, each with a
    /// warning.
    /// </summary>
    [Fact]
    public void ABrokenPointIsLeftOut()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        static XElement P(string name, int x, int y) => new("Point", new XAttribute("name", name), new XAttribute("x", x), new XAttribute("y", y));
        map.Map.Sections.Put(MapSection.Make(MapPoints.SectionId, "core.game", 1,
            [P("a", 3, 4), P("a", 5, 6), P("", 1, 1), P("far", 5000, 1), new XElement("Point", new XAttribute("name", "nowhere")), P("b", 7, 8)]));
        var s = Open(map);
        Assert.Equal([new("a", new(3, 4)), new("b", new(7, 8))], s.World.System<MapPoints>().All);
        Assert.Equal(4, s.World.BuildWarnings.Count(w => w.Contains("named point", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A resize takes the points to their places on the new map and notes the one it cuts off, as Cut says before.
    /// </summary>
    [Fact]
    public void AResizeMovesThePoints()
    {
        if (!MatchKit.Available) return;
        var s = WithPoints(("edge", new(1, 1)), ("well", new(20, 20)));
        int w = s.Edit.Map.Width, h = s.Edit.Map.Height;
        var plan = new ResizePlan(w, h, w, h) { OffsetX = -4, OffsetY = -2 };
        var cut = MapResize.Cut(EditorWorlds.ExportMap(s.World, s.Opened), s.Edit.Points.All, plan).Single(n => n.Kind == "point");
        var outcome = MapResize.Run(s, plan, MatchKit.Catalog(), MatchKit.Registry);
        Assert.Equal([new("well", new(16, 18))], outcome.Session.Edit.Points.All);
        Assert.Equal(cut, Assert.Single(outcome.Notes, n => n.Kind == "point"));
    }

    /// <summary>
    /// In the Original format the points are in the editor's file and not in the map; they are back in the world of the map opened
    /// again. A Remake map saved when the editor's file held them opens with them too and writes them as its section; those of the
    /// map's section win over the editor's file.
    /// </summary>
    [Fact]
    public void TheOriginalFormatKeepsThePointsInTheEditorsFile()
    {
        if (!MatchKit.Available) return;
        var s = WithPoints(("well", new(20, 20)), ("ambush", new(30, 31)));
        Assert.Null(NamedPointSidecar.ToXml(s));
        s.Format = MapFormat.Original;
        var part = NamedPointSidecar.ToXml(s);
        Assert.NotNull(part);
        var editor = new XElement("Editor", part);
        using (var vfs = Saved(s, "original", MapFormat.Original, editor))
        {
            var map = MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath("original"));
            Assert.Empty(map.Map.Sections);
            var again = Open(map);
            again.SidecarRead = MapPackages.ReadEditorXml(vfs.ReadAllBytes(vfs.Find(map.Ref.Path)!));
            NamedPointSidecar.Import(again);
            Assert.Equal(s.Edit.Points.All, again.Edit.Points.All);
            Assert.False(again.History.Unsaved);
            Assert.NotNull(EditorWorlds.ExportMap(again.World, again.Opened).Sections.Find(MapPoints.SectionId));
        }
        var own = WithPoints(("mine", new(9, 9)));
        own.SidecarRead = editor;
        NamedPointSidecar.Import(own);
        Assert.Equal("mine", Assert.Single(own.Edit.Points.All).Name);
    }
}
