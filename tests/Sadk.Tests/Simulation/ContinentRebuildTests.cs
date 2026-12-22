using System.Text;
using Core.Game.AI;
using Core.Game.Map;
using Core.Game.MapScript;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The continent rebuild (<c>NMap::Continents::Rebuild</c> S 00679430, map-format.md §5.6) and the computer players' refresh
/// after it (<c>NAI::System::RefreshPlayersAndResourceMap</c> S 00581960), as the map scripts' blocking doodads trigger them
/// (<c>logic.map_createDoodad</c> S 005ad880, <c>logic.map_removeDoodads</c> S 005af910).
/// </summary>
public sealed class ContinentRebuildTests
{
    /// <summary>
    /// The shipped maps carry the partition the original's editor computed with this algorithm: a rebuild of an unchanged map
    /// gives it back, ids, kinds, counts, bounds and neighbour lists included, on all twenty free-game maps and the eleven
    /// campaign maps.
    /// </summary>
    [Heavy]
    [Fact]
    public void RebuildOfAnUnchangedMapGivesTheStoredPartition()
    {
        if (!MatchKit.Available) return;
        int equal = 0;
        var differing = new List<string>();
        foreach (var name in MatchKit.FreeGameMaps.Concat(Enumerable.Range(1, 11).Select(i => $"C{i:00}")))
        {
            var world = MatchKit.Build(MatchKit.Map(name), MatchKit.WithoutComputers(MatchKit.Map(name)));
            var map = world.System<MapSystem>();
            var (grid, list, land) = Snapshot(map);
            map.RebuildContinents();
            var (grid2, list2, land2) = Snapshot(map);
            if (grid.SequenceEqual(grid2) && land == land2 && Same(list, list2)) equal++;
            else differing.Add(name);
        }
        Assert.True(differing.Count == 0, $"{equal} maps equal; differing: {string.Join(", ", differing)}");
    }

    /// <summary>
    /// A wall of blocking doodads down one column splits every continent it crosses (a hex row's neighbours lie in the
    /// columns x−1..x+1, so a full column separates its two sides); the wall's cells belong to no continent. The rebuild is
    /// announced, the computer players' cells and start continent follow the new grid. Removing the wall again
    /// (<c>map_removeDoodads</c>, radius 0 per cell) joins the halves back into the partition of the unchanged map.
    /// </summary>
    [Fact]
    public void BlockingDoodadsSplitAndJoinContinents()
    {
        if (!MatchKit.Available) return;
        var blocking = MatchKit.Registry.Entries(BaseKinds.Doodad)
            .First(e => e.Definition is DoodadDef { Blocking: true, LifeTime: < 1 } d && d.Type == DoodadType.Landscape);
        var probe = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var before = probe.System<MapSystem>();
        var doodads = probe.System<Core.Game.Entities.DoodadSystem>();
        int w = before.Width, h = before.Height;
        // a column free of doodads, so map_removeDoodads finds the wall's own doodad on every cell
        int k = Enumerable.Range(w / 4, w / 2).First(x => Enumerable.Range(0, h).All(y =>
            doodads.FindAtCell(new MapPos(x, y), DoodadType.Landscape) is null && !before.HasBits(new MapPos(x, y), GridBits.LogicObject)));
        var (grid0, list0, land0) = Snapshot(before);

        // a continent with cells on both sides of the column, next to it
        int split = -1, ySplit = -1;
        for (int y = 0; y < h && split < 0; y++)
        {
            int left = grid0[y * w + k - 1], right = grid0[y * w + k + 1];
            if (left >= 0 && left == right) (split, ySplit) = (left, y);
        }
        Assert.True(split >= 0);

        string script = $$"""
            function onLogicTick(t)
              if t == 0 then
                for y = 0, {{h - 1}} do logic.map_createDoodad({{k}}, y, {{blocking.Id}}) end
              elseif t == 1 then
                for y = 0, {{h - 1}} do logic.map_removeDoodads({{k}}, y, 0, {{blocking.Id}}) end
              end
            end
            """;
        var world = ScriptedWorld(script);
        var host = MatchKit.Host(world);
        host.Flush();
        var events = host.Step(1).Records.SelectMany(r => r.Events.ToArray()).ToList();
        var map = world.System<MapSystem>();

        Assert.Contains(events, e => e is MapChanged { Layer.Name: "continents" });
        for (int y = 0; y < h; y++)
            if (map.HasBits(new MapPos(k, y), GridBits.LogicObject)) Assert.Equal(-1, map.ContinentAt(new MapPos(k, y)));
        Assert.NotEqual(map.ContinentAt(new MapPos(k - 1, ySplit)), map.ContinentAt(new MapPos(k + 1, ySplit)));
        Assert.True(map.Continents.Count > list0.Count);
        Assert.Equal(map.Continents.Where(c => !c.IsWater).Aggregate(0u, (s, c) => s + c.CellCount), map.LandCellCount);
        for (int i = 0; i < map.Continents.Count; i++) Assert.Equal(i, map.Continents[i].Id);

        // the computer players read their continents again
        var ai = world.System<ComputerPlayerSystem>();
        var active = ai.AiPlayers.Where(p => p.Active).ToList();
        Assert.NotEmpty(active);
        foreach (var p in active)
        {
            Assert.Equal(map.ContinentAt(p.Start), p.StartContinentId);
            foreach (var c in p.Cells.All)
                if (map.InMap(c.Centre)) Assert.Equal(map.ContinentAt(c.Centre), c.ContinentId);
        }

        host.Step(1);
        Assert.Equal(map.ContinentAt(new MapPos(k - 1, ySplit)), map.ContinentAt(new MapPos(k + 1, ySplit)));
        var (grid2, list2, land2) = Snapshot(map);
        Assert.Equal(grid0, grid2);
        Assert.Equal(land0, land2);
        Assert.True(Same(list0, list2));
    }

    /// <summary>
    /// C05's own <c>removeStones</c> (the stone-to-dust sacrifice's reward: <c>logic.map_removeDoodads(x, y, 6, rock)</c> for the
    /// four rock types at the three <c>Stones</c> places, C05.lua) on the campaign map: the rocks there are gone, the continents
    /// are rebuilt over the freed cells and the script reports nothing.
    /// </summary>
    [Fact]
    public void C05RemovesItsStonesAndRebuildsTheContinents()
    {
        if (!MatchKit.Available) return;
        var log = new List<string>();
        var world = MatchKit.BuildScripted(MatchKit.Map("C05"), log);
        var host = MatchKit.Host(world);
        host.Flush();
        host.Step(2);
        var map = world.System<MapSystem>();
        var doodads = world.System<Core.Game.Entities.DoodadSystem>();
        var stones = new[] { new MapPos(55, 101), new MapPos(60, 103), new MapPos(47, 96) };
        var lua = world.System<MapScriptSystem>().Lua!;
        var rocks = Enumerable.Range(0, 4).Select(i => (int)(double)lua.GetGlobal($"doodad_medrock_{i}")!).ToHashSet();
        IEnumerable<MapPos> RockCells() => stones.SelectMany(p => HexGrid.Spiral(p, 6)).Where(c => map.InMap(c)
            && doodads.FindAtCell(c, DoodadType.Landscape) is { } d && rocks.Contains(d.TypeId));
        var cells = RockCells().ToList();
        Assert.NotEmpty(cells);
        Assert.All(cells, c => Assert.Equal(-1, map.ContinentAt(c)));
        int errors = log.Count;

        Assert.True(world.System<MapScriptSystem>().CallIfDefined("removeStones"));
        Assert.Empty(RockCells());
        Assert.Equal(errors, log.Count);
        Assert.Contains(host.Step(1).Records.SelectMany(r => r.Events.ToArray()), e => e is MapChanged { Layer.Name: "continents" });
        Assert.Contains(cells, c => map.ContinentAt(c) >= 0);
        var (grid, list, land) = Snapshot(map);
        map.RebuildContinents();
        Assert.Equal(grid, Snapshot(map).Grid);
    }

    static World ScriptedWorld(string source)
    {
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var script = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(source));
        return new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map, new MapScriptSource(script, MatchKit.Vfs, MatchKit.ScriptSupport)));
    }

    static (int[] Grid, List<ContinentInfo> List, uint Land) Snapshot(MapSystem map)
    {
        var grid = new int[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++) grid[y * map.Width + x] = map.ContinentAt(new MapPos(x, y));
        return (grid, map.Continents.ToList(), map.LandCellCount);
    }

    static bool Same(List<ContinentInfo> a, List<ContinentInfo> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id && p.First.IsWater == p.Second.IsWater
                                               && p.First.CellCount == p.Second.CellCount && p.First.Rect == p.Second.Rect
                                               && p.First.Neighbours.SequenceEqual(p.Second.Neighbours));
}
