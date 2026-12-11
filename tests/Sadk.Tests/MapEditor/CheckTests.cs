using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Tools, Check map and Statistics (docs/remake/map-editor.md §3): the checks find no error on the shipped maps and find the
/// errors made on purpose; Validate Map's refresh (<c>MapModifier_RefreshPatternBitsAll</c> S 00673050) is undoable; the
/// statistics add up.
/// </summary>
public sealed class CheckTests(ITestOutputHelper output)
{
    // core.mapeditor's own checks, as Check map runs them
    static List<MapProblem> RunOwn(MapCheckInput input) =>
        [.. MapChecks.Starts(input), .. MapChecks.MapInfo(input), .. MapChecks.Harbours(input), .. MapChecks.Objects(input)];

    static (World World, MapSystem Map, MapCheckInput Input) Open(string name)
    {
        var loaded = MatchKit.Map(name);
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, loaded);
        return (world, world.System<MapSystem>(), new MapCheckInput(world, EditorWorlds.ExportMap(world, loaded.Map), MatchKit.Registry));
    }

    /// <summary>
    /// The shipped multiplayer maps are played as they are: no check finds an error on them.
    /// </summary>
    [Theory]
    [InlineData("MP_2P_steinfjord")]
    [InlineData("MP_6P_ship_ahoi")]
    public void ShippedMapsHaveNoErrors(string name)
    {
        if (!MatchKit.Available) return;
        var (_, _, input) = Open(name);
        var problems = RunOwn(input);
        foreach (var p in problems) output.WriteLine($"{p.Level}: {p.Text} {p.Cell}");
        Assert.DoesNotContain(problems, p => p.Level == ProblemLevel.Error);
    }

    /// <summary>
    /// A start position moved into the water, and a second one onto the first one's cell, are errors at their cells.
    /// </summary>
    [Fact]
    public void StartsInWaterAndTwiceAreErrors()
    {
        if (!MatchKit.Available) return;
        var (world, map, _) = Open("MP_2P_steinfjord");
        MapPos? water = null;
        for (int y = 0; y < map.Height && water is null; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.HasBits(new MapPos(x, y), GridBits.Water)) { water = new MapPos(x, y); break; }
        var m = EditorWorlds.ExportMap(world, MatchKit.Map("MP_2P_steinfjord").Map);
        Assert.True(m.Info.StartPositions.Count >= 2);
        m.Info.StartPositions[0] = new Cell(water!.Value.X, water.Value.Y);
        m.Info.StartPositions[1] = m.Info.StartPositions[0];
        var problems = MapChecks.Starts(new MapCheckInput(world, m, MatchKit.Registry)).ToList();
        foreach (var p in problems) output.WriteLine($"{p.Level}: {p.Text} {p.Cell}");
        // in the water twice, and the second on the first one's cell
        Assert.True(problems.Count(p => p.Level == ProblemLevel.Error && p.Cell == water) >= 3);
        m.Info.StartPositions.Clear();
        Assert.Contains(MapChecks.Starts(new MapCheckInput(world, m, MatchKit.Registry)), p => p.Level == ProblemLevel.Error && p.Cell is null);
    }

    /// <summary>
    /// Validate Map's refresh in an edit: a cell whose pattern bits were spoilt gets them back, and undo brings the spoilt state
    /// back (the record keeps every cell's values).
    /// </summary>
    [Fact]
    public void ValidateMapRefreshesAndUndoes()
    {
        if (!MatchKit.Available) return;
        var (world, map, _) = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        uint good = map.GridStateAt(cell);
        map.SetGridState(cell, good ^ GridBits.Buildable);
        edit.Begin("validate");
        edit.Track(map.All, () => { edit.Bits.RefreshPatternBitsAll(); return 0; });
        var record = edit.End();
        Assert.Equal(good & GridBits.Buildable, map.GridStateAt(cell) & GridBits.Buildable);
        output.WriteLine($"{record.Changed} values changed");
        Assert.True(record.Changed >= 1);
        edit.Undo(record);
        Assert.Equal((good ^ GridBits.Buildable) & GridBits.Buildable, map.GridStateAt(cell) & GridBits.Buildable);
    }

    /// <summary>
    /// The statistics add up: land and water are the map's cells, and every per-area column of a cell row sums to the whole map.
    /// </summary>
    [Fact]
    public void StatisticsAddUp()
    {
        if (!MatchKit.Available) return;
        var (_, map, input) = Open("MP_6P_ship_ahoi");
        var rows = MapStatistics.Compute(input.Map, map, MatchKit.Registry);
        foreach (var r in rows) output.WriteLine($"{r.Group} {r.Name}: {string.Join(" ", r.Counts)}");
        long land = rows.Single(r => r.Group == "cells" && r.Name == "land").Counts[0];
        long water = rows.Single(r => r.Group == "cells" && r.Name == "water").Counts[0];
        Assert.Equal((long)map.Width * map.Height, land + water);
        foreach (var r in rows.Where(r => r.Group != "objects"))
            Assert.Equal(r.Counts[0], r.Counts.Skip(1).Sum());
        Assert.Contains(rows, r => r.Group == "deposits" && r.Counts[0] > 0);
        // every cell has one texture; the water share of a good is part of its cells
        Assert.Equal(land + water, rows.Where(r => r.Group == "textures").Sum(r => r.Counts[0]));
        Assert.All(rows.Where(r => r.Group == "resources.water"),
            w => Assert.True(w.Counts[0] <= rows.Single(r => r.Group == "resources" && r.Name == w.Name).Counts[0]));
        Assert.DoesNotContain(rows, r => r.Group == "objects" && r.Name.StartsWith("spawn.", StringComparison.Ordinal)
            && rows.Any(c => c.Group == "caves" && "spawn." + c.Name == r.Name));

        // the heights: every vertex once in the whole map's bins and once in a start area's
        var heights = MapStatistics.Heights(input.Map, map, 100);
        long vertices = (long)map.VertexWidth * map.VertexHeight;
        Assert.Equal(vertices, heights.Scopes[0].Vertices);
        Assert.Equal(vertices, heights.Scopes[0].Bins.Sum());
        Assert.Equal(vertices, heights.Scopes.Skip(1).Sum(s => s.Vertices));
        Assert.Equal(heights.Low, heights.Scopes[0].Min);
        Assert.Equal(heights.High, heights.Scopes[0].Max);
        Assert.InRange(heights.Scopes[0].Mean, heights.Low, heights.High);
        Assert.Equal(map.WaterLevel, heights.WaterLevel);
    }
}
