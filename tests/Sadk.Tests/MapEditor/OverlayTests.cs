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

    /// <summary>
    /// The ambient sounds' labels (the maintainer's tester, 2026-12-11: a name per emitter piled up): emitters of one sound within
    /// the reach of a group's first share its label, at their middle, with their number; another sound, or one farther away, has a
    /// label of its own; the order of the map decides the groups.
    /// </summary>
    [Fact]
    public void AmbientEmittersCloseTogetherShareALabel()
    {
        var groups = MapDataLayers.LabelGroups(
        [
            (7, new Godot.Vector3(0, 5, 0)), (7, new Godot.Vector3(10, 9, 0)), (3, new Godot.Vector3(5, 0, 5)),
            (7, new Godot.Vector3(0, 0, 20)), (7, new Godot.Vector3(100, 0, 0)),
        ], 30);
        Assert.Equal(3, groups.Count);
        Assert.Equal((7, 3), (groups[0].Type, groups[0].Count));
        Assert.Equal(new Godot.Vector3(10 / 3f, 14 / 3f, 20 / 3f), groups[0].Middle);
        Assert.Equal((3, 1), (groups[1].Type, groups[1].Count));
        Assert.Equal((7, new Godot.Vector3(100, 0, 0), 1), groups[2]);
    }

    /// <summary>
    /// The editor camera's steepest tilt by its distance (map-editor.md §3, the camera; the maintainer's tester, 2026-12-11: zoomed
    /// in, the camera ran into the ground): the match camera's unlocked zoom tilt (<c>CameraRules.TiltOf</c>, the original's −0.5,
    /// −0.6 and −0.8 at zoom 0, 1 and 2 with the eye's height taken 1.4 times): about 39°, 46° and 62°, never steeper farther out.
    /// </summary>
    [Fact]
    public void TheEditorCameraFlattensNearTheGround()
    {
        float Degrees(float d) => Godot.Mathf.RadToDeg(Core.Game.Rendering.Camera.CameraRules.PitchAt(d));
        Assert.Equal(38.94f, Degrees(0), 1);
        Assert.Equal(46.40f, Degrees(21), 1);
        Assert.Equal(61.82f, Degrees(42), 1);
        Assert.Equal(61.82f, Degrees(3000), 1);
        for (float d = 0; d < 60; d += 0.5f) Assert.True(Degrees(d + 0.5f) >= Degrees(d) - 1e-4f);
        // the editor's start tilt of 50° holds from about two zoom steps out, nearer it flattens
        Assert.True(Degrees(10) < 50 && Degrees(40) > 50);
    }
}
