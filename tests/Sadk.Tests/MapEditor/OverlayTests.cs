using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Core.MapEditor;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// What the View menu's Building spots overlay asks the game (docs/remake/map-editor.md §3, View): the waterway marks are the
/// game's own water street rule (<c>net.waterStreet</c>, <c>Map_IsShallowWaterCell</c> S 0052e550 with the data's maximum depth),
/// and the building spots are the construction flags the game computes for a player's cell, every cell counting as that player's
/// (<see cref="GameQuery.AllOwnedBy"/>).
/// </summary>
public sealed class OverlayTests(ITestOutputHelper output)
{
    /// <summary>
    /// Every water cell the editor marks lies between the water level and the data's maximum depth below it
    /// (<c>cfg_setMaxWaterStreetWaterDepth</c>), and every such cell is marked; a height edit that lowers a marked cell below the
    /// maximum takes its mark away.
    /// </summary>
    [Fact]
    public void WaterwayMarksAreTheGamesShallowWater()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        int max = world.System<VillageSystem>().GameConfig.MaxWaterStreetWaterDepth;
        Assert.True(max > 0);
        int marked = 0;
        MapPos? some = null;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                int depth = map.WaterLevel - map.HeightAt(cell.SampleVertex);
                bool shallow = depth > 0 && depth <= max;
                Assert.Equal(shallow, EditorOverlays.IsWaterway(net, cell));
                if (!shallow) continue;
                marked++;
                some ??= cell;
            }
        output.WriteLine($"{marked} waterway cells, maximum depth {max}");
        Assert.True(marked > 0);

        var edit = new MapEditing(world);
        edit.Begin("deepen");
        edit.SetHeight(some!.Value.SampleVertex, map.WaterLevel - max - 1);
        edit.End();
        Assert.False(EditorOverlays.IsWaterway(net, some.Value));
    }

    /// <summary>
    /// The building spots of an untouched map: the flags the game computes with every cell player 0's give spots on the land
    /// (sizes 7, 3, 1, mines 8) and none on the water, and only the cells the territory-bound question would give a player who
    /// owned them.
    /// </summary>
    [Fact]
    public void BuildingSpotsAreTheGamesConstructionFlags()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        var sizes = new Dictionary<uint, int>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                uint flags = EditorOverlays.SpotFlags(query, cell);
                if (map.HasBits(cell, GridBits.Water)) Assert.Equal(0u, flags & 0x1fu & ~0x10u);
                uint size = flags & 0x1f;
                sizes[size] = sizes.GetValueOrDefault(size) + 1;
                // nobody owns a cell of the editor's world: the game's own question gives nothing
                Assert.Equal(0u, map.Query.ComputeCellFlags(cell, EditorOverlays.AskedPlayer));
            }
        output.WriteLine(string.Join(", ", sizes.OrderBy(s => s.Key).Select(s => $"0x{s.Key:x}: {s.Value}")));
        Assert.True(sizes.GetValueOrDefault(7u) > 0);
        Assert.True(sizes.GetValueOrDefault(3u) > 0);
        Assert.True(sizes.GetValueOrDefault(1u) > 0);
    }
}
