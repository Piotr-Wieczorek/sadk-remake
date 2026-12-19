using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Swap objects (docs/remake/map-editor.md §3.6) without a window: the swap list's XML, the counts per entry, a texture swap with
/// the cells' flags derived anew (a cell whose flags change losing its ground resource, counted), a resource swap keeping its
/// amount, an object swap across kinds, lines building on the ones before, and the undo to the byte.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class SwapTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static (SwapResult Result, EditRecord Record) Run(MapEditing edit, params SwapLine[] lines)
    {
        edit.Begin("swap");
        var r = Swaps.Run(edit, LogicTests.Catalog(), lines, EditScope.WholeMap(edit.Map.Width, edit.Map.Height));
        return (r, edit.End());
    }

    static IEnumerable<MapPos> Cells(MapSystem map) =>
        Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width));

    [Fact]
    public void ASwapListRoundTripsThroughXml()
    {
        var lines = new[]
        {
            new SwapLine(Swaps.Textures, "pattern_snow", Swaps.Textures, "pattern_meadow"),
            new SwapLine("core.mapeditor.logic.stones", "stone_06", "core.mapeditor.logic.caves", "deerSpawn"),
            new SwapLine(Swaps.Resources, "gold", Swaps.Resources, ""),
        };
        Assert.Equal(lines, Swaps.FromXml(new XElement("Preset", Swaps.ToXml(lines))));
    }

    /// <summary>
    /// The most common texture swapped for another: every cell of it changes, the count before is the number of changed cells, the
    /// cells' bits follow the new pattern, and the cells that lost their ground resource are counted; undone to the byte.
    /// </summary>
    [Fact]
    public void ATextureSwapDerivesTheFlagsAnew()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = LogicTests.Export(world);
        var catalog = LogicTests.Catalog();
        var counts = Swaps.Counts(edit, catalog, EditScope.WholeMap(map.Width, map.Height));
        var (from, n) = counts.Where(c => c.Key.Kind == Swaps.Textures).OrderByDescending(c => c.Value).Select(c => (c.Key.Key, c.Value)).First();
        var resources = Cells(map).ToDictionary(c => c, map.ResourceAt);
        var (result, record) = Run(edit, new SwapLine(Swaps.Textures, from, Swaps.Textures, "pattern_rock"));
        Assert.Empty(result.Problems);
        Assert.Equal(n, result.Changed[0].Count);
        int rock = MatchKit.Registry.TryGet(BaseKinds.Pattern, "pattern_rock", out var r) ? r.Id : -1;
        var def = (PatternDef)r.Definition;
        int lost = 0;
        foreach (var p in result.Changed[0])
        {
            Assert.Equal(rock, map.PatternAt(p.Cell));
            Assert.Equal(def.ForMining, map.HasBits(p.Cell, GridBits.Mining));
            Assert.Equal(def.ForBuilding && !def.ForMining && !def.Blocked, map.HasBits(p.Cell, GridBits.Buildable));
            Assert.Equal(def.ForShip && !def.ForBuilding && !def.Blocked, map.HasBits(p.Cell, GridBits.ShipGround));
            if (resources[p.Cell].Type != -1 && map.ResourceAt(p.Cell).Type == -1) lost++;
        }
        Assert.Equal(lost, result.ResourcesLost[0]);
        edit.Undo(record);
        Assert.Equal(before, LogicTests.Export(world));
    }

    /// <summary>
    /// Lines run from top to bottom over the map the lines before left: A → B, then B → C gives C wherever A or B was.
    /// </summary>
    [Fact]
    public void LinesBuildOnTheOnesBefore()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var counts = Swaps.Counts(edit, LogicTests.Catalog(), EditScope.WholeMap(map.Width, map.Height));
        var two = counts.Where(c => c.Key.Kind == Swaps.Textures).OrderByDescending(c => c.Value).Take(2).ToList();
        var (result, _) = Run(edit,
            new SwapLine(Swaps.Textures, two[0].Key.Key, Swaps.Textures, two[1].Key.Key),
            new SwapLine(Swaps.Textures, two[1].Key.Key, Swaps.Textures, "pattern_sand"));
        Assert.Equal(two[0].Value, result.Changed[0].Count);
        Assert.Equal(two[0].Value + two[1].Value, result.Changed[1].Count);
    }

    /// <summary>
    /// Trees swapped for an animal cave (a replacement from another kind, §3.6): each tree goes and a cave stands where the game's
    /// rule lets it (the tree back where it does not); a resource swapped keeps its amount where the cell may hold the new good.
    /// Undone to the byte.
    /// </summary>
    [Fact]
    public void ObjectsAndResourcesSwapAcrossKinds()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var before = LogicTests.Export(world);
        var catalog = LogicTests.Catalog();
        var counts = Swaps.Counts(edit, catalog, EditScope.WholeMap(map.Width, map.Height));
        var tree = counts.Where(c => c.Key.Kind == LogicBase.Prefix + "trees").OrderByDescending(c => c.Value).First().Key.Key;
        var good = counts.Where(c => c.Key.Kind == Swaps.Resources).OrderByDescending(c => c.Value).First().Key.Key;
        var amounts = Cells(map).ToDictionary(c => c, map.ResourceAt);
        int treesBefore = resources.Deposits.Count(d => d.Type!.Key == tree);
        var (result, record) = Run(edit,
            new SwapLine(LogicBase.Prefix + "trees", tree, LogicBase.Prefix + "caves", "deerSpawn"),
            new SwapLine(Swaps.Resources, good, Swaps.Resources, "salt"));
        Assert.Empty(result.Problems);
        int treesAfter = resources.Deposits.Count(d => d.Type!.Key == tree);
        Assert.Equal(treesBefore - treesAfter, result.Changed[0].Count);
        Assert.True(result.Changed[0].Count > 0);
        int salt = MatchKit.Registry.TryGet(BaseKinds.Good, "salt", out var s) ? s.Id : -1;
        foreach (var p in result.Changed[1])
        {
            Assert.Equal(salt, map.ResourceAt(p.Cell).Type);
            Assert.Equal(amounts[p.Cell].Amount, map.ResourceAt(p.Cell).Amount);
        }
        edit.Undo(record);
        Assert.Equal(before, LogicTests.Export(world));
    }

    /// <summary>
    /// The shipped swap presets read and name known kinds and entries.
    /// </summary>
    [Fact]
    public void TheShippedSwapPresetsNameKnownEntries()
    {
        if (!MatchKit.Available) return;
        var catalog = LogicTests.Catalog();
        foreach (var id in new[] { "core.mapeditor.swap.preset.thaw", "core.mapeditor.swap.preset.stonestodeer" })
            foreach (var line in Swaps.FromXml(LogicTests.Preset("swap", id)))
            {
                Assert.NotNull(Swaps.RuleOf(line, catalog));
                var to = catalog.Kind(line.ToKind);
                if (to is not null) Assert.False(catalog.Objects([line.ToKind + ":" + line.To]).IsEmpty, $"{id}: {line.To}");
            }
    }
}
