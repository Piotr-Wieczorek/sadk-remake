using System.Xml.Linq;
using Core.Game;
using Core.Game.Chests;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Chests and ships on a map (docs/remake/map-editor.md §6): the game's own in the editor's world, undone to the byte, not in the
/// exported map part, and there at a match's start.
/// </summary>
public sealed class PlacedObjectTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-placed2-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static RegistryEntry Ware(int i) => MatchKit.Registry.EntriesById(BaseKinds.Good).Where(e => e.Definition is GoodDef { Type: GoodType.Ware }).ElementAt(i);

    static (byte[] Map, uint[] Bits, string Objects) State(EditorSession s) =>
        (S2mWriter.Write(PlacedBuildingTests.Export(s)), PlacedBuildingTests.Cells(s.Edit.Map).Select(s.Edit.Map.GridStateAt).ToArray(),
            string.Join(";", s.Edit.Chests.Select(c => $"{c.Id} {c.Cell} {c.GoodId} {c.GoodCount}")
                .Concat(s.Edit.Ships.Select(x => $"{x.Id} {x.Owner} {x.Cell} {x.ShipNumber}"))
                .Append(string.Join(",", Enumerable.Range(0, 8).Select(i => s.World.System<PlayerTable>()[i].ShipNameIndex)))));

    static void SameState((byte[] Map, uint[] Bits, string Objects) a, (byte[] Map, uint[] Bits, string Objects) b, string what)
    {
        Assert.Equal(a.Objects, b.Objects);
        Assert.True(a.Bits.AsSpan().SequenceEqual(b.Bits), what + ": the grid bits differ");
        PlacedBuildingTests.Same(a.Map, b.Map, what);
    }

    static EditRecord Edit(EditorSession s, Action<MapEditing> change)
    {
        s.Edit.Begin("edit");
        change(s.Edit);
        return s.Edit.End();
    }

    static MapPos ChestCell(MapEditing e, Func<MapPos, bool>? also = null) =>
        PlacedBuildingTests.Cells(e.Map).First(c => e.CanPlaceChest(c) && also?.Invoke(c) != false);

    static MapPos ShipCell(MapEditing e) => PlacedBuildingTests.Cells(e.Map).First(e.CanPlaceShip);

    /// <summary>
    /// A chest takes the doodad and the deposit of its cell with it and gives them back; ships keep their order and names; every step
    /// undone and redone is the same world.
    /// </summary>
    [Fact]
    public void ChestsAndShipsUndoToTheByte()
    {
        if (!MatchKit.Available) return;
        var s = PlacedBuildingTests.OpenWithTribes();
        var e = s.Edit;
        var states = new List<(byte[], uint[], string)> { State(s) };
        var records = new List<EditRecord>();
        void Do(Action<MapEditing> change)
        {
            records.Add(Edit(s, change));
            states.Add(State(s));
        }
        var doodads = s.World.System<DoodadSystem>();
        var under = ChestCell(e, c => doodads.FindAt(c.SampleVertex) is not null);
        var tree = ChestCell(e, c => e.DepositAt(c) is not null);
        Do(x => Assert.True(x.AddChest(Ware(0), 10, under).IsValid));
        Assert.Null(doodads.FindAt(under.SampleVertex));
        Do(x => Assert.True(x.AddChest(Ware(1), 3, tree).IsValid));
        Assert.Null(e.DepositAt(tree));
        Assert.False(e.CanPlaceChest(tree));
        Do(x => Assert.True(x.AddShip(0, ShipCell(x)).IsValid));
        Do(x => Assert.True(x.AddShip(1, ShipCell(x)).IsValid));
        Do(x => Assert.True(x.AddShip(0, ShipCell(x)).IsValid));
        Assert.Equal([0u, 0u, 1u], e.Ships.Select(x => x.ShipNumber));
        Assert.All(e.Ships, x => Assert.True(x.Finished && e.Map.HasBits(x.Cell, GridBits.Water)));
        Assert.False(e.CanPlaceShip(e.Ships[0].Cell));
        Assert.False(e.CanPlaceShip(e.StartPositions[0]));
        Do(x => Assert.True(x.Remove(x.Ships[0].Id)));
        Assert.Equal([0u, 0u], e.Ships.Select(x => x.ShipNumber));
        Do(x => Assert.True(x.Remove(x.Chests[0].Id)));
        Assert.False(e.Map.HasBits(under, GridBits.LogicObject));
        for (int i = records.Count - 1; i >= 0; i--)
        {
            e.Undo(records[i]);
            SameState(states[i], State(s), $"undo {i}");
        }
        for (int i = 0; i < records.Count; i++)
        {
            e.Redo(records[i]);
            SameState(states[i + 1], State(s), $"redo {i}");
        }
    }

    /// <summary>
    /// The exported map part with chests and ships is that of the same map without them, its continents too; the sections hold them,
    /// a good the registry lacks included.
    /// </summary>
    [Fact]
    public void TheMapPartHoldsNoneOfThem()
    {
        if (!MatchKit.Available) return;
        var (s, plain) = (PlacedBuildingTests.OpenWithTribes(), PlacedBuildingTests.OpenWithTribes());
        // cells with nothing that goes away under a chest
        var free = PlacedBuildingTests.Cells(s.Edit.Map).Where(c => s.Edit.CanPlaceChest(c) && s.Edit.DepositAt(c) is null
            && s.World.System<DoodadSystem>().FindAt(c.SampleVertex) is null).Where((_, i) => i % 50 == 0).Take(20).ToList();
        Edit(s, e =>
        {
            for (int i = 0; i < free.Count; i++) Assert.True(e.AddChest(Ware(i % 3), i + 1, free[i]).IsValid);
            for (int i = 0; i < 5; i++) Assert.True(e.AddShip(i % 2, ShipCell(e)).IsValid);
        });
        foreach (var session in new[] { s, plain }) Edit(session, e => e.RefreshForSave());
        PlacedBuildingTests.Same(S2mWriter.Write(PlacedBuildingTests.Export(plain)), S2mWriter.Write(PlacedBuildingTests.Export(s)), "the map part");
        Assert.All(free, c => Assert.True(s.Edit.Map.HasBits(c, GridBits.LogicObject)));

        var loaded = PlacedBuildingTests.Save(s, "placed", folder);
        Assert.Equal(20, MapChests.Of(loaded.Map).Count);
        Assert.Equal(5, MapShips.Of(loaded.Map).Count);
        var section = loaded.Map.Sections.Find(MapChests.SectionId)!;
        loaded.Map.Sections.Put(MapSection.Make(section.Id, section.Owner, 1, section.Root.Elements().Append(new XElement("Chest",
            new XAttribute("good", "amod.honey"), new XAttribute("amount", 4), new XAttribute("x", 7), new XAttribute("y", 8)))));
        var again = PlacedBuildingTests.Open(loaded);
        Assert.Contains(again.World.BuildWarnings, w => w.Contains("amod.honey", StringComparison.Ordinal));
        Assert.Equal(s.Edit.Chests.Select(c => (c.GoodId, c.GoodCount, c.Cell)), again.Edit.Chests.Select(c => (c.GoodId, c.GoodCount, c.Cell)));
        Assert.Equal(s.Edit.Ships.Select(x => (x.Owner, x.Cell, x.ShipNumber)), again.Edit.Ships.Select(x => (x.Owner, x.Cell, x.ShipNumber)));
        PlacedBuildingTests.Same(S2mWriter.Write(loaded.Map), S2mWriter.Write(PlacedBuildingTests.Export(again)), "opened and exported");
        foreach (var id in new[] { MapChests.SectionId, MapShips.SectionId })
            Assert.Equal(loaded.Map.Sections.Find(id)!.Bytes, PlacedBuildingTests.Export(again).Sections.Find(id)!.Bytes);
    }

    /// <summary>
    /// A match on the map has the chests and the active players' ships, the same in two worlds and after a load; a chest on a
    /// player's land opens.
    /// </summary>
    [Fact]
    public void AMatchStartsWithThem()
    {
        if (!MatchKit.Available) return;
        var s = PlacedBuildingTests.OpenWithTribes();
        var start = s.Edit.StartPositions[0];
        Edit(s, e =>
        {
            var near = HexGrid.Spiral(start, 8).First(c => HexGrid.Distance(c, start) > 4 && e.CanPlaceChest(c));
            Assert.True(e.AddChest(Ware(0), 7, near).IsValid);
            Assert.True(e.AddShip(1, ShipCell(e)).IsValid);
            Assert.False(e.ShipFindsAnchorage(0, ShipCell(e)));
            Assert.True(e.AddShip(0, PlacedBuildingTests.Cells(e.Map).First(c => e.CanPlaceShip(c) && e.ShipFindsAnchorage(0, c))).IsValid);
        });
        var loaded = PlacedBuildingTests.Save(s, "start", folder);
        World Match() => MatchKit.Build(loaded, MatchKit.Setup(loaded, (i, slot) => slot with
            { Kind = i == 0 ? SlotKind.LocalHuman : SlotKind.Closed, Tribe = PlacedBuildingTests.Tribes[0].Id }));
        var (a, b) = (Match(), Match());
        var ship = Assert.Single(a.System<NavySystem>().Ships);
        Assert.Equal((0, s.Edit.Ships[1].Cell, true), (ship.Owner, ship.Cell, ship.Finished));
        var chest = Assert.Single(a.System<ChestSystem>().Chests);
        Assert.Equal((Chest.GoodsContent, Ware(0).Id, 7, s.Edit.Chests[0].Cell), (chest.ContentKind, chest.GoodId, chest.GoodCount, chest.Cell));
        var (ha, hb) = (MatchKit.GameSpeedHost(a), MatchKit.GameSpeedHost(b));
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        for (int t = 0; t < 300; t++)
        {
            ha.Step();
            hb.Step();
        }
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        Assert.Equal(0, chest.Owner);
        var again = World.Load(a.Catalog, a.Registry!, SaveGame.Parse(a.Save(a.CurrentClock), a.Registry!));
        Assert.Equal(a.ComputeStateHash(), again.ComputeStateHash());
        Assert.Single(again.System<ChestSystem>().Chests);
        Assert.Equal(a.System<NavySystem>().Ships.Select(x => (x.Id, x.Cell)), again.System<NavySystem>().Ships.Select(x => (x.Id, x.Cell)));
        Assert.Single(a.System<NavySystem>().Ships);
    }
}
