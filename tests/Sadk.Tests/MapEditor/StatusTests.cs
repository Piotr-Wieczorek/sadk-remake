using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.MapEditor;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The status bar (docs/remake/map-editor.md §2): the user's choice and order of the fields, and what the fields that ask the
/// game show (the slope class, the building spot, the player area).
/// </summary>
public sealed class StatusTests
{
    /// <summary>
    /// A field switched on goes to the end, switched off leaves; a field dragged onto another moves before it, to the end without
    /// one, and an unknown field changes nothing.
    /// </summary>
    [Fact]
    public void FieldsAreSwitchedAndMoved()
    {
        string[] ids = ["a", "b", "c"];
        Assert.Equal(["a", "b", "c", "d"], EditorStatus.Toggled(ids, "d"));
        Assert.Equal(["a", "c"], EditorStatus.Toggled(ids, "b"));
        Assert.Equal(["c", "a", "b"], EditorStatus.Moved(ids, "c", "a"));
        Assert.Equal(["b", "c", "a"], EditorStatus.Moved(ids, "a", null));
        Assert.Equal(["a", "c", "b"], EditorStatus.Moved(ids, "b", "x"));
        Assert.Equal(ids, EditorStatus.Moved(ids, "x", "a"));
    }

    /// <summary>
    /// The building spot names the largest size the construction flags allow (<c>ConstructionMap_ComputeCellFlags</c>
    /// S 00675610), a flag only when no building fits.
    /// </summary>
    [Fact]
    public void TheSpotIsTheLargestSize()
    {
        Assert.Equal("large", EditorStatus.SpotKey(7 | 0x20));
        Assert.Equal("medium", EditorStatus.SpotKey(3 | 0x20));
        Assert.Equal("small", EditorStatus.SpotKey(1));
        Assert.Equal("mine", EditorStatus.SpotKey(8 | 0x20));
        Assert.Equal("harbour", EditorStatus.SpotKey(0x10));
        Assert.Equal("flag", EditorStatus.SpotKey(0x20));
        Assert.Equal("none", EditorStatus.SpotKey(0));
    }

    /// <summary>
    /// The player area is the nearest start position (the first of equally near ones), none without start positions.
    /// </summary>
    [Fact]
    public void TheAreaIsTheNearestStart()
    {
        MapPos[] starts = [new(10, 10), new(40, 10)];
        Assert.Equal((0, 0), EditorStatus.NearestStart(starts, new MapPos(10, 10)));
        Assert.Equal(1, EditorStatus.NearestStart(starts, new MapPos(38, 12))!.Value.Player);
        Assert.Null(EditorStatus.NearestStart([], new MapPos(5, 5)));
    }

    /// <summary>
    /// A cell raised above its neighbours shows the height difference to the lowest of them and the game's slope class for it
    /// (<c>Elevation_HeightDiffToSlopeClass</c> S 00675d30).
    /// </summary>
    [Fact]
    public void TheSlopeIsTheSteepestNeighbour()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        int h = map.HeightAt(cell.SampleVertex);
        var edit = new MapEditing(world);
        edit.Begin("raise");
        edit.SetHeight(cell.SampleVertex, h + 3000);
        edit.End();
        int steepest = EditorStatus.Steepest(map, cell);
        Assert.True(steepest < -2400, $"steepest {steepest}");
        Assert.Equal(-4, SlopeRules.SlopeClass(steepest));
    }
}
