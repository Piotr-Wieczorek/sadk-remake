using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── Start positions (map-editor.md §4.3, Start positions; MapInfo's start positions and slots, map-format.md §4.2) ───

    /// <summary>
    /// The start positions in map order: start position i is player slot i's, where the headquarters stands at a new game's
    /// start.
    /// </summary>
    public IReadOnlyList<MapPos> StartPositions => Map.Info.StartPositions;

    /// <summary>
    /// The eight player slots of the map info (kind, tribe, colour, team, computer level, name).
    /// </summary>
    public IReadOnlyList<MatchSlot> PlayerSlots => Map.Info.Slots;

    /// <summary>
    /// The original editor's Start Positions tool, left button (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 1): when the
    /// cell is not a start position yet (<c>MapInfo::HasStartPosition</c> S 00529870), it is appended
    /// (<c>MapInfo::AddStartPosition</c> S 005294c0) and becomes the start position of the next player without one; no terrain
    /// test and no upper count, as the original's. Returns the new start position's index, or −1 when the cell was one already
    /// or lies outside the map.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int AddStartPosition(MapPos cell)
    {
        Require();
        if (!Map.InMap(cell) || StartPositions.Contains(cell)) return -1;
        var after = StartPositions.Append(cell).ToArray();
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), after, Colours(), Colours()));
        return after.Length - 1;
    }

    /// <summary>
    /// The original editor's Start Positions tool, right button (<c>MapInfo::RemoveStartPosition</c> S 005294d0): the first start
    /// position on the cell is erased, the later ones move up a number. False when the cell is not a start position.
    /// <para>
    /// [original-bug] S 00674ed0: the original's erase (<c>Stl_VectorMapPos_EraseValue</c>) does not test "not found" and on a
    /// cell that is no start position shifts memory past the vector's end until the process ends; the remake does nothing there.
    /// </para>
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool RemoveStartPosition(MapPos cell)
    {
        Require();
        var list = StartPositions.ToList();
        int at = list.IndexOf(cell);
        if (at < 0) return false;
        list.RemoveAt(at);
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), list.ToArray(), Colours(), Colours()));
        return true;
    }

    /// <summary>
    /// Two start positions trade their numbers (players): the position of <paramref name="a"/> becomes player
    /// <paramref name="b"/>'s and the other way round; the players keep their colours. The remake's own (map-editor.md §4.3).
    /// False when either index is not a start position or both are the same.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SwapStartPositions(int a, int b)
    {
        Require();
        if (a == b || a < 0 || b < 0 || a >= StartPositions.Count || b >= StartPositions.Count) return false;
        var list = StartPositions.ToArray();
        (list[a], list[b]) = (list[b], list[a]);
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), list, Colours(), Colours()));
        return true;
    }

    /// <summary>
    /// A player slot's colour (MapInfo's colour index per slot, map-format.md §4.2); the slot that had the colour takes the
    /// slot's old one, so every player keeps a colour of their own. The remake's own (map-editor.md §4.3). False when nothing
    /// changes.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetPlayerColour(int slot, int colour)
    {
        Require();
        var before = Colours();
        if (slot < 0 || slot >= before.Length || before[slot] == colour) return false;
        var after = before.ToArray();
        int other = Array.IndexOf(before, colour);
        if (other >= 0) after[other] = before[slot];
        after[slot] = colour;
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), StartPositions.ToArray(), before, after));
        return true;
    }

    int[] Colours() => PlayerSlots.Select(s => s.Colour).ToArray();

    void Apply(StartsChange change)
    {
        change.Redo(World);
        Note(change);
    }

    /// <summary>
    /// A change of the start positions and the slots' colours, before and after.
    /// </summary>
    sealed class StartsChange(Map.MapInfoState info, MapPos[] startsBefore, MapPos[] startsAfter, int[] coloursBefore, int[] coloursAfter)
        : IEditChange
    {
        public void Undo(World world) => Write(startsBefore, coloursBefore);

        public void Redo(World world) => Write(startsAfter, coloursAfter);

        void Write(MapPos[] starts, int[] colours)
        {
            info.SetStartPositions(starts);
            for (int k = 0; k < colours.Length; k++)
                if (info.Slots[k].Colour != colours[k]) info.SetSlot(k, info.Slots[k] with { Colour = colours[k] });
        }

        public long Bytes => 64 + (startsBefore.Length + startsAfter.Length) * 8L + 64;
    }
}
