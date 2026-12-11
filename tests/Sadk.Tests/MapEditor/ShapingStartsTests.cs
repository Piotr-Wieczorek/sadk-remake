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

    /// <summary>
    /// A start position's player (the maintainer's tester, 2026-12-11: the default AI difficulty, and the tribe): its kind, computer
    /// level and tribe are set one change each and written into the map's info (map-format.md §4.2), the original's fields; a
    /// value that is none of them changes nothing. A start position placed seats a closed player, a computer (the local human for
    /// player 1), and keeps the stored level. Undone, the map part is as before.
    /// </summary>
    [Fact]
    public void APlayersKindLevelAndTribeAreSetAndSeated()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var registry = MatchKit.Registry;
        var slots = edit.PlayerSlots.ToArray();
        // a tribe slot 1 does not have (steinfjord stores the Scots)
        int other = registry.Entries(Sadk.Engine.Content.BaseKinds.Tribe).Select(t => t.Id).First(t => t != slots[1].Tribe);
        Assert.Equal((SlotKind.Closed, 2), (slots[2].Kind, slots[2].AiLevel));
        var before = Export(world);

        edit.Begin("add");
        Assert.Equal(2, edit.AddStartPosition(new MapPos(world.System<MapSystem>().Width / 2, world.System<MapSystem>().Height / 2)));
        var added = edit.End();
        Assert.Equal(slots[2] with { Kind = SlotKind.Computer }, edit.PlayerSlots[2]);
        Assert.Equal(slots[..2], edit.PlayerSlots.Take(2));

        edit.Begin("player");
        Assert.False(edit.SetPlayerAiLevel(1, 3));
        Assert.False(edit.SetPlayerAiLevel(1, -1));
        Assert.False(edit.SetPlayerAiLevel(1, slots[1].AiLevel));
        Assert.True(edit.SetPlayerAiLevel(1, 0));
        Assert.False(edit.SetPlayerTribe(1, 12345));
        Assert.True(edit.SetPlayerTribe(1, other));
        Assert.True(edit.SetPlayerTribe(2, -1));
        Assert.False(edit.SetPlayerKind(1, (SlotKind)7));
        Assert.True(edit.SetPlayerKind(2, SlotKind.Closed));
        Assert.False(edit.SetPlayerKind(8, SlotKind.Computer));
        var changed = edit.End();
        Assert.Equal(slots[1] with { AiLevel = 0, Tribe = other }, edit.PlayerSlots[1]);
        Assert.Equal(slots[2] with { Tribe = -1 }, edit.PlayerSlots[2]);

        // the original's fields, written as such
        var info = S2mReader.Parse(Export(world), _ => false).Info;
        Assert.Equal((other, 0), (info.Players[1].Tribe, info.Players[1].Ai));
        Assert.Equal((0, -1), (info.PlayerController[2], info.Players[2].Tribe));

        edit.Undo(changed);
        edit.Undo(added);
        Assert.Equal(before, Export(world));
        edit.Redo(added);
        edit.Redo(changed);
        Assert.Equal(other, edit.PlayerSlots[1].Tribe);
        edit.Undo(changed);
        edit.Undo(added);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// On a new map every slot is closed (<c>MapInfo::Reset</c> S 0052b8d0); the start positions placed there make player 1 the
    /// local human and the others computers, as in every shipped map, so a free game on the map has its opponents.
    /// </summary>
    [Fact]
    public void StartPositionsOnANewMapSeatTheHumanAndComputers()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        edit.Begin("clear");
        Assert.True(edit.SetStartPositions([]));
        for (int k = 0; k < edit.PlayerSlots.Count; k++) edit.SetPlayerKind(k, SlotKind.Closed);
        edit.End();
        Assert.All(edit.PlayerSlots, s => Assert.Equal(SlotKind.Closed, s.Kind));
        edit.Begin("place");
        edit.AddStartPosition(new MapPos(10, 10));
        edit.AddStartPosition(new MapPos(20, 20));
        edit.SetStartPositions([new MapPos(10, 10), new MapPos(20, 20), new MapPos(30, 30)]);
        edit.End();
        Assert.Equal([SlotKind.LocalHuman, SlotKind.Computer, SlotKind.Computer, SlotKind.Closed],
            edit.PlayerSlots.Take(4).Select(s => s.Kind));
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}
