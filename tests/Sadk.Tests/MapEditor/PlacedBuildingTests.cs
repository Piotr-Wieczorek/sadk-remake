using System.IO.Compression;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Village;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Buildings on a map (docs/remake/map-editor.md §6): placed as the game's own in the editor's world, undone to the byte, not in
/// the exported map part, and standing at a match's start.
/// </summary>
public sealed class PlacedBuildingTests : IDisposable
{
    const string MapName = "MP_2P_steinfjord";

    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-placed-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    internal static IReadOnlyList<RegistryEntry> Tribes => MatchKit.Registry.EntriesById(BaseKinds.Tribe);

    internal static RegistryEntry TypeOf(RegistryEntry tribe, Func<BuildingDef, bool> is_) =>
        MapEditing.BuildingTypes((TribeDef)tribe.Definition!, PlacementClassSet.Base).First(e => is_((BuildingDef)e.Definition!));

    internal static RegistryEntry Headquarters(RegistryEntry tribe) => TypeOf(tribe, VillageSystem.IsHeadquartersType);
    internal static RegistryEntry Tower(RegistryEntry tribe) => TypeOf(tribe, d => d.Military.TerritoryBuilding && d.Military.SoldierLimit > 0);
    internal static RegistryEntry Hut(RegistryEntry tribe) => TypeOf(tribe, d => d.Size == 7 && d.Production.WorkerLimit > 0);

    internal static EditorSession Open(LoadedMap? map = null)
    {
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map ?? MatchKit.Map(MapName));
        return s;
    }

    /// <summary>
    /// A map whose two slots have the first two tribes.
    /// </summary>
    internal static EditorSession OpenWithTribes()
    {
        var s = Open();
        s.Edit.Begin("tribes");
        s.Edit.SetPlayerTribe(0, Tribes[0].Id);
        s.Edit.SetPlayerTribe(1, Tribes[1].Id);
        s.Edit.End();
        return s;
    }

    internal static IEnumerable<MapPos> Cells(MapSystem map) =>
        Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width));

    /// <summary>
    /// The nearest cell to <paramref name="near"/> where a building may stand.
    /// </summary>
    internal static MapPos Site(MapEditing edit, RegistryEntry type, int slot, MapPos near, Func<MapPos, bool>? also = null) =>
        HexGrid.Spiral(near, 40).First(c => edit.CheckBuilding(type, slot, c) == BuildingCheck.Ok && also?.Invoke(c) != false);

    internal static EntityId Add(MapEditing edit, RegistryEntry type, int slot, MapPos cell, List<EditRecord>? records = null)
    {
        edit.Begin("building");
        var id = edit.AddBuilding(type, slot, cell);
        Assert.True(id.IsValid, $"{type.Key} at {cell}: {edit.CheckBuilding(type, slot, cell)}");
        records?.Add(edit.End());
        if (records is null) edit.End();
        return id;
    }

    internal static S2mMap Export(EditorSession s) => EditorWorlds.ExportMap(s.World, s.Opened);

    internal static void Same(byte[] a, byte[] b, string what)
    {
        int at = a.AsSpan().CommonPrefixLength(b);
        Assert.True(at == a.Length && a.Length == b.Length, $"{what}: differs at byte {at} of {a.Length} / {b.Length}");
    }

    LoadedMap Save(EditorSession s, string name) => Save(s, name, folder);

    internal static LoadedMap Save(EditorSession s, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"),
            MapPackages.Build(name, Export(s), null, null, new Dictionary<string, byte[]>(), null, MapFormat.Remake));
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath(name));
    }

    /// <summary>
    /// The world as far as an edit changes it: the map part, the land and the border marks, the buildings with their flags.
    /// </summary>
    internal static (byte[] Map, int[] Land, uint[] Bits, string Objects) State(EditorSession s)
    {
        var map = s.Edit.Map;
        return (S2mWriter.Write(Export(s)), Cells(map).Select(map.TerritoryAt).ToArray(), Cells(map).Select(map.GridStateAt).ToArray(),
            string.Join(";", s.Edit.Buildings.Select(b => $"{b.Id} {b.Type} {b.Owner} {b.Cell} flag {b.EntranceFlag}")));
    }

    internal static void SameState((byte[] Map, int[] Land, uint[] Bits, string Objects) a, (byte[] Map, int[] Land, uint[] Bits, string Objects) b, string what)
    {
        Assert.Equal(a.Objects, b.Objects);
        Assert.True(a.Land.AsSpan().SequenceEqual(b.Land), what + ": the land differs");
        Assert.True(a.Bits.AsSpan().SequenceEqual(b.Bits), what + ": the grid bits differ");
        Same(a.Map, b.Map, what);
    }

    /// <summary>
    /// A headquarters, a tower and a hut placed, the hut on the land they hold; each is the game's building, complete, with its
    /// flag and cells and nobody in it; undone and redone, and removed and undone, the world is as it was.
    /// </summary>
    [Fact]
    public void ABuildingIsTheGamesOwnAndUndoesToTheByte()
    {
        if (!MatchKit.Available) return;
        var s = OpenWithTribes();
        var (edit, map) = (s.Edit, s.Edit.Map);
        var tribe = Tribes[0];
        var start = edit.StartPositions[0];
        Assert.DoesNotContain(BuildingCheck.Ok, HexGrid.Spiral(start, 12).Select(c => edit.CheckBuilding(Hut(tribe), 0, c)));
        var states = new List<(byte[], int[], uint[], string)> { State(s) };
        var records = new List<EditRecord>();
        var hq = Add(edit, Headquarters(tribe), 0, Site(edit, Headquarters(tribe), 0, start), records);
        states.Add(State(s));
        var tower = Add(edit, Tower(tribe), 0, Site(edit, Tower(tribe), 0, start, c => HexGrid.Distance(c, start) > 8), records);
        states.Add(State(s));
        var hut = Add(edit, Hut(tribe), 0, Site(edit, Hut(tribe), 0, start), records);
        states.Add(State(s));
        Assert.Equal([0], map.Info.FixedTribeSlots);
        Assert.Equal([hq, tower, hut], edit.Buildings.Select(b => b.Id));
        foreach (var b in edit.Buildings)
        {
            Assert.True(b.Finished);
            Assert.Equal(0, b.WorkerCount);
            Assert.Equal(b, edit.BuildingAt(b.Cell));
            Assert.Equal(0, map.TerritoryAt(b.Cell));
            Assert.Equal(b.EntranceFlag, map.ObjectAt(HexGrid.Step(b.Cell, 1), CellLayer.Flag));
            Assert.All(b.FootprintCells, c => Assert.Equal(b, edit.BuildingAt(c)));
        }
        Assert.False(s.World.System<PlayerTable>()[0].Active);
        Assert.Contains(Cells(map), c => map.HasBits(c, GridBits.Border));

        for (int i = records.Count - 1; i >= 0; i--)
        {
            edit.Undo(records[i]);
            SameState(states[i], State(s), $"undo {i}");
        }
        Assert.Empty(map.Info.FixedTribeSlots);
        for (int i = 0; i < records.Count; i++)
        {
            edit.Redo(records[i]);
            SameState(states[i + 1], State(s), $"redo {i}");
        }
        edit.Begin("remove");
        Assert.True(edit.Remove(hq));
        var removed = edit.End();
        Assert.Equal([tower, hut], edit.Buildings.Select(b => b.Id));
        Assert.Equal([0], map.Info.FixedTribeSlots);
        edit.Undo(removed);
        SameState(states[^1], State(s), "a removal undone");
    }

    /// <summary>
    /// The editor's removal and its undo (detach, reattach) and a new player colour (announce again) carry their own reasons
    /// (<see cref="RemoveReason.Detached"/>, <see cref="AddReason.Reattached"/>, <see cref="RemoveReason.Reannounced"/>,
    /// <see cref="AddReason.Reannounced"/>), never a demolition or a placement, and the presentation's feed handles them in the
    /// arm of a removal and a placement: the model goes and comes back.
    /// </summary>
    [Fact]
    public void TheEditorsReasonsReachThePresentationAsARemovalAndAPlacement()
    {
        if (!MatchKit.Available) return;
        var s = OpenWithTribes();
        var edit = s.Edit;
        var tribe = Tribes[0];
        var start = edit.StartPositions[0];
        var records = new List<EditRecord>();
        var hq = Add(edit, Headquarters(tribe), 0, Site(edit, Headquarters(tribe), 0, start), records);
        var feed = new Core.Game.Rendering.Buildings.SimulationBuildings(_ => Godot.Colors.White);
        foreach (var e in s.World.TakeEvents()) feed.Apply(e);
        Assert.Equal(1, feed.Count);

        edit.Begin("remove");
        Assert.True(edit.Remove(hq));
        var removed = edit.End();
        var detached = s.World.TakeEvents();
        Assert.Contains(detached, e => e is BuildingRemoved { Reason: RemoveReason.Detached } r && r.Id == hq);
        Assert.Contains(detached, e => e is EntityRemoved { Kind.Name: "flag", Reason: RemoveReason.Detached });
        Assert.DoesNotContain(detached, e => e is EntityRemoved { Reason: RemoveReason.Removed });
        foreach (var e in detached) feed.Apply(e);
        Assert.Equal(0, feed.Count);

        edit.Undo(removed);
        var reattached = s.World.TakeEvents();
        Assert.Contains(reattached, e => e is BuildingAdded { Reason: AddReason.Reattached } a && a.Id == hq);
        Assert.DoesNotContain(reattached, e => e is EntityAdded { Reason: AddReason.Placed });
        foreach (var e in reattached) feed.Apply(e);
        Assert.Equal(1, feed.Count);

        edit.Begin("colour");
        Assert.True(edit.SetPlayerColour(0, 3) || edit.SetPlayerColour(0, 4));
        edit.End();
        var again = s.World.TakeEvents();
        Assert.Contains(again, e => e is BuildingRemoved { Reason: RemoveReason.Reannounced } r && r.Id == hq);
        Assert.Contains(again, e => e is BuildingAdded { Reason: AddReason.Reannounced } a && a.Id == hq);
        Assert.DoesNotContain(again, e => e is EntityRemoved { Reason: RemoveReason.Removed } or EntityAdded { Reason: AddReason.Placed });
        foreach (var e in again) feed.Apply(e);
        Assert.Equal(1, feed.Count);
    }

    /// <summary>
    /// The exported map part with buildings is that of the same map with the same ground and no building, and the world keeps its
    /// own; the buildings are in their section, and an opened map has them again.
    /// </summary>
    [Fact]
    public void TheMapPartHoldsOnlyTheGround()
    {
        if (!MatchKit.Available) return;
        var s = OpenWithTribes();
        var plain = OpenWithTribes();
        var (edit, map) = (s.Edit, s.Edit.Map);
        foreach (int slot in new[] { 0, 1 })
        {
            var start = edit.StartPositions[slot];
            Add(edit, Headquarters(Tribes[slot]), slot, Site(edit, Headquarters(Tribes[slot]), slot, start));
            for (int i = 0; i < 3; i++) Add(edit, Hut(Tribes[slot]), slot, Site(edit, Hut(Tribes[slot]), slot, start));
        }
        plain.Edit.Begin("ground");
        int levelled = 0;
        for (int y = 0; y < map.VertexHeight; y++)
            for (int x = 0; x < map.VertexWidth; x++)
            {
                var v = new FinePos(x, y);
                if (plain.Edit.Map.HeightAt(v) != map.HeightAt(v)) levelled++;
                plain.Edit.SetHeight(v, map.HeightAt(v));
            }
        // what stood where the buildings are went with them
        foreach (var kind in new[] { EntityKind.Doodad, EntityKind.Animal, EntityKind.Deposit })
        {
            var all = new List<EntityId>();
            plain.World.Query(kind, map.All, all);
            foreach (var id in all)
                if (!s.World.TryGet<IEntityView>(id, out _)) plain.Edit.Remove(id);
        }
        plain.Edit.End();
        Assert.True(levelled > 0);
        foreach (var session in new[] { s, plain })
        {
            session.Edit.Begin("save");
            session.Edit.RefreshForSave();
            session.Edit.End();
        }
        Same(S2mWriter.Write(Export(plain)), S2mWriter.Write(Export(s)), "the map part");
        Assert.Equal(8, edit.Buildings.Count);
        Assert.All(edit.Buildings, b => Assert.True(map.HasBits(b.Cell, GridBits.Building | GridBits.Blocked)));

        var loaded = Save(s, "placed");
        Assert.Equal(8, MapBuildings.Of(loaded.Map).Count);
        var again = Open(loaded);
        Assert.Equal(edit.Buildings.Select(b => (b.Type, b.Owner, b.Cell)), again.Edit.Buildings.Select(b => (b.Type, b.Owner, b.Cell)));
        Same(S2mWriter.Write(loaded.Map), S2mWriter.Write(Export(again)), "opened and exported");
        Assert.Equal(Export(s).Sections.Find(MapBuildings.SectionId)!.Bytes, Export(again).Sections.Find(MapBuildings.SectionId)!.Bytes);
        Assert.Equal([0, 1], again.Edit.Map.Info.FixedTribeSlots);
        Assert.Equal(Cells(map).Select(map.TerritoryAt), Cells(map).Select(again.Edit.Map.TerritoryAt));
    }

    /// <summary>
    /// A match on the map: the headquarters of slot 0 is the map's, slot 1 gets the game's; the other buildings stand complete with
    /// a soldier or a worker; the ground is the map's; two worlds agree over the first ticks, and so does one loaded from a save.
    /// </summary>
    [Fact]
    public void AMatchStartsWithTheMapsBuildings()
    {
        if (!MatchKit.Available) return;
        var s = OpenWithTribes();
        var edit = s.Edit;
        var start = edit.StartPositions[0];
        var away = HexGrid.Spiral(start, 30).Where(c => HexGrid.Distance(c, start) >= 6 && edit.Map.InMap(c));
        var at = away.First(c => edit.CheckBuilding(Headquarters(Tribes[0]), 0, c) == BuildingCheck.Ok);
        Add(edit, Headquarters(Tribes[0]), 0, at);
        Add(edit, Tower(Tribes[0]), 0, Site(edit, Tower(Tribes[0]), 0, at));
        Add(edit, Hut(Tribes[0]), 0, Site(edit, Hut(Tribes[0]), 0, at));
        var loaded = Save(s, "start");

        World Match(SlotKind second) => MatchKit.Build(loaded, MatchKit.Setup(loaded, (i, slot) => slot with
            { Kind = i == 0 ? SlotKind.LocalHuman : i == 1 ? second : SlotKind.Closed, Tribe = Tribes[2].Id }));
        var a = Match(SlotKind.Computer);
        Assert.DoesNotContain(a.BuildWarnings, w => w.Contains("building", StringComparison.Ordinal));
        var village = a.System<VillageSystem>();
        Assert.Equal(Tribes[0].Id, a.System<PlayerTable>()[0].TribeId);
        var mine = village.Buildings.Where(b => b.Owner == 0).ToList();
        Assert.Equal(edit.Buildings.Select(b => (b.Type!.Key, b.Cell)), mine.Select(b => (b.Type!.Key, b.Cell)));
        Assert.Equal(edit.StartPositions[1], Assert.Single(village.Buildings, b => b.Owner == 1).Cell);
        IMapInfoView info = a.System<MapSystem>();
        Assert.Equal([at, edit.StartPositions[1], null], new[] { 0, 1, 2 }.Select(info.StartOf));
        Assert.All(mine, b => Assert.True(b.Finished && !b.MarkedOutsideTerritory && b.TerritoryActive));
        Assert.NotEmpty(mine[0].OutputStock.Entries);
        Assert.Equal(1, mine[2].WorkerCount);
        var first = Assert.Single(village.Buildings, b => b.Owner == 1);
        var (map, ground) = (a.System<MapSystem>(), edit.Map);
        for (int y = 0; y < map.VertexHeight; y++)
            for (int x = 0; x < map.VertexWidth; x++)
                if (HexGrid.Distance(HexGrid.CellOfVertex(new FinePos(x, y)), first.Cell) > 5) Assert.Equal(ground.HeightAt(new FinePos(x, y)), map.HeightAt(new FinePos(x, y)));

        var b2 = Match(SlotKind.Computer);
        var (ha, hb) = (MatchKit.GameSpeedHost(a), MatchKit.GameSpeedHost(b2));
        Assert.Equal(a.ComputeStateHash(), b2.ComputeStateHash());
        for (int t = 0; t < 300; t++)
        {
            ha.Step();
            hb.Step();
        }
        Assert.Equal(a.ComputeStateHash(), b2.ComputeStateHash());
        Assert.Equal(edit.Buildings.Count, village.Buildings.Count(b => b.Owner == 0 && edit.Buildings.Any(e => e.Cell == b.Cell)));

        var loadedWorld = World.Load(a.Catalog, a.Registry!, SaveGame.Parse(a.Save(a.CurrentClock), a.Registry!));
        Assert.Equal(a.ComputeStateHash(), loadedWorld.ComputeStateHash());
        Assert.Equal(village.Buildings.Select(b => b.Id), loadedWorld.System<VillageSystem>().Buildings.Select(b => b.Id));
        var hl = MatchKit.GameSpeedHost(loadedWorld);
        for (int t = 0; t < 50; t++)
        {
            ha.Step();
            hl.Step();
        }
        Assert.Equal(a.ComputeStateHash(), loadedWorld.ComputeStateHash());

        // a slot nobody plays has none
        var closed = Match(SlotKind.Closed);
        Assert.All(closed.System<VillageSystem>().Buildings, b => Assert.Equal(0, b.Owner));
    }

    /// <summary>
    /// Two players' buildings whose lands meet: a match starts with the border they make, and nobody is told of land lost.
    /// </summary>
    [Fact]
    public void NobodyLosesLandAtTheStart()
    {
        if (!MatchKit.Available) return;
        var s = OpenWithTribes();
        var edit = s.Edit;
        var (one, two) = (edit.StartPositions[0], edit.StartPositions[1]);
        Add(edit, Headquarters(Tribes[0]), 0, one);
        var land = edit.Buildings[0].TerritoryRange;
        // as near to the first as it may stand, so its land takes cells of the first's
        var at = HexGrid.Spiral(one, 2 * land).First(c => HexGrid.Distance(c, one) > land && edit.CheckBuilding(Headquarters(Tribes[1]), 1, c) == BuildingCheck.Ok);
        var mine = Cells(edit.Map).Where(c => edit.Map.TerritoryAt(c) == 0).ToList();
        Add(edit, Headquarters(Tribes[1]), 1, at);
        Assert.Contains(mine, c => edit.Map.TerritoryAt(c) == 1);
        var loaded = Save(s, "border");

        var world = MatchKit.Build(loaded, MatchKit.Setup(loaded, (i, slot) => slot with { Kind = i < 2 ? SlotKind.LocalHuman : SlotKind.Closed }));
        Assert.Equal([one, at], world.System<VillageSystem>().Buildings.Select(b => b.Cell));
        Assert.DoesNotContain(world.TakeEvents().OfType<MessagePosted>(), m => m.MessageKey == MapSystem.LostTerritoryMessage);
        Assert.Equal(Cells(edit.Map).Select(edit.Map.TerritoryAt), Cells(edit.Map).Select(world.System<MapSystem>().TerritoryAt));
    }

    /// <summary>
    /// A player's tribe stays while its buildings stand, a type the registry lacks is named and kept, and the refusals are told
    /// apart.
    /// </summary>
    [Fact]
    public void TheRulesOfPlacementAndTheUnknownType()
    {
        if (!MatchKit.Available) return;
        var s = Open();
        var edit = s.Edit;
        var start = edit.StartPositions[0];
        edit.Begin("no tribe");
        edit.SetPlayerTribe(0, -1);
        edit.End();
        Assert.Equal(BuildingCheck.NoTribe, edit.CheckBuilding(Headquarters(Tribes[0]), 0, start));
        edit.Begin("tribes");
        edit.SetPlayerTribe(0, Tribes[0].Id);
        edit.SetPlayerTribe(1, Tribes[1].Id);
        edit.End();
        Assert.Equal(BuildingCheck.OtherTribe, edit.CheckBuilding(Tower(Tribes[1]), 0, start));
        Assert.Equal(BuildingCheck.OutsideMap, edit.CheckBuilding(Tower(Tribes[0]), 0, new MapPos(-1, 4)));
        var at = Site(edit, Headquarters(Tribes[0]), 0, start);
        Add(edit, Headquarters(Tribes[0]), 0, at);
        Assert.Equal(BuildingCheck.OtherPlayersLand, edit.CheckBuilding(Tower(Tribes[1]), 1, HexGrid.Step(at, 2, 6)));
        Assert.Equal(BuildingCheck.TooClose, edit.CheckBuilding(Tower(Tribes[0]), 0, HexGrid.Step(at, 2, 3)));
        edit.Begin("tribe");
        Assert.False(edit.SetPlayerTribe(0, Tribes[1].Id));
        Assert.True(edit.SetPlayerColour(0, 5));
        edit.End();
        Assert.Equal(Tribes[0].Id, edit.PlayerSlots[0].Tribe);
        Assert.Equal(5, s.World.System<PlayerTable>()[0].ColorIndex);

        var map = Export(s);
        var section = map.Sections.Find(MapBuildings.SectionId)!;
        map.Sections.Put(MapSection.Make(section.Id, section.Owner, 1,
            section.Root.Elements().Append(new System.Xml.Linq.XElement("Building", new System.Xml.Linq.XAttribute("type", "amod.tower"),
                new System.Xml.Linq.XAttribute("slot", 1), new System.Xml.Linq.XAttribute("x", 5), new System.Xml.Linq.XAttribute("y", 6)))));
        var other = Open(s.Loaded with { Map = map });
        Assert.Contains(other.World.BuildWarnings, w => w.Contains("amod.tower", StringComparison.Ordinal));
        Assert.Single(other.Edit.Buildings);
        Assert.Equal(map.Sections.Find(section.Id)!.Bytes, Export(other).Sections.Find(section.Id)!.Bytes);
    }
}
