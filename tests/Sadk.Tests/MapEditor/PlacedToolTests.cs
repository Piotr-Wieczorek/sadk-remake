using Core.Game.Chests;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Resize;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor's tools over buildings, ships and chests (docs/remake/map-editor.md §6): Copy, Mirror, Rotate, Resize, Check map,
/// Statistics.
/// </summary>
public sealed class PlacedToolTests(ITestOutputHelper output)
{
    static readonly RegistryEntry Ware = MatchKit.Available
        ? MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { Type: GoodType.Ware }) : null!;

    /// <summary>
    /// The two players' map with a headquarters, a tower, two huts, a chest and a ship of player 1 around the start.
    /// </summary>
    internal static EditorSession Settled()
    {
        var s = PlacedBuildingTests.OpenWithTribes();
        var e = s.Edit;
        var start = e.StartPositions[0];
        var tribe = PlacedBuildingTests.Tribes[0];
        var hq = PlacedBuildingTests.Headquarters(tribe);
        PlacedBuildingTests.Add(e, hq, 0, PlacedBuildingTests.Site(e, hq, 0, start));
        PlacedBuildingTests.Add(e, PlacedBuildingTests.Tower(tribe), 0, PlacedBuildingTests.Site(e, PlacedBuildingTests.Tower(tribe), 0, start));
        for (int i = 0; i < 2; i++)
            PlacedBuildingTests.Add(e, PlacedBuildingTests.Hut(tribe), 0, PlacedBuildingTests.Site(e, PlacedBuildingTests.Hut(tribe), 0, start));
        e.Begin("others");
        Assert.True(e.AddChest(Ware, 12, HexGrid.Spiral(start, 9).First(c => HexGrid.Distance(c, start) > 3 && e.CanPlaceChest(c))).IsValid);
        Assert.True(e.AddShip(0, HexGrid.Spiral(start, 60).First(c => e.CanPlaceShip(c) && e.ShipFindsAnchorage(0, c))).IsValid);
        e.End();
        return s;
    }

    static string Objects(MapEditing e) => string.Join(";", e.Buildings.Select(b => $"{b.Id} {b.Type} {b.Owner} {b.Cell}")
        .Concat(e.Ships.Select(s => $"{s.Id} {s.Owner} {s.Cell} {s.ShipNumber}")).Concat(e.Chests.Select(c => $"{c.Id} {c.Cell} {c.GoodId} {c.GoodCount}")));

    // the id counter runs on when a paste makes deposits and animals, undone or not
    static (byte[], int[], uint[], string) State(EditorSession s)
    {
        var m = PlacedBuildingTests.Export(s);
        m.UidCounter = 0;
        return PlacedBuildingTests.State(s) with { Map = S2mWriter.Write(m) };
    }

    static void Undone(EditorSession s, EditRecord record, (byte[], int[], uint[], string) before, string objects)
    {
        s.Edit.Undo(record);
        PlacedBuildingTests.SameState(before, State(s), "undone");
        Assert.Equal(objects, Objects(s.Edit));
    }

    /// <summary>
    /// The half with player 1's village mirrored: player 2 gets the same in the own tribe's buildings, what finds no place is listed,
    /// and one Undo takes it all back. With the players' numbers swapped the originals change hands too.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMirrorGivesTheOtherPlayerTheSame(bool swapped)
    {
        if (!MatchKit.Available) return;
        using var spawns = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var s = Settled();
        var (edit, map) = (s.Edit, s.Edit.Map);
        var starts = edit.StartPositions.ToList();
        var plan = new[] { MirrorPreset.LeftRight, MirrorPreset.TopBottom }.Select(p => new MirrorPlan(map.Width, map.Height, p))
            .First(p => p.PartOf(starts[0]) != p.PartOf(starts[1]) && p.PartOf(starts[0]) >= 0 && p.PartOf(starts[1]) >= 0);
        plan.Original = plan.PartOf(starts[0]);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        copies[0].Numbers = [swapped ? 1 : 2];
        var rows = new MirrorRows();
        rows.Kept[0] = swapped ? 2 : 1;
        var (before, objects) = (State(s), Objects(edit));
        int originals = edit.Buildings.Count(b => copies[0].InSource(b.Cell));
        Assert.Equal(4, originals);
        edit.Begin("mirror");
        var report = MirrorApply.Run(edit, copies, new PasteOptions(), rows);
        var record = edit.End();
        output.WriteLine(string.Join(", ", report.LeftOut));
        foreach (var b in edit.Buildings) output.WriteLine($"{b.Type} {b.Owner} {b.Cell}");
        var (mine, theirs) = swapped ? (1, 0) : (0, 1);
        var left = edit.Buildings.Where(b => copies[0].InSource(b.Cell)).ToList();
        var made = edit.Buildings.Where(b => copies[0].InTarget(b.Cell)).ToList();
        Assert.Equal(4, left.Count);
        Assert.All(left, b => Assert.Equal(mine, b.Owner));
        Assert.All(made, b => Assert.Equal(theirs, b.Owner));
        Assert.Equal(4, made.Count + report.LeftOut.Count(l => l.Text.StartsWith("!core.mapeditor.placed.left.building", StringComparison.Ordinal)));
        Assert.True(made.Count >= 2, "the headquarters and at least another");
        Assert.All(edit.Buildings, b => Assert.Contains(b.Type!, MapEditing.BuildingTypes(edit.TribeOf(b.Owner)!, edit.Map.PlacementClasses)));
        Assert.Contains(made, b => VillageSystem.IsHeadquartersType(b.Definition));
        Assert.Equal(2, edit.Chests.Count);
        Assert.All(edit.Chests, c => Assert.Equal(12, c.GoodCount));
        Assert.Equal([0, 1], edit.Ships.Select(x => x.Owner).Order());
        Assert.Equal([0, 1], map.Info.FixedTribeSlots.Order());
        Undone(s, record, before, objects);
        edit.Redo(record);
        Assert.Equal(4 + made.Count, edit.Buildings.Count);
    }

    /// <summary>
    /// A village copied and put down elsewhere on the same kind of ground: each building on the cells its picture covers, the ground
    /// as it was copied; a kept copy holds them too; the owner chosen in the panel gets them.
    /// </summary>
    [Fact]
    public void ACopyHoldsThem()
    {
        if (!MatchKit.Available) return;
        var s = Settled();
        var (edit, map) = (s.Edit, s.Edit.Map);
        var hq = edit.Buildings[0];
        var copy = MapCopy.FromXml(MapCopy.Capture(s.World, WholeDisc.Instance, hq.Cell.SampleVertex, 14).ToXml());
        Assert.Contains(copy.ObjectsOf(BuildingSection.SectionId), p => p is { X: 0, Y: 0, Slot: 0 } && p.Key == hq.Type!.Key);
        Assert.Contains(copy.Contents(MatchKit.Registry), c => c.Section == BuildingSection.SectionId && c.Entry == hq.Type);
        // another even row of dry land far from everybody's land
        var to = PlacedBuildingTests.Cells(map).First(c => (c.Y & 1) == 0 && HexGrid.Spiral(c, 6).All(n => map.InMap(n) && !map.HasBits(n, GridBits.Water)
            && map.TerritoryAt(n) == -1) && HexGrid.Distance(c, hq.Cell) > 25);
        var (before, objects) = (State(s), Objects(edit));
        edit.Begin("paste");
        var placed = new PlacedPaste();
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Owner = 1, Replace = true }, placed);
        var record = edit.End();
        output.WriteLine(string.Join(", ", placed.LeftOut));
        var made = edit.BuildingAt(to);
        Assert.NotNull(made);
        Assert.Equal((to, 1), (made!.Cell, made.Owner));
        Assert.Contains(made.Type!, MapEditing.BuildingTypes(edit.TribeOf(1)!, edit.Map.PlacementClasses));
        foreach (var v in copy.Vertices)
            if (HexGrid.Distance(new FinePos(v.X, v.Y), new FinePos(0, 0)) < 8)
                Assert.Equal(v.Height, map.HeightAt(new FinePos(to.SampleVertex.X + v.X, to.SampleVertex.Y + v.Y)));
        Undone(s, record, before, objects);

        edit.Begin("without");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Owner = 1, Replace = true }, new PlacedPaste { Allowed = false });
        edit.End();
        Assert.Null(edit.BuildingAt(to));
    }

    /// <summary>
    /// Resized with land added on every side, the buildings stand on the same ground moved, the ship and the chest with them; stretched
    /// they find places by their rules; cut to the other half they are listed before and after.
    /// </summary>
    [Fact]
    public void AResizedMapKeepsThem()
    {
        if (!MatchKit.Available) return;
        var s = Settled();
        var old = PlacedBuildingTests.Export(s);
        ResizeOutcome Run(ResizePlan plan) => MapResize.Run(s, plan, MatchKit.Catalog(), MatchKit.Registry);
        var larger = new ResizePlan(old.Width, old.Height, old.Width + 20, old.Height + 20) { OffsetX = 10, OffsetY = 10 };
        var moved = Run(larger);
        foreach (var n in moved.Notes) output.WriteLine($"{n.Kind}: {n.Text}");
        Assert.DoesNotContain(moved.Notes, n => n.Kind is "building" or "ship" or "goodschest");
        var e = moved.Session.Edit;
        Assert.Equal(s.Edit.Buildings.Select(b => (b.Type, b.Owner, larger.CellToNew(b.Cell))).Order(Comparer), e.Buildings.Select(b => (b.Type, b.Owner, b.Cell)).Order(Comparer));
        Assert.Equal(larger.CellToNew(s.Edit.Ships[0].Cell), e.Ships[0].Cell);
        Assert.Equal((larger.CellToNew(s.Edit.Chests[0].Cell), 12), (e.Chests[0].Cell, e.Chests[0].GoodCount));
        for (int y = 0; y < old.VertexHeight; y++)
            for (int x = 0; x < old.VertexWidth; x++)
            {
                var v = larger.VertexToNew(new FinePos(x, y));
                if (e.Map.InVertexGrid(v)) Assert.Equal(old.Heights[y * old.VertexWidth + x], e.Map.HeightAt(v));
            }
        Assert.Equal([0], e.Map.Info.FixedTribeSlots);
        Assert.Equal(4, MapBuildings.Of(PlacedBuildingTests.Export(moved.Session)).Count);

        var stretched = Run(new ResizePlan(old.Width, old.Height, old.Width * 2, old.Height * 2) { Stretch = true });
        Assert.Equal(4, stretched.Session.Edit.Buildings.Count + stretched.Notes.Count(n => n.Kind == "building"));
        Assert.Contains(stretched.Session.Edit.Buildings, b => VillageSystem.IsHeadquartersType(b.Definition));
        Assert.Single(stretched.Session.Edit.Ships);
        Assert.Single(stretched.Session.Edit.Chests);

        // the half without player 1: player 2 becomes player 1 and has none of it
        var start = s.Edit.StartPositions[0];
        int cutAt = start.X + 14;
        var half = new ResizePlan(old.Width, old.Height, old.Width - cutAt, old.Height) { OffsetX = -cutAt };
        Assert.Equal(4, MapResize.Cut(old, [], half, MatchKit.Registry).Count(n => n.Kind == "building"));
        var rest = Run(half);
        Assert.Equal(4, rest.Notes.Count(n => n.Kind == "building"));
        Assert.Empty(rest.Session.Edit.Buildings);
        Assert.Empty(rest.Session.Edit.Map.Info.FixedTribeSlots);
    }

    static readonly Comparer<(RegistryEntry?, int, MapPos)> Comparer =
        Comparer<(RegistryEntry?, int, MapPos)>.Create((a, b) => (a.Item3.Y, a.Item3.X).CompareTo((b.Item3.Y, b.Item3.X)));

    /// <summary>
    /// A turn by 60° about a place beside the village gives each target what its rules allow, for the player of the nearest start
    /// position or the same one, and undoes.
    /// </summary>
    [Fact]
    public void ATurnCarriesThem()
    {
        if (!MatchKit.Available) return;
        var s = Settled();
        var (edit, map) = (s.Edit, s.Edit.Map);
        var hq = edit.Buildings[0].Cell;
        var centre = new MapPos(map.Width / 2, map.Height / 2).SampleVertex;
        var (px, py) = MapTurn.Plane(hq.SampleVertex.X - centre.X, hq.SampleVertex.Y - centre.Y);
        var turn = new MapTurn { Centre = centre, Angle = Math.Atan2(py, px), Size = Math.Sqrt(px * px + py * py) + 20 };
        for (int k = 1; k < 6; k++) turn.Targets[k] = k == 3;
        var (before, objects) = (State(s), Objects(edit));
        edit.Begin("turn");
        var placed = new PlacedPaste();
        turn.Apply(edit, new PasteOptions { Replace = true, Owner = PasteOptions.NearestStart }, placed);
        var record = edit.End();
        output.WriteLine(string.Join(", ", placed.LeftOut));
        Assert.True(edit.Buildings.Count + placed.LeftOut.Count(l => l.Text.Contains("building", StringComparison.Ordinal)) == 8);
        Assert.Contains(edit.Buildings, b => b.Cell != hq && VillageSystem.IsHeadquartersType(b.Definition));
        Undone(s, record, before, objects);
    }

    /// <summary>
    /// Check map is silent about a village that stands well and names a building whose ground was dug away, a ship and a chest without
    /// their ground, a building where a headquarters comes and one of a player without a start position; Statistics counts them.
    /// </summary>
    [Fact]
    public void CheckMapAndStatistics()
    {
        if (!MatchKit.Available) return;
        var s = Settled();
        var edit = s.Edit;
        MapCheckInput Input() => new(s.World, PlacedBuildingTests.Export(s), MatchKit.Registry);
        Assert.Empty(PlacedChecks.Run(Input()));
        Assert.DoesNotContain(MapChecks.Starts(Input()), p => p.Cell == edit.StartPositions[0]);
        var rows = MapStatistics.Compute(Input().Map, edit.Map, MatchKit.Registry);
        Assert.Equal(4, rows.Where(r => r.Group == "buildings").Sum(r => r.Counts[0]));
        Assert.Equal(1, rows.Single(r => r is { Group: "objects", Name: "ship" }).Counts[0]);
        Assert.Equal(1, rows.Single(r => r is { Group: "objects", Name: "goodschest" }).Counts[0]);

        var hut = edit.Buildings[^1];
        edit.Begin("dig");
        foreach (var v in HexGrid.Spiral(hut.Cell.SampleVertex, 6)) edit.SetHeight(v, edit.Map.WaterLevel - 500);
        foreach (var v in HexGrid.Spiral(edit.Chests[0].Cell.SampleVertex, 6)) edit.SetHeight(v, edit.Map.WaterLevel - 500);
        foreach (var v in HexGrid.Spiral(edit.Ships[0].Cell.SampleVertex, 6)) edit.SetHeight(v, edit.Map.WaterLevel + 500);
        edit.End();
        var found = PlacedChecks.Run(Input()).ToList();
        foreach (var p in found) output.WriteLine($"{p.Level} {p.Text} {p.Cell}");
        Assert.Contains(found, p => p.Cell == hut.Cell && p.Level == ProblemLevel.Error);
        Assert.Contains(found, p => p.Cell == edit.Chests[0].Cell);
        Assert.Contains(found, p => p.Cell == edit.Ships[0].Cell && p.Level == ProblemLevel.Error);

        edit.Begin("start");
        edit.SetStartPositions([]);
        edit.End();
        Assert.Contains(PlacedChecks.Run(Input()), p => p.Text.Contains("nostart", StringComparison.Ordinal) && p.Level == ProblemLevel.Error);
        edit.Begin("start");
        edit.SetStartPositions([edit.Buildings[1].Cell]);
        edit.Remove(edit.Buildings[0].Id);
        edit.End();
        Assert.Contains(PlacedChecks.Run(Input()), p => p.Text.Contains("onstart", StringComparison.Ordinal));
    }
}
