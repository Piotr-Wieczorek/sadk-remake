using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Copy mode's copies (<see cref="MapCopy"/>, <see cref="PasteOptions"/>; docs/remake/map-editor.md §4.3, Copy): the capture, the
/// paste through the set-up mode with its undo, the turns on the lattice, the original's presets and copy buffer read as data.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class ShapingCopyTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    /// <summary>
    /// A copy turned over lands on the mirror place of the lattice: from left to right a vertex's position on the plane (its column
    /// plus half a step on an odd row) is negated, from top to bottom its row; turned twice it is back.
    /// </summary>
    [Fact]
    public void ACopyTurnsOverOnTheLattice()
    {
        var x = new PasteOptions { FlipX = true };
        var y = new PasteOptions { FlipY = true };
        for (int dy = -9; dy <= 9; dy++)
            for (int dx = -9; dx <= 9; dx++)
            {
                double plane = dx + 0.5 * (dy & 1);
                var (tx, ty) = MapCopy.Turned(dx, dy, x);
                Assert.Equal(dy, ty);
                Assert.Equal(-plane, tx + 0.5 * (ty & 1));
                Assert.Equal((dx, dy), MapCopy.Turned(tx, ty, x));
                Assert.Equal((dx, -dy), MapCopy.Turned(dx, dy, y));
            }
        // a cell's sample vertex lands on a cell's sample vertex, turned or not, from any row
        foreach (var o in new[] { x, y, new PasteOptions { FlipX = true, FlipY = true } })
            for (int cy = 0; cy < 4; cy++)
            {
                var centre = new MapPos(10, 10 + cy).SampleVertex;
                for (int r = 0; r < 4; r++)
                {
                    var s = new MapPos(10 + r, 12 + r).SampleVertex;
                    var (tx, ty) = MapCopy.Turned(s.X - centre.X, s.Y - centre.Y, o);
                    var at = new MapPos(20, 21).SampleVertex;
                    var t = new FinePos(at.X + tx, at.Y + ty);
                    Assert.Equal(t, HexGrid.CellOfVertex(t).SampleVertex);
                }
            }
    }

    /// <summary>
    /// A copy taken with its heights, patterns and objects and put down elsewhere gives the place the copied heights and patterns
    /// (heights as they are) and puts the deposits down where they may stand; Add raises the ground by the copy's relief. The paste
    /// is one edit, and undone it gives the map part back byte for byte, with the doodads the deposit's bracket rule took off
    /// anywhere on the map (<see cref="DoodadSystem.Obstructed"/>; steinfjord has nine) back in place.
    /// </summary>
    [Fact]
    public void ACopyIsPutDownAndUndone()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var from = resources.Deposits.First(d => d.Definition?.TreeTypes.Count > 0).Cell;
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 8);
        Assert.Equal(HexGrid.SpiralCount(8), copy.Vertices.Count);
        Assert.NotEmpty(copy.ObjectsOf(DepositSection.SectionId));
        Assert.Equal(copy.Cells.Count, copy.Cells.Select(c => (c.X, c.Y)).Distinct().Count());

        // a place on land far enough away
        var to = new MapPos(from.X > map.Width / 2 ? from.X - 25 : from.X + 25, from.Y);
        edit.Begin("paste");
        int done = copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions());
        var pasted = edit.End();
        Assert.True(done > 0);
        foreach (var v in copy.Vertices)
            Assert.Equal(v.Height, map.HeightAt(new FinePos(to.SampleVertex.X + v.X, to.SampleVertex.Y + v.Y)));
        foreach (var c in copy.ObjectsOf(TextureSection.SectionId))
            Assert.Equal(CopyKeys.Id(MatchKit.Registry, BaseKinds.Pattern, c.Key), map.PatternAt(HexGrid.CellOfVertex(new FinePos(to.SampleVertex.X + c.X, to.SampleVertex.Y + c.Y))));
        Assert.Contains(copy.CellsAt(to, new PasteOptions(), map.Width, map.Height), c => resources.DepositAt(c) is not null);
        var after = Export(world);

        edit.Undo(pasted);
        Assert.Equal(before, Export(world));
        edit.Redo(pasted);
        Assert.Equal(after, Export(world));
        edit.Undo(pasted);
        Assert.Equal(before, Export(world));

        // Add: the copy's relief over the ground there
        var heights = copy.Vertices.Select(v => map.HeightAt(new FinePos(to.SampleVertex.X + v.X, to.SampleVertex.Y + v.Y))).ToList();
        edit.Begin("add");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Height = HeightPaste.Add, Patterns = false, Deposits = false,
            Animals = false, Doodads = false, BlockingDoodads = false, Resources = false });
        var added = edit.End();
        for (int i = 0; i < copy.Vertices.Count; i++)
        {
            var v = copy.Vertices[i];
            Assert.Equal(heights[i] + v.Height - copy.BaseHeight, map.HeightAt(new FinePos(to.SampleVertex.X + v.X, to.SampleVertex.Y + v.Y)));
        }
        edit.Undo(added);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Replace what is there (map-editor.md §4.3, Copy): the target's deposits of a type taken are gone where the source has
    /// none and its deposits are the source's; a type switched off stays where it was; without the switch the paste only adds.
    /// Undone, the target is as before, to the byte.
    /// </summary>
    [Fact]
    public void ReplacingLeavesTheTargetAsTheSource()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var depositCells = resources.Deposits.Select(d => d.Cell).ToHashSet();
        // a source and a target of the same size, both with deposits
        var (from, to) = (from f in depositCells
                          from t in depositCells
                          where HexGrid.Distance(f, t) > 20 && f.X > 10 && f.Y > 10 && t.X > 10 && t.Y > 10
                              && f.X < map.Width - 10 && f.Y < map.Height - 10 && t.X < map.Width - 10 && t.Y < map.Height - 10
                          select (f, t)).First();
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 8);
        var o = new PasteOptions { Height = HeightPaste.Off, Patterns = false, Animals = false, Doodads = false, BlockingDoodads = false,
            Resources = false, Ambients = false, Caves = false };
        var target = copy.CellsAt(to, o, map.Width, map.Height).ToList();
        var deposits = copy.ObjectsOf(DepositSection.SectionId).ToDictionary(o => (o.X, o.Y), o => (string?)o.Key);
        var source = copy.Cells.ToDictionary(c => HexGrid.CellOfVertex(new FinePos(to.SampleVertex.X + c.X, to.SampleVertex.Y + c.Y)), c => deposits.GetValueOrDefault((c.X, c.Y)));
        string? DepositAt(MapPos c) => resources.DepositAt(c)?.Type?.Key;
        var before = LogicTests.Export(world);
        var kept = target.Select(DepositAt).OfType<string>().First();

        // only adding: every deposit the target had is still there
        var had = target.ToDictionary(c => c, DepositAt);
        edit.Begin("add");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        var added = edit.End();
        Assert.All(had.Where(kv => kv.Value is not null), kv => Assert.Equal(kv.Value, DepositAt(kv.Key)));
        edit.Undo(added);
        Assert.Equal(before, LogicTests.Export(world));

        // replacing: where the source has none, the target has none, except the type switched off
        o.Replace = true;
        var keptType = MatchKit.Registry.Get(BaseKinds.Deposit, kept);
        o.Take(keptType, false);
        var keptCells = target.Where(c => DepositAt(c) == kept).ToList();
        edit.Begin("replace");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        var replaced = edit.End();
        foreach (var c in target)
        {
            if (keptCells.Contains(c)) Assert.Equal(kept, DepositAt(c));
            else if (source.GetValueOrDefault(c) is null) Assert.Null(DepositAt(c));
        }
        Assert.Contains(target, c => source.GetValueOrDefault(c) is { } k && k != kept && DepositAt(c) == k);
        edit.Undo(replaced);
        Assert.Equal(before, LogicTests.Export(world));
    }

    /// <summary>
    /// Replace what is there at the map's last rows and columns: the vertex grid ends a row and a column beyond the cells, and a
    /// copy that reaches them is put down on the cells there are. Undone to the byte.
    /// </summary>
    [Fact]
    public void ReplacingReachesTheMapsEdge()
    {
        if (!MatchKit.Available) return;
        using var kind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = LogicTests.Export(world);
        var copy = MapCopy.Capture(world, WholeDisc.Instance, new MapPos(map.Width / 2, map.Height / 2).SampleVertex, 12);
        foreach (var at in new[] { new MapPos(0, 0), new MapPos(map.Width - 1, 0), new MapPos(0, map.Height - 1),
                                   new MapPos(map.Width - 1, map.Height - 1), new MapPos(map.Width / 2, map.Height - 1) })
        {
            edit.Begin("edge");
            Assert.True(copy.Paste(edit, WholeDisc.Instance, at, new PasteOptions { Replace = true }) > 0);
            edit.Undo(edit.End());
            Assert.Equal(before, LogicTests.Export(world));
        }
    }

    /// <summary>
    /// The fine choice of what is copied (map-editor.md §4.3, Copy: "What is copied"): a copy lists its types by layer with how often
    /// they are there, and a type switched off is not put down while the others of its layer are; the switch outlives a clone.
    /// </summary>
    [Fact]
    public void ATypeSwitchedOffIsNotPutDown()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var registry = MatchKit.Registry;
        var edit = new MapEditing(world);
        var from = resources.Deposits.First(d => d.Definition?.TreeTypes.Count > 0).Cell;
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 8);
        var contents = copy.Contents(registry);
        Assert.Equal(copy.ObjectsOf(TextureSection.SectionId).Count, contents.Where(c => c.Section == TextureSection.SectionId).Sum(c => c.Count));
        Assert.Equal(copy.ObjectsOf(DepositSection.SectionId).Count, contents.Where(c => c.Section == DepositSection.SectionId).Sum(c => c.Count));
        Assert.Equal(copy.ObjectsOf(DoodadSection.SectionId).Count + copy.ObjectsOf(DoodadSection.BlockingId).Count,
            contents.Where(c => c.Section is DoodadSection.SectionId or DoodadSection.BlockingId).Sum(c => c.Count));
        var o = new PasteOptions { Height = HeightPaste.Off, Patterns = false, Animals = false, Doodads = false, BlockingDoodads = false,
            Resources = false, Ambients = false, Caves = false };
        var to = new MapPos(from.X > map.Width / 2 ? from.X - 25 : from.X + 25, from.Y);
        var target = copy.CellsAt(to, o, map.Width, map.Height).ToList();
        Dictionary<RegistryEntry, int> Deposits() => target.Select(c => resources.DepositAt(c)?.Type).OfType<RegistryEntry>()
            .GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        Dictionary<RegistryEntry, int> Added(Dictionary<RegistryEntry, int> before) => Deposits()
            .Select(kv => (kv.Key, kv.Value - before.GetValueOrDefault(kv.Key))).Where(t => t.Item2 > 0).ToDictionary();
        var before = Deposits();

        // every type taken: the types that land there
        edit.Begin("all");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        var all = edit.End();
        var landed = Added(before);
        edit.Undo(all);
        Assert.NotEmpty(landed);
        var tree = landed.Keys.OrderBy(t => t.Key, StringComparer.Ordinal).First();
        Assert.Contains(contents, c => c.Section == DepositSection.SectionId && c.Entry == tree);

        o.Take(tree, false);
        Assert.False(o.Puts(DepositSection.SectionId, tree));
        var other = o.Clone();
        Assert.True(other.Skipped.SetEquals(o.Skipped));
        other.Take(tree, true);
        Assert.False(o.Takes(tree));
        edit.Begin("skipped");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        var skipped = edit.End();
        var without = Added(before);
        Assert.DoesNotContain(tree, without.Keys);
        foreach (var (type, n) in landed)
            if (type != tree) Assert.Equal(n, without.GetValueOrDefault(type));
        edit.Undo(skipped);

        // a layer's switch and its types are apart: the layer off puts nothing of it down, whatever its types
        var layers = ObjectParts.Sections.All().Where(s => s.CopyText is not null).Select(s => s.Id).ToList();
        Assert.Equal(11, layers.Count);
        foreach (var layer in layers)
        {
            var p = new PasteOptions();
            Assert.True(p.Uses(layer));
            p.Use(layer, false);
            Assert.False(p.Uses(layer));
            Assert.False(p.Puts(layer, tree));
        }
    }

    /// <summary>
    /// A copy keeps a cell's ambient sound (<c>MapCellInfo_Query</c> S 006011b0: the first on the cell) and its animal cave (the
    /// remake's), puts them down where the cell has no ambient (<c>MapEditor_PasteCell</c> S 00601300, <c>useAmbient</c>) and a
    /// spawn point may stand, undone to the byte; a kept copy's file keeps both; the original's presets start with both off.
    /// </summary>
    [Fact]
    public void ACopyCarriesAmbientSoundsAndCaves()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var registry = MatchKit.Registry;
        var cave = registry.Entries(BaseKinds.SpawnPointType).First(e => e.Definition is SpawnPointTypeDef { Type: SpawnType.Animal });
        var sound = registry.Entries(BaseKinds.Sound).First(e => e.Definition is SoundDef { Type: SoundType.Ambient });
        var inner = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
            .Where(c => c.X > 10 && c.Y > 10 && c.X < map.Width - 10 && c.Y < map.Height - 10).ToList();
        bool Free(MapPos c) => edit.CanPlaceSpawn(c) && edit.CanPlaceAmbient(c);
        var from = inner.First(Free);
        var to = inner.First(c => Free(c) && HexGrid.Distance(c.SampleVertex, from.SampleVertex) > 80);

        edit.Begin("objects");
        Assert.True(edit.AddSpawn(cave, from).IsValid);
        edit.AddAmbient(sound.Id, from);
        edit.End();
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 4);
        var centre = copy.Cells.Single(c => c.X == 0 && c.Y == 0);
        Assert.Equal(sound.Key, copy.ObjectsOf(AmbientSection.SectionId).Single(o => o.X == 0 && o.Y == 0).Key);
        Assert.Equal(cave.Key, copy.ObjectsOf(SpawnSection.CavesId).Single(o => o.X == 0 && o.Y == 0).Key);

        var only = new PasteOptions { Height = HeightPaste.Off, Patterns = false, Deposits = false, Animals = false, Doodads = false,
            BlockingDoodads = false, Resources = false };
        var before = Export(world);
        edit.Begin("paste");
        Assert.True(copy.Paste(edit, WholeDisc.Instance, to, only) >= 2);
        var pasted = edit.End();
        var ambients = world.System<AmbientSystem>();
        Assert.Equal(sound.Id, ambients.Ambients[ambients.FindAt(to)].Sound);
        Assert.Equal(cave, edit.SpawnAt(to)?.Type);
        // a second paste puts nothing on the cells that now have them
        edit.Begin("again");
        copy.Paste(edit, WholeDisc.Instance, to, only);
        var again = edit.End();
        Assert.Equal(1, ambients.Ambients.Count(a => a.Cell == to));
        edit.Undo(again);
        edit.Undo(pasted);
        Assert.Equal(before, Export(world));

        var kept = MapCopy.FromXml(copy.ToXml());
        Assert.Equal(copy.Cells, kept.Cells);
        Assert.False(PasteOptions.Preset("x").Ambients || PasteOptions.Preset("x").Caves);
    }

    /// <summary>
    /// The installation's <c>copypaste.lua</c> gives the original's five paste presets, each with what its calls set and the rest
    /// off (<c>FindOrAddPasteSetting</c> S 00608f50).
    /// </summary>
    [Fact]
    public void TheOriginalsPastePresetsAreRead()
    {
        if (!MatchKit.Available) return;
        var log = new List<string>();
        var presets = PastePresets.Read(MatchKit.Vfs, log.Add);
        Assert.Empty(log);
        Assert.Equal(new[] { "Height", "HeightAdd", "HeightSub", "Doodads", "Deposit" }, presets.Select(p => p.Name));
        Assert.Equal(HeightPaste.Copy, presets[0].Height);
        Assert.Equal(HeightPaste.Add, presets[1].Height);
        Assert.Equal(HeightPaste.Subtract, presets[2].Height);
        Assert.True(presets[3].Doodads && presets[3].BlockingDoodads && presets[3].Height == HeightPaste.Off && !presets[3].Patterns);
        Assert.True(presets[4].Deposits && !presets[4].Doodads);
    }

    /// <summary>
    /// The original's copy buffer file (<c>copypaste.dat</c>, S 00606050) is read into a copy: each vertex once with its height and
    /// doodad, each cell once with the first record's pattern, deposit and ambient sound.
    /// </summary>
    [Fact]
    public void TheOriginalsCopyBufferIsRead()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var tree = registry.Entries(BaseKinds.Deposit)[0];
        var sound = registry.Entries(BaseKinds.Sound).First(e => e.Definition is SoundDef { Type: SoundType.Ambient });
        var records = new List<int[]>();
        foreach (var v in HexGrid.Spiral(new FinePos(0, 0), 2))
            records.Add([v.X, v.Y, 100 + v.X, 5, v == new FinePos(0, 0) ? tree.Id : -1, -1, -1, -1, v == new FinePos(0, 0) ? sound.Id : -1]);
        var data = new List<byte>();
        data.AddRange(BitConverter.GetBytes(1));
        data.AddRange(BitConverter.GetBytes(records.Count));
        foreach (var r in records)
        {
            data.AddRange(BitConverter.GetBytes(1));
            foreach (int f in r) data.AddRange(BitConverter.GetBytes(f));
        }
        var copy = MapCopy.FromCopyPasteDat(data.ToArray(), registry, "copypaste.dat")!;
        Assert.Equal(records.Count, copy.Vertices.Count);
        Assert.Equal(2, copy.Radius);
        Assert.All(copy.Vertices, v => Assert.Equal(100 + v.X, v.Height));
        Assert.Equal(tree.Key, copy.ObjectsOf(DepositSection.SectionId).Single(o => o.X == 0 && o.Y == 0).Key);
        Assert.Equal(sound.Key, copy.ObjectsOf(AmbientSection.SectionId).Single(o => o.X == 0 && o.Y == 0).Key);
        Assert.Equal(copy.Cells.Count, copy.ObjectsOf(TextureSection.SectionId).Count);
        Assert.All(copy.ObjectsOf(TextureSection.SectionId), o => Assert.Equal(5, CopyKeys.Id(registry, BaseKinds.Pattern, o.Key)));
        Assert.Null(MapCopy.FromCopyPasteDat([1, 0, 0], registry, "short"));
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}
