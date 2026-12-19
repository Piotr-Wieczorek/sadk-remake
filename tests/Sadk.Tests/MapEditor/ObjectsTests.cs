using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Modes;
using Core.MapEditor.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map editor's object tools (docs/remake/map-editor.md §4.2, §4.3): the placements and rules of <see cref="MapEditing"/>'s
/// object part on the converted shipped maps, their undo to the byte, the object list's data (biomes, ground resources), Fill's
/// region and Select's magic wand.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class ObjectsTests(ITestOutputHelper output)
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static ObjectData ShippedObjectData()
    {
        var data = new ObjectData();
        data.Add(XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "objects.xml")).Root);
        return data;
    }

    static IEnumerable<MapPos> Cells(MapSystem map) =>
        Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width));

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    /// <summary>
    /// A spawn point (<c>LogicSpawnSystem::AddSpawn</c> S 0052cf50), an ambient sound (<c>NLogic::Ambients::Add</c> S 00536f40) and
    /// a ground resource (<c>AddResourceAtCell</c> S 006745e0) placed, and an ambient and a deposit taken away, in one edit: undone,
    /// the map part is the one before to the byte; redone, the one after.
    /// </summary>
    [Fact]
    public void SpawnsAmbientsAndResourcesUndoToTheByte()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var registry = MatchKit.Registry;
        var before = Export(world);

        var spawnType = registry.Entries(BaseKinds.SpawnPointType).First(e => e.Definition is SpawnPointTypeDef { Type: SpawnType.Animal });
        var sound = registry.Entries(BaseKinds.Sound).First(e => e.Definition is SoundDef { Type: SoundType.Ambient });
        var gold = registry.Get(BaseKinds.Good, "gold");
        var free = Cells(map).Where(c => c.X > 4 && c.Y > 4 && c.X < map.Width - 4 && c.Y < map.Height - 4).ToList();
        var spawnCell = free.First(edit.CanPlaceSpawn);
        var ambientCell = free.First(c => c != spawnCell && edit.CanPlaceAmbient(c));
        var goldCell = free.First(c => map.ResourceAt(c).Type == -1 && map.CanHoldResourceAt(c, gold.Id));
        var deposit = world.System<ResourceSystem>().Deposits[0];

        edit.Begin("test");
        Assert.True(edit.AddSpawn(spawnType, spawnCell).IsValid);
        edit.AddAmbient(sound.Id, ambientCell);
        Assert.False(edit.CanPlaceAmbient(ambientCell));
        Assert.False(edit.CanPlaceSpawn(spawnCell));
        edit.AddResource(goldCell, gold.Id, 2);
        Assert.Equal(new CellResource(2, gold.Id), map.ResourceAt(goldCell));
        Assert.True(edit.Remove(deposit.Id));
        Assert.True(edit.RemoveAmbientAt(ambientCell));
        edit.AddAmbient(sound.Id, ambientCell);
        var record = edit.End();
        world.TakeEvents();
        var after = Export(world);
        Assert.NotEqual(before, after);
        output.WriteLine($"{record.Changed} places changed");

        edit.Undo(record);
        Assert.Equal(before, Export(world));
        Assert.True(edit.CanPlaceSpawn(spawnCell));
        edit.Redo(record);
        Assert.Equal(after, Export(world));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A ground resource is put down with its amount on an empty cell that may hold it; a cell that holds one, the same good with
    /// another amount too, stays as it is unless replacing is on; clearing empties a cell at once, an unlimited one too; undone,
    /// the map part is the one before to the byte (the maintainer's tester, 2026-12-12).
    /// </summary>
    [Fact]
    public void AResourceIsPutWithItsAmountAndClearedAtOnce()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        int gold = MatchKit.Registry.Get(BaseKinds.Good, "gold").Id, coal = MatchKit.Registry.Get(BaseKinds.Good, "coal").Id;
        var before = Export(world);
        var free = Cells(map).Where(c => map.ResourceAt(c).Type == -1 && map.CanHoldResourceAt(c, gold)).Take(2).ToList();
        var (cell, unlimited) = (free[0], free[1]);
        var refused = Cells(map).First(c => !map.CanHoldResourceAt(c, gold));
        var there = map.ResourceAt(refused);

        edit.Begin("test");
        Assert.False(edit.PutResource(refused, gold, 7, replace: true));
        Assert.Equal(there, map.ResourceAt(refused));
        Assert.True(edit.PutResource(cell, gold, 3, replace: false));
        Assert.Equal(new CellResource(3, gold), map.ResourceAt(cell));
        Assert.False(edit.PutResource(cell, gold, 7, replace: false));
        Assert.False(edit.PutResource(cell, coal, 7, replace: false));
        Assert.Equal(new CellResource(3, gold), map.ResourceAt(cell));
        Assert.True(edit.PutResource(cell, gold, 5, replace: true));
        Assert.False(edit.PutResource(cell, gold, 5, replace: true));
        Assert.True(edit.PutResource(cell, coal, 99, replace: true));
        Assert.Equal(new CellResource(GroundResources.Cap, coal), map.ResourceAt(cell));
        Assert.True(edit.ClearResource(cell));
        Assert.Equal(new CellResource(0, -1), map.ResourceAt(cell));
        Assert.False(edit.ClearResource(cell));
        edit.SetResource(unlimited, new CellResource(GroundResources.Unlimited, gold));
        Assert.True(edit.ClearResource(unlimited));
        Assert.True(edit.PutResource(cell, gold, 7, replace: false));
        var record = edit.End();

        Assert.NotEqual(before, Export(world));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A spawn point the map already has is taken away and put back by undo as the same object in its slot of the system's
    /// vector (<see cref="SpawnPointSystem.DetachSpawn"/>: the original's unordered erase, S 0052ce80), so the map part is the
    /// same to the byte.
    /// </summary>
    [Fact]
    public void ARemovedSpawnPointComesBackInItsSlot()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var spawns = world.System<SpawnPointSystem>();
        var edit = new MapEditing(world);
        var map = world.System<MapSystem>();
        var type = MatchKit.Registry.Entries(BaseKinds.SpawnPointType).First(e => e.Definition is SpawnPointTypeDef { Type: SpawnType.Animal });
        // three spawn points of the editor's own, so the slot matters
        edit.Begin("three");
        foreach (var c in Cells(map).Where(c => c.X > 4 && c.Y > 4 && c.X < map.Width - 4).Where(edit.CanPlaceSpawn).Take(3).ToList())
            edit.AddSpawn(type, c);
        edit.End();
        var before = Export(world);
        var first = spawns.Spawns[0];

        edit.Begin("remove");
        Assert.True(edit.Remove(first.Id));
        Assert.False(map.HasBits(first.Cell, GridBits.LogicObject));
        var record = edit.End();
        Assert.NotEqual(before, Export(world));
        edit.Undo(record);
        Assert.Same(first, spawns.Spawns[0]);
        Assert.True(map.HasBits(first.Cell, GridBits.LogicObject));
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// The editor's placement rules are the game's (map-editor-devtools.md §3.10): a deposit, without
    /// <see cref="MapEditing.DepositsOnAnyLand"/>, where <c>GameQuery::CanPlaceDepositAt</c> S 0052eb10 allows it, an animal and a spawn point only on a walkable cell
    /// (<c>Map_IsCellWalkable</c> S 0052df20) without one, a doodad only where none stands on the vertex.
    /// </summary>
    [Fact]
    public void PlacementRulesAreTheGamesOwn()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var tree = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { TreeTypes.Count: > 0 });
        foreach (var c in Cells(map))
            Assert.Equal(resources.CanPlaceDepositAt(c, (DepositDef)tree.Definition!), edit.CanPlaceDeposit(c, tree));
        var water = Cells(map).First(c => map.HasBits(c, GridBits.Water));
        Assert.False(edit.CanPlaceAnimal(water));
        Assert.False(edit.CanPlaceSpawn(water));
        var withAnimal = resources.Animals.First().Cell;
        Assert.False(edit.CanPlaceAnimal(withAnimal));
        var doodad = world.System<DoodadSystem>().Of(DoodadClass.Static).First();
        Assert.False(edit.CanPlaceDoodad(doodad.Type!, doodad.FinePos));
    }

    /// <summary>
    /// Trees and stones on any land (the maintainer's tester, 2026-12-12): with <see cref="MapEditing.DepositsOnAnyLand"/> a tree goes
    /// on the mountains' patterns for mining and on the shore, where the original editor refuses it, never into the water nor where it
    /// would be drawn under water (2026-12-16); a match on the saved map keeps both.
    /// </summary>
    [Fact]
    public void TreesAndStonesGoOnAnyLandAndAMatchKeepsThem()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, loaded);
        var map = s.Edit.Map;
        var tree = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { TreeTypes.Count: > 0 });
        bool Mining(MapPos c) => MatchKit.Registry.TryGetById(BaseKinds.Pattern, map.PatternAt(c), out var p) && p.Definition is PatternDef { ForMining: true };
        var mountain = Cells(map).First(c => Mining(c) && !map.HasBits(c, GridBits.Deposit | GridBits.Building | GridBits.LogicObject | GridBits.Street | GridBits.Water | GridBits.Cliff));
        var shore = Cells(map).First(c => map.HasBits(c, GridBits.Shore) && !map.HasBits(c, GridBits.Water | GridBits.Deposit | GridBits.Building | GridBits.LogicObject | GridBits.Street | GridBits.Cliff)
                                         && !Mining(c) && !map.ObjectAt(c, CellLayer.Flag).IsValid && !s.Edit.DepositUnderWater(c, null));
        output.WriteLine($"a mountain cell {mountain}, a shore cell {shore}, the tree {tree.Key}");
        Assert.False(s.Edit.CanPlaceDeposit(mountain, tree));
        Assert.False(s.Edit.CanPlaceDeposit(shore, tree));

        s.Edit.DepositsOnAnyLand = true;
        Assert.True(s.Edit.CanPlaceDeposit(mountain, tree));
        Assert.True(s.Edit.CanPlaceDeposit(shore, tree));
        Assert.All(Cells(map).Where(c => map.HasBits(c, GridBits.Water)), c => Assert.False(s.Edit.CanPlaceDeposit(c, tree)));
        Assert.False(s.Edit.CanPlaceDepositAsOriginal(mountain, tree));
        s.Edit.Begin("trees");
        s.Edit.AddDeposit(tree, mountain);
        s.Edit.AddDeposit(tree, shore);
        s.Edit.End();

        var match = MatchKit.Build(loaded with { Map = EditorWorlds.ExportMap(s.World, s.Opened) });
        var deposits = match.System<ResourceSystem>();
        Assert.NotNull(deposits.DepositAt(mountain));
        Assert.NotNull(deposits.DepositAt(shore));
    }

    /// <summary>
    /// Deposits and animals keep off blocking textures, blocked heights and the water (the maintainer's tester, 2026-12-16): on a
    /// shipped map no place the editor lets a tree (any land) or an animal onto is water, a cliff (bit 0x40) or a blocking texture,
    /// and none lets a tree be drawn under water; some shore cells are refused for that alone. A blocking texture painted on a free
    /// cell turns both away.
    /// </summary>
    [Fact]
    public void DepositsAndAnimalsKeepOffBlockingTexturesCliffsAndWater()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var edit = s.Edit;
        edit.DepositsOnAnyLand = true;
        var map = edit.Map;
        var tree = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { TreeTypes.Count: > 0, RandomFinePosOffsetState: true });
        bool Blocking(MapPos c) => MatchKit.Registry.TryGetById(BaseKinds.Pattern, map.PatternAt(c), out var p) && p.Definition is PatternDef { Blocked: true };
        int trees = 0, animals = 0, underWater = 0;
        foreach (var c in Cells(map))
        {
            bool bad = map.HasBits(c, GridBits.Water | GridBits.Cliff) || Blocking(c);
            if (edit.CanPlaceDeposit(c, tree))
            {
                trees++;
                Assert.False(bad || edit.DepositUnderWater(c, (DepositDef)tree.Definition!), $"a tree at {c}");
            }
            else if (map.HasBits(c, GridBits.Shore) && !bad && edit.DepositUnderWater(c, (DepositDef)tree.Definition!)) underWater++;
            if (edit.CanPlaceAnimal(c))
            {
                animals++;
                Assert.False(bad, $"an animal at {c}");
            }
        }
        output.WriteLine($"{trees} cells take a tree, {animals} an animal; {underWater} shore cells refuse a tree that would stand under water");
        Assert.True(trees > 0 && animals > 0 && underWater > 0);

        var free = Cells(map).First(c => edit.CanPlaceDeposit(c, tree) && edit.CanPlaceAnimal(c));
        var blocked = MatchKit.Registry.Entries(BaseKinds.Pattern).First(e => e.Definition is PatternDef { Blocked: true });
        edit.Begin("paint");
        edit.SetPattern(free, blocked.Id);
        edit.End();
        Assert.False(edit.CanPlaceDeposit(free, tree));
        Assert.False(edit.CanPlaceAnimal(free));
    }

    /// <summary>
    /// Every doodad goes into the water (the maintainer's tester, 2026-12-16): each doodad type, blocking ones too, is placed on a vertex
    /// of a water cell by the doodad tool's rule (S 00604dd0 mode 8, which tests no water), and Check map lists none of them.
    /// </summary>
    [Fact]
    public void EveryDoodadGoesIntoTheWater()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, loaded);
        var edit = s.Edit;
        var map = edit.Map;
        var water = Cells(map).Where(c => map.HasBits(c, GridBits.Water) && edit.DoodadAt(c.SampleVertex) is null).GetEnumerator();
        var doodads = MatchKit.Registry.Entries(BaseKinds.Doodad).Where(e => e.Definition is DoodadDef).ToList();
        List<string> Problems() => MapChecks.Objects(new MapCheckInput(s.World, EditorWorlds.ExportMap(s.World, loaded.Map), MatchKit.Registry))
            .Select(p => p.Text).ToList();
        var before = Problems();
        edit.Begin("doodads");
        foreach (var d in doodads)
        {
            Assert.True(water.MoveNext());
            var v = water.Current.SampleVertex;
            Assert.True(edit.CanPlaceDoodad(d, v), d.Key);
            edit.AddDoodad(d, v);
        }
        edit.End();
        output.WriteLine($"{doodads.Count} doodad types placed in the water, {doodads.Count(d => ((DoodadDef)d.Definition!).Blocking)} of them blocking");
        Assert.Equal(before, Problems());
    }

    /// <summary>
    /// The object list's biomes (map-editor.md §4.2) from the original's display names: a prefixed name belongs to its biome, a
    /// name without one to every landscape (the original's common set), an explicit entry wins; every texture, deposit, doodad
    /// and cave of the converted installation belongs to some biome, and the Resources section's goods all exist.
    /// </summary>
    [Fact]
    public void TheWaterSignIsObsolete()
    {
        // the geologist's water sign is obsolete (the maintainer's tester, 2026-12-13): the list leaves it out, a mod offers it again
        var data = ShippedObjectData();
        Assert.True(data.IsObsolete(BaseKinds.Doodad, "doodad_waterSign"));
        Assert.False(data.IsObsolete(BaseKinds.Doodad, "doodad_coalSignS"));     // the coal sign stays
        data.Add(XElement.Parse("<Objects><Obsolete kind=\"doodad\" key=\"doodad_waterSign\" remove=\"true\"/></Objects>"));
        Assert.False(data.IsObsolete(BaseKinds.Doodad, "doodad_waterSign"));
        if (!MatchKit.Available) return;
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Doodad, "doodad_waterSign", out var sign));
        Assert.Equal("Water", (sign.Definition as DoodadDef)?.Name);
    }

    [Fact]
    public void BiomesComeFromTheOriginalsNames()
    {
        var data = ShippedObjectData();
        Assert.Equal(new[] { "highland" }, data.BiomesOf(BaseKinds.Pattern, "pattern_h_rock", "__Highland rock").ToArray());
        Assert.Equal(new[] { "desert" }, data.BiomesOf(BaseKinds.Doodad, "x", "!!MED rock 1").ToArray());
        Assert.Equal(new[] { "lava" }, data.BiomesOf(BaseKinds.Pattern, "x", "((00 LAVA rock").ToArray());
        Assert.Equal(new[] { "unused" }, data.BiomesOf(BaseKinds.Pattern, "pattern_acre", "DO NOT USE").ToArray());
        Assert.Equal(new[] { "lava" }, data.BiomesOf(BaseKinds.Deposit, "tree_lava_01", "LavaTreeA").ToArray());
        var common = data.BiomesOf(BaseKinds.Pattern, "pattern_water", "water");
        Assert.Equal(new[] { "meadow", "highland", "desert", "snow", "lava" }, common.ToArray());
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        foreach (var key in data.Resources) Assert.True(registry.TryGet(BaseKinds.Good, key, out _), key);
        foreach (var (kind, name) in new (string, Func<Def?, string?>)[]
                 {
                     (BaseKinds.Pattern, d => (d as PatternDef)?.Name), (BaseKinds.Deposit, d => (d as DepositDef)?.Name),
                     (BaseKinds.Doodad, d => (d as DoodadDef)?.Name), (BaseKinds.SpawnPointType, d => (d as SpawnPointTypeDef)?.Name),
                 })
        {
            var counts = new Dictionary<string, int>();
            foreach (var e in registry.Entries(kind))
            {
                var biomes = data.BiomesOf(kind, e.Key, name(e.Definition) ?? e.Key);
                Assert.NotEmpty(biomes);
                foreach (var b in biomes) counts[b] = counts.GetValueOrDefault(b) + 1;
            }
            output.WriteLine($"{kind}: {string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}"))}");
        }
    }

    /// <summary>
    /// Fill (map-editor.md §4.3) spreads from the clicked cell over the connected cells on its side of the coast, inside the
    /// selection when there is one, and over the clicked cell's texture alone with "check texture"; a click outside the selection
    /// fills nothing.
    /// </summary>
    /// <summary>
    /// A fill on the detailed grid (doodads) puts its entry at every vertex of the filled cells, each vertex once and with its
    /// nearest cell, so a whole map's fill reaches every vertex; on cells it is one place per cell at its sample vertex.
    /// </summary>
    [Fact]
    public void AFillOnTheDetailedGridReachesEveryVertexOnce()
    {
        if (!MatchKit.Available) return;
        var map = Open("MP_2P_steinfjord").System<MapSystem>();
        var cells = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).ToList();
        var places = FillMode.Places(map, cells, onVertices: true).ToList();
        Assert.Equal(map.VertexWidth * map.VertexHeight, places.Select(p => p.Vertex).Distinct().Count());
        Assert.Equal(places.Count, places.Select(p => p.Vertex).Distinct().Count());
        Assert.All(places, p => Assert.Equal(HexGrid.NearestCell(p.Vertex, map.Width, map.Height), p.Cell));
        Assert.Equal(cells.Select(c => c.SampleVertex), FillMode.Places(map, cells, onVertices: false).Select(p => p.Vertex));
    }

    [Fact]
    public void FillStopsAtTheCoastAndTheSelection()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var selection = new CellSelection(map.Width, map.Height);
        var land = Cells(map).First(c => c.X > 10 && c.Y > 10 && !map.HasBits(c, GridBits.Water)
                                         && HexGrid.Spiral(c, 3).All(n => map.InMap(n) && !map.HasBits(n, GridBits.Water)));
        var all = FillMode.Region(map, WholeDisc.Instance, selection, land, byTexture: false);
        Assert.Equal(land, all[0]);
        Assert.All(all, c => Assert.False(map.HasBits(c, GridBits.Water)));
        Assert.Equal(all.Count, all.Distinct().Count());
        // every reached cell has a reached neighbour (connected), and no land neighbour of a reached cell is left out
        var set = all.ToHashSet();
        foreach (var c in all)
            foreach (var n in HexGrid.Neighbours(c))
                if (map.InMap(n) && !map.HasBits(n, GridBits.Water)) Assert.Contains(n, set);

        var textured = FillMode.Region(map, WholeDisc.Instance, selection, land, byTexture: true);
        Assert.All(textured, c => Assert.Equal(map.PatternAt(land), map.PatternAt(c)));
        Assert.True(textured.Count <= all.Count);

        selection.Set(HexGrid.Spiral(land, 3), true);
        var inside = FillMode.Region(map, WholeDisc.Instance, selection, land, byTexture: false);
        Assert.Equal(HexGrid.SpiralCount(3), inside.Count);
        Assert.Empty(FillMode.Region(map, WholeDisc.Instance, selection, new MapPos(land.X + 10, land.Y), byTexture: false));
        output.WriteLine($"fill from {land}: {all.Count} land cells, {textured.Count} of its texture");
    }

    /// <summary>
    /// Select's magic wand (map-editor.md §4.3, Alt + click) takes the cells connected to the clicked one that have its texture.
    /// </summary>
    [Fact]
    public void TheWandTakesTheConnectedCellsOfTheTexture()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var start = new MapPos(map.Width / 2, map.Height / 2);
        var cells = SelectMode.Wand(map, start);
        int pattern = map.PatternAt(start);
        Assert.Equal(start, cells[0]);
        Assert.All(cells, c => Assert.Equal(pattern, map.PatternAt(c)));
        var set = cells.ToHashSet();
        foreach (var c in cells)
            foreach (var n in HexGrid.Neighbours(c))
                if (map.InMap(n) && map.PatternAt(n) == pattern) Assert.Contains(n, set);
    }

    /// <summary>
    /// The removing tools' disc lies on the detailed grid (the maintainer, 2026-12-11; <see cref="ObjectArea.OfVertices"/>): of
    /// two doodads that do not block on one cell, a disc of one vertex holds the one on it and not the other; an object on cells
    /// counts by its cell, the disc's vertex's nearest cell; a cell area (the selection) holds both by their cell.
    /// </summary>
    [Fact]
    public void RemovalTakesDoodadsByTheirVertex()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var free = edit.ObjectsIn(EntityKind.Doodad, GridRect.All(map.Width, map.Height))
            .Where(o => o.Type?.Definition is DoodadDef { Blocking: false }).ToList();
        var cell = free.GroupBy(o => o.Cell).First(g => g.Select(o => o.FinePos).Distinct().Count() >= 2).ToList();
        var a = cell[0];
        var b = cell.First(o => o.FinePos != a.FinePos);
        output.WriteLine($"cell {a.Cell}: doodads at {a.FinePos} and {b.FinePos}");

        var disc = ObjectArea.OfVertices([a.FinePos], map.Width, map.Height);
        Assert.True(disc.Contains(a.Cell, a.FinePos, onVertices: true));
        Assert.False(disc.Contains(b.Cell, b.FinePos, onVertices: true));
        Assert.Equal([HexGrid.NearestCell(a.FinePos, map.Width, map.Height)], disc.Cells);
        Assert.True(disc.Contains(a.Cell, a.Cell.SampleVertex, onVertices: false));

        var cells = new ObjectArea([a.Cell]);
        Assert.Null(cells.Vertices);
        Assert.True(cells.Contains(a.Cell, a.FinePos, onVertices: true));
        Assert.True(cells.Contains(b.Cell, b.FinePos, onVertices: true));
    }

    /// <summary>
    /// Add's Shift + press (map-editor.md §4.3; the maintainer's tester, 2026-12-11): it asks the objects' sections in the list's
    /// order and the textures last, never the ground resources, and the section chosen before has no say.
    /// </summary>
    [Fact]
    public void ThePickTakesObjectsThenTexturesNeverResources()
    {
        ObjectSection textures = new TextureSection(), resources = new ResourceSection(), deposits = new DepositSection(),
            doodads = new DoodadSection(false), animals = new AnimalSection();
        Assert.False(resources.Pickable);
        Assert.Equal([deposits, doodads, animals, textures],
            ObjectTools.PickOrder([deposits, resources, textures, doodads, animals]).ToList());
    }

    /// <summary>
    /// With <see cref="MapEditing.EndlessLifetimes"/> (the map editor's) a deposit or doodad whose type has a lifetime (a field,
    /// a sign) is put down with <see cref="int.MaxValue"/> ticks to live (the maintainer's tester, issue #8); without it, with its
    /// type's lifetime; a type without a lifetime keeps none either way. Undo gives the map back to the byte.
    /// </summary>
    [Fact]
    public void ObjectsPlacedInTheEditorLiveForever()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world) { DepositsOnAnyLand = true };
        var map = edit.Map;
        var before = LogicTests.Export(world);
        var field = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { LifeTime: > 0 });
        var tree = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { LifeTime: < 0, TreeTypes.Count: > 0 });
        var sign = MatchKit.Registry.Entries(BaseKinds.Doodad).First(e => e.Definition is DoodadDef { LifeTime: > 0 });
        var resources = world.System<ResourceSystem>();
        var doodads = world.System<DoodadSystem>();
        var cells = Cells(map).Where(c => edit.CanPlaceDepositOnLand(c) && edit.CanPlaceDeposit(c, field) && edit.CanPlaceDeposit(c, tree)).Take(6).ToList();
        Assert.Equal(6, cells.Count);

        foreach (bool endless in new[] { false, true })
        {
            edit.EndlessLifetimes = endless;
            edit.Begin("place");
            var f = edit.AddDeposit(field, cells[endless ? 0 : 1]);
            var t = edit.AddDeposit(tree, cells[endless ? 2 : 3]);
            var d = edit.AddDoodad(sign, cells[endless ? 4 : 5].SampleVertex);
            var record = edit.End();
            Assert.Equal(endless ? int.MaxValue : ((DepositDef)field.Definition!).LifeTime, resources.Deposits.Single(x => x.Id == f).TtlWithoutOwner);
            Assert.Equal(((DepositDef)tree.Definition!).LifeTime, resources.Deposits.Single(x => x.Id == t).TtlWithoutOwner);
            Assert.Equal(endless ? int.MaxValue : ((DoodadDef)sign.Definition!).LifeTime, doodads.ById(d)!.Lifetime);
            edit.Undo(record);
            Assert.Equal(before, LogicTests.Export(world));
        }
    }

    /// <summary>
    /// <see cref="MapEditing.ResourceGround"/> from the goods' <c>textures</c> (fish on the sea ground, the maintainer's tester,
    /// issue #8): a texture the good does not lie on, painted over a cell of fish, takes the fish away; one it lies on keeps it,
    /// whatever the patterns' bits. Without the rule the original's alone holds (S 00674360).
    /// </summary>
    [Fact]
    public void FishFollowsTheSeaGround()
    {
        if (!MatchKit.Available) return;
        var data = ShippedObjectData();
        Assert.NotNull(data.GroundOf("fish"));
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var map = edit.Map;
        var reg = MatchKit.Registry;
        Assert.True(reg.TryGet(BaseKinds.Good, "fish", out var fish));
        edit.ResourceGround = (good, pattern) =>
            reg.TryGetById(BaseKinds.Good, good, out var g) && data.GroundOf(g.Key) is { } t
                ? reg.TryGetById(BaseKinds.Pattern, pattern, out var p) && t.Contains(p.Key)
                : null;
        var sea = data.GroundOf("fish")!.Select(k => reg.TryGet(BaseKinds.Pattern, k, out var e) ? e : null).OfType<RegistryEntry>().ToList();
        Assert.True(sea.Count >= 2);
        var meadow = reg.Entries(BaseKinds.Pattern).First(e => e.Key == "pattern_meadow");
        var fishCells = Cells(map).Where(c => map.ResourceAt(c).Type == fish.Id).Take(2).ToList();
        Assert.Equal(2, fishCells.Count);
        var before = LogicTests.Export(world);

        edit.Begin("paint");
        var held = map.ResourceAt(fishCells[0]);
        int other = sea.First(e => e.Id != map.PatternAt(fishCells[0])).Id;
        edit.SetPattern(fishCells[0], other);
        Assert.Equal(held, map.ResourceAt(fishCells[0]));
        edit.SetPattern(fishCells[1], meadow.Id);
        Assert.Equal(-1, map.ResourceAt(fishCells[1]).Type);
        edit.Undo(edit.End());
        Assert.Equal(before, LogicTests.Export(world));
    }
}
