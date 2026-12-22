using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Resize;
using Core.MapEditor.Shaping;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Copy, Rotate, Mirror and Resize over the shipped maps, each map settled first (the first two players' tribes, a
/// headquarters, a chest and a ship by the first start, drawn cliffs around the copy's centre), held against the results of
/// the code before the map content kinds and the sections' capabilities (docs/remake/map-editor.md §4.3, §3.4, §3.5): the map
/// part as the editor exports it (the <c>.s2m</c> bytes, the sections, the drawn cliffs) after each step, and the notes a step
/// writes, as a hash per step in <c>shaping-goldens.txt</c>. <c>SADK_GOLDEN_WRITE=1</c> writes the file instead of comparing.
/// </summary>
public sealed class ShapingGoldenTests : IDisposable
{
    readonly IDisposable spawnKind = TestScope.With(new SpawnPointEditKind());

    public void Dispose() => spawnKind.Dispose();

    static string File => Path.Combine(LogicTests.Repo(), "tests", "Sadk.Tests", "MapEditor", "shaping-goldens.txt");

    static readonly string[] Maps = ["MP_4P_sudden_frost", "MP_6P_ship_ahoi", "MP_4P_butterfly_isle", "MP_2P_ladybird_isle",
        "MP_2P_fata_morgana", "sp01_ring_of_brodgar", "sp02_perpetual_ice", "C06", "C02", "sp03_the_sun", "MP_2P_glacial_cave",
        "sp04_hayfield", "C05", "MP_2P_thick_grove", "MP_6P_snowflake", "C04", "MP_4P_icicles", "MP_4P_luscious_green",
        "MP_6P_middle_of_nowhere", "C08", "MP_4P_quicksand", "C09", "C01", "MP_4P_white_desert_sun", "C11", "C03", "sp05_icebound",
        "C07", "MP_2P_oases", "C10"];

    public static IEnumerable<object[]> Shipped => Maps.Select(m => new object[] { m });

    /// <summary>
    /// The two players' map (light: every run).
    /// </summary>
    [Fact]
    public void SteinfjordAsBefore() => Check("MP_2P_steinfjord");

    /// <summary>
    /// Every other shipped map.
    /// </summary>
    [Heavy]
    [Theory]
    [MemberData(nameof(Shipped))]
    public void ShippedMapAsBefore(string map) => Check(map);

    static void Check(string name)
    {
        if (!MatchKit.Available) return;
        var got = Run(name);
        if (Environment.GetEnvironmentVariable("SADK_GOLDEN_WRITE") == "1")
        {
            lock (typeof(ShapingGoldenTests))
            {
                var lines = System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File).Where(l => !l.StartsWith(name + " ", StringComparison.Ordinal)).ToList() : [];
                lines.AddRange(got.Select(g => $"{name} {g.Step} {g.Hash}"));
                System.IO.File.WriteAllLines(File, lines.Order(StringComparer.Ordinal));
            }
            return;
        }
        var want = System.IO.File.ReadAllLines(File).Where(l => l.StartsWith(name + " ", StringComparison.Ordinal))
            .Select(l => l.Split(' ')).ToDictionary(p => p[1], p => p[2]);
        Assert.NotEmpty(want);
        var differ = got.Where(g => want.GetValueOrDefault(g.Step) != g.Hash).Select(g => g.Step).ToList();
        Assert.True(differ.Count == 0 && got.Count == want.Count, $"{name}: {string.Join(", ", differ)} differ ({got.Count} steps, {want.Count} kept)");
    }

    static List<(string Step, string Hash)> Run(string name)
    {
        var steps = new List<(string, string)>();
        void Step(string step, EditorSession s, string notes = "") => steps.Add((step, Hash(s, notes)));

        // Copy: a disc around the centre put down three ways, a selection of cells, and the copy kept and read back
        var s = Settled(name);
        var map = s.Edit.Map;
        var centre = new MapPos(map.Width / 2, map.Height / 2);
        Step("settled", s);
        var copy = MapCopy.Capture(s.World, WholeDisc.Instance, StartOf(s).SampleVertex, 14, s.Cliffs);
        var kept = copy.ToXml().ToString(SaveOptions.DisableFormatting);
        Paste(s, copy, new MapPos(map.Width / 3, map.Height / 3), new PasteOptions());
        Step("copy.paste", s);
        Paste(s, copy, new MapPos(2 * map.Width / 3, 2 * map.Height / 3),
            new PasteOptions { FlipX = true, FlipY = true, Replace = true, Height = HeightPaste.Add });
        Step("copy.flipped", s);
        var some = new PasteOptions { Deposits = false, BlockingDoodads = false, Height = HeightPaste.Subtract };
        if (s.World.Registry!.Entries(BaseKinds.Doodad).FirstOrDefault() is { } skipped) some.Take(skipped, false);
        Paste(s, copy, centre, some);
        Step("copy.some", s);
        var cells = Enumerable.Range(0, 10).SelectMany(dy => Enumerable.Range(0, 12).Select(dx => new MapPos(centre.X - 6 + dx, centre.Y - 5 + dy)))
            .Where(map.InMap).ToList();
        var selection = MapCopy.CaptureCells(s.World, centre.SampleVertex, cells, s.Cliffs);
        Paste(s, selection, new MapPos(map.Width / 4, 3 * map.Height / 4), new PasteOptions { Replace = true });
        Step("copy.cells", s);
        var again = Settled(name);
        Paste(again, MapCopy.FromXml(XElement.Parse(kept)), new MapPos(map.Width / 3, map.Height / 3), new PasteOptions());
        Step("copy.kept", again);

        // Rotate: six sectors about the centre, then three with one target off
        s = Settled(name);
        Turn(s, new MapTurn { Centre = centre.SampleVertex, Angle = 0.4, Size = Math.Min(map.Width, map.Height) * 1.2 });
        Step("rotate.six", s);
        var three = new MapTurn { Centre = StartOf(s).SampleVertex, Angle = 1.1, Size = Math.Min(map.Width, map.Height) * 0.8, Sectors = 3 };
        three.Targets[1] = false;
        Turn(s, three);
        Step("rotate.three", s);

        // Mirror: the presets that make a map fair, each on the settled map
        foreach (var preset in new[] { MirrorPreset.LeftRight, MirrorPreset.HalfTurn, MirrorPreset.QuartersMirrored, MirrorPreset.Tilted30 })
        {
            s = Settled(name);
            var plan = new MirrorPlan(map.Width, map.Height, preset);
            s.Edit.Begin("mirror");
            var report = MirrorApply.Run(s.Edit, plan.Make(map.VertexWidth, map.VertexHeight), new PasteOptions(), new MirrorRows(), s.Cliffs);
            s.Edit.End();
            Step("mirror." + preset, s, $"{report.Done} " + string.Join(";", report.LeftOut.Select(l => $"{l.Text} {l.Cell}")));
        }

        // Resize: placed freely larger (an odd row move), smaller (what it cuts), and stretched
        s = Settled(name);
        var grow = new ResizePlan(map.Width, map.Height, map.Width + 20, map.Height + 14) { OffsetX = 7, OffsetY = 5 };
        Resized("resize.grow", s, grow);
        var shrink = new ResizePlan(map.Width, map.Height, map.Width - map.Width / 4, map.Height - map.Height / 3) { OffsetX = -map.Width / 8, OffsetY = -3 };
        var cut = MapResize.Cut(EditorWorlds.ExportMap(s.World, s.Opened), s.Edit.Points.All, shrink, s.World.Registry);
        steps.Add(("resize.cut", HashText(string.Join("\n", cut.Select(n => $"{n.Kind} {n.Text} {n.Cell}")))));
        Resized("resize.shrink", s, shrink);
        Resized("resize.stretch", s, new ResizePlan(map.Width, map.Height, map.Width * 4 / 3, map.Height * 5 / 4) { Stretch = true, Seed = 7 });
        return steps;

        void Resized(string step, EditorSession from, ResizePlan plan)
        {
            var outcome = MapResize.Run(from, plan, MatchKit.Catalog(), MatchKit.Registry);
            Step(step, outcome.Session, string.Join("\n", outcome.Notes.Select(n => $"{n.Kind} {n.Text} {n.Cell}")));
        }
    }

    // the ship's place of a settled map: the same each time, and the search walks the water around every cell it tries
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MapPos?> ShipPlaces = new();

    // the map with the first two players' tribes, a headquarters, a chest and a ship by the first start, and three drawn cliffs
    internal static EditorSession Settled(string name)
    {
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));
        var e = s.Edit;
        var tribes = MatchKit.Registry.EntriesById(BaseKinds.Tribe);
        e.Begin("tribes");
        for (int slot = 0; slot < Math.Min(2, e.StartPositions.Count); slot++) e.SetPlayerTribe(slot, tribes[slot].Id);
        e.End();
        if (e.StartPositions.Count == 0 || e.TribeOf(0) is not { } tribe) return s;
        var start = StartOf(s);
        e.Begin("placed");
        var hq = MapEditing.BuildingTypes(tribe, Core.Game.Map.PlacementClassSet.Base).FirstOrDefault(t => Core.Game.Village.VillageSystem.IsHeadquartersType((BuildingDef)t.Definition!));
        if (hq is not null && HexGrid.Spiral(start, 30).Cast<MapPos?>().FirstOrDefault(c => e.CheckBuilding(hq, 0, c!.Value) == BuildingCheck.Ok) is { } site)
            e.AddBuilding(hq, 0, site);
        var ware = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => g.Definition is GoodDef { Type: GoodType.Ware });
        if (HexGrid.Spiral(start, 9).Cast<MapPos?>().FirstOrDefault(c => HexGrid.Distance(c!.Value, start) > 3 && e.CanPlaceChest(c.Value)) is { } chest)
            e.AddChest(ware, 12, chest);
        if (ShipPlaces.GetOrAdd(name, _ => HexGrid.Spiral(start, 60).Cast<MapPos?>().FirstOrDefault(c => e.Map.InMap(c!.Value) && e.CanPlaceShip(c.Value) && e.ShipFindsAnchorage(0, c.Value))) is { } ship)
            e.AddShip(0, ship);
        e.End();
        for (int dir = 0; dir < 3; dir++) s.Cliffs.Set(HexGrid.Step(start, dir + 2), dir, true);
        return s;
    }

    static MapPos StartOf(EditorSession s) =>
        s.Edit.StartPositions.Count > 0 ? s.Edit.StartPositions[0] : new MapPos(s.Edit.Map.Width / 2, s.Edit.Map.Height / 2);

    static void Paste(EditorSession s, MapCopy copy, MapPos at, PasteOptions o)
    {
        s.Edit.Begin("paste");
        copy.Paste(s.Edit, WholeDisc.Instance, at, o, new PlacedPaste(), s.Cliffs);
        s.Edit.End();
    }

    static void Turn(EditorSession s, MapTurn turn)
    {
        s.Edit.Begin("rotate");
        turn.Apply(s.Edit, new PasteOptions(), new PlacedPaste(), s.Cliffs);
        s.Edit.End();
    }

    static string Hash(EditorSession s, string notes)
    {
        var m = EditorWorlds.ExportMap(s.World, s.Opened);
        var bytes = new MemoryStream();
        bytes.Write(S2mWriter.Write(m));
        foreach (var section in m.Sections) bytes.Write(Encoding.UTF8.GetBytes($"\n{section.Id} {section.Owner} {section.Root.ToString(SaveOptions.DisableFormatting)}"));
        bytes.Write(Encoding.UTF8.GetBytes("\ncliffs " + s.Cliffs.ToXml()?.ToString(SaveOptions.DisableFormatting) + "\n" + notes));
        return System.Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..20];
    }

    static string HashText(string text) => System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
}
