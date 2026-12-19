using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The grids as patches (sim-boundary.md §4.4, step 1B): the host's grid mirror, kept current by the records' patches, equals the
/// live grids after every record, for every published grid (the engine's, core.game's, the object layers, exploration and
/// construction flags per player); the shown world's map is the mirror; mirroring changes nothing of the game (the state hash of a
/// run with the mirror equals that of a run without). The planes of the slots no one plays are not held (all zero), and read as
/// zeros, as the live grid's do.
/// </summary>
public sealed class GridPatchTests(ITestOutputHelper output)
{
    [Fact]
    public void TheMirrorFollowsAFreeGameRecordByRecord()
    {
        if (!MatchKit.Available) return;
        Run("MP_2P_steinfjord", scripted: false, ticks: 160, compareHash: true);
    }

    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", false, 1500)]
    [InlineData("C01", true, 800)]
    public void TheMirrorFollowsLongMatchesRecordByRecord(string map, bool scripted, int ticks)
    {
        if (!MatchKit.Available) return;
        Run(map, scripted, ticks, compareHash: false);
    }

    void Run(string mapName, bool scripted, int ticks, bool compareHash)
    {
        var world = Build(mapName, scripted);
        var host = Host(world);
        var mirror = host.MirrorGrids();
        Assert.Same(mirror, host.Shown.Map);
        Assert.True(host.GridPatches);
        var grids = world.Catalog.Grids.Select(t => (PublishedGrid)Activator.CreateInstance(t, nonPublic: true)!).ToList();
        Assert.Contains(grids, g => g.Layer == MapLayer.GridStates);
        Assert.Contains(grids, g => g.Layer == MapLayer.Objects(CellLayer.Building));
        Assert.Contains(grids, g => g.Layer == MapLayer.ConstructionFlags && g.PerPlayer);
        Assert.Contains(grids, g => g.Layer == MapLayer.Exploration && g.PerPlayer);
        var scratch = new Dictionary<MapLayer, byte[]>();
        long patches = 0;
        AssertEqual(world, mirror, grids, scratch);
        for (int t = 0; t < ticks; t++)
        {
            foreach (var r in host.Step(1).Records) patches += r.Grids.Length;
            AssertEqual(world, mirror, grids, scratch);
        }
        var (held, all) = mirror.PlaneBytes;
        output.WriteLine($"{mapName}: tick {world.Tick}, {patches} patches, {mirror.Applied} applied, {held} of {all} plane bytes held");
        Assert.True(patches > 0);
        // the free game on a two-player map: the six other slots' exploration and construction flags stay zero, and unheld (a
        // campaign map's script plays more slots)
        var perPlayer = grids.Where(g => g.PerPlayer).Sum(g => (long)world.Map!.Width * world.Map.Height * g.ElementBytes);
        if (!scripted) Assert.True(held <= all - 6 * perPlayer, $"{held} of {all} plane bytes held");
        if (!compareHash) return;
        // the same run without the mirror: the dirty tracking and the patches change nothing of the game
        var plain = Build(mapName, scripted);
        Host(plain).Step(ticks);
        Assert.Equal(plain.ComputeStateHash(), world.ComputeStateHash());
    }

    static World Build(string map, bool scripted) => scripted ? MatchKit.BuildScripted(MatchKit.Map(map)) : MatchKit.Build(MatchKit.Map(map));

    static SimHost Host(World world) =>
        new(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed));

    // every plane of every published grid: the mirror's values equal the live grid's; and the map view's cell reads agree
    static void AssertEqual(World world, GridMirror mirror, List<PublishedGrid> grids, Dictionary<MapLayer, byte[]> scratch)
    {
        foreach (var grid in grids)
        {
            var (w, h) = grid.Size(world);
            if (!scratch.TryGetValue(grid.Layer, out var live)) scratch[grid.Layer] = live = new byte[w * h * grid.ElementBytes];
            for (int p = 0; p < (grid.PerPlayer ? MatchSetup.SlotCount : 1); p++)
            {
                int plane = grid.PerPlayer ? p : -1;
                grid.Copy(world, GridRect.All(w, h), plane, live);
                if (!mirror.Values<byte>(grid.Layer, plane).SequenceEqual(live))
                    Assert.Fail($"{grid.Layer} (plane {plane}) differs from the live grid after tick {world.Tick}");
            }
        }
        var map = world.Map!;
        for (int y = 0; y < map.Height; y += 7)
            for (int x = 0; x < map.Width; x += 5)
            {
                var c = new MapPos(x, y);
                Assert.Equal(map.ObjectAt(c, CellLayer.Building), mirror.ObjectAt(c, CellLayer.Building));
                Assert.Equal(map.ObjectAt(c, CellLayer.Street), mirror.ObjectAt(c, CellLayer.Street));
                Assert.Equal(map.ConstructionFlagsAt(c, 0), mirror.ConstructionFlagsAt(c, 0));
                Assert.Equal(map.IsExplored(c, 1), mirror.IsExplored(c, 1));
                Assert.Equal(map.ResourceAt(c), mirror.ResourceAt(c));
                Assert.Equal(map.ContinentAt(c), mirror.ContinentAt(c));
            }
    }
}
