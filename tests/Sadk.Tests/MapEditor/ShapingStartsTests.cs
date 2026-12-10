using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The start positions and the players' colours in set-up mode (<see cref="MapEditing"/>, docs/remake/map-editor.md §4.3,
/// Start positions), on a converted shipped map: every change undone gives the map part back byte for byte.
/// </summary>
public sealed class ShapingStartsTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    /// <summary>
    /// A start position placed becomes the next player's; one removed lets the later ones move up a number; a cell that is no
    /// start position is left alone (the original's erase runs past the list there, S 00674ed0). Each edit undone and redone
    /// gives the map part back exactly.
    /// </summary>
    [Fact]
    public void StartPositionsAreAddedAndRemovedAndUndone()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var starts = edit.StartPositions.ToList();
        Assert.Equal(2, starts.Count);
        var before = Export(world);

        var cell = new MapPos(world.System<MapSystem>().Width / 2, world.System<MapSystem>().Height / 2);
        edit.Begin("add");
        Assert.Equal(2, edit.AddStartPosition(cell));
        Assert.Equal(-1, edit.AddStartPosition(cell));
        Assert.Equal(-1, edit.AddStartPosition(new MapPos(-1, 3)));
        var added = edit.End();
        Assert.Equal(starts.Append(cell), edit.StartPositions);
        var after = Export(world);
        Assert.NotEqual(before, after);

        edit.Begin("remove");
        Assert.False(edit.RemoveStartPosition(new MapPos(1, 1)));
        Assert.True(edit.RemoveStartPosition(starts[0]));
        var removed = edit.End();
        Assert.Equal(new[] { starts[1], cell }, edit.StartPositions);

        edit.Undo(removed);
        Assert.Equal(after, Export(world));
        edit.Undo(added);
        Assert.Equal(before, Export(world));
        edit.Redo(added);
        edit.Redo(removed);
        Assert.Equal(new[] { starts[1], cell }, edit.StartPositions);
        edit.Undo(removed);
        edit.Undo(added);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Two start positions trade numbers and keep the slots' colours; a colour chosen for a player is taken from the player who
    /// had it, who gets the old one. Undone, the map part is as before.
    /// </summary>
    [Fact]
    public void NumbersAndColoursTrade()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var starts = edit.StartPositions.ToList();
        var colours = edit.PlayerSlots.Select(s => s.Colour).ToArray();
        var before = Export(world);

        edit.Begin("swap");
        Assert.False(edit.SwapStartPositions(0, 0));
        Assert.False(edit.SwapStartPositions(0, 5));
        Assert.True(edit.SwapStartPositions(0, 1));
        var swapped = edit.End();
        Assert.Equal(new[] { starts[1], starts[0] }, edit.StartPositions);
        Assert.Equal(colours, edit.PlayerSlots.Select(s => s.Colour));

        edit.Begin("colour");
        Assert.False(edit.SetPlayerColour(0, colours[0]));
        Assert.True(edit.SetPlayerColour(0, colours[1]));
        var recoloured = edit.End();
        Assert.Equal(colours[1], edit.PlayerSlots[0].Colour);
        Assert.Equal(colours[0], edit.PlayerSlots[1].Colour);

        edit.Undo(recoloured);
        edit.Undo(swapped);
        Assert.Equal(before, Export(world));
        edit.Redo(swapped);
        edit.Redo(recoloured);
        Assert.Equal(colours[1], edit.PlayerSlots[0].Colour);
        edit.Undo(recoloured);
        edit.Undo(swapped);
        Assert.Equal(before, Export(world));
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}
