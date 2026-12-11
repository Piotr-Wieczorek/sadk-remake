using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map editor's set-up mode (<see cref="MapEditing"/>, docs/remake/map-editor.md §5) and the grid-bit passes it runs
/// (<see cref="GridBitPasses"/>), on the converted shipped maps.
/// </summary>
public sealed class MapEditingTests(ITestOutputHelper output)
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    /// <summary>
    /// The water, shore and cliff passes over the whole map (<c>RefreshWaterAndCliffsAll</c> S 00672f30, which the original's
    /// editor runs before it saves) and the pattern bits (<c>MapModifier_RefreshPatternBitsAll</c> S 00673050) give every shipped
    /// free-game map's stored bits back: the passes are the original's.
    /// </summary>
    [Theory]
    [MemberData(nameof(FreeGameMaps))]
    public void PassesGiveTheShippedMapsBitsBack(string name)
    {
        if (!MatchKit.Available) return;
        var world = Open(name);
        var map = world.System<MapSystem>();
        var stored = map.GridStates.ToArray();
        var storedResources = Enumerable.Range(0, stored.Length).Select(i => map.ResourceAt(new MapPos(i % map.Width, i / map.Width))).ToArray();
        var passes = new GridBitPasses(world);
        passes.RefreshWater(0, 0, map.Width, map.Height);
        passes.RefreshShore(0, 0, map.Width, map.Height);
        passes.RefreshPatternBitsAll();
        passes.RebuildCliffsAll();
        var bits = new (uint Bit, string Name)[]
        {
            (GridBits.Water, "water"), (GridBits.Shore, "shore"), (GridBits.Cliff, "cliff"), (GridBits.Blocked, "blocked"),
            (GridBits.Mining, "mining"), (GridBits.Buildable, "buildable"), (GridBits.ShipGround, "ship ground"),
        };
        var differ = new List<string>();
        foreach (var (bit, bitName) in bits)
        {
            int n = 0;
            for (int i = 0; i < stored.Length; i++)
                if (((stored[i] ^ map.GridStates[i]) & bit) != 0) n++;
            if (n > 0) differ.Add($"{bitName}: {n} cells");
        }
        int resources = 0;
        for (int i = 0; i < stored.Length; i++)
            if (map.ResourceAt(new MapPos(i % map.Width, i / map.Width)) != storedResources[i]) resources++;
        if (resources > 0) differ.Add($"ground resources emptied: {resources} cells");
        output.WriteLine($"{name}: {(differ.Count == 0 ? "identical" : string.Join(", ", differ))}");
        Assert.Empty(differ);
    }

    /// <summary>
    /// The remake editor's cliff rule (<see cref="CliffRule.Symmetric"/>) on every shipped free-game map: every steep step keeps a
    /// mark (the wall has no gap), the marks are about as many as the original editor's stored ones (within 3 %), and a rebuild
    /// of a part of the map gives the marks of the whole rebuild there (the marks follow from the ground around them, not from
    /// the order of the pass). The output names how many cells it marks otherwise than the original and how many cells' building
    /// spots change.
    /// </summary>
    [Theory]
    [MemberData(nameof(FreeGameMaps))]
    public void TheSymmetricCliffRuleOnTheShippedMaps(string name)
    {
        if (!MatchKit.Available) return;
        var world = Open(name);
        var map = world.System<MapSystem>();
        var stored = map.GridStates.ToArray();
        var query = GameQuery.AllOwnedBy(map, Core.MapEditor.EditorOverlays.AskedPlayer);
        uint[] Spots()
        {
            map.RecomputeConstruction(map.All);
            var spots = new uint[stored.Length];
            for (int i = 0; i < spots.Length; i++) spots[i] = Core.MapEditor.EditorOverlays.SpotFlags(query, new MapPos(i % map.Width, i / map.Width));
            return spots;
        }
        var storedSpots = Spots();

        var passes = new GridBitPasses(world) { Rule = CliffRule.Symmetric };
        passes.RebuildCliffsAll();
        var whole = map.GridStates.ToArray();
        int gaps = 0, marks = 0, added = 0, gone = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                for (int dir = 0; dir < 3; dir++)
                {
                    var o = HexGrid.Step(c, dir);
                    if (GridBitPasses.IsCliffEdge(map, c, o) && !map.HasBits(c, GridBits.Cliff) && !map.HasBits(o, GridBits.Cliff)) gaps++;
                }
                int i = y * map.Width + x;
                bool was = (stored[i] & GridBits.Cliff) != 0, now = (whole[i] & GridBits.Cliff) != 0;
                if (now) marks++;
                if (now && !was) added++;
                if (was && !now) gone++;
            }
        var spots = Spots();
        int spotsChanged = Enumerable.Range(0, spots.Length).Count(i => spots[i] != storedSpots[i]);
        int original = stored.Count(b => (b & GridBits.Cliff) != 0);
        output.WriteLine($"{name}: original {original} marks, symmetric {marks} (+{added} −{gone}), building spots changed on {spotsChanged} cells");
        Assert.Equal(0, gaps);
        Assert.InRange(marks, original * 0.97, original * 1.03 + 10);

        // a part rebuilt (a rectangle through the middle, its marks cleared first) gives the whole rebuild's marks back
        passes.UpdateCliffs(map.Width / 4, map.Height / 3, map.Width * 3 / 4, map.Height * 2 / 3);
        Assert.Equal(whole.Select(b => b & GridBits.Cliff), map.GridStates.ToArray().Select(b => b & GridBits.Cliff));
    }

    public static TheoryData<string> FreeGameMaps()
    {
        var data = new TheoryData<string>();
        foreach (var m in MatchKit.FreeGameMaps) data.Add(m);
        return data;
    }

    /// <summary>
    /// An edit of heights across the water level, patterns, a ground resource, added and removed deposits, a doodad and an
    /// animal: undone, the world's map part is the one before the edit to the byte (the id counter aside, which no undo takes
    /// back); redone, the one after it.
    /// </summary>
    [Fact]
    public void UndoAndRedoGiveTheMapPartBack()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);

        var centre = new MapPos(map.Width / 2, map.Height / 2);
        var tree = resources.Deposits.First(d => d.Definition is { } def && def.TreeTypes.Count > 0);
        var pattern = MatchKit.Registry.Entries(BaseKinds.Pattern).First(p => p.Definition is PatternDef { Blocked: false, ForBuilding: true }).Id;
        var doodad = MatchKit.Registry.Entries(BaseKinds.Doodad).First(d => d.Definition is DoodadDef { Blocking: false, LifeTime: < 1 });
        var animal = MatchKit.Registry.Entries(BaseKinds.Animal)[0];

        edit.Begin("test");
        foreach (var v in HexGrid.Spiral(centre.SampleVertex, 12)) edit.SetHeight(v, map.WaterLevel - 500);   // a lake
        foreach (var c in HexGrid.Spiral(new MapPos(centre.X + 20, centre.Y), 3)) edit.SetPattern(c, pattern);
        edit.SetResource(new MapPos(centre.X - 20, centre.Y), new CellResource(3, 0));
        Assert.True(edit.Remove(tree.Id));
        edit.AddDoodad(doodad, new MapPos(centre.X + 30, centre.Y).SampleVertex);
        edit.AddAnimal(animal, new MapPos(centre.X + 31, centre.Y + 2));
        var record = edit.End();
        Assert.True(record.Changed > 100, $"{record.Changed} places changed");
        world.TakeEvents();
        var after = Export(world);
        Assert.NotEqual(before, after);

        edit.Undo(record);
        Assert.Equal(before, Export(world));
        edit.Redo(record);
        Assert.Equal(after, Export(world));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A height that crosses the water level sets the water bit of the cell whose sample vertex it is and the shore bits around,
    /// as <c>SetVertexElevation</c> S 006736a0 does; the edit's close updates the cliff bits and announces the heights.
    /// </summary>
    [Fact]
    public void HeightBelowTheWaterLevelMakesWaterAndShore()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        // a dry cell whose neighbours are dry
        var cell = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
            .First(c => c.X > 5 && c.Y > 5 && c.X < map.Width - 5 && c.Y < map.Height - 5
                        && HexGrid.Spiral(c, 2).All(n => !map.HasBits(n, GridBits.Water | GridBits.Shore)));
        world.TakeEvents();
        edit.Begin("test");
        edit.SetHeight(cell.SampleVertex, map.WaterLevel - 1);
        var record = edit.End();
        Assert.True(map.HasBits(cell, GridBits.Water));
        foreach (var n in HexGrid.Neighbours(cell)) Assert.True(map.HasBits(n, GridBits.Shore), $"{n} is shore");
        Assert.Contains(world.TakeEvents(), e => e is MapChanged { Layer: var l } && l == MapLayer.Heights);
        edit.Undo(record);
        Assert.False(map.HasBits(cell, GridBits.Water));
        foreach (var n in HexGrid.Neighbours(cell)) Assert.False(map.HasBits(n, GridBits.Shore));
    }

    /// <summary>
    /// A brush held down shows each application (<see cref="MapEditing.Show"/>, the original's <c>FlushDirtyRects()</c> after
    /// S 00601a40): the heights are announced while the edit stays open, and the edit still undoes as one step.
    /// </summary>
    [Fact]
    public void ShowAnnouncesTheHeightsAndKeepsOneUndoStep()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var v = new MapPos(map.Width / 2, map.Height / 2).SampleVertex;
        world.TakeEvents();
        edit.Begin("stroke");
        edit.SetHeight(v, map.HeightAt(v) + 300);
        Assert.DoesNotContain(world.TakeEvents(), e => e is MapChanged { Layer: var l } && l == MapLayer.Heights);
        edit.Show();
        Assert.Contains(world.TakeEvents(), e => e is MapChanged { Layer: var l } && l == MapLayer.Heights);
        Assert.NotNull(edit.Open);
        edit.SetHeight(v, map.HeightAt(v) + 300);
        edit.Show();
        var record = edit.End();
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Heights written inside <see cref="MapEditing.DeferWater"/> leave the map as the same writes one by one do: the whole map
    /// flipped about the water level (nearly every vertex crosses it) and a disc raised across a coast, on four shipped maps, the
    /// map parts equal byte for byte; undone, the map as before.
    /// </summary>
    [Theory]
    [InlineData("MP_2P_steinfjord")]
    [InlineData("MP_6P_ship_ahoi")]
    [InlineData("MP_4P_icicles")]
    [InlineData("C01")]
    public void DeferredWaterBitsAreTheVertexByVertexOnes(string name)
    {
        if (!MatchKit.Available) return;
        foreach (var change in new[] { "flip", "disc" })
        {
            byte[]? one = null;
            foreach (bool deferred in new[] { false, true })
            {
                var world = Open(name);
                var map = world.System<MapSystem>();
                var edit = new MapEditing(world);
                var before = Export(world);
                int level = map.WaterLevel;
                // a disc around the first shore cell's sample vertex
                var shore = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
                    .First(c => map.HasBits(c, GridBits.Shore));
                var vertices = change == "flip"
                    ? Enumerable.Range(0, map.VertexWidth * map.VertexHeight).Select(i => new FinePos(i % map.VertexWidth, i / map.VertexWidth)).ToList()
                    : HexGrid.Spiral(shore.SampleVertex, 24).Where(map.InVertexGrid).ToList();
                edit.Begin("heights");
                using (deferred ? edit.DeferWater() : null)
                    foreach (var v in vertices)
                        edit.SetHeight(v, change == "flip" ? 2 * level - map.HeightAt(v) : map.HeightAt(v) + 900);
                var record = edit.End();
                var after = Export(world);
                if (one is null) one = after;
                else Assert.True(one.AsSpan().SequenceEqual(after), $"{name} {change}: the deferred bits differ");
                edit.Undo(record);
                var undone = Export(world);
                int at = before.AsSpan().CommonPrefixLength(undone);
                Assert.True(at == before.Length && undone.Length == before.Length, $"{name} {change} deferred={deferred}: undo differs at byte {at} of {before.Length}");
            }
        }
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}
