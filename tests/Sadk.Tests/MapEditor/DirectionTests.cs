using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Core.MapEditor;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Logic;
using Core.MapEditor.Mirror;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Core.MapEditor.Shaping;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Deposit = Core.Game.Entities.Deposit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The directions a map gives its objects (docs/remake/map-editor.md §3.7, "Turn object"; <see cref="MapDirections"/>): given, undone
/// and taken with the object in set-up mode, kept in the map's section, a match's world and its save and in no checksum, and
/// turned, mirrored and kept by the tools that move a part of the map.
/// </summary>
public sealed class DirectionTests : IDisposable
{
    const string Map = "MP_2P_steinfjord";

    readonly IDisposable spawnKind = TestScope.With(new SpawnPointEditKind());
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-directions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        spawnKind.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static EditorSession Open(LoadedMap map) => EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map);

    static RegistryEntry Type(string kind, Func<RegistryEntry, bool> which) => MatchKit.Registry.Entries(kind).First(which);

    static RegistryEntry Doodad => Type(BaseKinds.Doodad, e => e.Definition is DoodadDef { Blocking: false, LifeTime: < 1 });

    static List<(EntityKind Kind, string Type, FinePos At, int Direction)> Turned(World world) =>
        world.System<MapDirections>().Turned.Select(e => (e.Kind, e.Type!.Key, e.FinePos, e.Direction!.Value))
            .OrderBy(t => t.Kind.Name, StringComparer.Ordinal).ThenBy(t => t.FinePos.Y).ThenBy(t => t.FinePos.X).ThenBy(t => t.Item4).ToList();

    static string Section(World world, S2mMap opened) =>
        EditorWorlds.ExportMap(world, opened).Sections.Find(MapDirections.SectionId) is { } s ? System.Text.Encoding.UTF8.GetString(s.Bytes) : "";

    // one object of each kind the map holds, turned: the first deposit, a doodad, the first animal, and a cave put there
    static List<EntityId> TurnSome(EditorSession s)
    {
        var world = s.World;
        var edit = s.Edit;
        var ids = new List<EntityId>
        {
            world.System<ResourceSystem>().Deposits[0].Id,
            world.System<DoodadSystem>().Of(DoodadClass.Static).First().Id,
            world.System<ResourceSystem>().Animals.First().Id,
        };
        edit.Begin("turn");
        var cave = Type(BaseKinds.SpawnPointType, e => e.Definition is SpawnPointTypeDef { Type: SpawnType.Animal });
        for (int i = 0; ids.Count < 4; i++)
            if (new MapPos(30 + i % 40, 30 + i / 40) is var c && edit.CanPlaceSpawn(c)) ids.Add(edit.AddSpawn(cave, c));
        int direction = 30;
        foreach (var id in ids) Assert.True(edit.Turn(id, direction += 45));
        s.History.Add(edit.End());
        return ids;
    }

    // the saved map's folder as the game mounts it
    VirtualFileSystem Saved(EditorSession s, string name)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"),
            MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null, s.Format));
        var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return vfs;
    }

    /// <summary>
    /// A way on the map in degrees is the yaw the original turns a figure to that walks it
    /// (<c>Map_GetHexDirectionYawDegrees</c> S 00687000).
    /// </summary>
    [Fact]
    public void ADirectionCountsAsTheOriginalsYaw()
    {
        foreach (var from in new MapPos[] { new(10, 10), new(10, 11) })
            for (int dir = 0; dir < 6; dir++)
            {
                var (ax, ay) = MapTurn.Plane(from.SampleVertex.X, from.SampleVertex.Y);
                var to = HexGrid.Step(from, dir).SampleVertex;
                var (bx, by) = MapTurn.Plane(to.X, to.Y);
                Assert.Equal(MapDirections.Wrap((int)Math.Round(CharacterTurn.HexYaw(dir) * 180 / Math.PI)), MapDirections.Towards(bx - ax, by - ay));
            }
        Assert.Equal((0, 90, 180, 270), (MapDirections.Towards(0, 1), MapDirections.Towards(1, 0), MapDirections.Towards(0, -1), MapDirections.Towards(-1, 0)));
        Assert.Equal((359, 0, 15), (MapDirections.Wrap(-1), MapDirections.Wrap(720), MapDirections.Wrap(375)));
        Assert.Equal((45, 30, 15, 0, 345), (ObjectTurner.Next(37, 1), ObjectTurner.Next(37, -1), ObjectTurner.Next(0, 1), ObjectTurner.Next(345, 1), ObjectTurner.Next(0, -1)));
    }

    /// <summary>
    /// What the shipped maps hold: no animal has begun a step, so a direction given in the editor shows.
    /// </summary>
    [Fact]
    public void TheShippedMapsAnimalsStand()
    {
        if (!MatchKit.Available) return;
        var walking = new List<string>();
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var map = MatchKit.Map(name).Map;
            int n = map.Animals.Count(a => a.NextCell.X != -1), away = map.Animals.Count(a => a.CurrentCell != a.Home);
            if (n + away > 0) walking.Add($"{name}: {n} of {map.Animals.Count} with a next cell, {away} away from home");
        }
        Assert.Empty(walking);
    }

    /// <summary>
    /// Given, turned on, taken back; a run of turns of one object is one change; an undo gives the map's bytes back, an object taken
    /// off takes its direction with it and an undo brings it back with it; nothing is left of a direction taken away.
    /// </summary>
    [Fact]
    public void DirectionsAreGivenAndUndone()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        Assert.Equal("", Section(s.World, s.Opened));
        // the world's own line counts the ids given out, which an undo does not take back
        List<(string, uint)> States() => s.World.ComputeStateHashes().Where(h => h.Id != "world").ToList();
        var states = States();
        var ids = TurnSome(s);
        var turned = Turned(s.World);
        Assert.Equal(4, turned.Count);
        Assert.Equal([75, 120, 165, 210], ids.Select(id => s.Edit.DirectionOf(id)!.Value));
        string section = Section(s.World, s.Opened);

        s.Edit.Begin("wheel");
        Assert.False(s.Edit.Turn(ids[0], 75));
        foreach (int to in new[] { 90, 105, -30 }) Assert.True(s.Edit.Turn(ids[0], to));
        var wheel = s.Edit.End();
        Assert.Equal((1, 330), (wheel.Changed, s.Edit.DirectionOf(ids[0])));
        s.Edit.Undo(wheel);
        Assert.Equal(section, Section(s.World, s.Opened));

        s.Edit.Begin("there and back");
        s.Edit.Turn(ids[1], 90);
        s.Edit.Turn(ids[1], 120);
        Assert.True(s.Edit.End().IsEmpty);

        s.Edit.Begin("take off");
        foreach (var id in ids) Assert.True(s.Edit.Remove(id));
        var off = s.Edit.End();
        Assert.Equal("", Section(s.World, s.Opened));
        s.Edit.Undo(off);
        Assert.Equal(section, Section(s.World, s.Opened));

        s.Edit.Begin("none");
        foreach (var id in ids) Assert.True(s.Edit.Turn(id, null));
        var none = s.Edit.End();
        Assert.Equal(4, none.Changed);
        Assert.Empty(Turned(s.World));
        s.Edit.Undo(none);
        Assert.Equal(turned, Turned(s.World));
        Assert.NotNull(s.History.Undo());
        Assert.Equal(states, States());
        s.History.Redo();
        Assert.Equal(section, Section(s.World, s.Opened));
    }

    /// <summary>
    /// The objects of the saved map are announced with their directions in a match, whose checksums are those of the map without any;
    /// the match loaded from its save has the directions it had, an animal that walked none, and goes on alike.
    /// </summary>
    [Fact]
    public void AMatchAndItsSaveHaveTheDirections()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        s.Edit.Begin("animals");
        foreach (var a in s.World.System<ResourceSystem>().Animals) s.Edit.Turn(a.Id, 45);
        s.Edit.End();
        TurnSome(s);
        using var vfs = Saved(s, "turned");
        var map = MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath("turned"));
        var world = MatchKit.Build(map);
        var added = world.TakeEvents().OfType<EntityAdded>().Where(e => e.Direction is not null).ToList();
        Assert.Equal(Turned(s.World).Count, added.Count);
        Assert.Contains(added, e => e is DepositShown { Direction: 75 });
        Assert.All(Turned(world), t => Assert.Contains(added, e => e.Kind == t.Kind && e.FinePos == t.At && e.Direction == t.Direction));

        // the same map without the section: nothing but the state hash of the directions differs, so the net ticks' checks differ only
        // at the directions' turn
        var plain = MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath("turned"));
        plain.Map.Sections.Clear();
        var other = MatchKit.Build(plain);
        var host = MatchKit.Host(world);
        var otherHost = MatchKit.Host(other);
        host.Step(200);
        otherHost.Step(200);
        Assert.Equal("core.game.directions", Assert.Single(world.ComputeStateHashes().Except(other.ComputeStateHashes())).Item1);
        var parts = world.CheckParts;
        for (int n = 0; n < parts.Count; n++)
            Assert.Equal(parts[n] == "core.game.directions", world.ComputeNetTickCheck(n) != other.ComputeNetTickCheck(n));

        // a building has none: nothing would keep it
        Assert.False(world.System<MapDirections>().Turn(world.System<Core.Game.Village.VillageSystem>().Buildings[0], 90));

        var resources = world.System<ResourceSystem>();
        Assert.Contains(resources.Animals, a => a.Direction is null);
        Assert.All(resources.Animals.Where(a => a.Direction is not null), a => Assert.Equal(a.Home, a.Cell));

        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        MatchMaps.ForSave(vfs, save);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
        Assert.Equal(Turned(world), Turned(loaded));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    /// <summary>
    /// Every way a part of the map is moved (Copy's flips, Rotate's sixths, every symmetry Mirror offers, a part turned over) turns a
    /// direction as it turns the way from one object to another.
    /// </summary>
    [Fact]
    public void ADirectionTurnsWithTheGround()
    {
        var ways = new (int X, int Y)[] { (40, 0), (0, 40), (-24, 32), (36, -28), (-40, -40) };
        void Check(string what, DirectionTurn turn, Func<FinePos, (double X, double Y)> to, int within = 1)
        {
            var from = new FinePos(200, 200);
            foreach (var (x, y) in ways)
            {
                var at = new FinePos(from.X + x, from.Y + y);
                (double X, double Y) a = MapTurn.Plane(from.X, from.Y), b = MapTurn.Plane(at.X, at.Y), c = to(from), d = to(at);
                int before = MapDirections.Towards(b.X - a.X, b.Y - a.Y), after = MapDirections.Towards(d.X - c.X, d.Y - c.Y);
                int off = MapDirections.Wrap(turn.Of(before)!.Value - after + 180) - 180;
                Assert.True(Math.Abs(off) <= within, $"{what}: {before}° became {turn.Of(before)}°, the ground {after}°");
            }
        }
        foreach (bool x in new[] { false, true })
            foreach (bool y in new[] { false, true })
            {
                var o = new PasteOptions { FlipX = x, FlipY = y };
                (int, int) Place(int dx, int dy) => MapCopy.Turned(dx, dy, o);
                var turn = DirectionTurn.Of(Place);
                Assert.Equal(new DirectionTurn(x != y, y ? 180 : 0), turn);
                Check($"flip {x} {y}", turn, v => MapCopy.Turned(v.X, v.Y, o) is var (px, py) ? MapTurn.Plane(px, py) : default);
            }
        for (int k = 0; k < 6; k++)
        {
            int sixths = k;
            var turn = DirectionTurn.Of((x, y) => MapTurn.Rotated(x, y, sixths));
            Assert.Equal(new DirectionTurn(false, MapDirections.Wrap(-60 * k)), turn);
            Check($"turn {k}", turn, v => MapTurn.Rotated(v.X, v.Y, sixths) is var (px, py) ? MapTurn.Plane(px, py) : default);
        }
        int checkedSymmetries = 0;
        foreach (int parts in MirrorSymmetry.PartCounts)
            foreach (bool turned in new[] { false, true })
                foreach (int angle in MirrorSymmetry.Angles(parts, turned))
                {
                    var plan = new MirrorPlan(35, 41, new MirrorSymmetry(parts, turned, angle));
                    foreach (var copy in plan.Make(35 * 4 + 1, 41 * 4 + 1))
                    {
                        var turn = DirectionTurn.Of(copy);
                        // a quarter turn stretches the part where the map's halves differ: the axes turn by 90°, what lies between a little more or less
                        bool exact = plan.Symmetry.Exact;
                        if (turned || parts == 2) Assert.Equal(!turned, turn.Mirrored);
                        // the grid's moves turn by multiples of 30°; five parts by multiples of 72°, within the resampling
                        if (parts == 5) Assert.InRange(turn.Degrees - (int)Math.Round(turn.Degrees / 72.0) * 72, -2, 2);
                        else Assert.Equal(0, turn.Degrees % 30);
                        Check($"{plan.Symmetry} part {copy.Part}", turn, v =>
                        {
                            var (px, py) = plan.TargetOf(copy.Part, v.X + 0.5 * (v.Y & 1), v.Y);
                            return (px, py * MapTurn.RowStep);
                        }, exact ? 1 : 12);
                        checkedSymmetries++;
                    }
                }
        Assert.Equal(58 + 4 * 4, checkedSymmetries);
        var over = new PartTurn { From = new(20, 20), To = new(31, 33), FlipX = true, FlipY = true }.Make(115, 115, 461, 461, []);
        Assert.Equal(new DirectionTurn(false, 180), DirectionTurn.Of(over));
    }

    /// <summary>
    /// A copy takes the directions along, put down turned over as its options say and kept in its file; a part turned about a place
    /// and one mirrored have theirs turned and mirrored; an object without one gets none. Each is undone whole.
    /// </summary>
    [Fact]
    public void CopyRotateAndMirrorTakeTheDirectionsAlong()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        var (world, edit, map) = (s.World, s.Edit, s.Edit.Map);
        // two doodads a few steps from a cell in the middle of a place without any, the first turned
        var type = Doodad;
        var centre = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).First(c =>
            HexGrid.Spiral(c, 6).All(n => map.InMap(n) && edit.ObjectsIn(EntityKind.Doodad, new GridRect(n.X, n.Y, n.X, n.Y)).Count == 0
                && !map.HasBits(n, GridBits.Deposit)));
        FinePos At(int x, int y) => new(centre.SampleVertex.X + x, centre.SampleVertex.Y + y);
        edit.Begin("two");
        edit.Turn(edit.AddDoodad(type, At(3, 2)), 40);
        edit.AddDoodad(type, At(5, 2));
        edit.End();
        string before = Section(world, s.Opened);
        int? DirectionAt(FinePos v) => edit.DoodadAt(v) is { } d ? edit.DirectionOf(d.Id) : -1;

        var copy = MapCopy.FromXml(XElement.Parse(MapCopy.Capture(world, WholeDisc.Instance, centre.SampleVertex, 8).ToXml().ToString()));
        Assert.Equal(40, Assert.Single(copy.ObjectsOf(DoodadSection.SectionId).Concat(copy.ObjectsOf(DoodadSection.BlockingId)), o => o.Direction is not null).Direction);
        var options = new PasteOptions { Height = HeightPaste.Off, Patterns = false, Deposits = false, Animals = false, FlipX = true };
        edit.Begin("copy");
        copy.Paste(edit, WholeDisc.Instance, centre, options);
        var pasted = edit.End();
        Assert.Equal((320, (int?)null), (DirectionAt(At(-3, 2)), DirectionAt(At(-5, 2))));
        edit.Undo(pasted);
        Assert.Equal(before, Section(world, s.Opened));

        edit.Begin("rotate");
        copy.PasteTurned(edit, centre.SampleVertex, options, 2);
        var rotated = edit.End();
        var (rx, ry) = MapTurn.Rotated(3, 2, 2);
        Assert.Equal(40 - 120 + 360, DirectionAt(At(rx, ry)));
        edit.Undo(rotated);

        var part = new PartTurn { From = new(centre.X - 3, centre.Y - 3), To = new(centre.X + 3, centre.Y + 3), FlipX = false, FlipY = true };
        edit.Begin("mirror");
        MirrorApply.Run(edit, [part.Make(map.Width, map.Height, map.VertexWidth, map.VertexHeight, edit.StartPositions)], new PasteOptions(), new MirrorRows());
        var mirrored = edit.End();
        Assert.Equal((140, (int?)null), (DirectionAt(At(3, -2)), DirectionAt(At(5, -2))));
        Assert.Equal(-1, DirectionAt(At(3, 2)));
        edit.Undo(mirrored);
        Assert.Equal(before, Section(world, s.Opened));

        // a map in the Original format takes the objects without
        s.Format = MapFormat.Original;
        edit.Begin("original");
        copy.Paste(edit, WholeDisc.Instance, centre, options);
        edit.Undo(edit.End());
        edit.Begin("original");
        copy.Paste(edit, WholeDisc.Instance, centre, options);
        edit.End();
        Assert.Null(DirectionAt(At(-3, 2)));
        Assert.Equal(before, Section(world, s.Opened));
    }

    /// <summary>
    /// The editor's mirror first gives a source object without a direction the one it is drawn with (<see cref="MirrorApply.KeepStanding"/>),
    /// so its copy is mirrored from the way it stands, not turned at random: across a level line 75° becomes 105°, beside the turned
    /// one's 40° and 140° (the part is turned over onto itself, so each half is the other's source and the doodads' own places are
    /// cleared). An object the view draws no turn for keeps none; a map in the Original format turns nothing; all of it is undone
    /// with the mirror.
    /// </summary>
    [Fact]
    public void AMirrorKeepsTheWayTheSourceStands()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        var (world, edit, map) = (s.World, s.Edit, s.Edit.Map);
        var centre = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).First(c =>
            HexGrid.Spiral(c, 6).All(n => map.InMap(n) && edit.ObjectsIn(EntityKind.Doodad, new GridRect(n.X, n.Y, n.X, n.Y)).Count == 0
                && !map.HasBits(n, GridBits.Deposit)));
        FinePos At(int x, int y) => new(centre.SampleVertex.X + x, centre.SampleVertex.Y + y);
        edit.Begin("three");
        edit.Turn(edit.AddDoodad(Doodad, At(3, 2)), 40);
        var standing = edit.AddDoodad(Doodad, At(5, 2));
        edit.AddDoodad(Doodad, At(1, 2));
        edit.End();
        string before = Section(world, s.Opened);
        int? DirectionAt(FinePos v) => edit.DoodadAt(v) is { } d ? edit.DirectionOf(d.Id) : -1;
        int? Drawn(EntityId id) => id == standing ? 75 : null;

        var part = new PartTurn { From = new(centre.X - 3, centre.Y - 3), To = new(centre.X + 3, centre.Y + 3), FlipX = false, FlipY = true };
        var copies = new[] { part.Make(map.Width, map.Height, map.VertexWidth, map.VertexHeight, edit.StartPositions) };
        edit.Begin("mirror");
        Assert.Equal(1, MirrorApply.KeepStanding(edit, copies, Drawn));
        MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows());
        var mirrored = edit.End();
        Assert.Equal((105, 140, (int?)null), (DirectionAt(At(5, -2)), DirectionAt(At(3, -2)), DirectionAt(At(1, -2))));
        Assert.Equal(-1, DirectionAt(At(5, 2)));
        edit.Undo(mirrored);
        Assert.Equal(before, Section(world, s.Opened));
        Assert.Null(edit.DirectionOf(standing));

        s.Format = MapFormat.Original;
        edit.Begin("original");
        Assert.Equal(0, MirrorApply.KeepStanding(edit, copies, Drawn));
        edit.Undo(edit.End());
    }

    /// <summary>
    /// Resize keeps the directions: each object at its new place when the map is placed freely, what is cut off gone with its
    /// direction; stretched to twice the size every turned object is there again, its copies turned alike.
    /// </summary>
    [Fact]
    public void AResizeKeepsTheDirections()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        TurnSome(s);
        int w = s.Edit.Map.Width, h = s.Edit.Map.Height;
        var turned = Turned(s.World);
        var plan = new ResizePlan(w, h, w + 6, h + 4) { OffsetX = 3, OffsetY = 2 };
        var moved = Turned(MapResize.Run(s, plan, MatchKit.Catalog(), MatchKit.Registry).Session.World);
        Assert.Equal(turned.Select(t => t with { At = plan.VertexToNew(t.At) }), moved);

        var stretched = Turned(MapResize.Run(s, new ResizePlan(w, h, w * 3 / 2, h * 3 / 2) { Stretch = true }, MatchKit.Catalog(), MatchKit.Registry).Session.World);
        Assert.All(turned, t => Assert.Contains(stretched, n => n.Kind == t.Kind && n.Type == t.Type && n.Direction == t.Direction));
        Assert.All(stretched, n => Assert.Contains(turned, t => n.Kind == t.Kind && n.Type == t.Type && n.Direction == t.Direction));
    }

    /// <summary>
    /// The logical editor's Turn object: an angle, a drawn one in its range (over 0° too), downhill, and none; Replace object keeps
    /// the direction of the one it replaces. The edit's undo gives the map back.
    /// </summary>
    [Fact]
    public void TheLogicalEditorTurnsObjects()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        var edit = s.Edit;
        var catalog = LogicTests.Catalog();
        string Rule(string step) => $"""<Logic grid="cells" seed="7"><Rule name="r"><Do type="core.mapeditor.logic.{step}/></Rule></Logic>""";
        EditRecord Run(string step)
        {
            var list = LogicRuleList.FromXml(XElement.Parse(Rule(step)));
            edit.Begin("logic");
            var result = LogicEngine.Run(new LogicRun(edit, catalog, list.Grid, EditScope.WholeMap(edit.Map.Width, edit.Map.Height), list.Seed), list);
            Assert.Empty(result.Problems);
            return edit.End();
        }
        var resources = s.World.System<ResourceSystem>();
        const string Trees = "core.mapeditor.logic.trees";
        List<Deposit> Of() => resources.Deposits.Where(d => d.Definition?.Good?.Entry?.Key == "wood").ToList();
        int trees = Of().Count;

        Run($"""turnobject" objects="{Trees}" how="set" angle="25" """);
        Assert.Equal(trees, resources.Deposits.Count(d => d.Direction == 25));
        Assert.Equal(trees, Turned(s.World).Count);
        Run($"""turnobject" objects="{Trees}" how="random" min="350" max="10" """);
        var drawn = Of().Select(t => t.Direction!.Value).Distinct().Order().ToList();
        Assert.Equal([.. Enumerable.Range(0, 11), .. Enumerable.Range(350, 10)], drawn);

        var down = Run($"""turnobject" objects="{Trees}" how="down" angle="0" """);
        int slopes = 0;
        foreach (var t in Of())
        {
            if (edit.DownhillAt(t.FinePos) is not { } direction) continue;
            Assert.Equal(direction, t.Direction);
            // the ground some steps that way lies lower, as a rule (the direction is the mean slope's)
            double a = direction * Math.PI / 180;
            int dy = (int)Math.Round(Math.Cos(a) * 4 / MapTurn.RowStep), dx = (int)Math.Round(Math.Sin(a) * 4);
            var to = new FinePos(t.FinePos.X + dx, t.FinePos.Y + dy);
            if (edit.Map.InVertexGrid(to)) slopes += Math.Sign(edit.Map.HeightAt(t.FinePos) - edit.Map.HeightAt(to));
        }
        Assert.True(slopes > trees / 2, $"{slopes} of {trees} lie lower");

        string before = Section(s.World, s.Opened);
        var first = Of()[0];
        var (cell, kept, key) = (first.Cell, first.Direction, first.Type!.Key);
        var other = Of().Select(t => t.Type!.Key).First(k => k != key);
        var replaced = Run($"""replaceobject" from="{Trees}:{key}" to="{Trees}:{other}" """);
        Assert.Equal((other, kept), (resources.DepositAt(cell)!.Type!.Key, resources.DepositAt(cell)!.Direction));
        // a few of the shipped map's trees stand where the game's rule lets neither kind stand
        Assert.Equal(Of().Count, Turned(s.World).Count);
        edit.Undo(replaced);
        Assert.Equal(before, Section(s.World, s.Opened));

        var none = Run($"""turnobject" objects="{Trees}" how="game" """);
        Assert.Equal(trees, none.Changed);
        Assert.Equal("", Section(s.World, s.Opened));
        edit.Undo(none);
        edit.Undo(down);
        Assert.Equal(drawn, Of().Select(t => t.Direction!.Value).Distinct().Order());
    }

    /// <summary>
    /// The Original format has no directions: the part says how many objects have one and takes them away.
    /// </summary>
    [Fact]
    public void TheOriginalFormatTakesTheDirections()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Map(Map));
        TurnSome(s);
        var part = MapSectionParts.Own.Single(p => p.Id == MapDirections.SectionId);
        Assert.Equal(4, part.Count(s.Edit));
        s.Format = MapFormat.Original;
        s.Edit.Begin("drop");
        part.Drop!(s.Edit);
        var dropped = s.Edit.End();
        Assert.Equal((4, 0), (dropped.Changed, part.Count(s.Edit)));
        s.Edit.Begin("turn");
        Assert.False(s.Edit.Turn(s.World.System<ResourceSystem>().Deposits[0].Id, 10));
        s.Edit.End();
        s.Edit.Undo(dropped);
        Assert.Equal(4, part.Count(s.Edit));
    }

    /// <summary>
    /// The renderer's placement: an object with a direction stands at that yaw, in its place and its scales; every other object
    /// stands as without it, since the draws are taken all the same.
    /// </summary>
    [Fact]
    public void ATurnedObjectTakesNothingFromTheOthers()
    {
        var element = new LandscapeElement
        {
            Name = "bush", Mesh = "bush.kex", Shader = "x.fx", Type = "plain", Rot = [0, 360], ScaleX = [1, 2], ScaleY = [1, 2], ScaleZ = [1, 2], Offset = [0, 0],
        };
        var grid = new PlacementGrid(65, 65, 1, 0.866f, 0, 0, 0, (_, _) => 0);
        var names = new PlacementNames(_ => "bush", _ => "bush", _ => null, null, null);
        List<PlacedObject> Place(int? direction) => MapObjectPlacement.Place(Enumerable.Range(0, 5).Select(i =>
            new PlacementRequest(new ObjectId(i + 1), MapObjectList.Doodad, i, 0, 10 * i, 8, "doodad") { Direction = i == 2 ? direction : null }),
            new Dictionary<string, LandscapeElement> { ["bush"] = element }, names, grid, null).Objects;
        var plain = Place(null);
        var turned = Place(90);
        for (int i = 0; i < 5; i++)
            Assert.Equal(i == 2 ? plain[i] with { Yaw = 90 * 0.017453292f } : plain[i], turned[i]);
        Assert.Equal(plain[2].Yaw, turned[2].DrawnYaw);
        var basis = ObjectLayer.Facing(new Godot.Transform3D(Godot.Basis.FromScale(new(1, 2, 3)), new(4, 5, 6)), MathF.PI / 2);
        Assert.Equal((1f, 2f, 3f), (basis.Basis.Scale.X, basis.Basis.Scale.Y, basis.Basis.Scale.Z));
        // a model's front (the original's +z, Godot's −z) at 90° points along the columns
        Assert.Equal(1f, (basis.Basis * new Godot.Vector3(0, 0, -1)).Normalized().X, 5);
    }
}
